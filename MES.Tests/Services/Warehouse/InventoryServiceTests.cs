using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Models;
using MES.Services.Warehouse;
using MES.Tests.Tests;
using Moq;


using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Tests.Services;

/// <summary>
/// 库存服务测试：入库、出库、批次扣减、异常分支
/// </summary>
public class InventoryServiceTests : TestBase
{
    private InventoryService CreateService(AppDbContext ctx, Mock<IFixedLengthWorkOrderService>? fixedLenMock = null, Mock<IProductionRecordService>? prMock = null, Mock<IWorkOrderExecutionService>? woExecMock = null)
    {
        woExecMock ??= new Mock<IWorkOrderExecutionService>();
        var configMock = new Mock<IConfigParameterService>();
        var loggerMain = new Mock<ILogger<InventoryService>>();
        var loggerBatch = new Mock<ILogger<InventoryBatchWriteService>>();
        var loggerOutbound = new Mock<ILogger<OutboundWriteService>>();
        var loggerSync = new Mock<ILogger<InventorySyncService>>();
        var syncMock = new Mock<IInventorySyncService>();
        prMock ??= new Mock<IProductionRecordService>();
        var notifMock = new Mock<INotificationService>();
        fixedLenMock ??= new Mock<IFixedLengthWorkOrderService>();
        var pendingDeliveryMock = new Mock<IPendingDeliveryQueryService>();

        var batchWrite = new InventoryBatchWriteService(ctx, woExecMock.Object, prMock.Object, syncMock.Object, notifMock.Object, fixedLenMock.Object, loggerBatch.Object);
        var outboundWrite = new OutboundWriteService(ctx, woExecMock.Object, loggerOutbound.Object);
        var syncService = new InventorySyncService(ctx, configMock.Object, woExecMock.Object, loggerSync.Object,
            new MemoryCache(new MemoryCacheOptions()),
            new Mock<ISubcontractFinishedOrderService>().Object);

        return new InventoryService(ctx, batchWrite, outboundWrite, syncService, loggerMain.Object, new MemoryCache(new MemoryCacheOptions()), pendingDeliveryMock.Object);
    }

    // ========== 入库 ==========

