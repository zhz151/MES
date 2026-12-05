using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Warehouse;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using WorkOrderEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Services.Warehouse;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests;

/// <summary>
/// 出库写服务测试：退货出库（ReturnOut）新增/删除后须重算来源单（采购到货、委外回收）数量与状态。
/// </summary>
public class OutboundWriteServiceTests : TestBase
{
    private static OutboundWriteService CreateService(AppDbContext ctx)
    {
        var configMock = new Mock<IConfigParameterService>();
        var woExecMock = new Mock<IWorkOrderExecutionService>();
        woExecMock.Setup(x => x.RefreshByWorkOrderNosAsync(It.IsAny<List<string>>()))
            .Returns(Task.CompletedTask);

        var sync = new InventorySyncService(ctx, configMock.Object, woExecMock.Object,
            new Mock<ILogger<InventorySyncService>>().Object, new MemoryCache(new MemoryCacheOptions()),
            new Mock<ISubcontractFinishedOrderService>().Object);

        return new OutboundWriteService(ctx, woExecMock.Object,
            new Mock<ILogger<OutboundWriteService>>().Object, sync);
    }

    private static async Task<(PurchaseOrder Order, InventoryBatch Batch)> SeedPurchaseAndBatchAsync(AppDbContext ctx)
    {
        // 采购单到货字段刻意留 0（模拟存量/陈旧快照），只有触发同步后才会被回写，用于证明触发有效
        var order = new PurchaseOrder
        {
            OrderNo = "CG_RET001",
            SupplierId = 1,
            SupplierName = "测试供应商",
            OrderDate = DateTime.Today,
            Status = PurchaseOrderStatus.Open,
            MaterialCategory = MaterialForm.RoughTube,
            PlantGrade = "20#",
            Specification = "219*8",
            Quantity = 100,
            Weight = 1000m,
            RequiredDate = DateTime.Today.AddDays(30),
            ReceivedQuantity = 0,
            ReceivedWeight = 0m
        };
        ctx.PurchaseOrders.Add(order);

        var batch = new InventoryBatch
        {
            InventoryBatchNo = "INB_RET001",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "测试供应商",
            SourceOrderNo = order.OrderNo,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(batch);

        await ctx.SaveChangesAsync();
        return (order, batch);
    }

    /// <summary>
    /// 种一个仓库 + 一条成品合格库存批（可指定工单号 / 制造状态），用于「按库归属」销售出库用例。
    /// </summary>
    private static async Task<(Warehouse Warehouse, InventoryBatch Batch)> SeedWarehouseAndBatchAsync(
        AppDbContext ctx, string warehouseCode, string? workOrderNo,
        DeliveryState? manufacturingStatus = null, string? manufacturingStatusAppendix = null)
    {
        var warehouse = new Warehouse
        {
            Code = warehouseCode,
            Name = warehouseCode,
            SortOrder = 1,
            IsActive = true
        };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();

        var batch = new InventoryBatch
        {
            InventoryBatchNo = $"INB_{warehouseCode}_{workOrderNo ?? "NULL"}",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceName = "本厂",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            WorkOrderNo = workOrderNo,
            ManufacturingStatus = manufacturingStatus?.ToString(),
            ManufacturingStatusAppendix = manufacturingStatusAppendix,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            WarehouseId = warehouse.Id,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return (warehouse, batch);
    }

    /// <summary>种一条工单（仅用于「订单成品」交付条件比对）。</summary>
    private static async Task SeedWorkOrderAsync(
        AppDbContext ctx, string workOrderNo,
        DeliveryState deliveryState, string? deliveryStateAppendix = null)
    {
        ctx.WorkOrders.Add(new WorkOrderEntity
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO-TEST",
            OrderItemIds = "1",
            SignDate = new DateTime(2026, 1, 1),
            Salesman = "测试业务员",
            DeliveryDate = new DateTime(2026, 3, 1),
            DelayPenalty = false,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            DeliveryState = deliveryState,
            DeliveryStateAppendix = deliveryStateAppendix,
            PlantGrade = "20#",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            TotalQuantity = 10,
            TotalMeters = 0m,
            TotalWeight = 1000m,
            TotalItemCount = 1,
            ItemDetails = "1项,6000mm,10支;",
            Status = WorkOrderStatus.Pending,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task OutboundAsync_订单成品区销售出库_归属工单号强制取库存批工单()
    {
        // 订单成品区（FG）库存专属某个订单，销售出库不采信手填工单（不允许改工单借发）
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-FG-1", DeliveryState.Bright);
        var (_, batch) = await SeedWarehouseAndBatchAsync(
            ctx, WarehouseCodes.FinishedGoods, "WO-FG-1", DeliveryState.Bright);
        var svc = CreateService(ctx);

        var result = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-MANUAL-X",
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().Be("WO-FG-1");
        var saved = await ctx.OutboundRecords.FindAsync(result.Id);
        saved!.WorkOrderNo.Should().Be("WO-FG-1");
    }

    [Fact]
    public async Task OutboundAsync_外来成品待检区销售出库_抛业务异常()
    {
        // 外来成品待检区（EXTERNAL_FG）只能免检转出至订单成品区/备料成品区，不再允许直接销售出库（2026-12-05）
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-EXT-1", DeliveryState.Bright);
        var (_, batch) = await SeedWarehouseAndBatchAsync(
            ctx, WarehouseCodes.ExternalFinished, "WO-EXT-1", DeliveryState.Bright);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-MANUAL-X",
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许*销售出库*");
    }

    [Fact]
    public async Task OutboundAsync_备料成品区销售出库_抛业务异常()
    {
        // 备料成品区（FG_STOCK）须先免检转出至订单成品区（FG）才能销售出库（2026-12-05）
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-SHIP-9", DeliveryState.Bright);
        var (_, batch) = await SeedWarehouseAndBatchAsync(
            ctx, WarehouseCodes.FinishedStock, null, DeliveryState.Bright);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-SHIP-9",
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许*销售出库*");
    }

    [Fact]
    public async Task OutboundAsync_临界成品销售出库_抛业务异常()
    {
        // 制造状态与工单交货状态不一致 = 临界成品，不是正式交付态，不得销售出库（FG/FG_STOCK/EXTERNAL_FG 同口径）
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-FG-1", DeliveryState.Bright);
        var (_, batch) = await SeedWarehouseAndBatchAsync(
            ctx, WarehouseCodes.FinishedGoods, "WO-FG-1", DeliveryState.Hard);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*临界成品*不能销售出库*");
    }

    [Fact]
    public async Task OutboundAsync_订单成品区批次无关联工单_销售出库抛业务异常()
    {
        var ctx = CreateDbContext();
        var (_, batch) = await SeedWarehouseAndBatchAsync(ctx, WarehouseCodes.FinishedGoods, null);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-MANUAL-X",
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*无关联工单，无法出库*");
    }

    [Fact]
    public async Task OutboundAsync_退货出库_触发来源单到货重算()
    {
        var ctx = CreateDbContext();
        var (order, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = batch.InventoryBatchNo,
            TargetCompany = "测试供应商",
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(10);
        updated.ReceivedWeight.Should().Be(1000m);
        updated.Status.Should().Be(PurchaseOrderStatus.Partial);
    }

    [Fact]
    public async Task OutboundAsync_目标单位为空_抛业务异常()
    {
        var ctx = CreateDbContext();
        var (_, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.OtherOut,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*目标单位必填*");
    }

    [Fact]
    public async Task OutboundAsync_销售出库无工单号_抛业务异常()
    {
        var ctx = CreateDbContext();
        var (_, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "某客户",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*销售出库*工单号必填*");
    }

    [Fact]
    public async Task OutboundAsync_委外穿孔无单号_非圆棒也拦截()
    {
        // 入库批 MaterialForm=RoughTube（荒管），旧逻辑仅圆棒必填；新口径两类委外一律必填
        var ctx = CreateDbContext();
        var (_, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SubcontractOut,
            TargetCompany = "某委外单位",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*委外单号必填*");
    }

    [Fact]
    public async Task OutboundAsync_委外穿孔单号不存在_抛业务异常()
    {
        var ctx = CreateDbContext();
        var (_, batch) = await SeedPurchaseAndBatchAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW_NOT_EXIST",
            TargetCompany = "某委外单位",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task HardDeleteOutboundRecordAsync_退货出库_按原入库号反查来源单重算()
    {
        // 退货出库记录自身的 SourceOrderNo 为空（UI 常态），必须按「退货-原入库号」反查来源单
        var ctx = CreateDbContext();
        var (order, batch) = await SeedPurchaseAndBatchAsync(ctx);

        var record = new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = batch.InventoryBatchNo,
            SourceOrderNo = null,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        };
        ctx.OutboundRecords.Add(record);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.HardDeleteOutboundRecordAsync(record.Id);

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(10);
        updated.ReceivedWeight.Should().Be(1000m);
    }

    /// <summary>造一条退货出库用的库存批（可指定形态 / 余量），来源单号关联到指定采购单。</summary>
    private static InventoryBatch MakeReturnBatch(string batchNo, MaterialForm form,
        int qty, decimal weight, string sourceOrderNo)
        => new()
        {
            InventoryBatchNo = batchNo,
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "测试供应商",
            SourceOrderNo = sourceOrderNo,
            MaterialForm = form,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InitialQuantity = qty,
            InitialWeight = weight,
            RemainingQuantity = qty,
            RemainingWeight = weight,
            WarehouseId = 1,
            InboundDate = DateTime.Today
        };

    [Fact]
    public async Task OutboundAsync_退货形态与来料不一致_抛业务异常()
    {
        // 来料是荒管（INB_RET001），退货批是成品 → 原材料厂家不接受加工过的料退货，须拦截
        var ctx = CreateDbContext();
        var (_, sourceBatch) = await SeedPurchaseAndBatchAsync(ctx);
        var returnBatch = MakeReturnBatch("INB_FG_RET", MaterialForm.Finished, 10, 1000m, "CG_RET001");
        ctx.InventoryBatches.Add(returnBatch);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = returnBatch.Id,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = sourceBatch.InventoryBatchNo,
            TargetCompany = "测试供应商",
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*形态*不一致*");
    }

    [Fact]
    public async Task OutboundAsync_退货量超累计到货_抛业务异常()
    {
        // 该采购单累计到货 10 支，却退货 11 支 → 超上限拦截
        var ctx = CreateDbContext();
        var (order, sourceBatch) = await SeedPurchaseAndBatchAsync(ctx);
        order.ReceivedQuantity = 10;
        order.ReceivedWeight = 1000m;
        var returnBatch = MakeReturnBatch("INB_RET_OVER", MaterialForm.RoughTube, 20, 2000m, "CG_RET001");
        ctx.InventoryBatches.Add(returnBatch);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = returnBatch.Id,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = sourceBatch.InventoryBatchNo,
            TargetCompany = "测试供应商",
            OutboundQuantity = 11,
            OutboundWeight = 1100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*退货支数超限*");
    }

    [Fact]
    public async Task OutboundAsync_退货形态一致且未超到货_允许并重算来源单()
    {
        var ctx = CreateDbContext();
        var (order, sourceBatch) = await SeedPurchaseAndBatchAsync(ctx);
        order.ReceivedQuantity = 10;
        order.ReceivedWeight = 1000m;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = sourceBatch.Id,
            OutboundType = OutboundType.ReturnOut,
            ReturnSourceInventoryBatchNo = sourceBatch.InventoryBatchNo,
            TargetCompany = "测试供应商",
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today
        });

        var updated = await ctx.PurchaseOrders.FindAsync(order.Id);
        updated!.ReceivedQuantity.Should().Be(10);
        updated.ReceivedWeight.Should().Be(1000m);
        updated.Status.Should().Be(PurchaseOrderStatus.Partial);
    }

    // ===== 免检转出（2026-12-06 口径）=====

    /// <summary>单独种一个仓库（不附带库存批），用于免检转出的目标仓库。</summary>
    private static async Task<Warehouse> SeedTargetWarehouseAsync(
        AppDbContext ctx, string code, string name)
    {
        var warehouse = new Warehouse { Code = code, Name = name, SortOrder = 10, IsActive = true };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();
        return warehouse;
    }

    [Fact]
    public async Task OutboundAsync_免检转出至订单成品区_未填出库工单号_抛业务异常()
    {
        // 备料成品区的料本身无归属工单；转入订单成品区必须以手填出库工单号确定归属（2026-12-06）
        var ctx = CreateDbContext();
        var (_, batch) = await SeedWarehouseAndBatchAsync(ctx, WarehouseCodes.FinishedStock, null, DeliveryState.Bright);
        var fg = await SeedTargetWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ExemptTransferOut,
            TargetWarehouseId = fg.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*必须填写出库工单号*");
    }

    [Fact]
    public async Task OutboundAsync_免检转出至订单成品区_手填工单号成功且归属该工单()
    {
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-EX-1", DeliveryState.Bright);
        var (_, batch) = await SeedWarehouseAndBatchAsync(ctx, WarehouseCodes.FinishedStock, null, DeliveryState.Bright);
        var fg = await SeedTargetWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var svc = CreateService(ctx);

        var result = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ExemptTransferOut,
            WorkOrderNo = "WO-EX-1",
            TargetWarehouseId = fg.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().Be("WO-EX-1");
        result.TargetWarehouseId.Should().Be(fg.Id);
        var saved = await ctx.OutboundRecords.FindAsync(result.Id);
        saved!.WorkOrderNo.Should().Be("WO-EX-1");
        saved.TargetWarehouseId.Should().Be(fg.Id);
    }

    [Fact]
    public async Task OutboundAsync_免检转出至备料成品区_无需工单号且工单号为空()
    {
        // 转入备料成品区不绑定工单：不要求出库工单号，记录工单号保持为空（目标批由入库侧清空）
        var ctx = CreateDbContext();
        var (_, batch) = await SeedWarehouseAndBatchAsync(ctx, WarehouseCodes.ExternalFinished, null, DeliveryState.Bright);
        var stock = await SeedTargetWarehouseAsync(ctx, WarehouseCodes.FinishedStock, "备料成品区");
        var svc = CreateService(ctx);

        var result = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ExemptTransferOut,
            TargetWarehouseId = stock.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().BeNull();
        result.TargetWarehouseId.Should().Be(stock.Id);
    }

    [Fact]
    public async Task OutboundAsync_免检转出至订单成品区_库存批非成品_抛业务异常()
    {
        var ctx = CreateDbContext();
        await SeedWorkOrderAsync(ctx, "WO-EX-2", DeliveryState.Bright);
        var (warehouse, _) = await SeedWarehouseAndBatchAsync(
            ctx, WarehouseCodes.ExternalFinished, null, DeliveryState.Bright);
        // 换成荒管形态的库存批（外来待检区实际只会放成品，此处用于证明后端兜底）
        var rough = new InventoryBatch
        {
            InventoryBatchNo = "INB_ROUGH_EX",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "测试供应商",
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            ManufacturingStatus = DeliveryState.Bright.ToString(),
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            WarehouseId = warehouse.Id,
            InboundDate = DateTime.Today
        };
        ctx.InventoryBatches.Add(rough);
        await ctx.SaveChangesAsync();
        var fg = await SeedTargetWarehouseAsync(ctx, WarehouseCodes.FinishedGoods, "订单成品区");
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = rough.Id,
            OutboundType = OutboundType.ExemptTransferOut,
            WorkOrderNo = "WO-EX-2",
            TargetWarehouseId = fg.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*仅适用于成品*");
    }

    [Fact]
    public async Task OutboundAsync_免检转出至非成品区_抛业务异常()
    {
        var ctx = CreateDbContext();
        var (_, batch) = await SeedWarehouseAndBatchAsync(ctx, WarehouseCodes.FinishedStock, null, DeliveryState.Bright);
        var wip = await SeedTargetWarehouseAsync(ctx, WarehouseCodes.WorkInProgress, "余料库");
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundType = OutboundType.ExemptTransferOut,
            TargetWarehouseId = wip.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*只能是订单成品区或备料成品区*");
    }
}
