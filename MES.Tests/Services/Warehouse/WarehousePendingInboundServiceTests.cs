using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Services.Warehouse;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 仓库入库页「未完成待入库」卡片数据源：
/// 采购（Open/Partial）、委外穿孔子项（未完成且单头已发出）、委外制成品（未完成且已发出）。
/// </summary>
public class WarehousePendingInboundServiceTests : TestBase
{
    private static PurchaseOrder Purchase(
        string orderNo, PurchaseOrderStatus status, decimal weight = 1000m,
        decimal received = 300m, string supplier = "甲供应商", string sourceWo = "WO-1",
        MaterialForm form = MaterialForm.RoughTube)
        => new()
        {
            OrderNo = orderNo,
            Status = status,
            MaterialCategory = form,
            PlantGrade = "20#",
            Specification = "Φ108×6",
            Weight = weight,
            ReceivedWeight = received,
            ReceivedQuantity = 3,
            Quantity = 10,
            OrderDate = new DateTime(2026, 12, 1),
            RequiredDate = new DateTime(2026, 12, 10),
            SupplierName = supplier,
            SupplierId = 1,
            SourceWorkOrderNo = sourceWo
        };

    [Fact]
    public async Task 采购_只返回开放与部分到货_余量按重量差计算()
    {
        var ctx = CreateDbContext();
        ctx.PurchaseOrders.AddRange(
            Purchase("CG1", PurchaseOrderStatus.Open, weight: 1000m, received: 0m),
            Purchase("CG2", PurchaseOrderStatus.Partial, weight: 1000m, received: 400m),
            Purchase("CG3", PurchaseOrderStatus.Completed),
            Purchase("CG4", PurchaseOrderStatus.OverReceived));
        await ctx.SaveChangesAsync();

        var result = await new WarehousePendingInboundService(ctx).GetPendingPurchasesAsync(WarehouseCodes.Raw);

        result.Select(r => r.OrderNo).Should().BeEquivalentTo("CG1", "CG2");
        result.Single(r => r.OrderNo == "CG2").RemainingWeight.Should().Be(600m);
        result.Single(r => r.OrderNo == "CG2").Status.Should().Be(nameof(PurchaseOrderStatus.Partial));
        result.Single(r => r.OrderNo == "CG2").MaterialCategory.Should().Be(nameof(MaterialForm.RoughTube));
    }

    [Fact]
    public async Task 采购_关键字过滤单号与供应商()
    {
        var ctx = CreateDbContext();
        ctx.PurchaseOrders.AddRange(
            Purchase("CG260601001", PurchaseOrderStatus.Open, supplier: "乙供应商"),
            Purchase("CG260601002", PurchaseOrderStatus.Open, supplier: "甲供应商"));
        await ctx.SaveChangesAsync();

        var svc = new WarehousePendingInboundService(ctx);

        (await svc.GetPendingPurchasesAsync(null, "甲")).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG260601002");
        (await svc.GetPendingPurchasesAsync(null, "1001")).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG260601001");
    }

    [Fact]
    public async Task 采购_按目标仓库允许形态过滤_圆棒库不显示荒管()
    {
        var ctx = CreateDbContext();
        ctx.PurchaseOrders.AddRange(
            Purchase("CG-RB", PurchaseOrderStatus.Open, form: MaterialForm.RoundBar),
            Purchase("CG-RT", PurchaseOrderStatus.Open, form: MaterialForm.RoughTube),
            Purchase("CG-FG", PurchaseOrderStatus.Open, form: MaterialForm.Finished));
        await ctx.SaveChangesAsync();

        var svc = new WarehousePendingInboundService(ctx);

        (await svc.GetPendingPurchasesAsync(WarehouseCodes.RoundBar)).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG-RB");
        (await svc.GetPendingPurchasesAsync(WarehouseCodes.Raw)).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG-RT");
        (await svc.GetPendingPurchasesAsync(WarehouseCodes.ExternalFinished)).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG-FG");
        // 未指定仓库（或未知仓库）不过滤
        (await svc.GetPendingPurchasesAsync(null)).Select(r => r.OrderNo)
            .Should().BeEquivalentTo("CG-RB", "CG-RT", "CG-FG");
    }