    [Fact]
    public async Task InboundAsync_仓库不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = 999,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("仓库不存在");
    }

    [Fact]
    public async Task InboundAsync_成功入库_剩余量等于初始量()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        result.Should().NotBeNull();
        result.InventoryBatchNo.Should().StartWith("CK");
        result.RemainingQuantity.Should().Be(10);
        result.RemainingWeight.Should().Be(1000m);
    }

    // ========== 来源互斥 + 其它来源备注必填（2026-11-19） ==========

    private static CreateInboundRequest BuildSourceExclusiveRequest(int warehouseId, string source,
        string? sourceOrderNo = null, string? productionBatchNo = null, string? sourceRemark = null) => new()
    {
        WarehouseId = warehouseId,
        MaterialForm = MaterialForm.Finished,
        QualityStatus = QualityStatus.Qualified,
        PlantGrade = "Q345B",
        Specification = "219*8",
        InboundSource = source,
        SourceOrderNo = sourceOrderNo,
        ProductionBatchNo = productionBatchNo,
        SourceRemark = sourceRemark,
        SourceName = "供应商A",
        InitialQuantity = 10,
        InitialWeight = 1000m,
        InboundDate = DateTime.Today
    };

    [Fact]
    public async Task InboundAsync_来源为其它_未填来源备注_抛业务异常()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildSourceExclusiveRequest(wh.Id, InboundSourceKeys.Other));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*来源备注必填*");
    }

    [Fact]
    public async Task InboundAsync_来源为其它_填写来源单号_抛业务异常()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildSourceExclusiveRequest(
            wh.Id, InboundSourceKeys.Other, sourceOrderNo: "CG-001", sourceRemark: "测试"));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许填写来源单号*");
    }

    [Fact]
    public async Task InboundAsync_来源为其它_填写生产批号_抛业务异常()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildSourceExclusiveRequest(
            wh.Id, InboundSourceKeys.Other, productionBatchNo: "PB-001", sourceRemark: "测试"));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许填写生产批号*");
    }

    [Fact]
    public async Task InboundAsync_来源为外购_填写生产批号_抛业务异常()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildSourceExclusiveRequest(
            wh.Id, InboundSourceKeys.Purchase, sourceOrderNo: "CG-001", productionBatchNo: "PB-001"));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许填写生产批号*");
    }

    [Fact]
    public async Task InboundAsync_来源为检验_填写来源单号_抛业务异常()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildSourceExclusiveRequest(
            wh.Id, InboundSourceKeys.InspectionInbound, sourceOrderNo: "CG-001", productionBatchNo: "PB-001"));

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许填写来源单号*");
    }

    // ========== 成品包装「入库向」一包一库 ==========

    private static CreateInboundRequest BuildPackagingInboundRequest(int warehouseId, string packagingNo) => new()
    {
        WarehouseId = warehouseId,
        PackagingNo = packagingNo,
        MaterialForm = MaterialForm.Finished,
        QualityStatus = QualityStatus.Qualified,
        PlantGrade = "Q345B",
        Specification = "219*8",
        // 2026-11-24 订单成品区（FG）禁用「其它」来源，改走检验入库（需生产批号，取种子包装记录的批号）
        InboundSource = InboundSourceKeys.InspectionInbound,
        ProductionBatchNo = "PB-1",
        SourceRemark = "测试",
        SourceName = "供应商A",
        InitialQuantity = 10,
        InitialWeight = 1000m,
        InboundDate = DateTime.Today
    };

    private static async Task<Warehouse> SeedPackagingAsync(
        AppDbContext ctx, string warehouseCode, PackagingDestination destination)
    {
        ctx.Warehouses.Add(new Warehouse { Name = $"仓库{warehouseCode}", Code = warehouseCode });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261119-001",
            PackagingDate = new DateTime(2026, 11, 19),
            ProductionBatchNo = "PB-1",
            PackagingDestination = destination,
            Weight = 1000m
        });
        await ctx.SaveChangesAsync();
        return await ctx.Warehouses.FirstAsync(w => w.Code == warehouseCode);
    }

    [Fact]
    public async Task InboundAsync_包装入库向与目标仓库不符_抛业务异常()
    {
        var ctx = CreateDbContext();
        // 包装记录去向=备料成品区，却要入订单成品区
        var wh = await SeedPackagingAsync(ctx, WarehouseCodes.FinishedGoods, PackagingDestination.FinishedStock);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(BuildPackagingInboundRequest(wh.Id, "P261119-001"));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*入库向为「备料成品区」，不能入「订单成品区」*");
    }

    [Fact]
    public async Task InboundAsync_包装入库向与目标仓库一致_允许入库()
    {
        var ctx = CreateDbContext();
        var wh = await SeedPackagingAsync(ctx, WarehouseCodes.FinishedStock, PackagingDestination.FinishedStock);
        var svc = CreateService(ctx);

        var result = await svc.InboundAsync(BuildPackagingInboundRequest(wh.Id, "P261119-001"));

        result.Should().NotBeNull();
        result.PackagingNo.Should().Be("P261119-001");
    }

    // ========== 包装入库容量（2026-11-19） ==========

    private static CreateInboundRequest BuildLengthPackagingRequest(
        int warehouseId, string packagingNo, decimal length, int quantity, decimal weight) => new()
    {
        WarehouseId = warehouseId,
        PackagingNo = packagingNo,
        MinLength = length,
        MaxLength = length,
        MaterialForm = MaterialForm.Finished,
        QualityStatus = QualityStatus.Qualified,
        PlantGrade = "304",
        Specification = "219*8",
        // 2026-11-24 订单成品区（FG）禁用「其它」来源，改走检验入库（生产批号取种子包装记录的批号）
        InboundSource = InboundSourceKeys.InspectionInbound,
        ProductionBatchNo = "PB-FIX",
        SourceRemark = "测试",
        SourceName = "测试",
        InitialQuantity = quantity,
        InitialWeight = weight,
        InboundDate = DateTime.Today
    };

    [Fact]
    public async Task InboundAsync_同一包装重复入库累计超重_抛业务异常()
    {
        var ctx = CreateDbContext();
        // 包装记录重 1000kg、无支数
        var wh = await SeedPackagingAsync(ctx, WarehouseCodes.FinishedGoods, PackagingDestination.FinishedGoods);
        var svc = CreateService(ctx);

        // 第一次入 1000kg 恰好入满
        await svc.InboundAsync(BuildPackagingInboundRequest(wh.Id, "P261119-001"));
        ctx.ChangeTracker.Clear();

        // 第二次再入 1000kg → 累计 2000kg 超过包装重量 1000kg
        var act = () => svc.InboundAsync(BuildPackagingInboundRequest(wh.Id, "P261119-001"));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*超出包装重量*");
    }

    [Fact]
    public async Task InboundAsync_定尺包装按长度累计超量_抛业务异常()
    {
        var ctx = CreateDbContext();
        ctx.Warehouses.Add(new Warehouse { Name = "仓库FG", Code = WarehouseCodes.FinishedGoods });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261120-001",
            PackagingDate = new DateTime(2026, 11, 20),
            ProductionBatchNo = "PB-FIX",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Quantity = 3,
            Weight = 10000m,
            CutLines = new List<FinishedPackagingCutLine>
            {
                new() { SequenceNumber = 1, Length = 6000m, Quantity = 3, Weight = 300m }
            }
        });
        await ctx.SaveChangesAsync();
        var wh = await ctx.Warehouses.FirstAsync(w => w.Code == WarehouseCodes.FinishedGoods);
        var svc = CreateService(ctx);

        // 第一次把 6000mm 的 3 支全部入完
        await svc.InboundAsync(BuildLengthPackagingRequest(wh.Id, "P261120-001", 6000m, 3, 300m));
        ctx.ChangeTracker.Clear();

        // 第二次再入 1 支 6000mm → 累计 4 支超过该长度包装支数 3 支
        var act = () => svc.InboundAsync(BuildLengthPackagingRequest(wh.Id, "P261120-001", 6000m, 1, 100m));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*长度 6000mm 已入库 3 支*超出包装支数 3 支*");
    }

    [Fact]
    public async Task GetPagedAsync_入库后_返回包装编号()
    {
        var ctx = CreateDbContext();
        var wh = await SeedPackagingAsync(ctx, WarehouseCodes.FinishedGoods, PackagingDestination.FinishedGoods);
        var svc = CreateService(ctx);

        await svc.InboundAsync(BuildPackagingInboundRequest(wh.Id, "P261119-001"));
        ctx.ChangeTracker.Clear();

        var result = await svc.GetPagedAsync(new InventoryQueryParams { WarehouseId = wh.Id });

        result.Items.Should().HaveCount(1);
        result.Items[0].PackagingNo.Should().Be("P261119-001");
    }

    // ========== 定尺切割长度匹配标识 ==========

    private static FixedLengthLengthMaps BuildLengthMaps(params (string WorkOrderNo, decimal Length)[] byWorkOrder)
    {
        var maps = new FixedLengthLengthMaps();
        foreach (var (woNo, length) in byWorkOrder)
        {
            if (!maps.ByWorkOrderNo.TryGetValue(woNo, out var set))
                maps.ByWorkOrderNo[woNo] = set = new HashSet<decimal>();
            set.Add(length);
        }
        return maps;
    }

    /// <summary>
    /// 幂等补种工单 —— 2026-11-19 借料：订单成品入库前会校验归属工单必须真实存在。
    /// </summary>
    private async Task EnsureWorkOrderAsync(AppDbContext ctx, string workOrderNo, string salesOrderNo = "SO-X01")
    {
        if (await ctx.WorkOrders.AnyAsync(w => w.WorkOrderNo == workOrderNo)) return;
        await SeedWorkOrderAsync(ctx, workOrderNo, salesOrderNo, "X01");
    }

    private async Task<ProductionBatch> SeedProductionBatchAsync(AppDbContext ctx, string batchNo,
        string workOrderNo, string salesOrderNo, string mainNo)
    {
        await EnsureWorkOrderAsync(ctx, workOrderNo, salesOrderNo);
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = "219*8",
            Status = BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = OrderMatch.Order,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "Hard",
            LengthStatus = "Fixed",
            TechnicalRequirements = "无",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.3m,
            TotalQuantity = 100,
            TotalMeters = 1000m,
            TotalWeight = 5000m,
            TotalItemCount = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private async Task<MES.Data.Entities.WorkOrder.WorkOrder> SeedWorkOrderAsync(AppDbContext ctx, string workOrderNo,
        string salesOrderNo, string mainNo)
    {
        var wo = new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = "1",
            Status = WorkOrderStatus.Confirmed,
            SignDate = DateTime.Today,
            Salesman = "张三",
            DeliveryDate = DateTime.Today.AddMonths(1),
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.Hard,
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m
        };
        ctx.WorkOrders.Add(wo);
        await ctx.SaveChangesAsync();
        return wo;
    }

    private static Mock<IFixedLengthWorkOrderService> FixedLenMockWith(FixedLengthLengthMaps maps)
    {
        var fixedLenMock = new Mock<IFixedLengthWorkOrderService>();
        fixedLenMock.Setup(m => m.GetLengthMapsAsync()).ReturnsAsync(maps);
        return fixedLenMock;
    }

    /// <summary>种子成品库（FG），定尺切割长度匹配仅在此库核查</summary>
    private async Task<Warehouse> SeedFgWarehouseAsync(AppDbContext ctx)
    {
        var wh = new Warehouse { Name = "成品库", Code = "FG" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>
    /// 种子备料成品区（FG_STOCK）：经检验合格、未绑定工单的备料成品（2026-11-19 七库模型）
    /// </summary>
    private async Task<Warehouse> SeedFgStockWarehouseAsync(AppDbContext ctx)
    {
        var wh = new Warehouse { Name = "备料成品区", Code = "FG_STOCK" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>
    /// 种子外来成品待检区（EXTERNAL_FG）：外购 / 委外成品，性质类似原料库（2026-11-19 七库模型）
    /// </summary>
    private async Task<Warehouse> SeedExternalFgWarehouseAsync(AppDbContext ctx)
    {
        var wh = new Warehouse { Name = "外来成品待检区", Code = "EXTERNAL_FG" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>种子成品不合格区（DEFECT），不参与定尺切割长度匹配核查</summary>
    private async Task<Warehouse> SeedDefectWarehouseAsync(AppDbContext ctx)
    {
        var wh = new Warehouse { Name = "成品不合格区", Code = "DEFECT" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    [Fact]
    public async Task InboundAsync_生产批号关联_定尺长度命中本工单号_完全匹配()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-001", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-001",
            WorkOrderNo = "SO-X01-01",
            InboundDate = DateTime.Today
        });

        result.CutLengthMatchType.Should().Be(CutLengthMatchType.FullMatch);
    }

    [Fact]
    public async Task InboundAsync_生产批号关联_定尺长度不属本工单号_禁止入库()
    {
        // 2026-12-07：FG 订单成品 + 定尺 + 有工单 → 硬校验，长度不在工单集合直接拒绝
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-002", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6500m)); // 本工单号定尺 6500，无 6000
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-002",
            WorkOrderNo = "SO-X01-01",
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不在工单号（SO-X01-01）的定尺长度要求内*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_订单成品区_手工工单号被生产批次覆写_定尺长度命中()
    {
        // 2026-11-24：订单成品区的归属工单号不采信手工值，一律按生产批次（无包装号时）覆写。
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-003", "SO-X01-02", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-02", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-003",
            WorkOrderNo = "WO-手工乱填", // 应被生产批次工单覆写丢弃
            InboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().Be("SO-X01-02");
        result.CutLengthMatchType.Should().Be(CutLengthMatchType.FullMatch);
    }

    [Fact]
    public async Task InboundAsync_订单成品区_包装记录工单优先于生产批次()
    {
        // 2026-11-24 借料：生产批号仍属 A 工单，但包装记录快照指定的 B 工单才是本笔入库的归属。
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedWorkOrderAsync(ctx, "WO-PKG", "SO-PKG", "PK");
        await SeedProductionBatchAsync(ctx, "PB-014", "WO-SRC", "SO-SRC", "SR");
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261124-001",
            PackagingDate = new DateTime(2026, 11, 24),
            ProductionBatchNo = "PB-014",
            PackagingDestination = PackagingDestination.FinishedGoods,
            Weight = 1000m,
            WorkOrderNo = "WO-PKG"
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            PackagingNo = "P261124-001",
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            ProductionBatchNo = "PB-014",
            WorkOrderNo = "WO-手工乱填",
            InboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().Be("WO-PKG");
    }

    [Fact]
    public async Task InboundAsync_订单成品区_来源为其它_允许放行()
    {
        // 2026-11-27：订单成品区启用「其它」入库来源（「其它」为特例，允许放行）。
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        result.Should().NotBeNull();
        (await ctx.InventoryBatches.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task InboundAsync_生产批号为对外加工批次_被拦截()
    {
        // 2026-11-29：对外加工批次的成品入库走对外台账（EntrustedInventoryBatch），
        // 普通入库引用其生产批号时写入侧直接拦截。此处用「检验入库」（允许填生产批号、订单成品区放行）
        // 验证「对外加工批次不得进入」这一独立约束。
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        ctx.ProductionBatches.Add(new ProductionBatch
        {
            ProductionBatchNo = "PB-ENT-1",
            ProcessingOrderNo = "JG26112801-01",
            WorkOrderNo = "非工单",
            SalesOrderNo = "SO-001",
            Salesman = "张三",
            MaterialName = "无缝管",
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "20#",
            Specification = "219*8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            TotalWeight = 1000m,
            ProductionRatio = 1,
            Status = BatchStatus.InProgress
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            ProductionBatchNo = "PB-ENT-1",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*对外加工批次*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_非成品物料_不适用()
    {
        var ctx = CreateDbContext();
        // 2026-11-17：成品库维度白名单（仅成品管）生效后，非成品形态改在荒管库验证
        var wh = new Warehouse { Name = "原料库", Code = "RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, // 非 FG 成品（三维下由形态判定）
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            InboundDate = DateTime.Today
        });

        result.CutLengthMatchType.Should().BeNull();
    }

    [Fact]
    public async Task InboundAsync_物料维度不属于仓库_抛出BusinessException()
    {
        // 2026-11-17：后端补仓库维度白名单，绕开页面直调 API 也无法写入不符合维度的数据
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, // 荒管不属于成品库
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            WorkOrderNo = "WO-FG-TEST",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不符合当前仓库*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchInboundAsync_物料维度不属于仓库_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            MaterialForm = MaterialForm.SemiFinished, // 半成品不属于成品库
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, WorkOrderNo = "WO-FG-TEST" }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*第 1 行：物料维度*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_成品不合格区_外购来源_被物料维度拦截()
    {
        // 2026-11-19 七库模型：成品不合格区只收「检验 / 生产 / 其它」来源，外购成品应入外来成品待检区
        var ctx = CreateDbContext();
        var wh = await SeedDefectWarehouseAsync(ctx);
        await SeedPurchaseOrderAsync(ctx, "CG20261118099", null, MaterialForm.Finished);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Defect,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceOrderNo = "CG20261118099",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*物料维度*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_外购无来源单号_六库通用必填()
    {
        // 2026-11-18：外购/委外来源单号必填改为六库通用（后端兜底，防止绕开页面直调 API）
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*来源为「外购」时，来源单号必填*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    /// <summary>种子采购单（来源单硬校验 / 成品库归属互斥用）</summary>
    private async Task SeedPurchaseOrderAsync(AppDbContext ctx, string orderNo, string? sourceWorkOrderNo,
        MaterialForm materialCategory = MaterialForm.RoughTube)
    {
        ctx.PurchaseOrders.Add(new PurchaseOrder
        {
            OrderNo = orderNo,
            SupplierId = 1,
            SupplierName = "供应商A",
            OrderDate = DateTime.Today,
            Status = PurchaseOrderStatus.Open,
            MaterialCategory = materialCategory,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Quantity = 100,
            Weight = 10000m,
            RequiredDate = DateTime.Today.AddDays(30),
            SourceWorkOrderNo = sourceWorkOrderNo
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task InboundAsync_荒管库_外购来源带来源单工单号_允许入库()
    {
        // 2026-11-18：外购/委外的工单号跟随来源单，荒管库不再按仓库强制「必须无工单号」
        var ctx = CreateDbContext();
        var wh = new Warehouse { Name = "原料库", Code = "RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        await SeedPurchaseOrderAsync(ctx, "CG20261118001", "WO-RAW-001");
        var svc = CreateService(ctx);

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceOrderNo = "CG20261118001",
            SourceName = "供应商A",
            WorkOrderNo = "WO-RAW-001",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });

        result.WorkOrderNo.Should().Be("WO-RAW-001");
    }

    [Fact]
    public async Task InboundAsync_订单成品区_外购来源_被物料维度拦截()
    {
        // 2026-11-24：订单成品区只收「检验」来源（已禁用「其它」），外购成品应入外来成品待检区
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedPurchaseOrderAsync(ctx, "CG20261118002", null, MaterialForm.Finished);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceOrderNo = "CG20261118002",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*物料维度*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_备料成品区_外购来源_被物料维度拦截()
    {
        // 2026-11-19 七库模型：备料成品区同订单成品区，只收「检验 / 其它」来源
        var ctx = CreateDbContext();
        var wh = await SeedFgStockWarehouseAsync(ctx);
        await SeedPurchaseOrderAsync(ctx, "CG20261118003", "WO-FG-001", MaterialForm.Finished);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceOrderNo = "CG20261118003",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*物料维度*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchInboundAsync_备料成品区_外购来源_被物料维度拦截()
    {
        // 2026-11-19 七库模型：批量入库同样按三维白名单校验（带行号前缀）
        var ctx = CreateDbContext();
        var wh = await SeedFgStockWarehouseAsync(ctx);
        await SeedPurchaseOrderAsync(ctx, "CG20261118004", "WO-FG-002", MaterialForm.Finished);
        var svc = CreateService(ctx);

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.Purchase,
            SourceOrderNo = "CG20261118004",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*第 1 行：物料维度*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_生产或检验来源_生产批号为空_抛出BusinessException()
    {
        // 2026-11-17 全仓库通用：来源为「生产」/「检验」时生产批号必填（用荒管库验证，与成品库无关）
        var ctx = CreateDbContext();
        var wh = new Warehouse { Name = "原料库", Code = "RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "内部",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*来源为「生产」时，生产批号必填*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchInboundAsync_检验来源_生产批号为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = new Warehouse { Name = "原料库", Code = "RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.InspectionInbound,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*第 1 行：来源为「检验」时，生产批号必填*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InboundAsync_非定尺_不适用()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-NF", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            ProductionBatchNo = "PB-NF",
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Range, // 范围尺
            MinLength = 5000m,
            MaxLength = 6000m,
            InboundDate = DateTime.Today
        });

        result.CutLengthMatchType.Should().BeNull();
    }

    [Fact]
    public async Task InboundAsync_非成品库_即使关联可解析_不核查()
    {
        // 用户强调：核查仅针对成品库(FG)，成品不合格区等其他库房即使有生产批号关联的定尺入库也不核查
        var ctx = CreateDbContext();
        var wh = await SeedDefectWarehouseAsync(ctx); // DEFECT 成品不合格区
        await SeedProductionBatchAsync(ctx, "PB-004", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Defect, // 成品不合格区仅收次品/报废（本来形态可核查）
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "内部",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-004", // 且生产批号可解析
            InboundDate = DateTime.Today
        });

        result.CutLengthMatchType.Should().BeNull(); // 非成品库 → 不核查
    }

    [Fact]
    public async Task InboundAsync_成品无工单关联_不核查()
    {
        // 2026-11-16 阶段 6：库存三维下「备料成品 / 订单成品」同属 成品+合格，无法区分；
        // 定尺核查改为「成品 + 合格 + 工单号非空」才适用 → 无工单关联的成品即使定尺也不核查
        var ctx = CreateDbContext();
        var wh = await SeedFgStockWarehouseAsync(ctx); // FG_STOCK 备料成品区（备料成品无工单）

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified, // 备料成品
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            InboundDate = DateTime.Today
        });

        result.CutLengthMatchType.Should().BeNull(); // 无工单号 → 不核查
    }

    // ========== 定尺切割长度匹配硬校验（新建自动填充第2种 + 内联编辑） ==========

    [Fact]
    public async Task BatchInboundAsync_自动填充第2种_定尺长度不在工单号集合_禁止保存()
    {
        // 用户决策#3：新建自动填充第2种（检验入库按生产批号）+ 定尺 → 硬校验禁止保存
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-006", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.InspectionInbound,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, LengthStatus = LengthStatus.Fixed, MinLength = 7000m, MaxLength = 7000m, ProductionBatchNo = "PB-006", WorkOrderNo = "SO-X01-01" }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在工单号（SO-X01-01）的定尺长度要求内*");
        // 硬校验在 SaveChanges 前抛出 → 未落库
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchInboundAsync_自动填充第2种_定尺长度命中工单号_入库成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-007", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.InspectionInbound,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, LengthStatus = LengthStatus.Fixed, MinLength = 6000m, MaxLength = 6000m, ProductionBatchNo = "PB-007", WorkOrderNo = "SO-X01-01" }
            }
        });

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.InventoryBatches.AsNoTracking().SingleAsync();
        saved.CutLengthMatchType.Should().Be(nameof(CutLengthMatchType.FullMatch));
    }

    [Fact]
    public async Task BatchInboundAsync_订单成品定尺_长度不匹配工单集合_无论来源一律禁止()
    {
        // 2026-12-07：硬校验不再依赖前端开关，FG 订单成品 + 定尺族 + 有工单 → 一律校验
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-008", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.InspectionInbound,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, LengthStatus = LengthStatus.Fixed, MinLength = 7000m, MaxLength = 7000m, ProductionBatchNo = "PB-008", WorkOrderNo = "SO-X01-01" }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在工单号（SO-X01-01）的定尺长度要求内*");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BatchInboundAsync_第1种采购_即使长度不匹配_不核查()
    {
        // 2026-11-19 七库模型：外购成品落外来成品待检区（订单成品区已不收外购来源）
        // 2026-12-07：定尺硬校验仅针对 FG 订单成品区，外来成品待检区（EXTERNAL_FG）不校验
        var ctx = CreateDbContext();
        var wh = await SeedExternalFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-009", "SO-X01-01", "SO-X01", "X01");
        await SeedPurchaseOrderAsync(ctx, "CG20261118100", "SO-X01-01", MaterialForm.Finished);

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var result = await svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            InboundSource = InboundSourceKeys.Purchase, // 第1种
            SourceOrderNo = "CG20261118100",
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, LengthStatus = LengthStatus.Fixed, MinLength = 7000m, MaxLength = 7000m, WorkOrderNo = "SO-X01-01" }
            }
        });

        result.SuccessCount.Should().Be(1); // 不阻止保存
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_生产批次工单号都非空_定尺长度不在工单号_禁止保存()
    {
        // 用户决策#1：内联编辑核查条件=生产批次+工单号都非空；长度不在工单号定尺集 → 报错无法保存
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-010", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-010",
            WorkOrderNo = "SO-X01-01",
            InboundDate = DateTime.Today
        });

        var act = () => svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            MinLength = 7000m,
            MaxLength = 7000m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不在工单号（SO-X01-01）的定尺长度要求内*");
        // 硬校验在 SaveChanges 前抛出 → 长度未落库
        var after = await ctx.InventoryBatches.AsNoTracking().SingleAsync();
        after.MinLength.Should().Be(6000m);
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_生产批次为空_定尺不核查并清空标识()
    {
        // 用户决策#1：生产批次空 → 符合工单长度=""
        // 2026-11-24 订单成品区归属工单由生产批次覆写，故先按批次入库、再把生产批号清空构造「批次空」态
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-012", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-012", // 归属工单由生产批次覆写为 SO-X01-01
            InboundDate = DateTime.Today
        });
        batch.CutLengthMatchType.Should().Be(CutLengthMatchType.FullMatch); // 新建软计算按生产批号

        // 构造「生产批次为空」态（内联编辑不核查的条件之一）
        var tracked = await ctx.InventoryBatches.SingleAsync(b => b.Id == batch.Id);
        tracked.ProductionBatchNo = null;
        await ctx.SaveChangesAsync();

        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            MinLength = 7000m,
            MaxLength = 7000m // 不匹配工单号定尺集，但因生产批次空不核查、仅清空
        });

        updated.CutLengthMatchType.Should().BeNull(); // 内联编辑：生产批次空 → 清空
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_工单号为空_定尺不核查并清空标识()
    {
        // 用户决策#1：工单号空 → 符合工单长度=""
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await SeedProductionBatchAsync(ctx, "PB-011", "SO-X01-01", "SO-X01", "X01");

        var maps = BuildLengthMaps(("SO-X01-01", 6000m));
        var svc = CreateService(ctx, FixedLenMockWith(maps));

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            LengthStatus = LengthStatus.Fixed,
            MinLength = 6000m,
            MaxLength = 6000m,
            ProductionBatchNo = "PB-011",
            WorkOrderNo = "SO-X01-01", // 成品库必须绑定工单（2026-11-17 维度白名单）
            InboundDate = DateTime.Today
        });
        batch.CutLengthMatchType.Should().Be(CutLengthMatchType.FullMatch); // 新建软计算按生产批号

        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            WorkOrderNo = "", // 解绑工单后再校验：不匹配工单号定尺集，但因工单号空不核查、仅清空
            MinLength = 7000m,
            MaxLength = 7000m
        });

        updated.CutLengthMatchType.Should().BeNull(); // 内联编辑：工单号空 → 清空
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_解绑工单_刷新旧工单执行状况()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        // 2026-11-24 订单成品区归属工单由生产批次覆写，故先种生产批次来携带工单
        await SeedProductionBatchAsync(ctx, "PB-013", "SO-X01-01", "SO-X01", "X01");
        var woExecMock = new Mock<IWorkOrderExecutionService>();
        var svc = CreateService(ctx, woExecMock: woExecMock);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            ProductionBatchNo = "PB-013",
            InboundDate = DateTime.Today
        });

        woExecMock.Invocations.Clear();

        await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            WorkOrderNo = "" // 解绑工单（订单号/项次随工单号派生，自动为空）
        });

        // 解绑后 WorkOrderNo 已清空，但旧工单的成品入库数据须一并重算（G17 移除已解绑入库）
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("SO-X01-01"))), Times.AtLeastOnce);
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_关联工单_写入工单号并派生订单号项次()
    {
        var ctx = CreateDbContext();
        var wh = await SeedFgStockWarehouseAsync(ctx); // 备料成品（无工单）归属备料成品区
        await SeedWorkOrderAsync(ctx, "D26Z1104002-X01-01", "SO2604002", "X01");
        var svc = CreateService(ctx);

        // 原批次未关联工单
        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundDate = DateTime.Today
        });
        batch.WorkOrderNo.Should().BeNullOrEmpty();
        batch.SalesOrderNo.Should().BeNullOrEmpty();
        batch.OrderItemIds.Should().BeNullOrEmpty();

        // 「关联工单」操作按来源解析后回传工单号：订单号/项次由工单号派生（不落库）
        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            WorkOrderNo = "D26Z1104002-X01-01"
        });

        updated.WorkOrderNo.Should().Be("D26Z1104002-X01-01");
        updated.SalesOrderNo.Should().Be("SO2604002");
        updated.OrderItemIds.Should().Be("1");

        var persisted = await ctx.InventoryBatches.AsNoTracking().SingleAsync();
        persisted.WorkOrderNo.Should().Be("D26Z1104002-X01-01");
    }

    [Fact]
    public async Task ValidateProductionBatchAsync_返回订单号()
    {
        var ctx = CreateDbContext();
        await SeedProductionBatchAsync(ctx, "PB-021", "SO-X01-01", "SO-X01", "X01");
        var svc = CreateService(ctx);

        var result = await svc.ValidateProductionBatchAsync("PB-021");

        result.IsValid.Should().BeTrue();
        result.SalesOrderNo.Should().Be("SO-X01");
    }

    // ========== 出库 ==========

    [Fact]
    public async Task OutboundAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = 999,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("批次不存在");
    }

    [Fact]
    public async Task OutboundAsync_数量不足_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 5,
            InitialWeight = 500m
        });

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 10,
            OutboundWeight = 100m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-TEST-QTY",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*剩余支数不足*");
    }

    [Fact]
    public async Task OutboundAsync_重量不足_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 5,
            InitialWeight = 500m
        });

        var act = () => svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 600m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-TEST-WT",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*剩余重量不足*");
    }

    [Fact]
    public async Task OutboundAsync_成功出库_剩余量正确扣减()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        await EnsureWorkOrderAsync(ctx, "WO-001");
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            WorkOrderNo = "WO-001"
        });

        var record = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        record.Should().NotBeNull();
        record.OutboundQuantity.Should().Be(3);
        record.OutboundWeight.Should().Be(300m);
        // 未显式传出库工单号时，默认回退仓库批的工单号
        record.WorkOrderNo.Should().Be("WO-001");

        // 验证批次剩余量已更新
        var updated = await svc.GetByIdAsync(batch.Id);
        updated.RemainingQuantity.Should().Be(7);
        updated.RemainingWeight.Should().Be(700m);
    }

    // ========== 批量出库 ==========

    [Fact]
    public async Task BatchOutboundAsync_部分批次库存不足_事务全部回滚()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var b1 = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 2,
            InitialWeight = 200m
        });

        var b2 = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 5,
            InitialWeight = 500m
        });

        var act = () => svc.BatchOutboundAsync(new BatchOutboundRequest
        {
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-BATCH-001",
            TargetCompany = "客户Y",
            OutboundDate = DateTime.Today,
            Items = new List<OutboundItemRequest>
            {
                new() { InventoryBatchId = b1.Id, OutboundQuantity = 1, OutboundWeight = 100m },
                new() { InventoryBatchId = b2.Id, OutboundQuantity = 10, OutboundWeight = 100m } // 不足
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*剩余支数不足*");

        // 验证事务回滚：第一笔出库也被回滚
        var updatedB1 = await svc.GetByIdAsync(b1.Id);
        updatedB1.RemainingQuantity.Should().Be(2);
    }

    [Fact]
    public async Task BatchOutboundAsync_成功出库_出库工单号默认回退批次工单号()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        await EnsureWorkOrderAsync(ctx, "WO-001");
        var svc = CreateService(ctx);

        var b1 = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            WorkOrderNo = "WO-001"
        });

        var result = await svc.BatchOutboundAsync(new BatchOutboundRequest
        {
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "客户Y",
            OutboundDate = DateTime.Today,
            Items = new List<OutboundItemRequest>
            {
                new() { InventoryBatchId = b1.Id, OutboundQuantity = 3, OutboundWeight = 300m }
            }
        });

        result.SuccessCount.Should().Be(1);
        // 行/请求级未传出库工单号，默认回退仓库批的工单号
        result.Records.Should().ContainSingle().Which.WorkOrderNo.Should().Be("WO-001");

        var persisted = await ctx.OutboundRecords.FirstOrDefaultAsync(r => r.Id == result.Records[0].Id);
        persisted!.WorkOrderNo.Should().Be("WO-001");
    }

    [Fact]
    public async Task UpdateOutboundRecordAsync_更新出库工单号()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        await EnsureWorkOrderAsync(ctx, "WO-001");
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m,
            WorkOrderNo = "WO-001"
        });

        var record = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });
        record.WorkOrderNo.Should().Be("WO-001");

        var updated = await svc.UpdateOutboundRecordAsync(record.Id, new UpdateOutboundRecordRequest
        {
            WorkOrderNo = "WO-999"
        });

        updated.WorkOrderNo.Should().Be("WO-999");

        var persisted = await ctx.OutboundRecords.FirstOrDefaultAsync(r => r.Id == record.Id);
        persisted!.WorkOrderNo.Should().Be("WO-999");
    }

    // ========== 批量入库 ==========

    [Fact]
    public async Task BatchInboundAsync_仓库不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = 999,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 1, InitialWeight = 100m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("仓库不存在");
    }

    [Fact]
    public async Task BatchInboundAsync_成功批量入库()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 5, InitialWeight = 500m },
                new() { InitialQuantity = 10, InitialWeight = 1000m }
            }
        });

        result.Should().NotBeNull();
        result.SuccessCount.Should().Be(2);
        result.InventoryBatchNos.Should().HaveCount(2);
    }

    [Fact]
    public async Task BatchInboundAsync_采购来源单号不存在_按行号抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            SourceOrderNo = "CG_NOT_EXIST_BATCH",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 1, InitialWeight = 100m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("第 1 行：*CG_NOT_EXIST_BATCH*不存在*");
    }

    // ========== 查询 ==========

    [Fact]
    public async Task GetPagedAsync_关键字搜索_返回匹配结果()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q235B",
            Specification = "159*6",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商B",
            InitialQuantity = 20,
            InitialWeight = 2000m
        });

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        {
            Keyword = "成品",
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].MaterialForm.Should().Be(MaterialForm.Finished);
        result.Items[0].QualityStatus.Should().Be(QualityStatus.Qualified);
    }

    [Fact]
    public async Task GetPagedAsync_OnlyWithStock_只返回有库存批次()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var b2 = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q235B",
            Specification = "159*6",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商B",
            InitialQuantity = 5,
            InitialWeight = 500m
        });

        // 把 b2 出库到零
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = b2.Id,
            OutboundQuantity = 5,
            OutboundWeight = 500m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-STOCK-001",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        {
            OnlyWithStock = true,
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetPagedAsync_委外序号_列表DTO回显SourceOrderSequence()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        // 委外来源入库要求来源单与序号真实存在（硬校验），先建单与明细
        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW260822001",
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
            Sequence = 3,
            MaterialCategory = MaterialForm.RoughTube,
            ProcessSpecification = "219*8"
        });
        await ctx.SaveChangesAsync();

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW260822001",
            SourceOrderSequence = 3,
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SourceOrderSequence.Should().Be(3);
    }

    [Fact]
    public async Task GetPagedAsync_检验入库_来源工单按生产批号从生产批次派生()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await SeedProductionBatchAsync(ctx, "2603-412", "D26Z2604073:5", "SO-1", "1");

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            ProductionBatchNo = "2603-412",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SourceWorkOrderNo.Should().Be("D26Z2604073:5");
    }

    [Fact]
    public async Task GetPagedAsync_生产批号查不到生产批次_来源工单为空()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound,
            ProductionBatchNo = "NOT-EXIST",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].SourceWorkOrderNo.Should().BeNull();
    }

    // ========== 来源单硬校验（乱填 / 缺序号 / 序号不存在） ==========

    [Fact]
    public async Task InboundAsync_采购来源单号不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            SourceOrderNo = "CG_NOT_EXIST_001",
            InitialQuantity = 1,
            InitialWeight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*CG_NOT_EXIST_001*不存在*");
    }

    [Fact]
    public async Task InboundAsync_委外来源缺序号_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW260822099",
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

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW260822099",
            InitialQuantity = 1,
            InitialWeight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*必须填写委外序号*");
    }

    [Fact]
    public async Task InboundAsync_委外序号不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW260822100",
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
            ProcessSpecification = "219*8"
        });
        await ctx.SaveChangesAsync();

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW260822100",
            SourceOrderSequence = 9,
            InitialQuantity = 1,
            InitialWeight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在序号 9*");
    }

    // ========== 未加工原料退回（2026-12-07：无序号 + 形态 = 发出形态） ==========

    [Fact]
    public async Task InboundAsync_委外未加工圆棒退回_无序号_入库成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "圆棒库", WarehouseCodes.RoundBar);
        var svc = CreateService(ctx);

        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW260822101",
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

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "150*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW260822101",
            InitialQuantity = 1,
            InitialWeight = 100m,
            InboundDate = DateTime.Today
        });

        result.Should().NotBeNull();
        result.InventoryBatchNo.Should().StartWith("CK");
        var saved = await ctx.InventoryBatches.SingleAsync();
        saved.SourceOrderSequence.Should().BeNull();
        saved.WorkOrderNo.Should().BeNull();
    }

    [Fact]
    public async Task InboundAsync_委外来源单号不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "圆棒库", WarehouseCodes.RoundBar);
        var svc = CreateService(ctx);

        var act = () => svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "150*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW_NOT_EXIST_001",
            InitialQuantity = 1,
            InitialWeight = 100m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*WW_NOT_EXIST_001*不存在*");
    }

    [Fact]
    public async Task InboundAsync_委外未加工圆棒退回_单头形态与实际发出批不一致_按发出批形态放行()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "圆棒库", WarehouseCodes.RoundBar);
        var svc = CreateService(ctx);

        // 单头误记 RoughTube（人工选择），实际发出批为圆棒 @圆棒库
        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW261207099",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 10,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(subOrder);
        var outBatch = new InventoryBatch
        {
            InventoryBatchNo = "CK-OUT-099",
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            PlantGrade = "20#",
            Specification = "150*8"
        };
        ctx.InventoryBatches.Add(outBatch);
        await ctx.SaveChangesAsync();
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = outBatch.Id,
            InventoryBatchNo = outBatch.InventoryBatchNo,
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW261207099",
            OutboundQuantity = 10,
            OutboundWeight = 1000m,
            OutboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var result = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "150*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW261207099",
            InitialQuantity = 2,
            InitialWeight = 200m,
            InboundDate = DateTime.Today
        });

        result.Should().NotBeNull();
        result.InventoryBatchNo.Should().StartWith("CK");
    }

    [Fact]
    public async Task BatchInboundAsync_委外未加工圆棒退回_单头形态与实际发出批不一致_按发出批形态放行()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "圆棒库", WarehouseCodes.RoundBar);
        var svc = CreateService(ctx);

        var subOrder = new SubcontractOrder
        {
            OrderNo = "WW261207098",
            SupplierId = 1,
            SupplierName = "委外供应商",
            OrderDate = DateTime.Today,
            ProcessType = "Piercing",
            Status = SubcontractOrderStatus.Sent,
            OutMaterialCategory = MaterialForm.RoughTube,
            OutPlantGrade = "20#",
            OutSpecification = "150*8",
            OutQuantity = 10,
            OutWeight = 1000m
        };
        ctx.SubcontractOrders.Add(subOrder);
        var outBatch = new InventoryBatch
        {
            InventoryBatchNo = "CK-OUT-098",
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            PlantGrade = "20#",
            Specification = "150*8"
        };
        ctx.InventoryBatches.Add(outBatch);
        await ctx.SaveChangesAsync();
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = outBatch.Id,
            InventoryBatchNo = outBatch.InventoryBatchNo,
            OutboundType = OutboundType.SubcontractOut,
            SourceOrderNo = "WW261207098",
            OutboundQuantity = 10,
            OutboundWeight = 1000m,
            OutboundDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var result = await svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "20#",
            Specification = "150*8",
            InboundSource = InboundSourceKeys.Subcontract,
            SourceName = "委外供应商",
            SourceOrderNo = "WW261207098",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 2, InitialWeight = 200m }
            }
        });

        result.SuccessCount.Should().Be(1);
    }

    // ========== 更新 ==========

    [Fact]
    public async Task UpdateInventoryBatchAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateInventoryBatchAsync(999, new UpdateInventoryBatchRequest
        {
            InventoryBatchNo = "NEW-BATCH"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("入库批次不存在");
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_修改数量_剩余量同步更新()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            InitialQuantity = 20,
            InitialWeight = 2000m
        });

        updated.InitialQuantity.Should().Be(20);
        updated.RemainingQuantity.Should().Be(20);
        updated.InitialWeight.Should().Be(2000m);
        updated.RemainingWeight.Should().Be(2000m);
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_原料库定尺_不强制最小最大长度()
    {
        // 2026-11-09：长度必填只针对成品库 FG（与入库编制页 / 入库历史更正页前端同口径），
        // 原料库选定「定尺」但未填最小/最大长度时不得拦截保存
        var ctx = CreateDbContext();
        var wh = new Warehouse { Name = "原料库", Code = "RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            LengthStatus = LengthStatus.Fixed,
            MinLength = null,
            MaxLength = null
        });

        updated.LengthStatus.Should().Be(LengthStatus.Fixed);
        updated.MinLength.Should().BeNull();
        updated.MaxLength.Should().BeNull();
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_成品库多种定尺_未填长度_被拦截()
    {
        // 2026-11-09：后端定尺判定对齐前端 LengthStatus.IsFixedFamily()，「多种定尺」同属定尺族 → 成品库仍须填长度
        var ctx = CreateDbContext();
        var wh = await SeedFgWarehouseAsync(ctx);
        await EnsureWorkOrderAsync(ctx, "WO-FG-TEST");
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound, // 2026-11-24：订单成品区只收「检验」来源（已禁用「其它」）
            SourceName = "内部",
            ProductionBatchNo = "PB-CUTLEN", // 检验来源必须填生产批号（2026-11-17 全仓库通用规则）
            WorkOrderNo = "WO-FG-TEST", // 成品库必须绑定工单（2026-11-17 维度白名单）
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        Func<Task> act = () => svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            LengthStatus = LengthStatus.MultiFixed,
            MinLength = null,
            MaxLength = null
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*最小长度和最大长度必填*");
    }

    // ========== 附加生产批号（成品库 FG 行内编辑 + 批次完成状态重判） ==========

    private async Task<InventoryBatchDto> InboundFgForAdditionalTestAsync(AppDbContext ctx, InventoryService svc,
        int quantity = 1000, string? productionBatchNo = null)
        => await InboundFgCoreAsync(ctx, svc, quantity, productionBatchNo);

    private async Task<InventoryBatchDto> InboundFgCoreAsync(AppDbContext ctx, InventoryService svc,
        int quantity, string? productionBatchNo)
    {
        await EnsureWorkOrderAsync(ctx, "WO-FG-TEST");
        return await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = (await SeedFgWarehouseAsync(ctx)).Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.InspectionInbound, // 2026-11-24：订单成品区只收「检验」来源（已禁用「其它」）
            SourceName = "内部",
            ProductionBatchNo = productionBatchNo ?? "PB-FG-MAIN", // 检验来源必须填生产批号（2026-11-17 全仓库通用规则）
            WorkOrderNo = "WO-FG-TEST", // 成品库必须绑定工单（2026-11-17 维度白名单）
            InitialQuantity = quantity,
            InitialWeight = 1000m
        });
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_附加生产批号宽松文本_归一为持久化串()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await InboundFgForAdditionalTestAsync(ctx, svc);

        var updated = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = "2026-123，100；2026-154，300；"
        });

        updated.AdditionalBatchEntries.Should().Be(",2026-123:100,2026-154:300,");
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_附加生产批号空串_清空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await InboundFgForAdditionalTestAsync(ctx, svc);

        await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = "2026-123:100"
        });

        var cleared = await svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = string.Empty
        });

        cleared.AdditionalBatchEntries.Should().BeNull();
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_附加生产批号纯数字无对应批号_抛出格式错误()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await InboundFgForAdditionalTestAsync(ctx, svc);

        var act = () => svc.UpdateInventoryBatchAsync(batch.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = "500"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*纯数字*");
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_附加生产批号新增_新批次完成状态被重判()
    {
        var ctx = CreateDbContext();
        var mainBatch = await SeedProductionBatchAsync(ctx, "PB-ADDMAIN", "WO-ADDMAIN", "SO-ADDMAIN", "MA");
        var addedBatch = await SeedProductionBatchAsync(ctx, "PB-ADDSUB", "WO-ADDSUB", "SO-ADDSUB", "MB");
        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);
        var inbound = await InboundFgForAdditionalTestAsync(ctx, svc, productionBatchNo: mainBatch.ProductionBatchNo);
        prMock.Invocations.Clear();

        await svc.UpdateInventoryBatchAsync(inbound.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = $"{addedBatch.ProductionBatchNo}:100"
        });

        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(mainBatch.Id), Times.Once);
        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(addedBatch.Id), Times.Once);
    }

    [Fact]
    public async Task UpdateInventoryBatchAsync_附加生产批号清空_旧批次完成状态被重判()
    {
        var ctx = CreateDbContext();
        var mainBatch = await SeedProductionBatchAsync(ctx, "PB-CLRMAIN", "WO-CLRMAIN", "SO-CLRMAIN", "MC");
        var oldSubBatch = await SeedProductionBatchAsync(ctx, "PB-CLRSUB", "WO-CLRSUB", "SO-CLRSUB", "MD");
        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);
        var inbound = await InboundFgForAdditionalTestAsync(ctx, svc, productionBatchNo: mainBatch.ProductionBatchNo);

        await svc.UpdateInventoryBatchAsync(inbound.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = $"{oldSubBatch.ProductionBatchNo}:100"
        });
        prMock.Invocations.Clear();

        await svc.UpdateInventoryBatchAsync(inbound.Id, new UpdateInventoryBatchRequest
        {
            AdditionalBatchEntries = string.Empty
        });

        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(oldSubBatch.Id), Times.Once);
    }

    // ========== 物理删除 ==========

    [Fact]
    public async Task HardDeleteInventoryBatchAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.HardDeleteInventoryBatchAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("入库批次不存在");
    }

    [Fact]
    public async Task HardDeleteInventoryBatchAsync_有出库记录_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var outRecord = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-DEL-001",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });

        // 有出库记录时无法删除批次
        var act = () => svc.HardDeleteInventoryBatchAsync(batch.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*存在出库记录*");

        // 先删除出库记录，再删除批次
        await svc.HardDeleteOutboundRecordAsync(outRecord.Id);
        await svc.HardDeleteInventoryBatchAsync(batch.Id);

        // 验证已删除
        var getAct = () => svc.GetByIdAsync(batch.Id);
        await getAct.Should().ThrowAsync<BusinessException>().WithMessage("批次不存在");
    }

    // ========== 出库记录 ==========

    [Fact]
    public async Task GetOutboundRecordsAsync_按条件筛选()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-FILTER-001",
            TargetCompany = "客户A",
            OutboundDate = DateTime.Today
        });
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.OtherOut,
            TargetCompany = "客户B",
            OutboundDate = DateTime.Today
        });

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        {
            OutboundType = "SalesOut",
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].OutboundType.Should().Be(OutboundType.SalesOut);
        result.Items[0].InventoryBatchNo.Should().Be(batch.InventoryBatchNo);
        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetOutboundRecordsAsync_列表DTO_包含出库工单号()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.SalesOut,
            TargetCompany = "客户A",
            OutboundDate = DateTime.Today,
            WorkOrderNo = "WO-TEST-001"
        });

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        {
            PageIndex = 0,
            PageSize = 10
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].WorkOrderNo.Should().Be("WO-TEST-001");
    }

    // ========== B11 专项测试 ==========

    [Fact]
    public async Task GetPagedAsync_关键词搜索区域_返回匹配()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var batch = await ctx.InventoryBatches.OrderByDescending(b => b.Id).FirstAsync();
        batch.LocationArea = "A区-3排";
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        { PageIndex = 0, PageSize = 10, Keyword = "A区" });

        result.Items.Should().HaveCount(1);
        result.Items[0].LocationArea.Should().Be("A区-3排");
    }

    [Fact]
    public async Task GetPagedAsync_关键词搜索备注_返回匹配()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        var batch = await ctx.InventoryBatches.OrderByDescending(b => b.Id).FirstAsync();
        batch.Remark = "库存批次备注";
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new InventoryQueryParams
        { PageIndex = 0, PageSize = 10, Keyword = "库存批次" });

        result.Items[0].Remark.Should().Be("库存批次备注");
    }

    [Fact]
    public async Task GetPagedAsync_按工单号排序_成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });
        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q235B",
            Specification = "159*6",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商B",
            InitialQuantity = 20,
            InitialWeight = 2000m
        });

        var batches = await ctx.InventoryBatches.OrderBy(b => b.Id).ToListAsync();
        batches[0].WorkOrderNo = "WO-B";
        batches[1].WorkOrderNo = "WO-A";
        await ctx.SaveChangesAsync();

        var resultAsc = await svc.GetPagedAsync(new InventoryQueryParams
        { PageIndex = 0, PageSize = 20, SortBy = "workorderno", IsDescending = false });

        resultAsc.Items[0].WorkOrderNo.Should().Be("WO-A");
        resultAsc.Items[1].WorkOrderNo.Should().Be("WO-B");
    }

    // ========== 出库记录 B10 专项测试 ==========

    [Fact]
    public async Task GetOutboundRecordsAsync_按源单号排序_成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-SORT-001",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });
        // Add a second with different order so we can test ordering
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.OtherOut,
            TargetCompany = "客户Y",
            OutboundDate = DateTime.Today
        });

        // Update source order numbers for sort testing
        var records = await ctx.OutboundRecords.OrderBy(r => r.Id).ToListAsync();
        records[0].SourceOrderNo = "B-SO";
        records[1].SourceOrderNo = "A-SO";
        await ctx.SaveChangesAsync();

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        { PageIndex = 0, PageSize = 20, SortBy = "sourceorderno", IsDescending = false });

        result.Items[0].SourceOrderNo.Should().Be("A-SO");
        result.Items[1].SourceOrderNo.Should().Be("B-SO");
    }

    [Fact]
    public async Task GetOutboundRecordsAsync_按备注排序_成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-SORT-001",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.OtherOut,
            TargetCompany = "客户Y",
            OutboundDate = DateTime.Today
        });

        var records = await ctx.OutboundRecords.OrderBy(r => r.Id).ToListAsync();
        records[0].Remark = "B备注";
        records[1].Remark = "A备注";
        await ctx.SaveChangesAsync();

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        { PageIndex = 0, PageSize = 20, SortBy = "remark", IsDescending = false });

        result.Items[0].Remark.Should().Be("A备注");
        result.Items[1].Remark.Should().Be("B备注");
    }

    [Fact]
    public async Task GetOutboundRecordsAsync_关键词搜索出库类型_返回匹配()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.SalesOut,
            WorkOrderNo = "WO-SORT-001",
            TargetCompany = "客户X",
            OutboundDate = DateTime.Today
        });
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.OtherOut,
            TargetCompany = "客户Y",
            OutboundDate = DateTime.Today
        });

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        { PageIndex = 0, PageSize = 20, Keyword = "OtherOut" });

        result.Items.Should().HaveCount(1);
        result.Items[0].OutboundType.Should().Be(OutboundType.OtherOut);
    }

    [Fact]
    public async Task GetOutboundRecordsAsync_创建带退货原批次号_列表回显且关键词命中()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        // 退货来源（来料）批：与退货批形态一致，且关联外购单，方可作为正常退货来源
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "TH-ORIG-001", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", SourceOrderNo = "CG-TH001",
            InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
            RemainingQuantity = 10, RemainingWeight = 1000m
        });
        await ctx.SaveChangesAsync();

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.ReturnOut,
            WorkOrderNo = "WO001",
            TargetCompany = "供应商A",
            ReturnSourceInventoryBatchNo = "TH-ORIG-001",
            OutboundDate = DateTime.Today
        });

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        { PageIndex = 0, PageSize = 20, Keyword = "TH-ORIG-001" });

        result.Items.Should().HaveCount(1);
        result.Items[0].ReturnSourceInventoryBatchNo.Should().Be("TH-ORIG-001");
    }

    [Fact]
    public async Task GetOutboundRecordsAsync_按退货来源入库号排序_成功()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var svc = CreateService(ctx);

        // 两条退货来源（来料）批：形态与退货批一致，各关联一张外购单
        ctx.InventoryBatches.AddRange(
            new InventoryBatch
            {
                InventoryBatchNo = "A-ORIG", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished,
                QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8",
                InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", SourceOrderNo = "CG-A",
                InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
                RemainingQuantity = 10, RemainingWeight = 1000m
            },
            new InventoryBatch
            {
                InventoryBatchNo = "B-ORIG", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished,
                QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8",
                InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", SourceOrderNo = "CG-B",
                InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
                RemainingQuantity = 10, RemainingWeight = 1000m
            });
        await ctx.SaveChangesAsync();

        var batch = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Other,
            SourceRemark = "测试",
            SourceName = "供应商A",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 1,
            OutboundWeight = 100m,
            OutboundType = OutboundType.ReturnOut,
            TargetCompany = "供应商A",
            ReturnSourceInventoryBatchNo = "B-ORIG",
            OutboundDate = DateTime.Today
        });
        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundType = OutboundType.ReturnOut,
            TargetCompany = "供应商A",
            ReturnSourceInventoryBatchNo = "A-ORIG",
            OutboundDate = DateTime.Today
        });

        var result = await svc.GetOutboundRecordsAsync(new OutboundQueryParams
        { PageIndex = 0, PageSize = 20, SortBy = "returnsourceinventorybatchno", IsDescending = false });

        result.Items[0].ReturnSourceInventoryBatchNo.Should().Be("A-ORIG");
        result.Items[1].ReturnSourceInventoryBatchNo.Should().Be("B-ORIG");
    }

    // ========== 库存筛选上下文 ==========

    [Fact]
    public async Task GetInventoryFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        // 直接插入 InventoryBatch
        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK001", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m },
            new InventoryBatch { InventoryBatchNo = "CK002", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Defect, PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商B", InboundDate = DateTime.Today, InitialQuantity = 20, InitialWeight = 2000m, RemainingQuantity = 20, RemainingWeight = 2000m, ManufacturingStatus = "酸洗", HeatNo = "H001", LocationArea = "A区", LocationRack = "R01" }
        );
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetInventoryFilterContextsAsync();

        result.Should().ContainKeys("InventoryBatchNo", "InboundDate", "MaterialForm", "QualityStatus", "SourceName", "PlantGrade", "Specification", "WorkOrderNo");
        result.Should().NotContainKey("MaterialType");
        result["InventoryBatchNo"].Should().BeEquivalentTo(new[] { "CK001", "CK002" }, options => options.WithStrictOrdering());
        result["MaterialForm"].Should().BeEquivalentTo(new[] { "RoughTube", "Finished" });
        result["QualityStatus"].Should().BeEquivalentTo(new[] { "Qualified", "Defect" });
        result["ManufacturingStatus"].Should().Contain("酸洗");
        result["HeatNo"].Should().Contain("H001");
        result["LocationArea"].Should().Contain("A区");
    }

    [Fact]
    public async Task GetPagedAsync_按物料形态排序_按枚举声明顺序()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK-A", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoundBar, PlantGrade = "Q1", Specification = "20", InboundSource = InboundSourceKeys.Purchase, SourceName = "A", InboundDate = DateTime.Today, InitialQuantity = 1, InitialWeight = 10m, RemainingQuantity = 1, RemainingWeight = 10m },
            new InventoryBatch { InventoryBatchNo = "CK-B", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, PlantGrade = "Q2", Specification = "108*5", InboundSource = InboundSourceKeys.Purchase, SourceName = "B", InboundDate = DateTime.Today, InitialQuantity = 1, InitialWeight = 10m, RemainingQuantity = 1, RemainingWeight = 10m },
            new InventoryBatch { InventoryBatchNo = "CK-C", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube, PlantGrade = "Q3", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "C", InboundDate = DateTime.Today, InitialQuantity = 1, InitialWeight = 10m, RemainingQuantity = 1, RemainingWeight = 10m }
        );
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var asc = await svc.GetPagedAsync(new InventoryQueryParams
        { PageIndex = 0, PageSize = 10, SortBy = "materialform", IsDescending = false });
        asc.Items.Select(x => x.MaterialForm).Should().Equal(MaterialForm.RoughTube, MaterialForm.Finished, MaterialForm.RoundBar);

        var desc = await svc.GetPagedAsync(new InventoryQueryParams
        { PageIndex = 0, PageSize = 10, SortBy = "materialform", IsDescending = true });
        desc.Items.Select(x => x.MaterialForm).Should().Equal(MaterialForm.RoundBar, MaterialForm.Finished, MaterialForm.RoughTube);
    }

    [Fact]
    public async Task GetInventoryFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetInventoryFilterContextsAsync();

        result.Should().NotBeNull();
        foreach (var kvp in result)
            kvp.Value.Should().BeEmpty($"字段 {kvp.Key} 应返回空列表");
    }

    // ========== 出库筛选上下文 ==========

    [Fact]
    public async Task GetOutboundFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        // 需要 InventoryBatch 才能创建 OutboundRecord
        var batch = new InventoryBatch { InventoryBatchNo = "CK001", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = batch.Id, InventoryBatchNo = batch.InventoryBatchNo, OutboundType = Core.Enums.OutboundType.SalesOut, SourceOrderNo = "SO001", TargetCompany = "客户A", OutboundQuantity = 2, OutboundWeight = 200m, OutboundDate = DateTime.Today, CreatedBy = "user1" },
            new OutboundRecord { InventoryBatchId = batch.Id, InventoryBatchNo = batch.InventoryBatchNo, OutboundType = Core.Enums.OutboundType.OtherOut, SourceOrderNo = null, TargetCompany = null, OutboundQuantity = 3, OutboundWeight = 300m, OutboundDate = DateTime.Today, CreatedBy = "user2", Remark = "调拨" }
        );
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetOutboundFilterContextsAsync();

        result.Should().ContainKeys("InventoryBatchNo", "OutboundType", "SourceOrderNo", "TargetCompany", "Remark", "CreatedBy");
        result["InventoryBatchNo"].Should().Contain("CK001");
        result["OutboundType"].Should().Contain("SalesOut").And.Contain("OtherOut");
        result["SourceOrderNo"].Should().HaveCount(1).And.Contain("SO001");
        result["TargetCompany"].Should().HaveCount(1).And.Contain("客户A");
        result["Remark"].Should().HaveCount(1).And.Contain("调拨");
        // AppDbContext.SaveChangesAsync 将 CreatedBy 覆盖为 "system"（无 HttpContext 时）
        result["CreatedBy"].Should().AllBe("system");
    }

    [Fact]
    public async Task GetOutboundFilterContextsAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetOutboundFilterContextsAsync();

        result.Should().NotBeNull();
        foreach (var kvp in result)
            kvp.Value.Should().BeEmpty($"字段 {kvp.Key} 应返回空列表");
    }

    [Fact]
    public async Task InboundAsync_按生产批号入库_触发批次完成重判()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "PB-CREATE", "WO-CREATE", "SO-CREATE", "M-CREATE");
        var wh = await SeedWarehouseAsync(ctx);
        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);

        await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "内部",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        // 新增入库后须立即重判关联生产批次完成状态（与更正/删除同口径；此前仅创建路径漏刷）
        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batch.Id), Times.Once);
    }

    [Fact]
    public async Task BatchInboundAsync_按生产批号批量入库_触发批次完成重判()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "PB-BCREATE", "WO-BC", "SO-BC", "M-BC");
        var wh = await SeedWarehouseAsync(ctx);
        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);

        await svc.BatchInboundAsync(new BatchInboundRequest
        {
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "内部",
            Rows = new List<InboundRow>
            {
                new() { InitialQuantity = 10, InitialWeight = 1000m, ProductionBatchNo = batch.ProductionBatchNo }
            }
        });

        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batch.Id), Times.Once);
    }

    [Fact]
    public async Task HardDeleteInventoryBatch_非完成批次删除最后入库_重算批次跟踪()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "PB-DEL", "WO-DEL", "SO-DEL", "M-DEL");
        batch.Status = BatchStatus.None; // 非完成：修复前仅 Completed 才触发重算，导致"入库"当前工段残留
        await ctx.SaveChangesAsync();
        var wh = await SeedWarehouseAsync(ctx);
        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);

        var inbound = await svc.InboundAsync(new CreateInboundRequest
        {
            WarehouseId = wh.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound,
            SourceName = "内部",
            InitialQuantity = 10,
            InitialWeight = 1000m
        });

        // 创建入库本身已触发一次批次重判，清空后再验证「删除」这一次
        prMock.Invocations.Clear();

        await svc.HardDeleteInventoryBatchAsync(inbound.Id);

        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batch.Id), Times.Once);
    }

    [Fact]
    public async Task HardDeleteInventoryBatch_同一入库含主批号与附加批号_删除后两者都重算()
    {
        var ctx = CreateDbContext();
        var batchMain = await SeedProductionBatchAsync(ctx, "PB-MAIN", "WO-MAIN", "SO-MAIN", "M-MAIN");
        var batchAdd = await SeedProductionBatchAsync(ctx, "PB-ADD", "WO-ADD", "SO-ADD", "M-ADD");
        var wh = await SeedFgWarehouseAsync(ctx);
        var inv = new InventoryBatch
        {
            InventoryBatchNo = "CK-ADD-001", WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304", Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound, SourceName = "内部",
            InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
            RemainingQuantity = 10, RemainingWeight = 1000m,
            ProductionBatchNo = batchMain.ProductionBatchNo,
            AdditionalBatchEntries = ",PB-ADD:5,",
            RowVersion = new byte[8]
        };
        ctx.InventoryBatches.Add(inv);
        await ctx.SaveChangesAsync();

        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);

        await svc.HardDeleteInventoryBatchAsync(inv.Id);

        // 主批号与附加批号都必须重判：仅按主批号重算会让附加批号上的批次残留「完成」
        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batchMain.Id), Times.Once);
        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batchAdd.Id), Times.Once);
    }

    [Fact]
    public async Task HardDeleteInventoryBatch_主批号为空仅附加批号挂批次_删除后附加批号仍重算()
    {
        var ctx = CreateDbContext();
        var batchAdd = await SeedProductionBatchAsync(ctx, "PB-ONLY-ADD", "WO-OA", "SO-OA", "M-OA");
        var wh = await SeedFgWarehouseAsync(ctx);
        var inv = new InventoryBatch
        {
            InventoryBatchNo = "CK-ONLYADD-001", WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304", Specification = "219*8",
            InboundSource = InboundSourceKeys.ProductionInbound, SourceName = "内部",
            InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
            RemainingQuantity = 10, RemainingWeight = 1000m,
            ProductionBatchNo = null,
            AdditionalBatchEntries = ",PB-ONLY-ADD:5,",
            RowVersion = new byte[8]
        };
        ctx.InventoryBatches.Add(inv);
        await ctx.SaveChangesAsync();

        var prMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prMock: prMock);

        await svc.HardDeleteInventoryBatchAsync(inv.Id);

        // 主批号为空时旧实现不重算任何批次 → 挂在附加批号上的批次残留「完成」
        prMock.Verify(x => x.RefreshBatchTrackingFieldsAsync(batchAdd.Id), Times.Once);
    }

    // ========== 出库后工单执行状况增量刷新目标 ==========

    private OutboundWriteService CreateOutboundWriteService(AppDbContext ctx, out Mock<IWorkOrderExecutionService> woExecMock)
    {
        woExecMock = new Mock<IWorkOrderExecutionService>();
        var logger = new Mock<ILogger<OutboundWriteService>>();
        return new OutboundWriteService(ctx, woExecMock.Object, logger.Object);
    }

    private async Task<InventoryBatch> SeedInventoryBatchAsync(AppDbContext ctx, string workOrderNo)
    {
        var wh = await SeedWarehouseAsync(ctx);
        var batch = new InventoryBatch
        {
            InventoryBatchNo = "CK001", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B",
            Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A",
            InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
            RemainingQuantity = 10, RemainingWeight = 1000m, WorkOrderNo = workOrderNo, RowVersion = new byte[8]
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task OutboundAsync_出库工单号不同于批次工单号_增量刷新目标为出库工单号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx, "WO-001"); // 批次原工单号 WO-001
        var svc = CreateOutboundWriteService(ctx, out var woExecMock);

        await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = "WO-999", // 出库工单号显式填为计划工单号（≠批次原工单号）
            TargetCompany = "测试单位",
            OutboundDate = DateTime.Today
        });

        // 增量刷新必须刷出库记录实际工单号 WO-999，而非批次原工单号 WO-001
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-999"))), Times.AtLeastOnce);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-001"))), Times.Never);
    }

    [Fact]
    public async Task BatchOutboundAsync_行级出库工单号_增量刷新目标为出库工单号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx, "WO-001");
        var svc = CreateOutboundWriteService(ctx, out var woExecMock);

        var result = await svc.BatchOutboundAsync(new BatchOutboundRequest
        {
            OutboundType = OutboundType.ProductionPick,
            TargetCompany = "测试单位",
            OutboundDate = DateTime.Today,
            Items = new List<OutboundItemRequest>
            {
                new() { InventoryBatchId = batch.Id, OutboundQuantity = 3, OutboundWeight = 300m, WorkOrderNo = "WO-999" }
            }
        });

        result.SuccessCount.Should().Be(1);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-999"))), Times.AtLeastOnce);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-001"))), Times.Never);
    }

    [Fact]
    public async Task UpdateOutboundRecordAsync_修改出库工单号_增量刷新新旧工单()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx, "WO-001");
        var svc = CreateOutboundWriteService(ctx, out var woExecMock);

        var record = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = "WO-001",
            TargetCompany = "测试单位",
            OutboundDate = DateTime.Today
        });

        woExecMock.Invocations.Clear();

        await svc.UpdateOutboundRecordAsync(record.Id, new UpdateOutboundRecordRequest
        {
            WorkOrderNo = "WO-999"
        });

        // 新工单号 WO-999 计入出库量 → 必须刷新；旧工单号 WO-001 出库量消失 → 也必须刷新
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-999"))), Times.AtLeastOnce);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-001"))), Times.AtLeastOnce);
    }

    [Fact]
    public async Task HardDeleteOutboundRecordAsync_删除出库记录_增量刷新目标为出库记录工单号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx, "WO-001");
        var svc = CreateOutboundWriteService(ctx, out var woExecMock);

        var record = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = "WO-999", // 出库记录实际工单号≠批次原工单号
            TargetCompany = "测试单位",
            OutboundDate = DateTime.Today
        });

        woExecMock.Invocations.Clear();

        await svc.HardDeleteOutboundRecordAsync(record.Id);

        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-999"))), Times.AtLeastOnce);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains("WO-001"))), Times.Never);
    }

    [Fact]
    public async Task HardDeleteOutboundRecordAsync_已被生产批次合并投料领用_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx, "WO-001");
        var svc = CreateOutboundWriteService(ctx, out var woExecMock);

        var record = await svc.OutboundAsync(new CreateOutboundRequest
        {
            InventoryBatchId = batch.Id,
            OutboundQuantity = 3,
            OutboundWeight = 300m,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = "WO-001",
            TargetCompany = "测试单位",
            OutboundDate = DateTime.Today
        });

        // 生产批次合并投料已引用该出库记录（OutboundRecordId）
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = 1,
            InventoryBatchId = batch.Id,
            OutboundRecordId = record.Id,
            InputQuantity = 3,
            InputWeight = 300m
        });
        await ctx.SaveChangesAsync();

        var act = async () => await svc.HardDeleteOutboundRecordAsync(record.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("该出库记录已被生产批次合并投料领用，不可删除");
    }

    // ========== 物料进出存报表 ==========

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_期初及逐月递推结存()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "原料库");
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK-OP", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year - 1, 12, 15), InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "CK-JAN", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 1, 10), InitialQuantity = 5, InitialWeight = 500m, RemainingQuantity = 5, RemainingWeight = 500m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var opBatch = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "CK-OP");
        ctx.OutboundRecords.Add(new OutboundRecord { InventoryBatchId = opBatch.Id, InventoryBatchNo = opBatch.InventoryBatchNo, OutboundType = OutboundType.ProductionPick, OutboundQuantity = 2, OutboundWeight = 200m, OutboundDate = new DateTime(year, 2, 5), CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        result.Year.Should().Be(year);

        var row = result.Rows.Single();
        row.WarehouseName.Should().Be("原料库");
        row.MaterialForm.Should().Be(MaterialForm.Finished);
        row.QualityStatus.Should().Be(QualityStatus.Qualified);
        row.OpeningWeight.Should().Be(1000m);
        row.Months[0].In.Should().Be(500m);
        row.Months[0].Closing.Should().Be(1500m);
        row.Months[1].Out.Should().Be(200m);
        row.Months[1].Closing.Should().Be(1300m);
        row.TotalIn.Should().Be(500m);
        row.TotalOut.Should().Be(200m);
        row.ClosingWeight.Should().Be(1300m);
        result.Rows.Should().NotContain(r => r.MaterialFormDisplay == "合计");
    }

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_库房固定顺序_组内物料形态固定顺序()
    {
        var ctx = CreateDbContext();
        var raw = await SeedWarehouseAsync(ctx, "荒管库");
        var defect = new Warehouse { Name = "成品不合格区", Code = "WH002" };
        ctx.Warehouses.Add(defect);
        await ctx.SaveChangesAsync();
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK-R1", WarehouseId = raw.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 1, 1), InitialQuantity = 1, InitialWeight = 100m, RemainingQuantity = 1, RemainingWeight = 100m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "CK-R2", WarehouseId = raw.Id, MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 1, 2), InitialQuantity = 1, InitialWeight = 50m, RemainingQuantity = 1, RemainingWeight = 50m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "CK-D1", WarehouseId = defect.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Scrap,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Other, SourceName = "其他", InboundDate = new DateTime(year, 1, 3), InitialQuantity = 1, InitialWeight = 30m, RemainingQuantity = 1, RemainingWeight = 30m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        result.Rows.Select(r => r.WarehouseName + "|" + r.MaterialForm + "/" + r.QualityStatus)
            .Should().BeEquivalentTo(new[]
            {
                "荒管库|RoundBar/Qualified",
                "荒管库|Finished/Qualified",
                "成品不合格区|Finished/Scrap"
            }, o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_整行全0隐藏()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "余料库");
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK-Z", WarehouseId = wh.Id, MaterialForm = MaterialForm.SemiFinished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Other, SourceName = "其他", InboundDate = new DateTime(year, 5, 1), InitialQuantity = 0, InitialWeight = 0m, RemainingQuantity = 0, RemainingWeight = 0m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "CK-N", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 5, 2), InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        result.Rows.Should().NotContain(r => r.MaterialForm == MaterialForm.SemiFinished);
        result.Rows.Should().Contain(r => r.MaterialForm == MaterialForm.Finished);
        result.Rows.Should().NotContain(r => r.MaterialFormDisplay == "合计");
    }

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_入出全口径单值_同库房不同物料形态分行()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "成品库");
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "CK-P", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 3, 1), InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "CK-S", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Subcontract, SourceName = "委外A", InboundDate = new DateTime(year, 3, 15), InitialQuantity = 5, InitialWeight = 300m, RemainingQuantity = 5, RemainingWeight = 300m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var pBatch = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "CK-P");
        var sBatch = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "CK-S");
        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = pBatch.Id, InventoryBatchNo = pBatch.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundQuantity = 2, OutboundWeight = 200m, OutboundDate = new DateTime(year, 3, 20), CreatedBy = "u1" },
            new OutboundRecord { InventoryBatchId = sBatch.Id, InventoryBatchNo = sBatch.InventoryBatchNo, OutboundType = OutboundType.ReturnOut, OutboundQuantity = 1, OutboundWeight = 100m, OutboundDate = new DateTime(year, 3, 25), CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        var finished = result.Rows.Single(r => r.MaterialForm == MaterialForm.Finished);
        var surplus = result.Rows.Single(r => r.MaterialForm == MaterialForm.RoughTube && r.QualityStatus == QualityStatus.Qualified);
        finished.WarehouseName.Should().Be("成品库");
        surplus.WarehouseName.Should().Be("成品库");
        finished.Months[2].In.Should().Be(1000m);
        surplus.Months[2].In.Should().Be(300m);
        finished.Months[2].Out.Should().Be(200m);
        surplus.Months[2].Out.Should().Be(100m);
        finished.Months[2].Closing.Should().Be(1000m - 200m);
        surplus.Months[2].Closing.Should().Be(300m - 100m);
        result.Rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_入库报表来源粒度_按来源聚合固定顺序_全0来源隐藏()
    {
        var ctx = CreateDbContext();
        var raw = await SeedWarehouseAsync(ctx, "原料库");
        var finishedWh = new Warehouse { Name = "成品库", Code = "WH002" };
        ctx.Warehouses.Add(finishedWh);
        await ctx.SaveChangesAsync();
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "SR-1", WarehouseId = raw.Id, MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 1, 5), InitialQuantity = 10, InitialWeight = 100m, RemainingQuantity = 10, RemainingWeight = 100m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "SR-2", WarehouseId = raw.Id, MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Subcontract, SourceName = "委外A", InboundDate = new DateTime(year, 2, 5), InitialQuantity = 5, InitialWeight = 50m, RemainingQuantity = 5, RemainingWeight = 50m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "SR-3", WarehouseId = raw.Id, MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Other, SourceName = "其他", InboundDate = new DateTime(year, 3, 5), InitialQuantity = 0, InitialWeight = 0m, RemainingQuantity = 0, RemainingWeight = 0m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "SR-4", WarehouseId = finishedWh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.InspectionInbound, SourceName = "检验", InboundDate = new DateTime(year, 3, 6), InitialQuantity = 20, InitialWeight = 200m, RemainingQuantity = 20, RemainingWeight = 200m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "SR-5", WarehouseId = finishedWh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商B", InboundDate = new DateTime(year, 4, 6), InitialQuantity = 30, InitialWeight = 300m, RemainingQuantity = 30, RemainingWeight = 300m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        // 全口径行不受影响
        result.Rows.Select(r => r.WarehouseName + "|" + r.MaterialForm + "/" + r.QualityStatus)
            .Should().BeEquivalentTo(new[] { "原料库|RoundBar/Qualified", "成品库|Finished/Qualified" }, o => o.WithStrictOrdering());

        // 来源粒度：库房固定顺序→形态固定顺序→来源固定顺序，全 0 来源行隐藏
        result.InboundSourceRows.Select(r => r.WarehouseName + "|" + r.MaterialForm + "/" + r.QualityStatus + "|" + r.InboundSource)
            .Should().BeEquivalentTo(new[]
            {
                "原料库|RoundBar/Qualified|Purchase",
                "原料库|RoundBar/Qualified|Subcontract",
                "成品库|Finished/Qualified|Purchase",
                "成品库|Finished/Qualified|InspectionInbound"
            }, o => o.WithStrictOrdering());

        var rawRound = result.InboundSourceRows[0];
        rawRound.TotalIn.Should().Be(100m);
        rawRound.Months[0].In.Should().Be(100m);
        result.InboundSourceRows[1].TotalIn.Should().Be(50m);
        result.InboundSourceRows[1].Months[1].In.Should().Be(50m);
        result.InboundSourceRows[2].TotalIn.Should().Be(300m);
        result.InboundSourceRows[3].TotalIn.Should().Be(200m);
        result.InboundSourceRows.Should().NotContain(r => r.InboundSource == InboundSourceKeys.Other);
    }

    [Fact]
    public async Task GetMonthlyStockSummaryAsync_出库报表类型粒度_按类型聚合固定顺序_全0类型隐藏()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx, "原料库");
        var year = DateTime.Today.Year;

        ctx.InventoryBatches.AddRange(
            new InventoryBatch { InventoryBatchNo = "OT-1", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoundBar, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q235B", Specification = "159*6", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = new DateTime(year, 1, 1), InitialQuantity = 100, InitialWeight = 1000m, RemainingQuantity = 100, RemainingWeight = 1000m, CreatedBy = "u1" },
            new InventoryBatch { InventoryBatchNo = "OT-2", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商B", InboundDate = new DateTime(year, 1, 2), InitialQuantity = 50, InitialWeight = 500m, RemainingQuantity = 50, RemainingWeight = 500m, CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var round = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "OT-1");
        var finished = ctx.InventoryBatches.Single(b => b.InventoryBatchNo == "OT-2");
        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = round.Id, InventoryBatchNo = round.InventoryBatchNo, OutboundType = OutboundType.ProductionPick, OutboundQuantity = 10, OutboundWeight = 100m, OutboundDate = new DateTime(year, 1, 10), CreatedBy = "u1" },
            new OutboundRecord { InventoryBatchId = round.Id, InventoryBatchNo = round.InventoryBatchNo, OutboundType = OutboundType.SalesOut, OutboundQuantity = 20, OutboundWeight = 200m, OutboundDate = new DateTime(year, 2, 10), CreatedBy = "u1" },
            new OutboundRecord { InventoryBatchId = finished.Id, InventoryBatchNo = finished.InventoryBatchNo, OutboundType = OutboundType.ReturnOut, OutboundQuantity = 5, OutboundWeight = 50m, OutboundDate = new DateTime(year, 3, 10), CreatedBy = "u1" },
            new OutboundRecord { InventoryBatchId = finished.Id, InventoryBatchNo = finished.InventoryBatchNo, OutboundType = OutboundType.SubcontractOut, OutboundQuantity = 0, OutboundWeight = 0m, OutboundDate = new DateTime(year, 4, 10), CreatedBy = "u1" });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMonthlyStockSummaryAsync();

        // 类型粒度：库房固定顺序→形态固定顺序→类型固定顺序，全 0 类型行隐藏
        result.OutboundTypeRows.Select(r => r.WarehouseName + "|" + r.MaterialForm + "/" + r.QualityStatus + "|" + r.OutboundType)
            .Should().BeEquivalentTo(new[]
            {
                "原料库|RoundBar/Qualified|ProductionPick",
                "原料库|RoundBar/Qualified|SalesOut",
                "原料库|Finished/Qualified|ReturnOut"
            }, o => o.WithStrictOrdering());

        result.OutboundTypeRows[0].TotalOut.Should().Be(100m);
        result.OutboundTypeRows[0].Months[0].Out.Should().Be(100m);
        result.OutboundTypeRows[1].TotalOut.Should().Be(200m);
        result.OutboundTypeRows[1].Months[1].Out.Should().Be(200m);
        result.OutboundTypeRows[2].TotalOut.Should().Be(50m);
        result.OutboundTypeRows[2].Months[2].Out.Should().Be(50m);
        result.OutboundTypeRows.Should().NotContain(r => r.OutboundType == OutboundType.SubcontractOut.ToString());
    }

    // ========== 纯 DTO 派生列排序 / 筛选（2026-11-19）==========

    private async Task<InventoryBatch> SeedDerivedBatchAsync(
        AppDbContext ctx, Warehouse wh, string batchNo, string? workOrderNo,
        string inboundSource = InboundSourceKeys.Purchase,
        string? sourceOrderNo = null, int? sourceOrderSequence = null,
        string? productionBatchNo = null)
    {
        var batch = new InventoryBatch
        {
            InventoryBatchNo = batchNo,
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = inboundSource,
            SourceName = "供应商A",
            InboundDate = DateTime.Today,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            WorkOrderNo = workOrderNo,
            SourceOrderNo = sourceOrderNo,
            SourceOrderSequence = sourceOrderSequence,
            ProductionBatchNo = productionBatchNo
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    private static FilterDescriptor InFilter(string field, params string[] values)
        => new() { Field = field, Operator = "in", Values = values.ToList() };

    [Fact]
    public async Task GetPagedAsync_派生列筛选_订单号项次标准牌号()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var wo = await SeedWorkOrderAsync(ctx, "WO-1", "SO-1", "X01");
        wo.StandardGrade = "S30408";
        await ctx.SaveChangesAsync();
        await SeedDerivedBatchAsync(ctx, wh, "CK-1", "WO-1");
        await SeedDerivedBatchAsync(ctx, wh, "CK-2", null);

        var svc = CreateService(ctx);

        async Task<string[]> QueryAsync(FilterDescriptor filter)
        {
            var r = await svc.GetPagedAsync(new InventoryQueryParams
            {
                PageIndex = 1,
                PageSize = 50,
                Filters = [filter]
            });
            return r.Items.Select(i => i.InventoryBatchNo).ToArray();
        }

        (await QueryAsync(InFilter("SalesOrderNo", "SO-1"))).Should().Equal("CK-1");
        (await QueryAsync(InFilter("OrderItemIds", "1"))).Should().Equal("CK-1");
        (await QueryAsync(InFilter("StandardGrade", "S30408"))).Should().Equal("CK-1");
        (await QueryAsync(InFilter("SalesOrderNo", "SO-X"))).Should().BeEmpty();
    }

    [Fact]
    public async Task GetPagedAsync_派生列筛选_来源工单_采购单与生产批次()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        await SeedPurchaseOrderAsync(ctx, "CG-1", "WO-P");
        await SeedProductionBatchAsync(ctx, "P-1", "WO-B", "SO-B", "X01");
        await SeedDerivedBatchAsync(ctx, wh, "CK-P", null, InboundSourceKeys.Purchase, "CG-1", null);
        await SeedDerivedBatchAsync(ctx, wh, "CK-B", null, InboundSourceKeys.ProductionInbound, null, null, "P-1");
        await SeedDerivedBatchAsync(ctx, wh, "CK-N", null, InboundSourceKeys.Other);

        var svc = CreateService(ctx);

        var both = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 1,
            PageSize = 50,
            Filters = [InFilter("SourceWorkOrderNo", "WO-P", "WO-B")]
        });
        both.Items.Select(i => i.InventoryBatchNo).Should().BeEquivalentTo(new[] { "CK-P", "CK-B" });

        var onlyPurchase = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 1,
            PageSize = 50,
            Filters = [InFilter("SourceWorkOrderNo", "WO-P")]
        });
        onlyPurchase.Items.Should().ContainSingle().Which.InventoryBatchNo.Should().Be("CK-P");
    }

    [Fact]
    public async Task GetPagedAsync_派生列排序_订单号与来源工单()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        await SeedWorkOrderAsync(ctx, "WO-A", "SO-2", "X01");
        await SeedWorkOrderAsync(ctx, "WO-B", "SO-1", "X01");
        await SeedPurchaseOrderAsync(ctx, "CG-1", "WO-P2");
        await SeedPurchaseOrderAsync(ctx, "CG-2", "WO-P1");
        await SeedDerivedBatchAsync(ctx, wh, "CK-A", "WO-A", InboundSourceKeys.Purchase, "CG-1", null);
        await SeedDerivedBatchAsync(ctx, wh, "CK-B", "WO-B", InboundSourceKeys.Purchase, "CG-2", null);

        var svc = CreateService(ctx);

        var bySo = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 1,
            PageSize = 50,
            SortBy = "SalesOrderNo",
            IsDescending = false
        });
        bySo.Items.Select(i => i.InventoryBatchNo).Should().Equal("CK-B", "CK-A");

        var bySourceWo = await svc.GetPagedAsync(new InventoryQueryParams
        {
            PageIndex = 1,
            PageSize = 50,
            SortBy = "SourceWorkOrderNo",
            IsDescending = false
        });
        bySourceWo.Items.Select(i => i.InventoryBatchNo).Should().Equal("CK-B", "CK-A");
    }

    // ========== 退货出库「原采购/委外单」候选（投料链溯源） ==========

    [Fact]
    public async Task GetReturnSourceCandidatesAsync_外购入库批自身即为候选()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-P1", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified, PlantGrade = "20#", Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", SourceOrderNo = "CG001",
            InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m,
            RemainingQuantity = 10, RemainingWeight = 1000m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        var batch = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "CK-P1");

        var result = await svc.GetReturnSourceCandidatesAsync(batch.Id);

        result.Should().ContainSingle();
        result[0].SourceOrderNo.Should().Be("CG001");
        result[0].InventoryBatchNo.Should().Be("CK-P1");
        result[0].SupplierName.Should().Be("供应商A");
        result[0].InboundSource.Should().Be(InboundSourceKeys.Purchase);
    }

    [Fact]
    public async Task GetReturnSourceCandidatesAsync_沿生产批次投料链溯源原委外单()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        var src = new InventoryBatch
        {
            InventoryBatchNo = "CK-WW1", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified, PlantGrade = "20#", Specification = "80",
            InboundSource = InboundSourceKeys.Subcontract, SourceName = "委外单位A",
            SourceOrderNo = "WW001", SourceOrderSequence = 2,
            InboundDate = DateTime.Today, InitialQuantity = 5, InitialWeight = 500m,
            RemainingQuantity = 0, RemainingWeight = 0m
        };
        ctx.InventoryBatches.Add(src);
        var production = new ProductionBatch
        {
            ProductionBatchNo = "PB-001", WorkOrderNo = "非工单", SalesOrderNo = "SO001", Salesman = "张三",
            MaterialName = "无缝管", SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB", DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "20#", Specification = "219*8", LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(), TotalWeight = 1000m, ProductionRatio = 1
        };
        ctx.ProductionBatches.Add(production);
        await ctx.SaveChangesAsync();
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = production.Id, SourceType = BatchInputType.Warehouse,
            InventoryBatchId = src.Id, InputQuantity = 5, InputWeight = 500m
        });
        var ret = new InventoryBatch
        {
            // 退货形态须与来料（荒管）一致，才可溯源到该委外单
            InventoryBatchNo = "CK-RET", WarehouseId = wh.Id, MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Defect, PlantGrade = "20#", Specification = "219*8",
            InboundSource = InboundSourceKeys.Other, SourceName = "-", ProductionBatchNo = "PB-001",
            InboundDate = DateTime.Today, InitialQuantity = 3, InitialWeight = 300m,
            RemainingQuantity = 3, RemainingWeight = 300m
        };
        ctx.InventoryBatches.Add(ret);
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.GetReturnSourceCandidatesAsync(ret.Id);

        result.Should().ContainSingle();
        result[0].SourceOrderNo.Should().Be("WW001");
        result[0].SourceOrderSequence.Should().Be(2);
        result[0].InventoryBatchNo.Should().Be("CK-WW1");
        result[0].InboundSource.Should().Be(InboundSourceKeys.Subcontract);
    }

    [Fact]
    public async Task GetReturnSourceCandidatesAsync_无可溯源原单_返回空()
    {
        var ctx = CreateDbContext();
        var wh = await SeedWarehouseAsync(ctx);
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "CK-NONE", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified, PlantGrade = "20#", Specification = "219*8",
            InboundSource = InboundSourceKeys.Other, SourceName = "-",
            InboundDate = DateTime.Today, InitialQuantity = 1, InitialWeight = 100m,
            RemainingQuantity = 1, RemainingWeight = 100m
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);
        var batch = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "CK-NONE");

        var result = await svc.GetReturnSourceCandidatesAsync(batch.Id);

        result.Should().BeEmpty();
    }
}
