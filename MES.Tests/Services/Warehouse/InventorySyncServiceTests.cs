using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using WorkOrderEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Services.Warehouse;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests.Services;

/// <summary>
/// 库存来源单同步服务测试：采购单/委外单到货字段与入库批次汇总一致，批次删光后应回退归零
/// </summary>
public class InventorySyncServiceTests : TestBase
{
    private InventorySyncService CreateService(AppDbContext ctx)
    {
        var configMock = new Mock<IConfigParameterService>();
        var woExecMock = new Mock<IWorkOrderExecutionService>();
        woExecMock.Setup(x => x.RefreshByWorkOrderNosAsync(It.IsAny<List<string>>()))
            .Returns(Task.CompletedTask);
        var loggerMock = new Mock<ILogger<InventorySyncService>>();
        return new InventorySyncService(ctx, configMock.Object, woExecMock.Object, loggerMock.Object,
            new MemoryCache(new MemoryCacheOptions()),
            new Mock<ISubcontractFinishedOrderService>().Object);
    }

    private async Task<PurchaseOrder> SeedPurchaseOrderAsync(AppDbContext ctx, string orderNo,
        PurchaseOrderStatus status, int? quantity, int receivedQty = 0, decimal receivedWt = 0m)
    {
        var order = new PurchaseOrder
        {
            OrderNo = orderNo,
            SupplierId = 1,
            SupplierName = "测试供应商",
            OrderDate = DateTime.Today,
            Status = status,
            MaterialCategory = MaterialForm.RoughTube,
            PlantGrade = "20#",
            Specification = "219*8",
            Quantity = quantity,
            Weight = 1000m,
            RequiredDate = DateTime.Today.AddDays(30),
            ReceivedQuantity = receivedQty,
            ReceivedWeight = receivedWt
        };
        ctx.PurchaseOrders.Add(order);
        await ctx.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_批次删光_采购单到货字段回退为零状态Open()
    {
        // 场景：采购单曾到货（残留快照），但关联批次已被删除（表内无匹配）→ 应回退为 0 / Open
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_RESIDUE001",
            PurchaseOrderStatus.Completed, quantity: 41, receivedQty: 1500, receivedWt: 32000m);
        order.LastArrivalDate = DateTime.Today;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "CG_RESIDUE001" });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(0);
        updated.ReceivedWeight.Should().Be(0m);
        updated.LastArrivalDate.Should().BeNull();
        updated.Status.Should().Be(PurchaseOrderStatus.Open);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_有批次_汇总到货并置状态()
    {
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_OK001", PurchaseOrderStatus.Open, quantity: 100);

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "BATCH001",
            InboundSource = "采购",
            SourceName = "测试供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 30,
            InitialWeight = 300m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "CG_OK001" });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(30);
        updated.ReceivedWeight.Should().Be(300m);
        updated.LastArrivalDate.Should().Be(DateTime.Today);
        updated.Status.Should().Be(PurchaseOrderStatus.Partial);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_支数已够但重量超量_判超量到货()
    {
        // 复现 CG260301075：采购量 30 支/680kg，实到 45 支/1417kg
        // 原支数口径 → 45>=30 判 Completed；重量口径 → 1417 > 680×1.05 且超出 737kg > 100kg → OverReceived
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_OVER001", PurchaseOrderStatus.Open, quantity: 30);
        order.Weight = 680m;
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "BATCH_OVER001",
            InboundSource = "采购",
            SourceName = "测试供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 45,
            InitialWeight = 1417m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "CG_OVER001" });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(45);
        updated.ReceivedWeight.Should().Be(1417m);
        updated.Status.Should().Be(PurchaseOrderStatus.OverReceived);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_有退货出库_按净到货重量判状态()
    {
        // 到货 1000kg（满量）后退货出库 200kg → 净到货 800kg < 1000×0.965 → Partial
        // ReceivedWeight 仍存总到货（退货另列显示），只有状态按净到货判定
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_RETSYNC001", PurchaseOrderStatus.Open, quantity: 100);

        var batch = new InventoryBatch
        {
            InventoryBatchNo = "BATCH_RETSYNC001",
            InboundSource = "采购",
            SourceName = "测试供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 100,
            InitialWeight = 1000m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = batch.InventoryBatchNo,
            SourceOrderNo = null,
            OutboundQuantity = 20,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "CG_RETSYNC001" });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedWeight.Should().Be(1000m);
        updated.Status.Should().Be(PurchaseOrderStatus.Partial);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_委外净回收96percent_按96_5percent完成线判部分回收()
    {
        // 2026-11-23：订单级完成线 = 基准重量 × 订单要求回收率，不再叠加绝对偏差
        // 无出库记录时基准回退计划发出重量 1000kg；回收 960 < 1000 × 96.5% = 965 → PartialReturned
        var ctx = CreateDbContext();
        var order = new SubcontractOrder
        {
            OrderNo = "WW_RATIO001",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 100,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(order);
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "BATCH_WW_RATIO001",
            InboundSource = "委外",
            SourceName = "委外供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 96,
            InitialWeight = 960m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "WW_RATIO001" });

        var updated = await ctx.SubcontractOrders.FindAsync(order.Id);
        updated!.Status.Should().Be(SubcontractOrderStatus.PartialReturned);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_委外净回收97percent_判已完成()
    {
        var ctx = CreateDbContext();
        var order = new SubcontractOrder
        {
            OrderNo = "WW_RATIO002",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 100,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(order);
        await ctx.SaveChangesAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "BATCH_WW_RATIO002",
            InboundSource = "委外",
            SourceName = "委外供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 97,
            InitialWeight = 970m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "WW_RATIO002" });

        var updated = await ctx.SubcontractOrders.FindAsync(order.Id);
        updated!.Status.Should().Be(SubcontractOrderStatus.Completed);
    }

    [Fact]
    public async Task SyncSourceOrdersAsync_委外订单按实发重量乘要求回收率判完成()
    {
        // 计划发出 1000kg，实际出库只有 900kg；回收 900kg、要求回收率 96.5%
        // 实发口径：900 ≥ 900 × 96.5% = 868.5 → Completed
        // （若仍按计划重量 1000 × 96.5% = 965 会误判为 PartialReturned）
        var ctx = CreateDbContext();

        var srcBatch = new InventoryBatch
        {
            InventoryBatchNo = "IB_WW_ACTUAL_SRC",
            InboundSource = "外购",
            SourceName = "圆钢供应商",
            MaterialForm = MaterialForm.RoundBar,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "150",
            InitialQuantity = 100,
            InitialWeight = 1200m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(srcBatch);
        await ctx.SaveChangesAsync();

        var order = new SubcontractOrder
        {
            OrderNo = "WW_ACTUAL001",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 100,
            OutWeight = 1000m,
            RequiredRecoveryRate = 96.5m
        };
        ctx.SubcontractOrders.Add(order);
        await ctx.SaveChangesAsync();

        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = srcBatch.Id,
            InventoryBatchNo = srcBatch.InventoryBatchNo,
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = order.OrderNo,
            OutboundQuantity = 90,
            OutboundWeight = 900m,
            OutboundDate = DateTime.Today
        });
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "BATCH_WW_ACTUAL001",
            InboundSource = "委外",
            SourceName = "委外供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 90,
            InitialWeight = 900m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SyncSourceOrdersAsync(new List<string> { "WW_ACTUAL001" });

        var updated = await ctx.SubcontractOrders.FindAsync(order.Id);
        updated!.Status.Should().Be(SubcontractOrderStatus.Completed);
    }

    // ========== 来源单工单号变更实时扫描 ==========

    private async Task<InventoryBatch> SeedInboundBatchAsync(AppDbContext ctx, string batchNo, string sourceOrderNo,
        int? sourceOrderSequence, string workOrderNo, int warehouseId)
    {
        var batch = new InventoryBatch
        {
            InventoryBatchNo = batchNo,
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "测试供应商",
            SourceOrderNo = sourceOrderNo,
            SourceOrderSequence = sourceOrderSequence,
            WorkOrderNo = workOrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 10,
            InitialWeight = 100m,
            WarehouseId = warehouseId,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_采购单工单号已变更_返回批次及期望工单号()
    {
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_CHG001", PurchaseOrderStatus.Open, quantity: 100);
        order.SourceWorkOrderNo = "D26Z1104002-X01-01";
        await ctx.SaveChangesAsync();

        await SeedInboundBatchAsync(ctx, "CK260209073", "CG_CHG001", null,
            workOrderNo: "OLD-WO-01", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209073");
        result[0].SourceOrderNo.Should().Be("CG_CHG001");
        result[0].ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_委外单明细工单号已变更_按序号返回()
    {
        var ctx = CreateDbContext();
        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW_CHG001",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 10,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(subOrder);
        await ctx.SaveChangesAsync();

        ctx.SubcontractReturnItems.Add(new SubcontractReturnItem
        {
            SubcontractOrderId = subOrder.Id,
            Sequence = 1,
            MaterialCategory = MaterialForm.RoughTube,
            ProcessSpecification = "219*8",
            SourceWorkOrderNo = "D26Z1104002-X01-01"
        });
        await ctx.SaveChangesAsync();

        await SeedInboundBatchAsync(ctx, "CK260209074", "WW_CHG001", sourceOrderSequence: 1,
            workOrderNo: "OLD-WO-02", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209074");
        result[0].SourceOrderSequence.Should().Be(1);
        result[0].ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_批次工单号已一致且工单存在_不返回()
    {
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_SAME001", PurchaseOrderStatus.Open, quantity: 100);
        order.SourceWorkOrderNo = "D26Z1104002-X01-01";
        await ctx.SaveChangesAsync();
        await SeedWorkOrderAsync(ctx, "D26Z1104002-X01-01", "SO2604002", "X01");

        await SeedInboundBatchAsync(ctx, "CK260209075", "CG_SAME001", null,
            workOrderNo: "D26Z1104002-X01-01", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_来源单清空工单号_批次残留旧工单号_提示取消()
    {
        // 场景：采购单 SourceWorkOrderNo 已清空（工单被删后手工清空/待重选），批次残留旧工单号 → 判「已取消」
        var ctx = CreateDbContext();
        await SeedPurchaseOrderAsync(ctx, "CG_CANCEL001", PurchaseOrderStatus.Open, quantity: 100);
        // 不设置 SourceWorkOrderNo → purchaseMap 中为 null（空）

        await SeedInboundBatchAsync(ctx, "CK260209077", "CG_CANCEL001", null,
            workOrderNo: "OLD-WO-CANCEL", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209077");
        result[0].IsCancelled.Should().BeTrue();
        result[0].ExpectedWorkOrderNo.Should().Be("OLD-WO-CANCEL");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_来源单清空工单号_但批次工单仍存在_提示未关联而非取消()
    {
        // 场景：采购单 SourceWorkOrderNo 已清空，批次残留工单号 → 该工单在工单管理中仍存在
        //   ⇒ 属于「来源单未关联工单」，不是「已取消」（避免误报）
        var ctx = CreateDbContext();
        await SeedPurchaseOrderAsync(ctx, "CG_NOTLINK001", PurchaseOrderStatus.Open, quantity: 100);
        await SeedWorkOrderAsync(ctx, "WO-STILL-EXISTS-01", "SO2604002", "X01");

        await SeedInboundBatchAsync(ctx, "CK260209079", "CG_NOTLINK001", null,
            workOrderNo: "WO-STILL-EXISTS-01", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209079");
        result[0].IsWorkOrderNotLinkedInSource.Should().BeTrue();
        result[0].IsCancelled.Should().BeFalse();
        result[0].ExpectedWorkOrderNo.Should().Be("WO-STILL-EXISTS-01");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_工单已物理删除_批次与来源单一致_提示取消()
    {
        // 场景：采购单 SourceWorkOrderNo=工单A、批次工单号=工单A（两者一致），但工单A已被物理删除 → 判「已取消」
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_DELETED001", PurchaseOrderStatus.Open, quantity: 100);
        order.SourceWorkOrderNo = "WO-DELETED-01";
        await ctx.SaveChangesAsync();
        // 不 seed WorkOrder → existingWorkOrderSet 无此工单

        await SeedInboundBatchAsync(ctx, "CK260209078", "CG_DELETED001", null,
            workOrderNo: "WO-DELETED-01", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209078");
        result[0].IsCancelled.Should().BeTrue();
        result[0].ExpectedWorkOrderNo.Should().Be("WO-DELETED-01");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_批次工单号为空_采购单有工单号_提示同步()
    {
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_EMPTYWO001", PurchaseOrderStatus.Open, quantity: 100);
        order.SourceWorkOrderNo = "D26Z1104002-X01-01";
        await ctx.SaveChangesAsync();

        await SeedInboundBatchAsync(ctx, "CK260209076", "CG_EMPTYWO001", null,
            workOrderNo: "", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209076");
        result[0].ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_来源单已不存在_提示来源单缺失()
    {
        // 场景：采购单被删除（物料管理侧无此单号）→ 入库批成为孤儿，应提示来源单缺失
        var ctx = CreateDbContext();
        await SeedInboundBatchAsync(ctx, "CK260209090", "CG_GONE001", null,
            workOrderNo: "", warehouseId: 1);

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209090");
        result[0].IsSourceOrderMissing.Should().BeTrue();
        result[0].IsCancelled.Should().BeFalse();
        result[0].IsMaterialCategoryMismatch.Should().BeFalse();
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_物料类型与来源单不一致_提示物料类别()
    {
        // 场景：采购单物料类别=荒管(RoughTube)，入库批物料类型=成品(Finished) → 提示物料类型不一致
        var ctx = CreateDbContext();
        await SeedPurchaseOrderAsync(ctx, "CG_MAT001", PurchaseOrderStatus.Open, quantity: 100);

        var batch = await SeedInboundBatchAsync(ctx, "CK260209091", "CG_MAT001", null,
            workOrderNo: "", warehouseId: 1);
        batch.MaterialForm = MaterialForm.Finished;
        batch.QualityStatus = QualityStatus.Qualified;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().ContainSingle();
        result[0].InventoryBatchNo.Should().Be("CK260209091");
        result[0].IsMaterialCategoryMismatch.Should().BeTrue();
        result[0].ExpectedMaterialCategory.Should().Be(MaterialForm.RoughTube);
        result[0].ActualMaterialCategory.Should().Be(MaterialForm.Finished);
    }

    // ========== 关联工单即时解析（入库更正页点击「关联工单=是」按来源匹配回填） ==========

    private async Task<WorkOrderEntity> SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo, string salesOrderNo, string mainNo)
    {
        var wo = new WorkOrderEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = "1",
            Status = WorkOrderStatus.Confirmed,
            StandardCode = "GB/T 8163",
            PlantGrade = "20#",
            Specification = "219*8",
            SignDate = DateTime.Today,
            Salesman = "测试员",
            DeliveryDate = DateTime.Today.AddDays(30)
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();
        return wo;
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_采购批次_返回工单号订单号()
    {
        var ctx = CreateDbContext();
        var order = await SeedPurchaseOrderAsync(ctx, "CG_RESOLVE001", PurchaseOrderStatus.Open, quantity: 100);
        order.SourceWorkOrderNo = "D26Z1104002-X01-01";
        await ctx.SaveChangesAsync();
        await SeedWorkOrderAsync(ctx, "D26Z1104002-X01-01", "SO2604002", "X01");

        var batch = await SeedInboundBatchAsync(ctx, "CK260209100", "CG_RESOLVE001", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.Purchase;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
        result.SalesOrderNo.Should().Be("SO2604002");
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_委外批次_按序号返回()
    {
        var ctx = CreateDbContext();
        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW_RESOLVE001",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoundBar,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 10,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(subOrder);
        await ctx.SaveChangesAsync();

        ctx.SubcontractReturnItems.Add(new SubcontractReturnItem
        {
            SubcontractOrderId = subOrder.Id,
            Sequence = 1,
            MaterialCategory = MaterialForm.RoughTube,
            ProcessSpecification = "219*8",
            SourceWorkOrderNo = "D26Z1104002-X01-01"
        });
        await ctx.SaveChangesAsync();
        await SeedWorkOrderAsync(ctx, "D26Z1104002-X01-01", "SO2604002", "X01");

        var batch = await SeedInboundBatchAsync(ctx, "CK260209101", "WW_RESOLVE001", sourceOrderSequence: 1,
            workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.Subcontract;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
        result.SalesOrderNo.Should().Be("SO2604002");
    }

    [Fact]
    public async Task ValidateSourceOrderAsync_委外制成品_返回牌号目标规格供应商工单号()
    {
        var ctx = CreateDbContext();
        ctx.SubcontractFinishedOrders.Add(new SubcontractFinishedOrder
        {
            OrderNo = "WZ_VALID001",
            SupplierId = 999,
            SupplierName = "制成品供应商快照",
            OrderDate = DateTime.Today,
            WorkOrderNo = "D26Z1104002-X01-01",
            OutMaterialForm = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            TargetSpecification = "89*6",
            OutQuantity = 10,
            OutWeight = 1000m,
            RequiredRecoveryRate = 0.95m,
            Status = SubcontractOrderStatus.Sent
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ValidateSourceOrderAsync("WZ_VALID001", InboundSourceKeys.SubcontractManufacturing);

        result.IsValid.Should().BeTrue();
        result.PlantGrade.Should().Be("20#");
        result.Specification.Should().Be("89*6");          // 目标规格优先
        result.ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
        result.SupplierName.Should().Be("制成品供应商快照");  // 档案缺失时回退单据快照
    }

    [Fact]
    public async Task ValidateSourceOrderAsync_委外制成品_目标规格为空_回退发出规格()
    {
        var ctx = CreateDbContext();
        ctx.SubcontractFinishedOrders.Add(new SubcontractFinishedOrder
        {
            OrderNo = "WZ_VALID002",
            SupplierId = 1,
            SupplierName = "制成品供应商",
            OrderDate = DateTime.Today,
            OutMaterialForm = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            TargetSpecification = null,
            OutQuantity = 10,
            OutWeight = 1000m,
            RequiredRecoveryRate = 0.95m,
            Status = SubcontractOrderStatus.Sent
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ValidateSourceOrderAsync("WZ_VALID002", InboundSourceKeys.SubcontractManufacturing);

        result.IsValid.Should().BeTrue();
        result.Specification.Should().Be("150*8");         // 目标规格空 → 回退发出规格
        result.ExpectedWorkOrderNo.Should().BeNull();
    }

    [Fact]
    public async Task ValidateSourceOrderAsync_委外制成品单不存在_无效()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.ValidateSourceOrderAsync("WZ_NOT_EXIST", InboundSourceKeys.SubcontractManufacturing);

        result.IsValid.Should().BeFalse();
        result.Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task ValidateSourceOrderAsync_委外无序号_按实际发出批形态返回而非单头字段()
    {
        var ctx = CreateDbContext();
        // 单头误记 RoughTube，实际发出批为圆棒
        ctx.SubcontractOrders.Add(new SubcontractOrder
        {
            OrderNo = "WW261207077",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "Φ108",
            OutQuantity = 10,
            OutWeight = 1000m
        });
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-OUT-077",
            WarehouseId = 22,
            MaterialForm = MaterialForm.RoundBar,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            PlantGrade = "45#",
            Specification = "Φ90"
        });
        await ctx.SaveChangesAsync();
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchNo = "CK-OUT-077",
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW261207077",
            OutboundQuantity = 10,
            OutboundWeight = 1000m,
            OutboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ValidateSourceOrderAsync("WW261207077", InboundSourceKeys.Subcontract);

        result.IsValid.Should().BeTrue();
        result.MaterialCategory.Should().Be(MaterialForm.RoundBar);
        result.PlantGrade.Should().Be("45#");
        result.Specification.Should().Be("Φ90");
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_委外制成品批次_返回工单号订单号()
    {
        var ctx = CreateDbContext();
        ctx.SubcontractFinishedOrders.Add(new SubcontractFinishedOrder
        {
            OrderNo = "WZ_RESOLVE001",
            SupplierId = 1,
            SupplierName = "委外制成品供应商",
            OrderDate = DateTime.Today,
            WorkOrderNo = "D26Z1104002-X01-01",
            OutMaterialForm = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 10,
            OutWeight = 1000m,
            RequiredRecoveryRate = 0.95m,
            Status = SubcontractOrderStatus.Sent
        });
        await ctx.SaveChangesAsync();
        await SeedWorkOrderAsync(ctx, "D26Z1104002-X01-01", "SO2604002", "X01");

        var batch = await SeedInboundBatchAsync(ctx, "CK260209102", "WZ_RESOLVE001", null,
            workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.SubcontractManufacturing;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
        result.SalesOrderNo.Should().Be("SO2604002");
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_检验入库批次_返回批次工单号订单号()
    {
        var ctx = CreateDbContext();
        ctx.ProductionBatches.Add(new ProductionBatch
        {
            ProductionBatchNo = "P2608001",
            ManufacturingItem = OrderMatch.Stock,
            WorkOrderNo = "D26Z1104002-X01-01",
            SalesOrderNo = "SO2604002",
            PlantGrade = "20#",
            Specification = "219*8",
            MaterialName = "无缝钢管",
            Salesman = "测试员",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 8163",
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "无",
            Status = BatchStatus.InProgress
        });
        await ctx.SaveChangesAsync();

        var batch = await SeedInboundBatchAsync(ctx, "CK260209102", "", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.InspectionInbound;
        batch.ProductionBatchNo = "P2608001";
        batch.SourceOrderNo = null;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().Be("D26Z1104002-X01-01");
        result.SalesOrderNo.Should().Be("SO2604002");
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_仓库自身行为来源_无需解析且提示直接填写工单号()
    {
        // 转库入库/客户退货/对外加工/其它：无上游来源单 → 非失败态，仅提示手工填写工单号
        var ctx = CreateDbContext();
        var batch = await SeedInboundBatchAsync(ctx, "CK260209103", "", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.Other;
        batch.SourceOrderNo = null;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().BeNullOrEmpty();
        result.Warnings.Should().ContainSingle().Which.Should().Contain("其它").And.Contain("请直接填写工单号");
    }

    [Fact]
    public async Task GetSourceOrderChangedBatchesAsync_仓库自身行为来源_不参与来源单比对()
    {
        // 「其它」等仓库自身行为来源即便误填了来源单号，也不应按采购/委外单比对而误报「来源单已不存在」
        var ctx = CreateDbContext();
        var batch = await SeedInboundBatchAsync(ctx, "CK260209105", "CG_GONE002", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.Other;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetSourceOrderChangedBatchesAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_采购单未关联工单_工单号为空()
    {
        var ctx = CreateDbContext();
        await SeedPurchaseOrderAsync(ctx, "CG_NOWO001", PurchaseOrderStatus.Open, quantity: 100); // SourceWorkOrderNo 为空

        var batch = await SeedInboundBatchAsync(ctx, "CK260209104", "CG_NOWO001", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.Purchase;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task ResolveLinkedWorkOrderAsync_检验入库有包装号_包装记录工单优先于生产批次()
    {
        // 2026-11-24 订单成品区权威源优先级：包装记录快照 → 生产批次工单。
        // 当前包装侧已禁止借料（两者通常一致），此处用不一致数据锁定优先级本身：
        // 有包装号时返回包装记录工单 B，而不是生产批次工单 A。
        var ctx = CreateDbContext();
        ctx.ProductionBatches.Add(new ProductionBatch
        {
            ProductionBatchNo = "PB-SRC-A",
            ManufacturingItem = OrderMatch.Stock,
            WorkOrderNo = "WO-SRC-A",
            SalesOrderNo = "SO-SRC",
            PlantGrade = "20#",
            Specification = "219*8",
            MaterialName = "无缝钢管",
            Salesman = "测试员",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 8163",
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "无",
            Status = BatchStatus.InProgress
        });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261124-001",
            PackagingDate = new DateTime(2026, 11, 24),
            ProductionBatchNo = "PB-SRC-A",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Weight = 1000m,
            WorkOrderNo = "WO-PKG-B"
        });
        await ctx.SaveChangesAsync();

        var batch = await SeedInboundBatchAsync(ctx, "CK261124001", "", null, workOrderNo: "", warehouseId: 1);
        batch.InboundSource = InboundSourceKeys.InspectionInbound;
        batch.ProductionBatchNo = "PB-SRC-A";
        batch.PackagingNo = "P261124-001";
        batch.SourceOrderNo = null;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.ResolveLinkedWorkOrderAsync(batch.Id);

        result.IsValid.Should().BeTrue();
        result.ExpectedWorkOrderNo.Should().Be("WO-PKG-B");
    }
}