    [Fact]
    public async Task 委外穿孔_只返回已发出单头的未完成子项()
    {
        var ctx = CreateDbContext();
        var ww1 = Order("WW1");
        var ww2 = Order("WW2");
        ctx.SubcontractOrders.AddRange(ww1, ww2);
        // 子项冗余列 OrderNo 不赋值（常规建单路径不写，真库全 NULL）→ 必须回落单头导航取单号
        ctx.SubcontractReturnItems.AddRange(
            Item(ww1, 1, SubcontractOrderStatus.Sent, required: 1000m, returned: 0m),
            Item(ww1, 2, SubcontractOrderStatus.PartialReturned, required: 1000m, returned: 400m),
            Item(ww1, 3, SubcontractOrderStatus.Completed, required: 1000m, returned: 1000m),
            Item(ww1, 4, SubcontractOrderStatus.Sent, required: 1000m, forceCompleted: true),
            // WW2 未发出：无 SubcontractOut 出库记录 → 不显示
            Item(ww2, 1, SubcontractOrderStatus.Sent, required: 1000m));
        // WW1 已发出
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = 1,
            InventoryBatchNo = "IB-WW1",
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW1",
            OutboundQuantity = 10,
            OutboundWeight = 2000m,
            OutboundDate = new DateTime(2026, 12, 1)
        });
        await ctx.SaveChangesAsync();

        var result = await new WarehousePendingInboundService(ctx).GetPendingPiercingsAsync(WarehouseCodes.Raw);

        result.Select(r => (r.OrderNo, r.Sequence))
            .Should().BeEquivalentTo(new[] { ("WW1", 1), ("WW1", 2) });
        result.Single(r => r.Sequence == 2).RemainingWeight.Should().Be(600m);
        result.Single(r => r.Sequence == 2).Status.Should().Be(nameof(SubcontractOrderStatus.PartialReturned));
        result.Single(r => r.Sequence == 1).SupplierName.Should().Be("甲供应商");
    }

    [Fact]
    public async Task 委外穿孔_按目标仓库允许形态过滤_荒管库不显示半成品子项()
    {
        var ctx = CreateDbContext();
        var ww1 = Order("WW1");
        ctx.SubcontractOrders.Add(ww1);
        ctx.SubcontractReturnItems.AddRange(
            Item(ww1, 1, SubcontractOrderStatus.Sent, required: 1000m, form: MaterialForm.RoughTube),
            Item(ww1, 2, SubcontractOrderStatus.Sent, required: 1000m, form: MaterialForm.SemiFinished));
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = 1,
            InventoryBatchNo = "IB-WW1",
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW1",
            OutboundQuantity = 10,
            OutboundWeight = 2000m,
            OutboundDate = new DateTime(2026, 12, 1)
        });
        await ctx.SaveChangesAsync();

        var svc = new WarehousePendingInboundService(ctx);

        (await svc.GetPendingPiercingsAsync(WarehouseCodes.Raw)).Select(r => r.Sequence)
            .Should().BeEquivalentTo(new[] { 1 });
        (await svc.GetPendingPiercingsAsync(null)).Select(r => r.Sequence)
            .Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [Fact]
    public async Task 委外穿孔_圆棒库_单头级未加工退回_无序号()
    {
        var ctx = CreateDbContext();
        var ww1 = Order("WW-RB");
        ww1.OutMaterialCategory = MaterialForm.RoundBar;
        ww1.OutQuantity = 30;
        ww1.OutWeight = 300m;
        var ww2 = Order("WW-CMP");
        ww2.OutQuantity = 30;
        ww2.OutWeight = 300m;
        ww2.Status = SubcontractOrderStatus.Completed;
        var ww3 = Order("WW-NOT-SENT");
        ww3.OutQuantity = 30;
        ww3.OutWeight = 300m;
        ctx.SubcontractOrders.AddRange(ww1, ww2, ww3);

        // 仅 WW-RB 已发出；WW-CMP 已完成、WW-NOT-SENT 未发出 → 均不显示
        // ⚠️ 实发（20 支/260kg）故意与计划（30 支/300kg）不同 → 单头行数据值须取实发
        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = 1, InventoryBatchNo = "IB-1", OutboundType = OutboundType.SubcontractOut, SourceOrderNo = "WW-RB", OutboundQuantity = 20, OutboundWeight = 260m, OutboundDate = new DateTime(2026, 12, 1) },
            new OutboundRecord { InventoryBatchId = 2, InventoryBatchNo = "IB-2", OutboundType = OutboundType.SubcontractOut, SourceOrderNo = "WW-CMP", OutboundQuantity = 30, OutboundWeight = 300m, OutboundDate = new DateTime(2026, 12, 1) });
        // 已回收：圆棒未加工 5支/50kg + 荒管 10支/100kg（单头行取全部形态合计）
        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "IB-RB", WarehouseId = 1, SourceOrderNo = "WW-RB", MaterialForm = MaterialForm.RoundBar, InitialQuantity = 5, InitialWeight = 50m, InboundSource = "Subcontract", SourceName = "甲供应商", PlantGrade = "20#", Specification = "Φ108" },
            new InventoryBatch { InventoryBatchNo = "IB-RT", WarehouseId = 1, SourceOrderNo = "WW-RB", MaterialForm = MaterialForm.RoughTube, InitialQuantity = 10, InitialWeight = 100m, InboundSource = "Subcontract", SourceName = "甲供应商", PlantGrade = "20#", Specification = "Φ89" });
        await ctx.SaveChangesAsync();

        var svc = new WarehousePendingInboundService(ctx);

        var roundBarRows = await svc.GetPendingPiercingsAsync(WarehouseCodes.RoundBar);
        var row = roundBarRows.Should().ContainSingle().Subject;
        row.OrderNo.Should().Be("WW-RB");
        row.Sequence.Should().BeNull();
        row.MaterialCategory.Should().Be(nameof(MaterialForm.RoundBar));
        // 应回取实发（20 支/260kg），而非计划（30 支/300kg）
        row.RequiredQuantity.Should().Be(20);
        row.RequiredWeight.Should().Be(260m);
        row.ReturnedQuantity.Should().Be(15);
        row.ReturnedWeight.Should().Be(150m);
        row.RemainingWeight.Should().Be(110m);

        // 荒管库仍只列子项行（无子项 → 空），不会出现圆棒单头行
        (await svc.GetPendingPiercingsAsync(WarehouseCodes.Raw)).Should().BeEmpty();
    }

    [Fact]
    public async Task 委外穿孔_圆棒库_单头形态与实际发出批不一致_按发出批形态计入()
    {
        var ctx = CreateDbContext();
        // 单头误记 RoughTube（人工选择），实际发出批为圆棒 → 应按发出批归圆棒库
        var ww = Order("WW-MISMATCH");
        ww.OutMaterialCategory = MaterialForm.RoughTube;
        ww.OutQuantity = 13;
        ww.OutWeight = 3488m;
        ctx.SubcontractOrders.Add(ww);
        // 实发（12 支/3400kg）与计划（13 支/3488kg）不同 → 单头行数据值须取实发
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = 1,
            InventoryBatchNo = "CK-OUT-1",
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW-MISMATCH",
            OutboundQuantity = 12,
            OutboundWeight = 3400m,
            OutboundDate = new DateTime(2026, 12, 7)
        });
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-OUT-1",
            WarehouseId = 22,
            MaterialForm = MaterialForm.RoundBar,
            InitialQuantity = 13,
            InitialWeight = 3488m,
            InboundSource = "Subcontract",
            SourceName = "甲供应商",
            PlantGrade = "20#",
            Specification = "Φ108"
        });
        await ctx.SaveChangesAsync();

        var svc = new WarehousePendingInboundService(ctx);

        var row = (await svc.GetPendingPiercingsAsync(WarehouseCodes.RoundBar))
            .Should().ContainSingle().Subject;
        row.OrderNo.Should().Be("WW-MISMATCH");
        row.Sequence.Should().BeNull();
        row.MaterialCategory.Should().Be(nameof(MaterialForm.RoundBar));
        // 应回取实发（12 支/3400kg），而非计划（13 支/3488kg）
        row.RequiredQuantity.Should().Be(12);
        row.RequiredWeight.Should().Be(3400m);
        row.RemainingWeight.Should().Be(3400m);

        // 荒管库不因单头字段 RoughTube 误列（实际发出形态为圆棒）
        (await svc.GetPendingPiercingsAsync(WarehouseCodes.Raw)).Should().BeEmpty();
    }

    [Fact]
    public async Task 委外制成品_未发出不显示_已完成不显示_剩余按完成线计算()
    {
        var ctx = CreateDbContext();
        ctx.SubcontractFinishedOrders.AddRange(
            Finished("WZ1", SubcontractOrderStatus.PartialReturned, rate: 96.5m),
            Finished("WZ2", SubcontractOrderStatus.Sent, rate: 96.5m),   // 实发 0 → 不显示
            Finished("WZ3", SubcontractOrderStatus.Completed, rate: 96.5m));
        ctx.OutboundRecords.AddRange(
            new OutboundRecord
            {
                InventoryBatchId = 1, InventoryBatchNo = "IB-WZ1",
                OutboundType = OutboundType.SubcontractManufacturingOut,
                SourceOrderNo = "WZ1", OutboundQuantity = 10, OutboundWeight = 1000m,
                OutboundDate = new DateTime(2026, 12, 1)
            },
            new OutboundRecord
            {
                InventoryBatchId = 2, InventoryBatchNo = "IB-WZ3",
                OutboundType = OutboundType.SubcontractManufacturingOut,
                SourceOrderNo = "WZ3", OutboundQuantity = 10, OutboundWeight = 1000m,
                OutboundDate = new DateTime(2026, 12, 1)
            });
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB-IN-1",
            WarehouseId = 1,
            InitialQuantity = 5,
            InitialWeight = 500m,
            SourceOrderNo = "WZ1",
            InboundSource = "SubcontractManufacturing",
            PlantGrade = "20#",
            Specification = "Φ89",
            SourceName = "甲供应商"
        });
        await ctx.SaveChangesAsync();

        var result = await new WarehousePendingInboundService(ctx).GetPendingSubcontractFinishedAsync(WarehouseCodes.ExternalFinished);

        result.Select(r => r.OrderNo).Should().BeEquivalentTo("WZ1");
        var row = result.Single();
        row.ActualOutWeight.Should().Be(1000m);
        row.InWeight.Should().Be(500m);
        row.CompletionLineWeight.Should().Be(965m);
        row.RemainingWeight.Should().Be(465m);
        row.OutMaterialForm.Should().Be(nameof(MaterialForm.SemiFinished));
    }

    private static SubcontractOrder Order(string orderNo) => new()
    {
        OrderNo = orderNo,
        SupplierId = 1,
        SupplierName = "甲供应商",
        OrderDate = new DateTime(2026, 12, 1),
        ProcessType = "穿孔",
        OutMaterialCategory = MaterialForm.RoundBar,
        OutPlantGrade = "20#",
        OutSpecification = "Φ108",
        ReturnDeadline = new DateTime(2026, 12, 20)
    };

    private static SubcontractReturnItem Item(
        SubcontractOrder order, int sequence, SubcontractOrderStatus status,
        decimal required, decimal returned = 0m, bool forceCompleted = false,
        MaterialForm form = MaterialForm.RoughTube)
        => new()
        {
            // OrderNo 冗余列刻意留空：常规建单不写入，查询须回落 SubcontractOrder.OrderNo
            SubcontractOrder = order,
            Sequence = sequence,
            MaterialCategory = form,
            PlantGrade = "20#",
            ProcessSpecification = "Φ89×6",
            RequiredQuantity = 10,
            RequiredWeight = required,
            ReturnedQuantity = returned > 0 ? 5 : 0,
            ReturnedWeight = returned,
            ProcessStatus = status.ToString(),
            IsForceCompleted = forceCompleted,
            SourceWorkOrderNo = "WO-1"
        };

    private static SubcontractFinishedOrder Finished(string orderNo, SubcontractOrderStatus status, decimal rate)
        => new()
        {
            OrderNo = orderNo,
            SupplierId = 1,
            SupplierName = "甲供应商",
            OrderDate = new DateTime(2026, 12, 1),
            OutMaterialForm = MaterialForm.SemiFinished,
            OutPlantGrade = "20#",
            OutSpecification = "Φ89",
            OutQuantity = 10,
            OutWeight = 1000m,
            TargetQuantity = 10,
            TargetWeight = 900m,
            RequiredRecoveryRate = rate,
            RequireRecoveryDate = new DateTime(2026, 12, 20),
            Status = status,
            WorkOrderNo = "WO-1"
        };
}
