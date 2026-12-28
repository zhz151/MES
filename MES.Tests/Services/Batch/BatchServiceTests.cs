using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Services.Batch;
using MES.Services.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;
using QuestPDF.Infrastructure;


using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;

namespace MES.Tests.Services;

/// <summary>
/// 批次服务测试：创建、查询、更新、删除、生产模式、打印
/// </summary>
public class BatchServiceTests : TestBase
{
    static BatchServiceTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private BatchService CreateService(AppDbContext ctx, Mock<IProductionRecordService>? prodRecordMock = null, Mock<IWorkOrderExecutionService>? workOrderExecMock = null, Mock<IProcessCardColumnDefinitionService>? pccMock = null, Mock<IWorkOrderListSummaryRefreshService>? listSummaryMock = null, IProcessDefinitionService? processDefService = null, INumberingRuleConfigService? numberingRuleService = null)
    {
        var loggerMock = new Mock<ILogger<BatchService>>();
        prodRecordMock ??= new Mock<IProductionRecordService>();
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        workOrderExecMock ??= new Mock<IWorkOrderExecutionService>();
        pccMock ??= CreateProcessCardColumnDefinitionServiceMock();
        var styleMock = CreateProcessCardStyleDefinitionServiceMock();
        listSummaryMock ??= new Mock<IWorkOrderListSummaryRefreshService>();
        return new BatchService(ctx, loggerMock.Object, prodRecordMock.Object, configMock.Object, workOrderExecMock.Object, new Mock<IOperationLogService>().Object, new Mock<ISectionNameDisplayService>().Object, processDefService ?? CreateProcessDefinitionServiceMock(), pccMock.Object, styleMock.Object, new MemoryCache(new MemoryCacheOptions()), listSummaryMock.Object, numberingRuleService: numberingRuleService);
    }

    /// <summary>工艺卡列布局配置服务 mock：默认返回空配置映射（打印合并时请求列全部走兜底）</summary>
    private static Mock<IProcessCardColumnDefinitionService> CreateProcessCardColumnDefinitionServiceMock()
    {
        var mock = new Mock<IProcessCardColumnDefinitionService>();
        mock.Setup(x => x.GetConfigMapAsync())
            .ReturnsAsync(new Dictionary<string, ProcessCardColumnDefinitionDto>(StringComparer.OrdinalIgnoreCase));
        return mock;
    }

    /// <summary>工艺卡版式配置服务 mock：默认返回空样式映射（打印时全部回退硬编码默认值）</summary>
    private static Mock<IProcessCardStyleDefinitionService> CreateProcessCardStyleDefinitionServiceMock()
    {
        var mock = new Mock<IProcessCardStyleDefinitionService>();
        mock.Setup(x => x.GetStyleMapAsync())
            .ReturnsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        return mock;
    }

    // ========== 种子数据辅助方法 ==========

    /// <summary>
    /// 种子一个工单（含订单），返回工单号
    /// </summary>
    private async Task<string> SeedWorkOrderAsync(AppDbContext ctx)
    {
        var cust = await SeedCustomerAsync(ctx);
        var sr = await SeedRegisterAsync(ctx);
        var gm = await SeedGradeMappingAsync(ctx);

        var notifMock = new Mock<INotificationService>();
        var orderConfigMock = new Mock<IConfigParameterService>();
        orderConfigMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        var orderSvc = new OrderService(ctx, new Mock<ILogger<OrderService>>().Object, notifMock.Object, orderConfigMock.Object, new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()));

        var order = await orderSvc.CreateAsync(new CreateSalesOrderRequest
        {
            SignDate = DateTime.Today,
            CustomerId = cust.Id,
            Items = new List<CreateOrderItemRequest>
            {
                new()
                {
                    StandardNo = sr.StandardNo,
                    StandardGrade = gm.StandardGrade,
                    PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                    OuterDiameter = 219m,
                    WallThickness = 8m,
                    OuterDiameterNegative = 0.5m,
                    OuterDiameterPositive = 0.5m,
                    WallThicknessNegative = 0.5m,
                    WallThicknessPositive = 0.5m,
                    LengthStatus = LengthStatus.Fixed,
                    MinLength = 6000m,
                    MaxLength = 6000m,
                    Quantity = 10,
                    ContractWeight = 2500m,
                    DeliveryDate = DateTime.Today.AddMonths(1),
                    SettlementMethod = SettlementMethod.Theoretical,
                    DeliveryState = DeliveryState.SolutionAnnealedAndPickled
                }
            }
        });

        // 确认订单
        await orderSvc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        // 生成工单
        var items = await ctx.OrderItems.Where(oi => oi.SalesOrderId == order.Id).ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var woSvc = new WorkOrderService(ctx, new Mock<ILogger<WorkOrderService>>().Object, new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()));
        var generated = await woSvc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = order.OrderNumber,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new() { OrderItemIds = itemIds }
            }
        });

        return generated[0].WorkOrderNo;
    }

    /// <summary>
    /// 种子一个测试仓库
    /// </summary>
    private async Task<Warehouse> SeedWarehouseAsync(AppDbContext ctx)
    {
        var wh = new Warehouse { Name = "原料仓库", Code = "WH-RAW" };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    // ========== 创建批次 ==========

    [Fact]
    public async Task CreateAsync_无工单_创建成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-001",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            Remark = "测试批次无工单"
        });

        result.Should().NotBeNull();
        result.ProductionBatchNo.Should().NotBeNullOrEmpty();
        result.ProductionBatchNo.Should().Match("*??-????"); // YYMM-XXXX 格式
        result.TagNo.Should().Be("TAG-001");
        result.Status.Should().Be(BatchStatus.None);
    }

    // ========== 新建手工录号（编号规则「编辑」档） ==========

    private static CreateProductionBatchRequest MinimalBatchRequest() => new()
    {
        WorkOrderNo = "非工单",
        ProductionType = ProductionType.RoughTube,
        ManufacturingItem = OrderMatch.Order,
        PlantGrade = "20#",
        Specification = "219×8",
        DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
        ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
        MaterialName = PipeManufacturingType.SeamlessPipe,
        LengthStatus = LengthStatus.NonFixed,
        TotalWeight = 1000m,
        ProductionRatio = 1,
        SourcePlantGrade = "20#",
        SourceSpecification = "219×8",
        SourceLengthStatus = LengthStatus.NonFixed,
        InputWeight = 1200m,
        InputQuantity = 100
    };

    private static async Task EnableBatchNoEditableAsync(AppDbContext ctx)
    {
        var def = NumberingRuleKeys.GetDefault(NumberingRuleKeys.BatchNo);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        await numberingSvc.SaveAsync(new NumberingRuleConfigSaveRequest
        {
            RuleKey = def.RuleKey,
            Prefix = def.Prefix,
            DateFormat = def.DateFormat,
            PrefixDateSeparator = def.PrefixDateSeparator,
            SeqSeparator = def.SeqSeparator,
            SeqDigits = def.SeqDigits,
            EditMode = NumberingEditMode.Editable,
        });
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_手工生产批号生效()
    {
        var ctx = CreateDbContext();
        await EnableBatchNoEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var req = MinimalBatchRequest();
        req.ProductionBatchNo = "  补账-批号#001  ";
        var result = await svc.CreateAsync(req);

        result.ProductionBatchNo.Should().Be("补账-批号#001");
    }

    [Fact]
    public async Task CreateAsync_编号方式为只读_手工生产批号被拒()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var req = MinimalBatchRequest();
        req.ProductionBatchNo = "MANUAL-BATCH-001";

        var act = () => svc.CreateAsync(req);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*只读*");
        (await ctx.ProductionBatches.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_手工生产批号重复被拒()
    {
        var ctx = CreateDbContext();
        await EnableBatchNoEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var first = MinimalBatchRequest();
        first.ProductionBatchNo = "MANUAL-BATCH-DUP";
        await svc.CreateAsync(first);

        var second = MinimalBatchRequest();
        second.ProductionBatchNo = "MANUAL-BATCH-DUP";
        var act = () => svc.CreateAsync(second);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已存在*");
    }

    [Fact]
    public async Task CreateAsync_编号方式为编辑_留空仍按规则自动生成()
    {
        var ctx = CreateDbContext();
        await EnableBatchNoEditableAsync(ctx);
        var numberingSvc = new MES.Services.Configuration.NumberingRuleConfigService(ctx);
        var svc = CreateService(ctx, numberingRuleService: numberingSvc);

        var req = MinimalBatchRequest();
        req.ProductionBatchNo = "   ";
        var result = await svc.CreateAsync(req);

        result.ProductionBatchNo.Should().Match("*??-????");
    }

    /// <summary>
    /// 批次头「投料信息」以仓库出库为准（2026-11-08）：
    /// 即使请求里传了与仓库不一致的原料类型 / 炉号 / 工厂牌号，也必须被首条仓库投料行的快照覆盖。
    /// </summary>
    [Fact]
    public async Task CreateAsync_仓库投料_批次头原料类型炉号牌号取首条仓库行快照()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var wh = await SeedWarehouseAsync(ctx);
        var ib = new InventoryBatch
        {
            InventoryBatchNo = "RK-TEST-0001",
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.RoughTube,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304L",
            Specification = "219×8",
            InboundSource = "采购",
            SourceName = "德龙",
            HeatNo = "NY260110AT07",
            InboundDate = DateTime.Today,
            InitialQuantity = 100,
            InitialWeight = 1200m,
            RemainingQuantity = 0,
            RemainingWeight = 0m
        };
        ctx.InventoryBatches.Add(ib);
        await ctx.SaveChangesAsync();

        var outbound = new OutboundRecord
        {
            InventoryBatchId = ib.Id,
            InventoryBatchNo = ib.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            OutboundQuantity = 100,
            OutboundWeight = 1200m,
            OutboundDate = DateTime.Today
        };
        ctx.OutboundRecords.Add(outbound);
        await ctx.SaveChangesAsync();

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "304L",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1200m,
            ProductionRatio = 1,
            // 故意传错：应被仓库快照覆盖
            SourceMaterialType = MaterialForm.Finished,
            SourceHeatNo = "WRONG-HEAT",
            SourcePlantGrade = "WRONG-GRADE",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new()
                {
                    SourceType = BatchInputType.Warehouse,
                    InventoryBatchId = ib.Id,
                    OutboundRecordId = outbound.Id,
                    InputQuantity = 100,
                    InputWeight = 1200m
                }
            }
        });

        var saved = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == result.Id);
        saved.SourceMaterialType.Should().Be(MaterialForm.RoughTube);
        saved.SourceHeatNo.Should().Be("NY260110AT07");
        saved.SourcePlantGrade.Should().Be("304L");
    }

    [Fact]
    public async Task CreateAsync_带工单_自动填充工单字段()
    {
        var ctx = CreateDbContext();
        var workOrderNo = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = workOrderNo,
            TagNo = "TAG-WO-001",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal
        });

        result.Should().NotBeNull();
        result.WorkOrderNo.Should().Be(workOrderNo);

        // 验证工单字段已复制
        var detail = await svc.GetByIdAsync(result.Id);
        detail.SalesOrderNo.Should().NotBeNullOrEmpty();
        detail.PlantGrade.Should().NotBeNullOrEmpty();
        detail.Specification.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task CreateAsync_带工单_刷新用料计划总览()
    {
        var ctx = CreateDbContext();
        var workOrderNo = await SeedWorkOrderAsync(ctx);
        var listSummaryMock = new Mock<IWorkOrderListSummaryRefreshService>();
        var svc = CreateService(ctx, listSummaryMock: listSummaryMock);

        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = workOrderNo,
            TagNo = "TAG-WO-LS-001",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal
        });

        // 带工单批次创建后，按订单号刷新用料计划总览（产能工量依赖批次）
        listSummaryMock.Verify(x => x.RefreshBySalesOrderAsync(It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_工单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "NONEXISTENT-WO",
            TagNo = "TAG-ERR"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工单不存在*");
    }

    [Fact]
    public async Task CreateAsync_带生产模式_保存成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-PG",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            Remark = "带生产模式测试",
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new()
                {
                    ProcessName = "矫切酸检",
                    ManufacturingSpec = "Φ50×5",
                    ColdRolling = 1,
                    Pickle = 2,
                    Inspection = 3
                },
                new()
                {
                    ProcessName = "60冷轧",
                    ManufacturingSpec = "Φ50×5",
                    // 2026-11-01 组内序号必须 1..N 连续，跨组允许重复
                    ColdRolling = 1,
                    Solution = 2
                }
            }
        });

        result.Should().NotBeNull();

        // 验证生产模式已保存
        var groups = await svc.GetProcessGroupsAsync(result.Id);
        groups.Should().HaveCount(2);
        groups[0].SequenceNumber.Should().Be(1);
        groups[0].ProcessName.Should().Be("矫切酸检");
        groups[1].SequenceNumber.Should().Be(2);
        groups[1].ProcessName.Should().Be("60冷轧");
    }

    /// <summary>
    /// 2026-12-02：生产模式已配置主工段时，批次该行生产模式必须包含主工段，否则抛出 BusinessException。
    /// </summary>
    [Fact]
    public async Task CreateAsync_生产模式缺少主工段_抛出BusinessException()
    {
        var ctx = CreateDbContext();

        // 配置：60冷轧已启用且主工段 = 冷轧
        var processDefMock = new Mock<IProcessDefinitionService>();
        processDefMock.Setup(x => x.GetEnabledProcessesAsync())
            .ReturnsAsync(new List<ProcessInfoDto>
            {
                new()
                {
                    ProcessKey = ProcessKeys.ColdRoll60,
                    ProcessName = ProcessKeys.ToChinese(ProcessKeys.ColdRoll60) ?? ProcessKeys.ColdRoll60,
                    DisplayOrder = 1,
                    IsEnabled = true,
                    MainSection = SectionKeys.ColdRolling,
                }
            });
        processDefMock.Setup(x => x.GetProcessNameMapAsync()).ReturnsAsync(ProcessKeys.KeyToChinese);
        var svc = CreateService(ctx, processDefService: processDefMock.Object);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-MAIN-SECTION",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 「60冷轧」主工段为 ColdRolling，本行缺少该工段 → 应被拦截
                new() { ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "Φ50×5", Solution = 1 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*必须包含主工段*");
    }

    /// <summary>
    /// 2026-11-01：组内序号必须从 1 开始连续编号（最大号 == 组内非空工段数）。
    /// 跳号（如冷拔组填 1/3/4/5/6）会让执行序号与显示错位。
    /// </summary>
    [Fact]
    public async Task CreateAsync_组内序号跳号_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-GAP-SECTIONS",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 2 个工段却填了 1 和 3 → 跳号
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Degrease = 3 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*连续编号*");
    }

    /// <summary>
    /// 2026-11-03：「入库」工位必须是该生产模式的最后一个工段（后面不能再有工段）。
    /// </summary>
    [Fact]
    public async Task CreateAsync_入库工位不在组内末位_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WH-NOT-LAST",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 入库=1、去油=2 → 入库后面还有工段
                new() { ProcessName = "包装", ManufacturingSpec = "Φ50×5", Warehouse = 1, Degrease = 2 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*最后一个工段*");
    }

    /// <summary>
    /// 2026-11-15：「包装入库」与「普通入库」在同一生产模式只能二选一。
    /// </summary>
    [Fact]
    public async Task CreateAsync_包装入库与普通入库同时填写_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-PACKING-WAREHOUSE-CONFLICT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "包装", ManufacturingSpec = "Φ50×5", Packing = 1, Warehouse = 2 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*只能二选一*");
    }

    /// <summary>
    /// 2026-11-03：「入库」工位只能出现在批次的最后一个生产模式中。
    /// </summary>
    [Fact]
    public async Task CreateAsync_入库工位不在最后一个生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WH-NOT-LAST-GROUP",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 入库在第一个生产模式（虽是组内末位），后面还有生产模式
                new() { ProcessName = "前置", ManufacturingSpec = "Φ50×5", Warehouse = 1 },
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*最后一个生产模式*");
    }

    /// <summary>
    /// 2026-11-01：允许跨生产模式序号重复，只要求各组组内 1..N 连续。
    /// </summary>
    [Fact]
    public async Task CreateAsync_跨生产模式序号重复但组内连续_保存成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DUP-SECTIONS",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "矫切酸检", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Pickle = 2 },
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Solution = 2 }
            }
        });

        result.Should().NotBeNull();
        var groups = await svc.GetProcessGroupsAsync(result.Id);
        groups.Should().HaveCount(2);
        groups[0].ColdRolling.Should().Be(1);
        groups[1].ColdRolling.Should().Be(1);
    }

    [Fact]
    public async Task CreateAsync_定尺状态_自动计算制成倍数()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-RATIO",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            LengthStatus = LengthStatus.Fixed,
            TotalWeight = 1000m,
            TotalQuantity = 100,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        result.Should().NotBeNull();

        // 投料单重 = 1200/100 = 12, 工单单重 = 1000/100 = 10
        // 制成倍数 = floor(12/10) = 1
        var detail = await svc.GetByIdAsync(result.Id);
        detail.ProductionRatio.Should().Be(1);
    }

    // ========== 查询批次详情 ==========

    [Fact]
    public async Task GetByIdAsync_存在_返回详情()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DETAIL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        detail.Should().NotBeNull();
        detail.Id.Should().Be(created.Id);
        detail.ProductionBatchNo.Should().Be(created.ProductionBatchNo);
        detail.TagNo.Should().Be("TAG-DETAIL");
        detail.Status.Should().Be(BatchStatus.None);
        detail.ProcessGroups.Should().BeEmpty();
    }

    /// <summary>
    /// 回归：非工单批次没有结算方式（库内为空串），详情 DTO 必须落 null，
    /// 禁止用 `?? default` 把枚举首成员（过磅）伪装成实际值——详情页与工艺卡会因此显示不一致。
    /// </summary>
    [Fact]
    public async Task GetByIdAsync_批次枚举列为空_映射为null而非枚举首成员()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-NULLABLE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            InputWeight = 1200m,
            InputQuantity = 100
        });

        // 模拟存量空值（真库 19 条非工单批次 SettlementMethod 为空串）
        var entity = await ctx.ProductionBatches.SingleAsync(b => b.Id == created.Id);
        entity.SettlementMethod = "";
        entity.DeliveryState = "";
        entity.LengthStatus = "";
        await ctx.SaveChangesAsync();

        var detail = await svc.GetByIdAsync(created.Id);

        detail.SettlementMethod.Should().BeNull();
        detail.DeliveryState.Should().BeNull();
        detail.LengthStatus.Should().BeNull();
    }

    [Fact]
    public async Task GetByIdAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetByIdAsync(99999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    // ========== 更新批次 ==========

    [Fact]
    public async Task UpdateAsync_部分字段_更新成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-OLD",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        var updated = await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            TagNo = "TAG-NEW",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            Remark = "备注已更新",
            RowVersion = detail.RowVersion
        });

        updated.TagNo.Should().Be("TAG-NEW");
        updated.Remark.Should().Be("备注已更新");
    }

    [Fact]
    public async Task UpdateAsync_RowVersion冲突_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CONFLICT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var act = () => svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            TagNo = "TAG-CONFLICT-NEW",
            RowVersion = new byte[8] { 0, 0, 0, 0, 0, 0, 0, 1 } // 与默认的8个0不同
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已被其他用户修改*");
    }

    [Fact]
    public async Task UpdateAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.UpdateAsync(99999, new UpdateProductionBatchRequest
        {
            TagNo = "TAG",
            RowVersion = new byte[8] { 0, 0, 0, 0, 0, 0, 0, 1 }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    [Fact]
    public async Task UpdateAsync_更新工单字段_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var existingWo = await SeedWorkOrderAsync(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WO-UPDATE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        var updated = await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            WorkOrderNo = existingWo,
            SalesOrderNo = "SO-MANUAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "304",
            SourcePlantGrade = "304",
            Specification = "219*8",
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal,
            RowVersion = detail.RowVersion
        });

        updated.WorkOrderNo.Should().Be(existingWo);
        updated.SalesOrderNo.Should().Be("SO-MANUAL");
        updated.PlantGrade.Should().Be("304");
        updated.Specification.Should().Be("219*8");
    }

    /// <summary>2026-12-16：旧 UpdateAsync 补齐统一校验 —— 制成倍数为 0 拒绝。</summary>
    [Fact]
    public async Task UpdateAsync_制成倍数为0_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-UPD-RATIO-ZERO",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        var act = () => svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            ProductionRatio = 0,
            RowVersion = detail.RowVersion
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*制成倍数必须大于0*");
    }

    /// <summary>2026-12-16：旧 UpdateAsync 补齐统一校验 —— 制造状态为空拒绝（与 CreateAsync / SaveAllAsync 一致）。</summary>
    [Fact]
    public async Task UpdateAsync_制造状态为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-UPD-MFG-EMPTY",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var entity = await ctx.ProductionBatches.FirstAsync(b => b.Id == created.Id);
        entity.ManufacturingStatus = null;
        await ctx.SaveChangesAsync();
        var detail = await svc.GetByIdAsync(created.Id);

        var act = () => svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            RowVersion = detail.RowVersion
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*制造状态不能为空*");
    }

    /// <summary>2026-12-16：旧 UpdateAsync 补齐统一校验 —— 改为不存在的工单号拒绝。</summary>
    [Fact]
    public async Task UpdateAsync_工单号不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-UPD-WO-NOT-EXISTS",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        var act = () => svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            WorkOrderNo = "WO-NOT-EXISTS-XYZ",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal,
            RowVersion = detail.RowVersion
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*工单不存在*");
    }

    /// <summary>2026-12-16：定尺族制成倍数自动计算仅作默认，手动优先 —— 请求手填值不得被后端按单重重算覆盖。</summary>
    [Fact]
    public async Task UpdateAsync_定尺族_手填制成倍数不被自动重算覆盖()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-UPD-FIXED-RATIO",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        // 改为定尺；工单单重 500/10=50，投料单重 1200/10=120 → 自动计算为 2，但请求手填 1 应保留（手动优先）
        await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            LengthStatus = LengthStatus.Fixed,
            TotalWeight = 500m,
            TotalQuantity = 10,
            InputWeight = 1200m,
            InputQuantity = 10,
            ProductionRatio = 1,
            RowVersion = detail.RowVersion
        });

        var after = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == created.Id);
        after.ProductionRatio.Should().Be(1);
    }

    [Fact]
    public async Task UpdateAsync_变更工单号_新旧工单号都刷新执行状况()
    {
        var ctx = CreateDbContext();
        var woExecMock = new Mock<IWorkOrderExecutionService>();
        var svc = CreateService(ctx, workOrderExecMock: woExecMock);
        var oldWo = await SeedWorkOrderAsync(ctx);
        var newWo = await SeedWorkOrderAsync(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = oldWo,
            TagNo = "TAG-WO-CHANGE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal
        });

        var detail = await svc.GetByIdAsync(created.Id);

        woExecMock.Invocations.Clear();

        await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            WorkOrderNo = newWo,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            RowVersion = detail.RowVersion
        });

        // 新工单号（当前归属）与旧工单号（投料量已迁出）都必须重算
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains(newWo))), Times.AtLeastOnce);
        woExecMock.Verify(x => x.RefreshByWorkOrderNosAsync(It.Is<List<string>>(l => l.Contains(oldWo))), Times.AtLeastOnce);
    }

    // ========== 更新状态 ==========

    [Fact]
    public async Task UpdateStatusAsync_None到InProgress_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-STATUS",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        await svc.UpdateStatusAsync(created.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.InProgress,
            RowVersion = detail.RowVersion
        });

        var after = await svc.GetByIdAsync(created.Id);
        after.Status.Should().Be(BatchStatus.InProgress);
    }

    [Fact]
    public async Task UpdateStatusAsync_Completed回退_清除强制完成标记()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ROLLBACK",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var detail = await svc.GetByIdAsync(created.Id);

        // 先开到在产
        await svc.UpdateStatusAsync(created.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.InProgress,
            RowVersion = detail.RowVersion
        });
        var inProgress = await svc.GetByIdAsync(created.Id);

        // 直接完成
        await svc.UpdateStatusAsync(created.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.Completed,
            RowVersion = inProgress.RowVersion
        });

        var completed = await svc.GetByIdAsync(created.Id);
        completed.Status.Should().Be(BatchStatus.Completed);
        completed.IsForceCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateStatusAsync_None直接强制完成_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await CreateSimpleFlowBatchAsync(svc, "TAG-FORCE-NONE");
        var detail = await svc.GetByIdAsync(created.Id);
        detail.Status.Should().Be(BatchStatus.None);

        // 未产支持直接强制完成（人工跳过全部工段）
        await svc.UpdateStatusAsync(created.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.Completed,
            RowVersion = detail.RowVersion
        });

        var after = await svc.GetByIdAsync(created.Id);
        after.Status.Should().Be(BatchStatus.Completed);
        after.IsForceCompleted.Should().BeTrue();
    }

    // ========== 删除批次 ==========

    [Fact]
    public async Task DeleteAsync_级联删除生产模式()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DEL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "矫切酸检", ManufacturingSpec = "Φ50×5", ColdRolling = 1 }
            }
        });

        await svc.DeleteAsync(created.Id);

        var act = () => svc.GetByIdAsync(created.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    /// <summary>
    /// 2026-11-26：删除判定改为「无任何生产或检验记录」—— 轧拉坯称重属生产侧实测数据，
    /// 存在即拒绝删除，且数据必须保留。
    /// </summary>
    [Fact]
    public async Task DeleteAsync_批次含轧拉坯称重记录_拒绝删除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WEIGH-DEL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        var weighGroup = await ctx.ProcessGroups.SingleAsync(pg => pg.ProductionBatchId == created.Id);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = weighGroup.Id,
            ProcessName = weighGroup.ProcessName,
            ManufacturingSpec = weighGroup.ManufacturingSpec,
            SequenceNumber = weighGroup.SequenceNumber,
            Quantity = 100,
            Weight = 1200m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var act = () => svc.DeleteAsync(created.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产或检验记录*");

        // 数据必须原样保留
        (await ctx.BatchWeighings.CountAsync(w => w.ProductionBatchId == created.Id)).Should().Be(1);
        (await ctx.ProcessGroups.CountAsync(pg => pg.ProductionBatchId == created.Id)).Should().Be(1);
    }

    /// <summary>
    /// 2026-11-26：删除判定不再看批次状态 —— 直接流转到「完成」但无任何生产/检验记录的批次仍可删除。
    /// </summary>
    [Fact]
    public async Task DeleteAsync_状态非未产但无记录_允许删除()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DONE-DEL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        // 直接改状态为「完成」，但未产生任何生产/检验记录
        var entity = await ctx.ProductionBatches.SingleAsync(b => b.Id == created.Id);
        entity.Status = BatchStatus.Completed;
        await ctx.SaveChangesAsync();

        await svc.DeleteAsync(created.Id);

        (await ctx.ProductionBatches.CountAsync(b => b.Id == created.Id)).Should().Be(0);
        (await ctx.ProcessGroups.CountAsync(pg => pg.ProductionBatchId == created.Id)).Should().Be(0);
    }

    [Fact]
    public async Task DeleteAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteAsync(99999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    // ========== 生产模式 ==========

    [Fact]
    public async Task AddProcessGroupAsync_成功添加()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ADD-PG",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var pg = await svc.AddProcessGroupAsync(created.Id, new CreateProcessGroupRequest
        {
            ProcessName = "冷拔",
            ManufacturingSpec = "100*10",
            ColdRolling = 1,
            Degrease = 2
        });

        pg.Should().NotBeNull();
        pg.SequenceNumber.Should().Be(1);
        pg.ProcessName.Should().Be("冷拔");
        pg.ManufacturingSpec.Should().Be("100*10");
    }

    [Fact]
    public async Task AddProcessGroupAsync_批次不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.AddProcessGroupAsync(99999, new CreateProcessGroupRequest
        {
            ProcessName = "冷拔"
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    [Fact]
    public async Task CreateAsync_两条成检生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DUP-FINAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1 },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "273×10", Inspection = 1 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*仅允许一条*");
    }

    /// <summary>
    /// 2026-11-05：断切倍率只允许 ≥1 的整数（空 = 1）。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CreateAsync_断切倍率小于1_抛出BusinessException(int cuttingTreatment)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var pg = new CreateProcessGroupRequest
        {
            ProcessName = ProcessKeys.ColdDraw,
            ManufacturingSpec = "219×8",
            ColdDraw = 1,
            CuttingTreatment = cuttingTreatment
        };

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-TREATMENT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest> { pg }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率必须为 ≥1 的数（最多 1 位小数）*");
    }

    /// <summary>
    /// 2026-11-05：有「断切」或「定尺」工段时，断切倍率必填。
    /// </summary>
    [Fact]
    public async Task CreateAsync_有断切或定尺工段但断切倍率为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-REQUIRED",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", OilPipeCut = 1, CuttingTreatment = null }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率不能为空*");
    }

    /// <summary>
    /// 2026-11-05：断切倍率累乘（空 = 1）必须等于制成倍数，非定尺批次同样校验。
    /// </summary>
    [Fact]
    public async Task CreateAsync_断切倍率累乘与制成倍数不一致_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-MISMATCH",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, CuttingTreatment = 2 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率累乘*");
    }

    /// <summary>
    /// 2026-11-05：断切倍率空值按 1 参与累乘，累乘结果等于制成倍数时创建成功。
    /// </summary>
    [Fact]
    public async Task CreateAsync_断切倍率累乘为空值按1且与制成倍数一致_创建成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-MATCH",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 2,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, CuttingTreatment = 2 },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1, CuttingTreatment = null }
            }
        });

        result.Should().NotBeNull();
        result.Id.Should().BeGreaterThan(0);
        ctx.ProcessGroups.Count(pg => pg.ProductionBatchId == result.Id).Should().Be(2);
    }

    /// <summary>
    /// 2026-12-16（方案 A）：断切倍率支持最多 1 位小数（如 2 × 5.5 = 11），小数行备注必填。
    /// </summary>
    [Fact]
    public async Task CreateAsync_断切倍率小数且备注必填_累乘等于制成倍数_创建成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-DECIMAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 11,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, CuttingTreatment = 2 },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1, CuttingTreatment = 5.5m, Remark = "定尺不对称断切（一半5一半6）" }
            }
        });

        result.Should().NotBeNull();
        result.Id.Should().BeGreaterThan(0);
        ctx.ProcessGroups.Count(pg => pg.ProductionBatchId == result.Id).Should().Be(2);
    }

    /// <summary>
    /// 2026-12-16（方案 A）：断切倍率为小数时，该生产模式备注不能为空。
    /// </summary>
    [Fact]
    public async Task CreateAsync_断切倍率为小数但备注为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-DECIMAL-NOREMARK",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 11,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, CuttingTreatment = 2 },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1, CuttingTreatment = 5.5m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率为小数时，备注不能为空*");
    }

    /// <summary>
    /// 2026-12-16（方案 A）：断切倍率最多 1 位小数。
    /// </summary>
    [Fact]
    public async Task CreateAsync_断切倍率超过1位小数_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-CUT-RATE-DECIMAL-2",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 11,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, CuttingTreatment = 5.55m, Remark = "测试" }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率最多只能有 1 位小数*");
    }

    /// <summary>
    /// 2026-11-05：UpdateAsync 改制成倍数时同样校验断切倍率累乘（绕过编辑页的写路径）。
    /// </summary>
    [Fact]
    public async Task UpdateAsync_断切倍率累乘与制成倍数不一致_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-UPD-CUT-RATE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        var detail = await svc.GetByIdAsync(created.Id);

        var act = () => svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            ProductionRatio = 2,
            RowVersion = detail.RowVersion
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率累乘*");
    }

    /// <summary>
    /// 2026-11-05：AddProcessGroupAsync 追加带「断切」工段的行时，断切倍率必填（与创建/编辑同口径）。
    /// </summary>
    [Fact]
    public async Task AddProcessGroupAsync_有断切工段但断切倍率为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ADD-CUT-RATE-REQUIRED",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        var act = () => svc.AddProcessGroupAsync(created.Id, new CreateProcessGroupRequest
        {
            ProcessName = "冷拔",
            ManufacturingSpec = "100*10",
            OilPipeCut = 1
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率不能为空*");
    }

    /// <summary>
    /// 2026-11-05：AddProcessGroupAsync 追加行后按全组重算断切倍率累乘，与制成倍数不一致时拦截。
    /// </summary>
    [Fact]
    public async Task AddProcessGroupAsync_断切倍率累乘与制成倍数不一致_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ADD-CUT-RATE-MISMATCH",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        var act = () => svc.AddProcessGroupAsync(created.Id, new CreateProcessGroupRequest
        {
            ProcessName = "冷拔",
            ManufacturingSpec = "100*10",
            OilPipeCut = 1,
            CuttingTreatment = 2
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*断切倍率累乘*");
    }

    /// <summary>
    /// 回归（2026-10-19）：保留行配对不能只按序号相等判断。
    /// 真库批次 2601-467 仅剩一条被引用的成检行但序号=2（缺 1），
    /// 编辑保存时请求只有 1 行，旧逻辑把它重复计入 → 误报「同一批次仅允许一条成检生产模式」。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_保留成检行序号缺口_不误报重复成检且原地复用并修正序号()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-GAP-FINAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1 }
            }
        });

        // 「成检」行被生产记录引用 → 编辑时不可删除、必须保留
        var finalInspectionGroup = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.AdditionalFinalInspection);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = finalInspectionGroup.Id,
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            SectionName = SectionKeys.Inspection,
            SequenceNumber = finalInspectionGroup.SequenceNumber,
            ExecDate = DateTime.Today
        });

        // 删除未被引用的第 1 行 → 制造「仅剩 1 行且序号=2」的历史缺口
        var dropGroup = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.ColdDraw);
        ctx.ProcessGroups.Remove(dropGroup);
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, ManufacturingSpec = "219×8", Inspection = 1 }
            }
        });

        await act.Should().NotThrowAsync();

        var remaining = await ctx.ProcessGroups
            .Where(pg => pg.ProductionBatchId == created.Id)
            .ToListAsync();
        remaining.Should().ContainSingle();
        remaining[0].Id.Should().Be(finalInspectionGroup.Id);          // 保留行原地复用，未新建
        remaining[0].SequenceNumber.Should().Be(1);                    // 序号缺口被修正
        remaining[0].ProcessName.Should().Be(ProcessKeys.AdditionalFinalInspection);
    }

    /// <summary>
    /// 回归（2026-11-06）：轧拉坯称重记录直挂生产模式行，其 FK 为 NoAction（避免 ProductionBatch 多重级联路径）。
    /// 称重行挂在「下一个变形工段」所在的生产模式上，该模式往往尚未开工，
    /// 没有生产记录/委外/检验可兜住 → 修复前编辑保存会被判「无引用」而删除，
    /// 真库随即触发 FK_BatchWeighing_ProcessGroup_ProcessGroupId 冲突（编辑必失败）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_生产模式行被轧拉坯称重引用_保留原行并原地更新()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WEIGH-REF",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 }
            }
        });

        var weighGroup = await ctx.ProcessGroups.SingleAsync(pg => pg.ProductionBatchId == created.Id);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = weighGroup.Id,
            ProcessName = weighGroup.ProcessName,
            ManufacturingSpec = weighGroup.ManufacturingSpec,
            SequenceNumber = weighGroup.SequenceNumber,
            Quantity = 100,
            Weight = 1200m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        // 编辑：同一位置改制造规格 → 若旧行被删，称重记录的 ProcessGroupId 将悬空（真库即外键冲突）
        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×9", ColdDraw = 1 }
            }
        });

        await act.Should().NotThrowAsync();

        var remaining = await ctx.ProcessGroups
            .Where(pg => pg.ProductionBatchId == created.Id)
            .ToListAsync();
        remaining.Should().ContainSingle();
        remaining[0].Id.Should().Be(weighGroup.Id);                 // 被称重引用的行原地复用，未删后重建
        remaining[0].ManufacturingSpec.Should().Be("219×9");        // 编辑内容仍生效

        var weighing = await ctx.BatchWeighings.SingleAsync(w => w.ProductionBatchId == created.Id);
        weighing.ProcessGroupId.Should().Be(weighGroup.Id);         // 称重记录仍指向有效行
    }

    /// <summary>
    /// 2026-12-17：被关联记录引用的生产模式行，用户请求删除时不再直接报错阻断，改为：
    /// 首次保存返回 RequiresCleanupConfirm + 关联记录统计 + 清理令牌（不落库）；
    /// 前端两次确认后携 ForceDeleteRelated=true + CleanupToken 重提交，同一保存流程清理关联记录并保存。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_请求删除被引用的生产模式_首次返回清理确认_确认后清理并保存()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-REF-CONFIRM",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "Φ50×5", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        });

        var lg30 = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.ColdRoll30);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = lg30.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = lg30.SequenceNumber,
            ExecDate = DateTime.Today
        });
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = lg30.Id,
            ProcessName = lg30.ProcessName,
            ManufacturingSpec = lg30.ManufacturingSpec,
            SequenceNumber = lg30.SequenceNumber,
            Quantity = 100,
            Weight = 1200m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        // 请求只保留冷拔（等价于编辑页删掉 LG30）
        var request = new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        };

        // 首次保存：返回清理确认，不落库
        var first = await svc.SaveAllAsync(created.Id, request);
        first.RequiresCleanupConfirm.Should().BeTrue();
        first.CleanupImpact.Should().NotBeNull();
        first.CleanupImpact!.ProductionRecordCount.Should().Be(1);
        first.CleanupImpact.BatchWeighingCount.Should().Be(1);
        first.CleanupImpact.TotalCount.Should().Be(2);
        first.CleanupImpact.RemovedProcessNames.Should().Contain("30冷轧");
        first.CleanupToken.Should().NotBeNullOrWhiteSpace();

        ctx.ChangeTracker.Clear();
        (await ctx.ProcessGroups.CountAsync(pg => pg.ProductionBatchId == created.Id)).Should().Be(2);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == created.Id)).Should().Be(1);
        (await ctx.BatchWeighings.CountAsync(w => w.ProductionBatchId == created.Id)).Should().Be(1);

        // 两次确认后带令牌强制清理并保存
        request.ForceDeleteRelated = true;
        request.CleanupToken = first.CleanupToken;
        var second = await svc.SaveAllAsync(created.Id, request);
        second.RequiresCleanupConfirm.Should().BeFalse();

        ctx.ChangeTracker.Clear();
        var remaining = await ctx.ProcessGroups
            .Where(pg => pg.ProductionBatchId == created.Id)
            .ToListAsync();
        remaining.Should().ContainSingle();
        remaining[0].ProcessName.Should().Be(ProcessKeys.ColdDraw);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == created.Id)).Should().Be(0);
        (await ctx.BatchWeighings.CountAsync(w => w.ProductionBatchId == created.Id)).Should().Be(0);
    }

    /// <summary>
    /// 2026-12-17：强制清理令牌不匹配（确认期间关联记录已变化）→ 抛出 BusinessException 且不落库。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_强制清理令牌不匹配_抛出BusinessException且不落库()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-REF-BADTOKEN",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "Φ50×5", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        });

        var lg30 = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.ColdRoll30);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = lg30.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = lg30.SequenceNumber,
            ExecDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;
        var request = new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            },
            ForceDeleteRelated = true,
            CleanupToken = "BAD-TOKEN"
        };

        await FluentActions.Awaiting(() => svc.SaveAllAsync(created.Id, request))
            .Should().ThrowAsync<BusinessException>()
            .WithMessage("*关联记录已发生变化*");

        ctx.ChangeTracker.Clear();
        (await ctx.ProcessGroups.CountAsync(pg => pg.ProductionBatchId == created.Id)).Should().Be(2);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == created.Id)).Should().Be(1);
    }

    /// <summary>
    /// 2026-12-17：待删生产模式关联的委外记录即使已有回收记录，也纳入「确认清理」流程：
    /// 首次返回清理统计（含回收记录数），确认后连同回收记录一并删除（不再阻断保存）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_待删生产模式关联委外已有回收记录_确认后连同回收记录一并清理()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-REF-OUTSRC",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "Φ50×5", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        });

        var lg30 = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.ColdRoll30);
        var outsource = new SectionOutsource
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = lg30.Id,
            ProcessName = lg30.ProcessName,
            ManufacturingSpec = lg30.ManufacturingSpec,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = lg30.SequenceNumber,
            EndProcessGroupId = lg30.Id,
            EndProcessName = lg30.ProcessName,
            EndSectionName = SectionKeys.ColdRolling,
            EndSequenceNumber = lg30.SequenceNumber,
            IsInternal = false,
            OutsourceVendor = "测试委外单位",
            SendOutDate = DateTime.Today,
            SendQuantity = 100,
            SendWeight = 1200m
        };
        ctx.SectionOutsources.Add(outsource);
        await ctx.SaveChangesAsync();
        ctx.OutsourceRecoveries.Add(new OutsourceRecovery
        {
            SectionOutsourceId = outsource.Id,
            RecoveryDate = DateTime.Today,
            RecoveryQuantity = 100,
            RecoveryWeight = 1200m,
            DataSource = "MANUAL"
        });
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;
        var request = new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        };

        // 首次保存：返回清理确认，统计含委外记录与回收记录，不落库
        var first = await svc.SaveAllAsync(created.Id, request);
        first.RequiresCleanupConfirm.Should().BeTrue();
        first.CleanupImpact.Should().NotBeNull();
        first.CleanupImpact!.SectionOutsourceCount.Should().Be(1);
        first.CleanupImpact.OutsourceRecoveryCount.Should().Be(1);
        first.CleanupImpact.TotalCount.Should().Be(2);
        first.CleanupImpact.RemovedProcessNames.Should().Contain("30冷轧");

        ctx.ChangeTracker.Clear();
        (await ctx.ProcessGroups.CountAsync(pg => pg.ProductionBatchId == created.Id)).Should().Be(2);
        (await ctx.SectionOutsources.CountAsync(s => s.ProductionBatchId == created.Id)).Should().Be(1);
        (await ctx.OutsourceRecoveries.CountAsync()).Should().Be(1);

        // 确认后：委外记录连同回收记录一并清理
        request.ForceDeleteRelated = true;
        request.CleanupToken = first.CleanupToken;
        var second = await svc.SaveAllAsync(created.Id, request);
        second.RequiresCleanupConfirm.Should().BeFalse();

        ctx.ChangeTracker.Clear();
        var remaining = await ctx.ProcessGroups
            .Where(pg => pg.ProductionBatchId == created.Id)
            .ToListAsync();
        remaining.Should().ContainSingle();
        remaining[0].ProcessName.Should().Be(ProcessKeys.ColdDraw);
        (await ctx.SectionOutsources.CountAsync(s => s.ProductionBatchId == created.Id)).Should().Be(0);
        (await ctx.OutsourceRecoveries.CountAsync()).Should().Be(0);
    }

    /// <summary>
    /// 2026-12-16：轧拉坯称重不再阻断生产模式删除 —— 请求删掉仅被称重引用的生产模式时，
    /// 保存成功，生产模式行与其称重记录一并删除（不再要求用户先去手删称重）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_请求删除仅被称重引用的生产模式_删除行并连带删除称重()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-WEIGH-DELETE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "Φ50×5", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        });

        var lg30 = await ctx.ProcessGroups.SingleAsync(
            pg => pg.ProductionBatchId == created.Id && pg.ProcessName == ProcessKeys.ColdRoll30);
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = created.Id,
            ProcessGroupId = lg30.Id,
            ProcessName = lg30.ProcessName,
            ManufacturingSpec = lg30.ManufacturingSpec,
            SequenceNumber = lg30.SequenceNumber,
            Quantity = 100,
            Weight = 1200m,
            WeighDate = DateTime.Today
        });
        await ctx.SaveChangesAsync();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1 }
            }
        });

        await act.Should().NotThrowAsync();

        ctx.ChangeTracker.Clear();
        var remaining = await ctx.ProcessGroups
            .Where(pg => pg.ProductionBatchId == created.Id)
            .ToListAsync();
        remaining.Should().ContainSingle();
        remaining[0].ProcessName.Should().Be(ProcessKeys.ColdDraw);
        (await ctx.BatchWeighings.CountAsync(w => w.ProductionBatchId == created.Id)).Should().Be(0);
    }

    /// <summary>
    /// 2026-11-01：编辑（SaveAllAsync）路径同样要求组内序号 1..N 连续。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_组内序号跳号_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-GAP-SAVEALL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Degrease = 2 }
            }
        });

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 2 个工段填 1 和 4 → 跳号
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Degrease = 4 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*连续编号*");
    }

    /// <summary>
    /// 2026-12-16：编辑路径补齐「制成倍数必须大于0」校验（与 CreateAsync 一致）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_制成倍数为0_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-RATIO-ZERO",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 0,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*制成倍数必须大于0*");
    }

    /// <summary>
    /// 2026-12-16：编辑路径补齐高代低牌号替代校验（与 CreateAsync 一致）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_来源牌号不可替代工单牌号_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-GRADE-SAVEALL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "304L",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不可替代*");
    }

    /// <summary>
    /// 2026-12-16：编辑路径补齐「制造状态不能为空」校验（与 CreateAsync 一致）。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_制造状态为空_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-MFGSTATUS-EMPTY",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var entity = await ctx.ProductionBatches.SingleAsync(b => b.Id == created.Id);
        entity.ManufacturingStatus = null;
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = null,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*制造状态不能为空*");
    }

    /// <summary>
    /// 2026-12-16：定尺族制成倍数自动计算仅作默认，手动优先 —— 编辑路径按请求手填值保存，不被按单重重算覆盖。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_定尺族_手填制成倍数不被自动重算覆盖()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-FIXED-RECALC",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.Fixed,
            TotalWeight = 500m,
            TotalQuantity = 10,
            ProductionRatio = 2,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.Fixed,
            InputWeight = 1200m,
            InputQuantity = 10
        });

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).RowVersion;

        // 请求手填 1（按单重重算本为 floor((1200/10) / (500/10)) = 2），断切倍率累乘 1 一致 → 保存后保留手填值 1
        var act = () => svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.Fixed,
            TotalWeight = 500m,
            TotalQuantity = 10,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.Fixed,
            InputWeight = 1200m,
            InputQuantity = 10,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1, CuttingTreatment = 1 }
            }
        });

        await act.Should().NotThrowAsync();
        ctx.ChangeTracker.Clear();
        (await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id)).ProductionRatio.Should().Be(1);
    }

    [Fact]
    public async Task AddProcessGroupAsync_重复添加成检生产模式_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ADD-DUP-FINAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        await svc.AddProcessGroupAsync(created.Id, new CreateProcessGroupRequest
        {
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "219×8",
            Inspection = 1
        });

        var act = () => svc.AddProcessGroupAsync(created.Id, new CreateProcessGroupRequest
        {
            ProcessName = ProcessKeys.AdditionalFinalInspection,
            ManufacturingSpec = "273×10",
            Inspection = 2
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不能重复添加*");
    }

    // ========== 分页查询 ==========

    [Fact]
    public async Task GetPagedAsync_关键词搜索()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "SEARCH-TAG",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            Keyword = "SEARCH-TAG",
            PageIndex = 1,
            PageSize = 20
        });

        result.Items.Should().NotBeEmpty();
        result.Items.Any(i => i.TagNo == "SEARCH-TAG").Should().BeTrue();
    }

    [Fact]
    public async Task GetPagedAsync_状态筛选()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "STATUS-FILTER",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        // 改状态为 InProgress
        var detail = await svc.GetByIdAsync(created.Id);
        await svc.UpdateStatusAsync(created.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.InProgress,
            RowVersion = detail.RowVersion
        });

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            Status = "InProgress",
            PageIndex = 1,
            PageSize = 20
        });

        result.Items.Should().NotBeEmpty();
        result.Items.All(i => i.Status == BatchStatus.InProgress).Should().BeTrue();
    }

    [Fact]
    public async Task GetPagedAsync_排序_默认降序()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "SORT-A",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });
        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "SORT-B",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20
        });

        result.Items.Should().NotBeEmpty();
        result.TotalCount.Should().BeGreaterThanOrEqualTo(2);
    }

    // ========== 编号生成 ==========

    [Fact]
    public async Task GetNextBatchNoAsync_返回YYMM_XXXX格式()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batchNo = await svc.GetNextBatchNoAsync();

        batchNo.Should().NotBeNullOrEmpty();
        batchNo.Should().Match("*??-????");
    }

    [Fact]
    public async Task GetNextBatchNoAsync_已有批次_序号递增()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var first = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "SEQ-NO-1",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var nextNo = await svc.GetNextBatchNoAsync();

        nextNo.Should().NotBe(first.ProductionBatchNo);

        // 解析序号验证递增
        var firstSeq = int.Parse(first.ProductionBatchNo[5..9]);
        var nextSeq = int.Parse(nextNo[5..9]);
        nextSeq.Should().BeGreaterThanOrEqualTo(firstSeq);
    }

    // ========== 可用批次 ==========

    [Fact]
    public async Task GetAvailableBatchesAsync_无数据_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableBatchesAsync();

        available.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAvailableBatchesAsync_关联工单号_出库工单号优先_空则回退库存批工单号()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var wh = await SeedWarehouseAsync(ctx);
        var ib1 = new InventoryBatch { InventoryBatchNo = "CK-IB-1", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m, WorkOrderNo = "IB-WO-1" };
        var ib2 = new InventoryBatch { InventoryBatchNo = "CK-IB-2", WarehouseId = wh.Id, MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified, PlantGrade = "Q345B", Specification = "219*8", InboundSource = InboundSourceKeys.Purchase, SourceName = "供应商A", InboundDate = DateTime.Today, InitialQuantity = 10, InitialWeight = 1000m, RemainingQuantity = 10, RemainingWeight = 1000m, WorkOrderNo = "IB-WO-2" };
        ctx.InventoryBatches.AddRange(ib1, ib2);
        await ctx.SaveChangesAsync();

        // 出库记录1：带出库工单号 → 优先取它
        // 出库记录2：出库工单号为空 → 回退库存批工单号
        ctx.OutboundRecords.AddRange(
            new OutboundRecord { InventoryBatchId = ib1.Id, InventoryBatchNo = ib1.InventoryBatchNo, OutboundType = OutboundType.ProductionPick, WorkOrderNo = "OUT-WO-1", OutboundQuantity = 5, OutboundWeight = 500m, OutboundDate = DateTime.Today, CreatedBy = "user1" },
            new OutboundRecord { InventoryBatchId = ib2.Id, InventoryBatchNo = ib2.InventoryBatchNo, OutboundType = OutboundType.ProductionPick, WorkOrderNo = null, OutboundQuantity = 5, OutboundWeight = 500m, OutboundDate = DateTime.Today, CreatedBy = "user1" });
        await ctx.SaveChangesAsync();

        var available = await svc.GetAvailableBatchesAsync();

        var b1 = available.Should().ContainSingle(x => x.InventoryBatchNo == "CK-IB-1").Subject;
        b1.WorkOrderNo.Should().Be("OUT-WO-1");
        var b2 = available.Should().ContainSingle(x => x.InventoryBatchNo == "CK-IB-2").Subject;
        b2.WorkOrderNo.Should().Be("IB-WO-2");
    }

    // ========== 复制上批次生产模式 ==========

    [Fact]
    public async Task GetLastBatchProcessGroupsAsync_无批次_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var groups = await svc.GetLastBatchProcessGroupsAsync();

        groups.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLastBatchProcessGroupsAsync_有批次_返回生产模式()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "COPY-SRC",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "矫切酸检", ManufacturingSpec = "Φ50×5", ColdRolling = 1, Pickle = 2 },
                new() { ProcessName = "60冷轧", ManufacturingSpec = "Φ50×5", ColdRolling = 1 }
            }
        });

        var groups = await svc.GetLastBatchProcessGroupsAsync();

        groups.Should().NotBeEmpty();
        groups.Should().HaveCount(2);
        groups[0].ProcessName.Should().Be("矫切酸检");
        groups[1].ProcessName.Should().Be("60冷轧");
        groups[0].ColdRolling.Should().Be(1);
    }

    // ========== 打印 ==========

    [Fact]
    public async Task PrintBatchAsync_成功生成PDF()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "PRINT-TEST",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var pdfBytes = await svc.PrintBatchAsync(created.Id);

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
        pdfBytes[1].Should().Be((byte)'P');
        pdfBytes[2].Should().Be((byte)'D');
        pdfBytes[3].Should().Be((byte)'F');
    }

    [Fact]
    public async Task PrintBatchAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintBatchAsync(99999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*生产批次不存在*");
    }

    [Fact]
    public async Task PrintProcessCardAsync_选中批次_成功生成PDF()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "CARD-PRINT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var pdfBytes = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = new[] { created.Id },
            Columns = new List<ProcessCardColumnDef>
            {
                new() { BlockKey = "BatchInfo", Key = "ProductionBatchNo", Label = "生产批号", Visible = true },
                new() { BlockKey = "BatchInfo", Key = "Status", Label = "状态", Visible = true },
                new() { BlockKey = "BatchInfo", Key = "TagNo", Label = "挂牌号", Visible = true }
            }
        });

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
    }

    [Fact]
    public async Task PrintProcessCardAsync_格式设置配置覆盖请求列_成功生成PDF()
    {
        var ctx = CreateDbContext();
        var pccMock = CreateProcessCardColumnDefinitionServiceMock();
        pccMock.Setup(x => x.GetConfigMapAsync())
            .ReturnsAsync(new Dictionary<string, ProcessCardColumnDefinitionDto>(StringComparer.OrdinalIgnoreCase)
            {
                ["BatchInfo|ProductionBatchNo"] = new()
                {
                    BlockKey = "BatchInfo",
                    FieldKey = "ProductionBatchNo",
                    Label = "生产批号",
                    Visible = true,
                    RowIndex = 1,
                    ColumnIndex = 1,
                    ColumnWeight = 9
                }
            });
        var svc = CreateService(ctx, pccMock: pccMock);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "CARD-CONFIG",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var pdfBytes = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = new[] { created.Id },
            Columns = new List<ProcessCardColumnDef>
            {
                new() { BlockKey = "BatchInfo", Key = "ProductionBatchNo", Label = "生产批号", Visible = true },
                new() { BlockKey = "BatchInfo", Key = "TagNo", Label = "挂牌号", Visible = true, ColumnWeight = 9 }
            }
        });

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        // 打印链路必须读取格式设置配置（DB 权威覆盖请求列）
        pccMock.Verify(x => x.GetConfigMapAsync(), Times.Once);
    }

    [Fact]
    public async Task PrintProcessCardAsync_Ids为空_打印全部()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "CARD-ALL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });

        var pdfBytes = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = Array.Empty<int>(),
            Columns = new List<ProcessCardColumnDef>
            {
                new() { BlockKey = "BatchInfo", Key = "ProductionBatchNo", Label = "生产批号", Visible = true }
            }
        });

        pdfBytes.Should().NotBeNull();
        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
    }

    [Fact]
    public async Task PrintProcessCardAsync_无数据_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = Array.Empty<int>(),
            Columns = new List<ProcessCardColumnDef>()
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*未找到批次数据*");
    }

    // ========== 工艺卡「技术要求」区块（2026-10-14） ==========

    /// <summary>种子一个可反查到技术要求的批次（源订单号 + 项次序号 → OrderItem → ProductRequirement）</summary>
    private static async Task<ProductionBatch> SeedBatchWithTechRequirementAsync(AppDbContext ctx, string orderNo, int sequence, string batchNo)
    {
        var orderItem = new OrderItem
        {
            OrderNumber = orderNo,
            Sequence = sequence,
            StandardGrade = "20#",
            PlantGrade = "20#",
            Specification = "219×8"
        };
        ctx.OrderItems.Add(orderItem);
        await ctx.SaveChangesAsync();

        ctx.ProductRequirements.Add(new ProductRequirement
        {
            OrderItemId = orderItem.Id,
            OrderNo = orderNo,
            ItemSequence = sequence,
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.3m,
            WallThicknessNegative = 1m,
            WallThicknessPositive = 0.8m,
            Roughness = "Ra1.6",
            PipeCap = "有",
            PmiInspection = InspectionRequirementStage.FinalOnly,
            EddyCurrent = InspectionRequirementStage.FinalOnly,
            PrintingContent = "标准号+牌号+规格",
            ColorMarkRequirement = "红色",
            OtherRequirement = "无"
        });

        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = "非工单",
            SalesOrderNo = orderNo,
            Salesman = "张三",
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe.ToString(),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "20#",
            Specification = "219×8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            TotalWeight = 1000m,
            ProductionRatio = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task PrintProcessCardAsync_批次可反查技术要求_渲染技术要求区块()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await SeedBatchWithTechRequirementAsync(ctx, "TECH-ORD-001", 1, "TECH-BATCH-001");

        // 同一批次、同一基础列，仅「是否带技术要求列」不同 → 带技术要求列的输出必然更长（区块被渲染）
        var baseColumns = new List<ProcessCardColumnDef>
        {
            new() { BlockKey = "BatchInfo", Key = "ProductionBatchNo", Label = "生产批号", Visible = true }
        };
        var withTech = new List<ProcessCardColumnDef>(baseColumns)
        {
            new() { BlockKey = "TechReq", Key = "OuterDiameterNegative", Label = "外径下差", Visible = true },
            new() { BlockKey = "TechReq", Key = "PmiInspection", Label = "PMI检验", Visible = true },
            new() { BlockKey = "TechReq", Key = "EddyCurrent", Label = "涡流探伤", Visible = true },
            new() { BlockKey = "TechReq", Key = "PrintingContent", Label = "喷印内容", Visible = true },
            new() { BlockKey = "TechReq", Key = "OtherRequirement", Label = "其他要求", Visible = true }
        };

        var withoutTechPdf = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = new[] { batch.Id },
            Columns = baseColumns
        });
        var withTechPdf = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = new[] { batch.Id },
            Columns = withTech
        });

        withTechPdf.Should().NotBeEmpty();
        withTechPdf[0].Should().Be((byte)'%');
        withTechPdf.Length.Should().BeGreaterThan(withoutTechPdf.Length);
    }

    [Fact]
    public async Task PrintProcessCardAsync_批次反查不到技术要求_整块跳过不报错()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        // 批次有源订单号+项次序号，但库内无对应订单项次/技术要求 → 技术要求区块整体跳过
        var batch = new ProductionBatch
        {
            ProductionBatchNo = "TECH-BATCH-002",
            WorkOrderNo = "非工单",
            SalesOrderNo = "NO-SUCH-ORDER",
            Salesman = "张三",
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe.ToString(),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "20#",
            Specification = "219×8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            TotalWeight = 1000m,
            ProductionRatio = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();

        var pdfBytes = await svc.PrintProcessCardAsync(new ProcessCardPrintRequest
        {
            Ids = new[] { batch.Id },
            Columns = new List<ProcessCardColumnDef>
            {
                new() { BlockKey = "BatchInfo", Key = "ProductionBatchNo", Label = "生产批号", Visible = true },
                new() { BlockKey = "TechReq", Key = "OuterDiameterNegative", Label = "外径下差", Visible = true },
                new() { BlockKey = "TechReq", Key = "PrintingContent", Label = "喷印内容", Visible = true }
            }
        });

        pdfBytes.Should().NotBeEmpty();
        pdfBytes[0].Should().Be((byte)'%');
    }

    // ========== B10/B11 专项测试 ==========

    [Fact]
    public async Task GetPagedAsync_按当前规格排序_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var b1 = await svc.CreateAsync(new CreateProductionBatchRequest { WorkOrderNo = "非工单", TagNo = "SORT-CS-1", ProductionType = ProductionType.RoughTube, ManufacturingItem = OrderMatch.Order, PlantGrade = "20#", Specification = "219×8", DeliveryState = DeliveryState.SolutionAnnealedAndPickled, ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled, MaterialName = PipeManufacturingType.SeamlessPipe, LengthStatus = LengthStatus.NonFixed, TotalWeight = 1000m, ProductionRatio = 1, SourcePlantGrade = "20#", SourceSpecification = "219×8", SourceLengthStatus = LengthStatus.NonFixed, InputWeight = 1200m, InputQuantity = 100 });
        var b2 = await svc.CreateAsync(new CreateProductionBatchRequest { WorkOrderNo = "非工单", TagNo = "SORT-CS-2", ProductionType = ProductionType.RoughTube, ManufacturingItem = OrderMatch.Order, PlantGrade = "20#", Specification = "219×8", DeliveryState = DeliveryState.SolutionAnnealedAndPickled, ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled, MaterialName = PipeManufacturingType.SeamlessPipe, LengthStatus = LengthStatus.NonFixed, TotalWeight = 1000m, ProductionRatio = 1, SourcePlantGrade = "20#", SourceSpecification = "219×8", SourceLengthStatus = LengthStatus.NonFixed, InputWeight = 1200m, InputQuantity = 100 });

        var entity1 = await ctx.ProductionBatches.FindAsync(b1.Id);
        entity1!.CurrentSpec = "B-Spec";
        var entity2 = await ctx.ProductionBatches.FindAsync(b2.Id);
        entity2!.CurrentSpec = "A-Spec";
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "currentspec", IsDescending = false });

        result.Items[0].CurrentSpec.Should().Be("A-Spec");
        result.Items[1].CurrentSpec.Should().Be("B-Spec");
    }

    [Fact]
    public async Task GetPagedAsync_按对应规格排序_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var b1 = await svc.CreateAsync(new CreateProductionBatchRequest { WorkOrderNo = "非工单", TagNo = "SORT-CORR-1", ProductionType = ProductionType.RoughTube, ManufacturingItem = OrderMatch.Order, PlantGrade = "20#", Specification = "219×8", DeliveryState = DeliveryState.SolutionAnnealedAndPickled, ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled, MaterialName = PipeManufacturingType.SeamlessPipe, LengthStatus = LengthStatus.NonFixed, TotalWeight = 1000m, ProductionRatio = 1, SourcePlantGrade = "20#", SourceSpecification = "219×8", SourceLengthStatus = LengthStatus.NonFixed, InputWeight = 1200m, InputQuantity = 100 });
        var b2 = await svc.CreateAsync(new CreateProductionBatchRequest { WorkOrderNo = "非工单", TagNo = "SORT-CORR-2", ProductionType = ProductionType.RoughTube, ManufacturingItem = OrderMatch.Order, PlantGrade = "20#", Specification = "219×8", DeliveryState = DeliveryState.SolutionAnnealedAndPickled, ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled, MaterialName = PipeManufacturingType.SeamlessPipe, LengthStatus = LengthStatus.NonFixed, TotalWeight = 1000m, ProductionRatio = 1, SourcePlantGrade = "20#", SourceSpecification = "219×8", SourceLengthStatus = LengthStatus.NonFixed, InputWeight = 1200m, InputQuantity = 100 });

        var entity1 = await ctx.ProductionBatches.FindAsync(b1.Id);
        entity1!.CorrespondingSpec = "B-Corr";
        var entity2 = await ctx.ProductionBatches.FindAsync(b2.Id);
        entity2!.CorrespondingSpec = "A-Corr";
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams
        { PageIndex = 1, PageSize = 20, SortBy = "correspondingspec", IsDescending = false });

        result.Items[0].CorrespondingSpec.Should().Be("A-Corr");
        result.Items[1].CorrespondingSpec.Should().Be("B-Corr");
    }

    [Fact]
    public async Task GetPagedAsync_关键词搜索创建人_返回匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.CreateAsync(new CreateProductionBatchRequest { WorkOrderNo = "非工单", TagNo = "CREATOR-TEST", ProductionType = ProductionType.RoughTube, ManufacturingItem = OrderMatch.Order, PlantGrade = "20#", Specification = "219×8", DeliveryState = DeliveryState.SolutionAnnealedAndPickled, ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled, MaterialName = PipeManufacturingType.SeamlessPipe, LengthStatus = LengthStatus.NonFixed, TotalWeight = 1000m, ProductionRatio = 1, SourcePlantGrade = "20#", SourceSpecification = "219×8", SourceLengthStatus = LengthStatus.NonFixed, InputWeight = 1200m, InputQuantity = 100 });
        var entity = await ctx.ProductionBatches.FirstAsync(b => b.TagNo == "CREATOR-TEST");
        entity.CreatedBy = "测试创建人";
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams
        { PageIndex = 1, PageSize = 20, Keyword = "测试创建人" });

        result.Items.Should().HaveCount(1);
        result.Items[0].CreatedBy.Should().Be("测试创建人");
    }

    // ========== 通用筛选测试（FilterDescriptor） ==========

    [Fact]
    public async Task GetPagedAsync_Filters_BatchNo_Contains_返回匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "2501-0001");
        await SeedBatchViaDirectAsync(ctx, batchNo: "2501-0002");

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProductionBatchNo", Operator = "contains", Value = "0001" }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("2501-0001");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_WorkOrderNo_In_返回匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", workOrderNo: "WO-A");
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002", workOrderNo: "WO-B");

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "WorkOrderNo", Operator = "in", Values = new List<string> { "WO-A" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].WorkOrderNo.Should().Be("WO-A");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_Status_In_返回匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", status: BatchStatus.None);
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002", status: BatchStatus.InProgress);

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "Status", Operator = "in", Values = new List<string> { "None" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.Items[0].ProductionBatchNo.Should().Be("B001");
    }

    [Fact]
    public async Task GetPagedAsync_Filters_NoMatch_返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001");

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ProductionBatchNo", Operator = "contains", Value = "NONEXISTENT" }
            }
        });

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task GetPagedAsync_Filters_ManufacturingItem_In_返回匹配()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", manufacturingItem: OrderMatch.Stock);
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002", manufacturingItem: OrderMatch.Order);
        await SeedBatchViaDirectAsync(ctx, batchNo: "B003", manufacturingItem: OrderMatch.Critical);

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "ManufacturingItem", Operator = "in", Values = new List<string> { "Stock", "Critical" } }
            }
        });

        result.Items.Should().HaveCount(2);
        result.Items.Select(x => x.ProductionBatchNo).Should().BeEquivalentTo(new[] { "B001", "B003" });
    }

    [Fact]
    public async Task GetPagedAsync_排序_ManufacturingItem_按展示顺序()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", manufacturingItem: OrderMatch.Critical);
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002", manufacturingItem: OrderMatch.Order);
        await SeedBatchViaDirectAsync(ctx, batchNo: "B003", manufacturingItem: OrderMatch.Stock);

        var asc = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            SortBy = "manufacturingitem",
            IsDescending = false
        });
        asc.Items.Select(x => x.ProductionBatchNo).Should().Equal("B003", "B002", "B001");

        var desc = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            SortBy = "manufacturingitem",
            IsDescending = true
        });
        desc.Items.Select(x => x.ProductionBatchNo).Should().Equal("B001", "B002", "B003");
    }

    // ========== GetFilterContextsAsync ==========

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", plantGrade: "304", standardCode: "GB/T 8163");
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002", plantGrade: "316L", standardCode: "GB/T 14976");

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKey("ProductionBatchNo");
        contexts["ProductionBatchNo"].Should().BeEquivalentTo(new[] { "B001", "B002" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("PlantGrade");
        contexts["PlantGrade"].Should().BeEquivalentTo(new[] { "304", "316L" }, opts => opts.WithStrictOrdering());
        contexts.Should().ContainKey("StandardCode");
        contexts["StandardCode"].Should().BeEquivalentTo(new[] { "GB/T 14976", "GB/T 8163" }, opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_各项返回空列表()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var contexts = await svc.GetFilterContextsAsync();

        contexts.Should().ContainKeys(
            "ProductionBatchNo", "TagNo", "WorkOrderNo", "SalesOrderNo",
            "CurrentExecDate",
            "CurrentGroupName", "CurrentSectionName", "CurrentEquipmentName",
            "CurrentOutsource", "CurrentSpec", "NextSectionName",
            "CorrespondingSpec", "SignDate", "Salesman", "CustomerShortName",
            "DeliveryDate", "StandardCode", "PlantGrade", "Specification", "CreatedBy");
        foreach (var kvp in contexts)
            kvp.Value.Should().BeEmpty($"{kvp.Key} should be empty when no data");
    }

    [Fact]
    public async Task GetFilterContextsAsync_Nullable字段排除null()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // TagNo 为 null 的批次
        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", tagNo: null);

        var contexts = await svc.GetFilterContextsAsync();

        contexts["TagNo"].Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilterContextsAsync_状态跟踪可空列_空值以哨兵置首()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await SeedBatchViaDirectAsync(ctx, batchNo: "B001");
        await SeedBatchViaDirectAsync(ctx, batchNo: "B002");
        var entity = await ctx.ProductionBatches.FirstAsync(b => b.ProductionBatchNo == "B002");
        entity.CurrentOutsource = "某委外单位";
        entity.CurrentEquipmentName = "50轧机";
        await ctx.SaveChangesAsync();

        var contexts = await svc.GetFilterContextsAsync();

        // 有非空值时：空值哨兵置首 + 非空值升序
        contexts["CurrentOutsource"].Should().Equal("__EXCEL_FILTER_NULL__", "某委外单位");
        contexts["CurrentEquipmentName"].Should().Equal("__EXCEL_FILTER_NULL__", "50轧机");
        // 全为空时：仅哨兵
        contexts["CurrentSectionName"].Should().Equal("__EXCEL_FILTER_NULL__");
    }

    [Fact]
    public async Task GetFilterContextsAsync_Salesman从BatchSnapshot读取()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 1. 种子 SalesOrder 含业务员快照字段
        var salesOrder = new SalesOrder
        {
            OrderNumber = "SO-CUSTOM",
            SignDate = new DateTime(2025, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "订单业务员"
        };
        ctx.SalesOrders.Add(salesOrder);
        await ctx.SaveChangesAsync();

        // 2. 种子 ProductionBatch 使用该 SalesOrderNo，Salesman 设不同值（快照）
        await SeedBatchViaDirectAsync(ctx, batchNo: "B001", salesOrderNo: "SO-CUSTOM", salesman: "批次快照业务员");

        var contexts = await svc.GetFilterContextsAsync();

        // 不再从 CustomerProfile 覆盖，返回 ProductionBatch 自身的快照值
        contexts["Salesman"].Should().Contain("批次快照业务员");
        contexts["Salesman"].Should().NotContain("订单业务员");
    }

    // ========== 首页生产批次进度查询卡：归一化模糊搜索（2026-12-22） ==========

    [Fact]
    public async Task SearchByBatchNoAsync_去连字符归一化精确命中()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0011", workOrderNo: "WO-001");
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0012", workOrderNo: "WO-002");

        var result = await svc.SearchByBatchNoAsync("26120011");

        var hit = result.Should().ContainSingle().Subject;
        hit.ProductionBatchNo.Should().Be("2612-0011");
        hit.WorkOrderNo.Should().Be("WO-001");
        hit.IsExactMatch.Should().BeTrue();
        hit.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SearchByBatchNoAsync_含空格容错_归一化精确命中()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0011");

        var result = await svc.SearchByBatchNoAsync("2612 0011");

        result.Should().ContainSingle().Which.IsExactMatch.Should().BeTrue();
    }

    [Fact]
    public async Task SearchByBatchNoAsync_模糊包含_按批号倒序_limit截断()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0011");
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0012");
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0013");

        var all = await svc.SearchByBatchNoAsync("2612");
        all.Should().HaveCount(3);
        all.Should().OnlyContain(x => !x.IsExactMatch);
        all.Select(x => x.ProductionBatchNo).Should().Equal("2612-0013", "2612-0012", "2612-0011");

        var limited = await svc.SearchByBatchNoAsync("2612", limit: 2);
        limited.Should().HaveCount(2);
    }

    [Fact]
    public async Task SearchByBatchNoAsync_归一化后不足3字符_返回空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        await SeedBatchViaDirectAsync(ctx, batchNo: "2612-0011");

        (await svc.SearchByBatchNoAsync("26-")).Should().BeEmpty();
        (await svc.SearchByBatchNoAsync("  ")).Should().BeEmpty();
    }

    // ========== 辅助方法：直接种子（避开 CreateAsync 的复杂校验） ==========

    /// <summary>
    /// 直接插入 ProductionBatch 实体，仅用于筛选/筛选上下文测试。
    /// 所有非可空字段均提供默认值。
    /// </summary>
    private async Task<ProductionBatch> SeedBatchViaDirectAsync(AppDbContext ctx,
        string batchNo = "2501-0001",
        string workOrderNo = "WO-001",
        string salesOrderNo = "SO-001",
        OrderMatch manufacturingItem = OrderMatch.Order,
        string materialName = "不锈钢管",
        string settlementMethod = "Weighing",
        string standardCode = "GB/T 8163",
        string deliveryState = "SolutionAnnealedAndPickled",
        string plantGrade = "304",
        string specification = "48*4",
        string lengthStatus = "Fixed",
        string technicalRequirements = "标准",
        BatchStatus status = BatchStatus.None,
        string salesman = "测试业务员",
        string createdBy = "admin",
        string? tagNo = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = salesOrderNo,
            ManufacturingItem = manufacturingItem,
            MaterialName = materialName,
            SettlementMethod = settlementMethod,
            StandardCode = standardCode,
            DeliveryState = deliveryState,
            PlantGrade = plantGrade,
            Specification = specification,
            LengthStatus = lengthStatus,
            TechnicalRequirements = technicalRequirements,
            Status = status,
            Salesman = salesman,
            CreatedBy = createdBy,
            TagNo = tagNo,
            SignDate = new DateTime(2025, 1, 1),
            DeliveryDate = new DateTime(2025, 6, 1),
            ProductionRatio = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    #region 枚举字符串验证 — CreateAsync 入参

    [Fact]
    public async Task CreateAsync_所有枚举字段使用有效英文值_成功()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-ENUM-VALID",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            DeliveryState = DeliveryState.Hard,
            ManufacturingStatus = DeliveryState.Hard,
            LengthStatus = LengthStatus.NonFixed,
            TechnicalRequirements = RequirementType.Normal,
            PlantGrade = "304",
            Specification = "50×5",
            SourcePlantGrade = "304",
            SourceSpecification = "50×5",
            SourceLengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            InputWeight = 1200m,
            InputQuantity = 100,
        });

        result.Should().NotBeNull();

        // 回读验证所有枚举字段值正确存储
        var detail = await svc.GetByIdAsync(result.Id);
        detail.Should().NotBeNull();
        detail!.ProductionType.Should().Be(ProductionType.RoughTube);
        detail.ManufacturingItem.Should().Be(OrderMatch.Order);
        detail.MaterialName.Should().Be("SeamlessPipe");
        detail.SettlementMethod.Should().Be(SettlementMethod.Theoretical);
        detail.DeliveryState.Should().Be(DeliveryState.Hard);
        detail.LengthStatus.Should().Be(LengthStatus.NonFixed);
        detail.TechnicalRequirements.Should().Be("Normal");
    }

    /// <summary>
    /// DTO 枚举字段已使用类型安全的枚举类型，编译器确保传入值合法。
    /// 此测试验证 null 枚举字段（如 ManufacturingItem）仍然会被 Service 层拒绝。
    /// </summary>
    [Fact]
    public async Task CreateAsync_枚举字段为null_被验证拒绝()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-NULL-REJECT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = null,
            PlantGrade = "304",
            Specification = "50×5",
            SourcePlantGrade = "304",
            SourceSpecification = "50×5",
            TotalWeight = 1000m,
            ProductionRatio = 1,
            InputWeight = 1200m,
            InputQuantity = 100,
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*制造物品不能为空*");
    }

    #endregion

    // ========== 合并投料明细快照（不再实时 JOIN 仓库） ==========

    private async Task<InventoryBatch> SeedSnapshotInventoryBatchAsync(AppDbContext ctx, string batchNo = "CK-SNAP-1")
    {
        var wh = await SeedWarehouseAsync(ctx);
        var ib = new InventoryBatch
        {
            InventoryBatchNo = batchNo,
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            HeatNo = "HN-001",
            InboundDate = DateTime.Today,
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m
        };
        ctx.InventoryBatches.Add(ib);
        await ctx.SaveChangesAsync();
        return ib;
    }

    /// <summary>种一条消耗该库存批次的生产领料出库记录（口径 A：出库即整单领用）</summary>
    private static async Task<OutboundRecord> SeedProductionPickOutboundAsync(
        AppDbContext ctx, InventoryBatch ib, int quantity, decimal weight)
    {
        var record = new OutboundRecord
        {
            InventoryBatchId = ib.Id,
            InventoryBatchNo = ib.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            OutboundQuantity = quantity,
            OutboundWeight = weight,
            OutboundDate = DateTime.Today
        };
        ctx.OutboundRecords.Add(record);
        await ctx.SaveChangesAsync();
        return record;
    }

    private CreateProductionBatchRequest CreateBatchRequestWithSource(int inventoryBatchId, long? outboundRecordId = null)
    {
        return new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-SNAP",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "Q345B",
            Specification = "219*8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "Q345B",
            SourceSpecification = "219*8",
            SourceLengthStatus = LengthStatus.NonFixed,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { InventoryBatchId = inventoryBatchId, OutboundRecordId = outboundRecordId, InputQuantity = 10, InputWeight = 1000m }
            }
        };
    }

    [Fact]
    public async Task CreateAsync_合并投料来源_快照字段从库存批次复制()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);

        var result = await svc.CreateAsync(CreateBatchRequestWithSource(ib.Id, outbound.Id));

        var detail = await svc.GetByIdAsync(result.Id);
        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.InventoryBatchId.Should().Be(ib.Id);
        item.InventoryBatchNo.Should().Be("CK-SNAP-1");
        item.HeatNo.Should().Be("HN-001");
        item.PlantGrade.Should().Be("Q345B");
        item.Specification.Should().Be("219*8");
        item.SourceName.Should().Be("供应商A");
        item.WarehouseName.Should().Be("原料仓库");
        // 2026-11-16 阶段 6：快照三维反推旧物料类型（成品+合格 → Finished，OrderFinished 已不可区分）
        item.MaterialType.Should().Be(MaterialForm.Finished);
        item.InputQuantity.Should().Be(10);
        item.InputWeight.Should().Be(1000m);
    }

    /// <summary>
    /// 2026-10-16（V5.62）：仓库模式（带合并投料来源）→ 投料类型强制「仓库投料」。
    /// 根因：CreateProductionBatchRequest.InputType 的 DTO 默认值为 SplitFromNumber，
    /// 前端仓库分支原先漏赋值 → 真库出现「有来源入库号却标编号拆分」的批次；
    /// 现后端以 SourceItems.Count &gt; 0 为判据强制推导。
    /// </summary>
    [Fact]
    public async Task CreateAsync_仓库投料来源_投料类型强制为仓库投料()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var ib = await SeedSnapshotInventoryBatchAsync(ctx);

        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);
        var request = CreateBatchRequestWithSource(ib.Id, outbound.Id);
        request.InputType = BatchInputType.SplitFromNumber; // 模拟前端漏赋值 → 沿用 DTO 默认值

        var result = await svc.CreateAsync(request);

        var detail = await svc.GetByIdAsync(result.Id);
        detail.InputType.Should().Be(BatchInputType.Warehouse);
    }

    /// <summary>
    /// 2026-10-16（V5.62）：更新路径补来源明细 → 投料类型同步推导为「仓库投料」。
    /// </summary>
    [Fact]
    public async Task UpdateAsync_补合并投料来源_投料类型强制为仓库投料()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);

        // 先建一个无来源明细的批次（保持「编号拆分」）
        var createRequest = CreateBatchRequestWithSource(ib.Id);
        createRequest.SourceItems = null;
        createRequest.InputType = BatchInputType.SplitFromNumber;
        createRequest.InputQuantity = 10;
        createRequest.InputWeight = 1000m;
        var created = await svc.CreateAsync(createRequest);

        var before = await svc.GetByIdAsync(created.Id);
        before.InputType.Should().Be(BatchInputType.SplitFromNumber);

        // 再补来源明细 → 应推导为「仓库投料」
        await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            RowVersion = before.RowVersion,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { InventoryBatchId = ib.Id, OutboundRecordId = outbound.Id, InputQuantity = 10, InputWeight = 1000m }
            }
        });

        var after = await svc.GetByIdAsync(created.Id);
        after.InputType.Should().Be(BatchInputType.Warehouse);
    }

    /// <summary>种一个可被拆分的源生产批次（投料信息齐全，便于快照断言）</summary>
    private static async Task<ProductionBatch> SeedSourceBatchAsync(
        MES.Data.AppDbContext ctx, string batchNo, string heatNo, int validQty, int validWeight)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = "非工单",
            SalesOrderNo = "SO-SRC",
            SignDate = DateTime.Today,
            Salesman = "张三",
            DeliveryDate = DateTime.Today.AddDays(7),
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe.ToString(),
            SettlementMethod = SettlementMethod.Theoretical.ToString(),
            StandardCode = "GB/T 14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled.ToString(),
            PlantGrade = "Q345B",
            Specification = "219*8",
            LengthStatus = LengthStatus.NonFixed.ToString(),
            TechnicalRequirements = RequirementType.Normal.ToString(),
            SourceHeatNo = heatNo,
            SourcePlantGrade = "Q345B",
            SourceSpecification = "219*8",
            SourceMaterialType = MaterialForm.Finished,
            SourceName = "供应商源",
            SourceLengthStatus = LengthStatus.NonFixed.ToString(),
            SourceUnitWeight = 100m,
            // 可拆分候选判据：非工单 + 状态「完成」+ 无「入库」工段 + 有效量 > 0
            Status = BatchStatus.Completed,
            // 2026-11-11：有效投料恒等于领料量（编号拆分直接扣减领料支数/重量）
            InputQuantity = validQty,
            InputWeight = validWeight,
            CurrentValidQty = validQty,
            CurrentValidWeight = validWeight,
            TotalWeight = validWeight,
            ProductionRatio = 1
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    /// <summary>
    /// 2026-12-16「先拆再改」：投料来源明细支持「原批次拆分」行 —— 快照取自源生产批次的投料信息，
    /// 批次级投料类型推导为「编号拆分」，**不扣减源批次任何字段/量**。
    /// </summary>
    [Fact]
    public async Task CreateAsync_原批次拆分来源_不扣减源批次_投料类型为编号拆分()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var sourceBatch = await SeedSourceBatchAsync(ctx, "SRC-BATCH-1", "HN-SRC-1", 50, 5000);

        var request = CreateBatchRequestWithSource(0);
        request.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = sourceBatch.Id, InputQuantity = 10, InputWeight = 1000m }
        };
        request.InputType = BatchInputType.Warehouse; // 模拟前端误传 → 后端应权威推导为编号拆分

        var result = await svc.CreateAsync(request);

        var detail = await svc.GetByIdAsync(result.Id);
        detail.InputType.Should().Be(BatchInputType.SplitFromNumber);

        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.SourceType.Should().Be(BatchInputType.SplitFromNumber);
        item.SourceProductionBatchId.Should().Be(sourceBatch.Id);
        item.InventoryBatchId.Should().BeNull();
        item.InventoryBatchNo.Should().Be("SRC-BATCH-1");
        item.HeatNo.Should().Be("HN-SRC-1");
        item.MaterialType.Should().Be(MaterialForm.Finished);

        // 「先拆再改」：原批次任何字段/量都不动
        var afterSource = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == sourceBatch.Id);
        afterSource.InputQuantity.Should().Be(50);
        afterSource.InputWeight.Should().Be(5000m);
        afterSource.CurrentValidQty.Should().Be(50);
        afterSource.CurrentValidWeight.Should().Be(5000);
    }

    /// <summary>2026-10-17：原批次拆分行必须指定源生产批次，否则拒绝。</summary>
    [Fact]
    public async Task CreateAsync_原批次拆分行缺源生产批次_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var request = CreateBatchRequestWithSource(0);
        request.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = null, InputQuantity = 10, InputWeight = 1000m }
        };

        var act = async () => await svc.CreateAsync(request);

        await act.Should().ThrowAsync<MES.Core.Exceptions.BusinessException>()
            .WithMessage("*编号拆分必须指定源生产批次*");
    }

    /// <summary>2026-10-17：同一批次允许混加「仓库投料」与「编号拆分」来源（两类来源可并存）。</summary>
    [Fact]
    public async Task CreateAsync_混加仓库投料与编号拆分_允许通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);
        var src = await SeedSourceBatchAsync(ctx, "SRC-MIX", "HN-MIX", 10, 1000);

        var request = CreateBatchRequestWithSource(ib.Id, outbound.Id);
        request.SourceItems!.Add(new SourceBatchItemRequest
        {
            SourceType = BatchInputType.SplitFromNumber,
            SourceProductionBatchId = src.Id,
            InputQuantity = 5,
            InputWeight = 500m
        });

        var result = await svc.CreateAsync(request);

        var detail = await svc.GetByIdAsync(result.Id);
        detail.SourceItems.Should().HaveCount(2);
        detail.SourceItems.Select(s => s.SourceType).Should().BeEquivalentTo(
            new[] { BatchInputType.Warehouse, BatchInputType.SplitFromNumber });
        // 批次级投料类型推导：含任一仓库投料行 → 仓库投料
        detail.InputType.Should().Be(BatchInputType.Warehouse);

        // 编号拆分行不扣减源批次有效量（2026-12-16「先拆再改」）
        var afterSource = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == src.Id);
        afterSource.CurrentValidQty.Should().Be(10);
        afterSource.CurrentValidWeight.Should().Be(1000);
    }

    /// <summary>2026-11-08：口径 A —— 仓库投料须整单领用，部分领用拒绝。</summary>
    [Fact]
    public async Task CreateAsync_仓库投料部分领用_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);

        var request = CreateBatchRequestWithSource(ib.Id, outbound.Id);
        request.SourceItems![0].InputQuantity = 5;
        request.SourceItems[0].InputWeight = 500m;

        var act = async () => await svc.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*整单领用*");
    }

    /// <summary>2026-11-08：同一出库记录只能归属一张生产批次。</summary>
    [Fact]
    public async Task CreateAsync_出库记录已被其它批次领用_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);

        var other = await SeedBatchViaDirectAsync(ctx, batchNo: "B-OCCUPY");
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = other.Id,
            SourceType = BatchInputType.Warehouse,
            InventoryBatchId = ib.Id,
            OutboundRecordId = outbound.Id,
            InputQuantity = 10,
            InputWeight = 1000m
        });
        await ctx.SaveChangesAsync();

        var request = CreateBatchRequestWithSource(ib.Id, outbound.Id);
        var act = async () => await svc.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*已被其它生产批次领用*");
    }

    /// <summary>2026-12-16「先拆再改」：拆分时不校验原批次状态/工单号等，任何批次均可作为来源。</summary>
    [Fact]
    public async Task CreateAsync_源批次非完成状态_仍允许编号拆分来源()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-ING", "HN-ING", 10, 1000);
        src.Status = BatchStatus.InProgress;
        src.WorkOrderNo = "WO-ANY";
        await ctx.SaveChangesAsync();

        var request = CreateBatchRequestWithSource(0);
        request.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 5, InputWeight = 500m }
        };

        var result = await svc.CreateAsync(request);

        (await svc.GetByIdAsync(result.Id)).InputType.Should().Be(BatchInputType.SplitFromNumber);
    }

    /// <summary>2026-12-16「先拆再改」：拆分不再扣减源批次，故拆分后源批次仍保留原有效量。</summary>
    [Fact]
    public async Task 拆分后原批次有效量不变()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-FULL", "HN-FULL", 10, 1000);

        var request = CreateBatchRequestWithSource(0);
        request.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 10, InputWeight = 1000m }
        };
        await svc.CreateAsync(request);

        var afterSource = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == src.Id);
        afterSource.CurrentValidQty.Should().Be(10);
        afterSource.CurrentValidWeight.Should().Be(1000);
    }

    /// <summary>2026-12-16「先拆再改」：拆分保存不与原批次数量比较（数量存疑由列表通知提示）。</summary>
    [Fact]
    public async Task CreateAsync_拆分领料超过源批次可用量_允许通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-OVER", "HN-OVER", 10, 1000);

        var request = CreateBatchRequestWithSource(0);
        request.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 11, InputWeight = 900m }
        };

        var result = await svc.CreateAsync(request);

        (await svc.GetByIdAsync(result.Id)).InputType.Should().Be(BatchInputType.SplitFromNumber);
    }

    /// <summary>2026-12-16「先拆再改」：多次原样保存带编号拆分来源的批次，不扣减/不回补源批次。</summary>
    [Fact]
    public async Task UpdateAsync_源批次拆分来源批次原样保存_源批次不变()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-RESAVE", "HN-RESAVE", 10, 1000);

        var createRequest = CreateBatchRequestWithSource(0);
        createRequest.SourceItems = new List<SourceBatchItemRequest>
        {
            new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 10, InputWeight = 1000m }
        };
        var created = await svc.CreateAsync(createRequest);

        var before = await svc.GetByIdAsync(created.Id);

        await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            RowVersion = before.RowVersion,
            Remark = "原样保存",
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 10, InputWeight = 1000m }
            }
        });

        var afterSource = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == src.Id);
        afterSource.InputQuantity.Should().Be(10);
        afterSource.InputWeight.Should().Be(1000m);
        afterSource.CurrentValidQty.Should().Be(10);
        afterSource.CurrentValidWeight.Should().Be(1000);
    }

    // ========== 编辑页「批次拆分」模式（先拆再改） ==========

    /// <summary>2026-12-16：拆分保存创建新子批次，复制原批次字段；状态按新建默认、投料为「编号拆分」单行；原批次不变。</summary>
    [Fact]
    public async Task SplitBatchAsync_创建子批次_复制原批次字段_不扣减原批次()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-SPLIT", "HN-SPLIT", 50, 5000);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = src.Id,
            SequenceNumber = 1,
            ProcessName = ProcessKeys.ColdRoll60,
            ManufacturingSpec = "219*8"
        });
        await ctx.SaveChangesAsync();

        var result = await svc.SplitBatchAsync(src.Id, new SplitBatchRequest
        {
            ProductionBatchNo = "SRC-SPLITA",
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 10, InputWeight = 1000m }
            }
        });

        result.ProductionBatchNo.Should().Be("SRC-SPLITA");
        result.Status.Should().Be(BatchStatus.None);

        var detail = await svc.GetByIdAsync(result.Id);
        detail.ProductionBatchNo.Should().Be("SRC-SPLITA");
        detail.Status.Should().Be(BatchStatus.None);
        detail.InputType.Should().Be(BatchInputType.SplitFromNumber);
        detail.InputQuantity.Should().Be(10);
        detail.InputWeight.Should().Be(1000m);
        detail.CurrentValidQty.Should().Be(10);
        detail.CurrentValidWeight.Should().Be(1000);
        // 复制原批次字段
        detail.WorkOrderNo.Should().Be("非工单");
        detail.SalesOrderNo.Should().Be("SO-SRC");
        detail.Specification.Should().Be("219*8");
        detail.PlantGrade.Should().Be("Q345B");
        // 源生产批号 = 直接父批次号（拆分不变量：请求值不可覆盖）
        detail.SourceProductionNo.Should().Be("SRC-SPLIT");
        // 单一「编号拆分」来源行
        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.SourceType.Should().Be(BatchInputType.SplitFromNumber);
        item.SourceProductionBatchId.Should().Be(src.Id);
        // 复制原批次生产模式
        var groups = await svc.GetProcessGroupsAsync(result.Id);
        groups.Should().ContainSingle();
        groups[0].ProcessName.Should().Be(ProcessKeys.ColdRoll60);

        // 原批次任何字段/量不动
        var afterSrc = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == src.Id);
        afterSrc.InputQuantity.Should().Be(50);
        afterSrc.InputWeight.Should().Be(5000m);
        afterSrc.CurrentValidQty.Should().Be(50);
        afterSrc.CurrentValidWeight.Should().Be(5000);
        afterSrc.Status.Should().Be(BatchStatus.Completed);
    }

    /// <summary>2026-12-16：拆分保存时请求传入的 SourceProductionNo 不能覆盖「源生产批号 = 直接父批次号」不变量。</summary>
    [Fact]
    public async Task SplitBatchAsync_请求传源生产批号_仍取直接父批次号()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-SPLIT2", "HN-SPLIT2", 50, 5000);

        var result = await svc.SplitBatchAsync(src.Id, new SplitBatchRequest
        {
            ProductionBatchNo = "SRC-SPLIT2A",
            SourceProductionNo = "试图覆盖的批号",
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 10, InputWeight = 1000m }
            }
        });

        var detail = await svc.GetByIdAsync(result.Id);
        detail.SourceProductionNo.Should().Be("SRC-SPLIT2");
    }

    /// <summary>2026-12-16：拆分批号必须为原批次号 + 单个大写字母（A-Z）。</summary>
    [Fact]
    public async Task SplitBatchAsync_批号不合规_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-FMT", "HN-FMT", 10, 1000);

        var act = async () => await svc.SplitBatchAsync(src.Id, new SplitBatchRequest
        {
            ProductionBatchNo = "SRC-FMT1",
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 5, InputWeight = 500m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*后加单个大写字母*");
    }

    /// <summary>2026-12-16：拆分来源行必须是指向原批次的单一「编号拆分」行。</summary>
    [Fact]
    public async Task SplitBatchAsync_来源不是原批次_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-OWN", "HN-OWN", 10, 1000);
        var other = await SeedSourceBatchAsync(ctx, "SRC-OTHER", "HN-OTHER", 10, 1000);

        var act = async () => await svc.SplitBatchAsync(src.Id, new SplitBatchRequest
        {
            ProductionBatchNo = "SRC-OWNA",
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = other.Id, InputQuantity = 5, InputWeight = 500m }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*单一「编号拆分」行*");
    }

    /// <summary>
    /// 2026-12-16：拆分创建子批次与新建/编辑同口径校验 —— 断切倍率累乘必须等于制成倍数
    /// （此前拆分入口不校验，2602-068B 以制成倍数 4、生产模式断切倍率累乘 2 成功创建）。
    /// </summary>
    [Fact]
    public async Task SplitBatchAsync_断切倍率累乘与制成倍数不一致_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-CUT", "HN-CUT", 10, 1000);

        var act = async () => await svc.SplitBatchAsync(src.Id, new SplitBatchRequest
        {
            ProductionBatchNo = "SRC-CUTA",
            ProductionRatio = 4,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 5, InputWeight = 500m }
            },
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "Φ50×5", ColdDraw = 1, CuttingTreatment = 2 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*断切倍率累乘（2）*制成倍数（4）*");

        // 失败不落子批次
        (await ctx.ProductionBatches.CountAsync(b => b.ProductionBatchNo == "SRC-CUTA")).Should().Be(0);
    }

    /// <summary>2026-12-16：拆分保存成功后自动建议下一个未用字母（A 已用 → B）。</summary>
    [Fact]
    public async Task GetNextSplitBatchNoAsync_返回下一个未用字母()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-NEXT", "HN-NEXT", 10, 1000);
        await SeedSourceBatchAsync(ctx, "SRC-NEXTA", "HN-A", 1, 100);

        var next = await svc.GetNextSplitBatchNoAsync(src.Id);

        next.Should().Be("SRC-NEXTB");
    }

    /// <summary>2026-12-16：26 个字母全部用尽后无法继续拆分。</summary>
    [Fact]
    public async Task GetNextSplitBatchNoAsync_字母全部用尽_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-Z", "HN-Z", 10, 1000);
        for (var c = 'A'; c <= 'Z'; c++)
            await SeedSourceBatchAsync(ctx, "SRC-Z" + c, "HN-" + c, 1, 100);

        var act = async () => await svc.GetNextSplitBatchNoAsync(src.Id);

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*已全部使用*");
    }

    /// <summary>2026-12-16：拆分通知① —— 原批次不是「非工单」或不是「完成」状态时返回必须修正通知。</summary>
    [Fact]
    public async Task GetSplitAlertsAsync_原批次非非工单或非完成状态_返回通知()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-ALERT1", "HN-ALERT1", 10, 1000);
        src.WorkOrderNo = "WO-ALERT1"; // 非「非工单」
        await ctx.SaveChangesAsync();
        var child = await SeedSourceBatchAsync(ctx, "SRC-ALERT1A", "HN-A1", 10, 1000);
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = child.Id,
            SourceType = BatchInputType.SplitFromNumber,
            SourceProductionBatchId = src.Id,
            InputQuantity = 10,
            InputWeight = 1000m
        });
        await ctx.SaveChangesAsync();

        var alerts = await svc.GetSplitAlertsAsync();

        var alert = alerts.Should().ContainSingle(a => a.ProductionBatchId == src.Id).Subject;
        alert.ProductionBatchNo.Should().Be("SRC-ALERT1");
        alert.OriginalWeight.Should().Be(1000m);
        alert.SplitCount.Should().Be(1);
        alert.SplitWeight.Should().Be(1000m);
        alert.MustBeNotWorkOrderAndCompleted.Should().BeTrue();
        alert.QuantitySuspicious.Should().BeFalse();
    }

    /// <summary>2026-12-16：拆分通知② —— 直接子批次重量合计 Z &gt; X*1.1 或 Z &lt; X*0.8 时返回数量存疑通知。</summary>
    [Fact]
    public async Task GetSplitAlertsAsync_拆分重量超出1_1倍或低于0_8倍_返回数量存疑通知()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var srcOver = await SeedSourceBatchAsync(ctx, "SRC-OVER1", "HN-O1", 10, 1000);
        var srcUnder = await SeedSourceBatchAsync(ctx, "SRC-UNDER1", "HN-U1", 10, 1000);

        var overChild = await SeedSourceBatchAsync(ctx, "SRC-OVER1A", "HN-OA", 10, 1101);
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = overChild.Id,
            SourceType = BatchInputType.SplitFromNumber,
            SourceProductionBatchId = srcOver.Id,
            InputQuantity = 10,
            InputWeight = 1101m
        });
        var underChild = await SeedSourceBatchAsync(ctx, "SRC-UNDER1A", "HN-UA", 10, 799);
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = underChild.Id,
            SourceType = BatchInputType.SplitFromNumber,
            SourceProductionBatchId = srcUnder.Id,
            InputQuantity = 10,
            InputWeight = 799m
        });
        await ctx.SaveChangesAsync();

        var alerts = await svc.GetSplitAlertsAsync();

        var a1 = alerts.Should().ContainSingle(a => a.ProductionBatchId == srcOver.Id).Subject;
        a1.QuantitySuspicious.Should().BeTrue();
        a1.MustBeNotWorkOrderAndCompleted.Should().BeFalse();
        a1.SplitWeight.Should().Be(1101m);

        var a2 = alerts.Should().ContainSingle(a => a.ProductionBatchId == srcUnder.Id).Subject;
        a2.QuantitySuspicious.Should().BeTrue();
        a2.MustBeNotWorkOrderAndCompleted.Should().BeFalse();
        a2.SplitWeight.Should().Be(799m);
    }

    /// <summary>2026-12-16：拆分通知 —— 原批次为「非工单」+「完成」且 Z 在 [0.8X, 1.1X] 内时不返回通知。</summary>
    [Fact]
    public async Task GetSplitAlertsAsync_合规拆分_不返回通知()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var src = await SeedSourceBatchAsync(ctx, "SRC-OK1", "HN-OK1", 10, 1000);
        var c1 = await SeedSourceBatchAsync(ctx, "SRC-OK1A", "HN-OKA", 5, 500);
        var c2 = await SeedSourceBatchAsync(ctx, "SRC-OK1B", "HN-OKB", 5, 500);
        ctx.ProductionBatchInventories.AddRange(
            new ProductionBatchInventory { ProductionBatchId = c1.Id, SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 5, InputWeight = 500m },
            new ProductionBatchInventory { ProductionBatchId = c2.Id, SourceType = BatchInputType.SplitFromNumber, SourceProductionBatchId = src.Id, InputQuantity = 5, InputWeight = 500m });
        await ctx.SaveChangesAsync();

        var alerts = await svc.GetSplitAlertsAsync();

        alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByIdAsync_合并投料明细_快照优先_仓库修改不影响展示()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var ib = await SeedSnapshotInventoryBatchAsync(ctx);
        var outbound = await SeedProductionPickOutboundAsync(ctx, ib, 10, 1000m);
        var result = await svc.CreateAsync(CreateBatchRequestWithSource(ib.Id, outbound.Id));

        // 创建后修改库存批次字段（模拟仓库侧后续变更）
        ib.PlantGrade = "CHANGED-GRADE";
        ib.InventoryBatchNo = "CK-SNAP-CHANGED";
        ib.Specification = "999*9";
        await ctx.SaveChangesAsync();

        // 合并投料明细应展示创建时的快照值，而非实时 JOIN 后的当前仓库值
        var detail = await svc.GetByIdAsync(result.Id);
        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.InventoryBatchNo.Should().Be("CK-SNAP-1");
        item.PlantGrade.Should().Be("Q345B");
        item.Specification.Should().Be("219*8");
    }

    [Fact]
    public async Task GetByIdAsync_合并投料明细_历史数据快照为空_兜底回退实时JOIN()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var ib = await SeedSnapshotInventoryBatchAsync(ctx, batchNo: "CK-SNAP-HIST");
        var batch = await SeedBatchViaDirectAsync(ctx, batchNo: "B-SNAP-HIST");

        // 手动插入关联（快照字段为空 = 模拟迁移前历史数据）
        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = batch.Id,
            InventoryBatchId = ib.Id,
            OutboundRecordId = null,
            InputQuantity = 5,
            InputWeight = 500m
        });
        await ctx.SaveChangesAsync();

        var detail = await svc.GetByIdAsync(batch.Id);
        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.InventoryBatchNo.Should().Be("CK-SNAP-HIST");
        item.PlantGrade.Should().Be("Q345B");
        item.WarehouseName.Should().Be("原料仓库");
        item.InputQuantity.Should().Be(5);
    }

    // ========== P4 对外加工投料（两段式：来料区先「对外料投产」出库，建批反向引用出库记录，整笔一对一） ==========

    /// <summary>
    /// 种一条对外加工库台账「来料区」来料 + 一条已手工开出的「对外料投产」出库记录（结余按出库量扣减）。
    /// 建批时反向引用该出库记录，不再二次扣减/新建。
    /// </summary>
    private static async Task<(int BatchId, int RecordId)> SeedEntrustedRawIssueAsync(
        AppDbContext ctx, string batchNo, int totalQty, decimal totalWeight, int issueQty, decimal issueWeight,
        string orderNo = "JG-0001", int sequence = 1)
    {
        var eb = new MES.Data.Entities.Materials.EntrustedInventoryBatch
        {
            EntrustedBatchNo = batchNo,
            Stage = EntrustedInventoryStage.Raw,
            CustomerId = 1,
            CustomerName = "委托客户A",
            OrderNo = orderNo,
            Sequence = sequence,
            MaterialForm = MaterialForm.RoughTube,
            PlantGrade = "Q345B",
            Specification = "219*8",
            InitialQuantity = totalQty,
            InitialWeight = totalWeight,
            RemainingQuantity = totalQty - issueQty,
            RemainingWeight = totalWeight - issueWeight,
            InboundDate = DateTime.Today
        };
        ctx.EntrustedInventoryBatches.Add(eb);
        await ctx.SaveChangesAsync();

        var rec = new MES.Data.Entities.Materials.EntrustedOutboundRecord
        {
            EntrustedInventoryBatchId = eb.Id,
            OutboundType = EntrustedOutboundType.RawIssue,
            OrderNo = "JG-0001",
            OutboundQuantity = issueQty,
            OutboundWeight = issueWeight,
            OutboundDate = DateTime.Today
        };
        ctx.EntrustedOutboundRecords.Add(rec);
        await ctx.SaveChangesAsync();
        return (eb.Id, rec.Id);
    }

    /// <summary>对外加工批次开卡请求（非工单口径，来料来源为「对外料投产」出库记录，整笔一对一）</summary>
    private static CreateProductionBatchRequest CreateExternalProcessingRequest(
        int entrustedOutboundRecordId, int qty, decimal weight)
    {
        return new CreateProductionBatchRequest
        {
            ProductionType = ProductionType.ExternalProcessing,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "Q345B",
            Specification = "219*8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            ProductionRatio = 1,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new()
                {
                    SourceType = BatchInputType.EntrustedProcessing,
                    EntrustedOutboundRecordId = entrustedOutboundRecordId,
                    InputQuantity = qty,
                    InputWeight = weight
                }
            }
        };
    }

    [Fact]
    public async Task CreateAsync_对外加工投料_反向引用出库记录_不扣减结余_投料类型为对外加工()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var (batchId, recordId) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-1", 50, 5000m, 10, 1000m);
        var request = CreateExternalProcessingRequest(recordId, 10, 1000m);

        var result = await svc.CreateAsync(request);

        var detail = await svc.GetByIdAsync(result.Id);
        detail.InputType.Should().Be(BatchInputType.EntrustedProcessing);
        detail.WorkOrderNo.Should().Be("非工单");
        // 加工单号由投料（台账 OrderNo + Sequence）自动带出，与工单号并列
        detail.ProcessingOrderNo.Should().Be("JG-0001-01");

        var item = detail.SourceItems.Should().ContainSingle().Subject;
        item.SourceType.Should().Be(BatchInputType.EntrustedProcessing);
        item.EntrustedInventoryBatchId.Should().Be(batchId);
        item.EntrustedOutboundRecordId.Should().Be(recordId);
        item.InventoryBatchNo.Should().Be("DW-RAW-1");
        item.PlantGrade.Should().Be("Q345B");
        item.Specification.Should().Be("219*8");
        item.InputQuantity.Should().Be(10);
        item.InputWeight.Should().Be(1000m);
        // 对外加工来料不属内部仓库，明细「仓库」列固定标注「对外加工库-来料区」（不落空）
        item.WarehouseName.Should().Be("对外加工库-来料区");

        // 两段式：建批只引用出库记录，不再二次扣减结余（结余停在手工出库后的 40/4000）
        var freshEb = await ctx.EntrustedInventoryBatches.AsNoTracking().FirstAsync(x => x.Id == batchId);
        freshEb.RemainingQuantity.Should().Be(40);
        freshEb.RemainingWeight.Should().Be(4000m);

        // 出库记录保留（仍 1 条、数值不变，未新建）
        var issues = await ctx.EntrustedOutboundRecords.AsNoTracking()
            .Where(r => r.EntrustedInventoryBatchId == batchId && r.OutboundType == EntrustedOutboundType.RawIssue)
            .ToListAsync();
        issues.Should().ContainSingle();
        issues[0].Id.Should().Be(recordId);
        issues[0].OutboundQuantity.Should().Be(10);
        issues[0].OutboundWeight.Should().Be(1000m);
    }

    [Fact]
    public async Task CreateAsync_对外加工批次_制造物品为备料_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var (_, recordId) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-1", 50, 5000m, 10, 1000m);
        var request = CreateExternalProcessingRequest(recordId, 10, 1000m);
        request.ManufacturingItem = OrderMatch.Stock;

        var act = () => svc.CreateAsync(request);

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*备料*");
    }

    [Fact]
    public async Task CreateAsync_对外加工投料_同批次合并不同加工单号来料_抛业务异常()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 两笔来料分属不同加工单（JG-0001-01 / JG-0001-02）
        var (_, rec1) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-A", 50, 5000m, 10, 1000m, "JG-0001", 1);
        var (_, rec2) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-B", 50, 5000m, 10, 1000m, "JG-0001", 2);

        var request = new CreateProductionBatchRequest
        {
            ProductionType = ProductionType.ExternalProcessing,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "Q345B",
            Specification = "219*8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            ProductionRatio = 1,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new() { SourceType = BatchInputType.EntrustedProcessing, EntrustedOutboundRecordId = rec1, InputQuantity = 10, InputWeight = 1000m },
                new() { SourceType = BatchInputType.EntrustedProcessing, EntrustedOutboundRecordId = rec2, InputQuantity = 10, InputWeight = 1000m }
            }
        };

        var act = () => svc.CreateAsync(request);
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*不能合并多个加工单的来料*");
    }

    [Fact]
    public async Task UpdateAsync_对外加工投料_替换为另一张出库记录_只解链不回退结余()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var (batchId1, record1) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-2", 50, 5000m, 10, 1000m);
        var created = await svc.CreateAsync(CreateExternalProcessingRequest(record1, 10, 1000m));
        var before = await svc.GetByIdAsync(created.Id);

        // 替换来源：改用另一张「对外料投产」出库记录（整笔一对一）
        var (_, record2) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-2b", 100, 10000m, 20, 2000m);

        await svc.UpdateAsync(created.Id, new UpdateProductionBatchRequest
        {
            ProductionType = ProductionType.ExternalProcessing,
            ManufacturingItem = OrderMatch.Order,
            RowVersion = before.RowVersion,
            SourceItems = new List<SourceBatchItemRequest>
            {
                new()
                {
                    SourceType = BatchInputType.EntrustedProcessing,
                    EntrustedOutboundRecordId = record2,
                    InputQuantity = 20,
                    InputWeight = 2000m
                }
            }
        });

        var after = await svc.GetByIdAsync(created.Id);
        after.SourceItems.Should().ContainSingle().Which.EntrustedOutboundRecordId.Should().Be(record2);

        // 替换来源只解链，不回退旧出库记录对应的结余（批次1 结余仍停在手工出库后的 40/4000）
        var freshEb1 = await ctx.EntrustedInventoryBatches.AsNoTracking().FirstAsync(x => x.Id == batchId1);
        freshEb1.RemainingQuantity.Should().Be(40);
        freshEb1.RemainingWeight.Should().Be(4000m);

        // 两张出库记录均保留（旧记录不删除）
        (await ctx.EntrustedOutboundRecords.AsNoTracking().CountAsync()).Should().Be(2);
        // 旧记录已解链，可再次被领用
        (await ctx.ProductionBatchInventories.AsNoTracking().AnyAsync(p => p.EntrustedOutboundRecordId == record1)).Should().BeFalse();
        // 新记录已被引用
        (await ctx.ProductionBatchInventories.AsNoTracking().AnyAsync(p => p.EntrustedOutboundRecordId == record2)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteAsync_对外加工投料_只解链_不回退结余_不删除出库记录()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var (batchId, recordId) = await SeedEntrustedRawIssueAsync(ctx, "DW-RAW-3", 50, 5000m, 10, 1000m);
        var created = await svc.CreateAsync(CreateExternalProcessingRequest(recordId, 10, 1000m));

        await svc.DeleteAsync(created.Id);

        // 两段式：删批只解链，不回退结余（结余停在手工出库后的 40/4000）
        var freshEb = await ctx.EntrustedInventoryBatches.AsNoTracking().FirstAsync(x => x.Id == batchId);
        freshEb.RemainingQuantity.Should().Be(40);
        freshEb.RemainingWeight.Should().Be(4000m);

        // 出库记录保留
        var issues = await ctx.EntrustedOutboundRecords.AsNoTracking()
            .Where(r => r.EntrustedInventoryBatchId == batchId && r.OutboundType == EntrustedOutboundType.RawIssue)
            .ToListAsync();
        issues.Should().ContainSingle();

        // 已解链，可再次被领用
        (await ctx.ProductionBatchInventories.AsNoTracking().AnyAsync(p => p.EntrustedOutboundRecordId == recordId)).Should().BeFalse();
    }

    // ========== 流转判定 ComputeFlowJudgment ==========

    /// <summary>
    /// 反射调用 private static ComputeFlowJudgment（纯内存判定，返回 (判定, 判定原因)）
    /// </summary>
    private static (string Judgment, string? Reason) InvokeComputeFlowJudgment(
        (int Seq, DateTime Date)[] seqRecords,
        DateTime? inboundDate,
        (int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)[]? modes = null)
    {
        var method = typeof(BatchService).GetMethod("ComputeFlowJudgment", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        return ((string Judgment, string? Reason))method.Invoke(null, new object?[] { seqRecords, inboundDate, modes })!;
    }

    /// <summary>生产模式元组数组辅助（显式目标类型，避免 null 字面量导致隐式数组推断失败）</summary>
    private static (int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)[] Modes(
        params (int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)[] modes)
        => modes;

    public static TheoryData<(int Seq, DateTime Date)[], DateTime?, (int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)[]?, string, string?> FlowJudgmentCases => new()
    {
        // ===== 正常 =====
        { Array.Empty<(int, DateTime)>(), null, null, "Normal", null },                                              // 未产
        { Array.Empty<(int, DateTime)>(), new DateTime(2026, 8, 20), null, "Normal", null },                        // 仅仓库入库（终点覆盖，无模式记录不触发模式规则）
        { new[] { (1, new DateTime(2026, 8, 10)) }, null, null, "Normal", null },                                   // 单点记录，位置=全量max
        { new[] { (1, new DateTime(2026, 8, 10)), (2, new DateTime(2026, 8, 10)), (3, new DateTime(2026, 8, 11)) }, null, null, "Normal", null }, // 完整连续，位置=全量max
        { new[] { (1, new DateTime(2026, 8, 10)), (2, new DateTime(2026, 8, 11)) }, new DateTime(2026, 8, 12), null, "Normal", null },               // 已入库终点，入库日期最新
        { new[] { (1, new DateTime(2026, 8, 10, 8, 0, 0)), (2, new DateTime(2026, 8, 10, 17, 30, 0)) }, null, null, "Normal", null },  // 同日不同时刻：按日比较视为一致
        { new[] { (1, new DateTime(2026, 8, 10, 9, 0, 0)), (2, new DateTime(2026, 8, 11, 16, 0, 0)) }, new DateTime(2026, 8, 11, 8, 0, 0), null, "Normal", null }, // 入库与末工段同日、时刻更早：按日比较视为一致

        // ===== 正常（生产模式级规则 2/3 不触发）=====
        { new[] { (1, new DateTime(2026, 8, 10)) }, null, Modes((1, true, false, "冷拔", null), (2, false, false, "冷轧60", null)), "Normal", null }, // 仅首模式已执行、后续未开始 → 不跳档
        { new[] { (1, new DateTime(2026, 8, 10)), (2, new DateTime(2026, 8, 10)) }, null, Modes((1, true, false, "冷拔", null), (2, true, false, "冷轧60", null)), "Normal", null }, // 模式顺序完整
        { new[] { (2, new DateTime(2026, 8, 10)) }, null, Modes((2, true, false, "冷拔", null), (2, false, false, null, null)), "Normal", null }, // 并列序号（异常存量）不互相前置
        { new[] { (1, new DateTime(2026, 8, 10)) }, null, Modes((1, false, false, "冷拔", null)), "Normal", null }, // 无执行记录的模式不报主工段缺失

        // ===== 疑问（规则1：日期错位）=====
        { new[] { (1, new DateTime(2026, 8, 15)), (2, new DateTime(2026, 8, 10)) }, null, null, "Doubt",
            "日期错位：进度位置日期 2026-08-10 早于最晚记录日期 2026-08-15" },  // 低序晚录：位置(seq2=8-10) ≠ 全量max(8-15)
        { new[] { (1, new DateTime(2026, 8, 15)), (2, new DateTime(2026, 8, 10)) }, new DateTime(2026, 8, 12), null, "Doubt",
            "日期错位：进度位置日期 2026-08-12 早于最晚记录日期 2026-08-15" }, // 入库后低序晚录：位置=入库(8-12)，全量max(8-15)

        // ===== 疑问（生产模式级规则 2：跳生产模式）=====
        { new[] { (1, new DateTime(2026, 8, 10)), (3, new DateTime(2026, 8, 11)) }, null, Modes((1, true, false, "冷拔", null), (2, false, false, "冷轧60", null), (3, true, false, "冷轧30", null)), "Doubt",
            "跳生产模式：第2道「冷轧60」未执行" }, // 模式2未执行、模式3已执行
        { new[] { (2, new DateTime(2026, 8, 10)) }, null, Modes((1, false, false, "冷拔", null), (2, true, false, "冷轧60", null)), "Doubt",
            "跳生产模式：第1道「冷拔」未执行" }, // 跳首模式：模式1未执行、模式2已执行
        { new[] { (1, new DateTime(2026, 8, 10)), (3, new DateTime(2026, 8, 11)) }, new DateTime(2026, 8, 12), Modes((1, true, false, "冷拔", null), (2, false, false, "冷轧60", null), (3, true, false, "冷轧30", null)), "Doubt",
            "跳生产模式：第2道「冷轧60」未执行" }, // 已入库仍跳模式

        // ===== 疑问（生产模式级规则 3：变形类无主工段）=====
        { new[] { (1, new DateTime(2026, 8, 10)) }, null, Modes((1, true, true, "冷拔", "冷拔")), "Doubt",
            "变形类无主工段：第1道「冷拔」缺「冷拔」记录" }, // 模式有执行记录、但主工段无生产记录/委外覆盖
        { new[] { (1, new DateTime(2026, 8, 10)), (2, new DateTime(2026, 8, 10)) }, null, Modes((1, true, true, "冷拔", "冷拔"), (2, true, true, "冷轧60", "冷轧")), "Doubt",
            "变形类无主工段：第1道「冷拔」缺「冷拔」记录、第2道「冷轧60」缺「冷轧」记录" }, // 多个模式同时缺主工段

        // ===== 疑问（多规则并发：原因以「；」拼接）=====
        { new[] { (1, new DateTime(2026, 8, 15)), (2, new DateTime(2026, 8, 10)), (3, new DateTime(2026, 8, 11)) }, null, Modes((1, true, false, "冷拔", null), (2, false, false, "冷轧60", null), (3, true, false, "冷轧30", null)), "Doubt",
            "日期错位：进度位置日期 2026-08-11 早于最晚记录日期 2026-08-15；跳生产模式：第2道「冷轧60」未执行" }
    };

    [Theory]
    [MemberData(nameof(FlowJudgmentCases))]
    public void ComputeFlowJudgment_正常疑问判定(
        (int Seq, DateTime Date)[] seqRecords,
        DateTime? inboundDate,
        (int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)[]? modes,
        string expected,
        string? expectedReason)
    {
        var (judgment, reason) = InvokeComputeFlowJudgment(seqRecords, inboundDate, modes);
        judgment.Should().Be(expected);
        reason.Should().Be(expectedReason);
    }

    // ========== 流转判定 排序/筛选（GetPagedAsync 内存路径） ==========

    /// <summary>创建简单批次（无生产记录=未产=正常），返回 DTO（含 Id）</summary>
    private static async Task<ProductionBatchListDto> CreateSimpleFlowBatchAsync(BatchService svc, string tagNo)
    {
        return await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = tagNo,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100
        });
    }

    /// <summary>给批次注入低序晚录生产记录（seq2 08-10 &lt; seq1 08-15 → 位置日期 ≠ 全量max → 疑问）</summary>
    private static async Task SeedDoubtRecordsAsync(AppDbContext ctx, int batchId)
    {
        ctx.ProductionRecords.AddRange(
            new ProductionRecord { ProductionBatchId = batchId, ProcessGroupId = 1, ProcessName = "Test", SectionName = "Test", SequenceNumber = 1, ExecDate = new DateTime(2026, 8, 15) },
            new ProductionRecord { ProductionBatchId = batchId, ProcessGroupId = 1, ProcessName = "Test", SectionName = "Test", SequenceNumber = 2, ExecDate = new DateTime(2026, 8, 10) });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetPagedAsync_FlowJudgment筛选_只返回匹配判定()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var normal = await CreateSimpleFlowBatchAsync(svc, "FLOW-NORMAL");
        var doubt = await CreateSimpleFlowBatchAsync(svc, "FLOW-DOUBT");
        await SeedDoubtRecordsAsync(ctx, doubt.Id);

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            Filters = new List<FilterDescriptor>
            {
                new() { Field = "FlowJudgment", Operator = "in", Values = new List<string> { "Doubt" } }
            }
        });

        result.Items.Should().HaveCount(1);
        result.TotalCount.Should().Be(1);
        result.Items.Should().ContainSingle(i => i.TagNo == "FLOW-DOUBT");
        result.Items.Single().FlowJudgment.Should().Be("Doubt");
    }

    [Fact]
    public async Task GetPagedAsync_FlowJudgment排序_疑问在前()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var normal = await CreateSimpleFlowBatchAsync(svc, "FLOW-NORMAL");
        var doubt = await CreateSimpleFlowBatchAsync(svc, "FLOW-DOUBT");
        await SeedDoubtRecordsAsync(ctx, doubt.Id);

        var result = await svc.GetPagedAsync(new BatchQueryParams
        {
            PageIndex = 1,
            PageSize = 20,
            SortBy = "FlowJudgment",
            IsDescending = false
        });

        // 升序：疑问(0)在前，正常(1)在后
        result.Items.Should().NotBeEmpty();
        result.Items.Should().Contain(i => i.TagNo == "FLOW-NORMAL");
        result.Items.Should().Contain(i => i.TagNo == "FLOW-DOUBT");
        result.Items.First().TagNo.Should().Be("FLOW-DOUBT");
        result.Items.Last().TagNo.Should().Be("FLOW-NORMAL");
    }

    // ========== 强制完成：四派生字段一律显示「正常」 ==========

    /// <summary>创建带工单批次并制造异常底数（疑问记录 + 库内支数均衡疑问 / 存疑数量不符），返回批次 DTO</summary>
    private async Task<ProductionBatchListDto> SeedAbnormalBatchAsync(AppDbContext ctx, BatchService svc, string tagNo)
    {
        var workOrderNo = await SeedWorkOrderAsync(ctx);
        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = workOrderNo,
            TagNo = tagNo,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            SettlementMethod = SettlementMethod.Theoretical,
            StandardCode = "GB/T 8163",
            TechnicalRequirements = RequirementType.Normal
        });
        await SeedDoubtRecordsAsync(ctx, batch.Id);

        var entity = await ctx.ProductionBatches.FirstAsync(b => b.Id == batch.Id);
        entity.QuantityBalance = BatchQuantityBalanceStatus.Doubt;
        entity.CutDoubt = CutDoubtType.QuantityMismatch;
        await ctx.SaveChangesAsync();
        return batch;
    }

    [Fact]
    public async Task GetPagedAsync_强制完成批次_四派生字段均显示正常且库值不改写()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await SeedAbnormalBatchAsync(ctx, svc, "FORCE-NORMAL");

        var detail = await svc.GetByIdAsync(batch.Id);
        await svc.UpdateStatusAsync(batch.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.Completed,
            RowVersion = detail.RowVersion
        });

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20 });
        var item = result.Items.Single(i => i.Id == batch.Id);
        item.IsForceCompleted.Should().BeTrue();
        item.ExecutionMatch.Should().Be(ProductionFlowKeys.Normal);
        item.FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        item.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Normal);
        item.CutDoubt.Should().Be(CutDoubtType.Normal);

        // 详情 DTO 同口径
        var afterDetail = await svc.GetByIdAsync(batch.Id);
        afterDetail.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Normal);
        afterDetail.CutDoubt.Should().Be(CutDoubtType.Normal);

        // 库内原始值不被改写（释放强制完成后可恢复真实判定）
        var raw = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        raw.QuantityBalance.Should().Be(BatchQuantityBalanceStatus.Doubt);
        raw.CutDoubt.Should().Be(CutDoubtType.QuantityMismatch);
    }

    [Fact]
    public async Task GetPagedAsync_强制完成批次_异常值筛选不命中正常值筛选命中()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var batch = await SeedAbnormalBatchAsync(ctx, svc, "FORCE-FILTER");

        var detail = await svc.GetByIdAsync(batch.Id);
        await svc.UpdateStatusAsync(batch.Id, new UpdateBatchStatusRequest
        {
            Status = BatchStatus.Completed,
            RowVersion = detail.RowVersion
        });

        var abnormalFilters = new (string Field, string Value)[]
        {
            ("ExecutionMatch", "Error"),
            ("FlowJudgment", ProductionFlowKeys.Doubt),
            ("QuantityBalance", nameof(BatchQuantityBalanceStatus.Doubt)),
            ("CutDoubt", nameof(CutDoubtType.QuantityMismatch)),
        };
        foreach (var (field, value) in abnormalFilters)
        {
            var r = await svc.GetPagedAsync(new BatchQueryParams
            {
                PageIndex = 1,
                PageSize = 20,
                Filters = new List<FilterDescriptor>
                {
                    new() { Field = field, Operator = "in", Values = new List<string> { value } }
                }
            });
            r.Items.Should().NotContain(i => i.Id == batch.Id, $"{field}={value} 不应命中强制完成批次");
        }

        var normalFilters = new (string Field, string Value)[]
        {
            ("ExecutionMatch", ProductionFlowKeys.Normal),
            ("FlowJudgment", ProductionFlowKeys.Normal),
            ("QuantityBalance", nameof(BatchQuantityBalanceStatus.Normal)),
            ("CutDoubt", nameof(CutDoubtType.Normal)),
        };
        foreach (var (field, value) in normalFilters)
        {
            var r = await svc.GetPagedAsync(new BatchQueryParams
            {
                PageIndex = 1,
                PageSize = 20,
                Filters = new List<FilterDescriptor>
                {
                    new() { Field = field, Operator = "in", Values = new List<string> { value } }
                }
            });
            r.Items.Should().Contain(i => i.Id == batch.Id, $"{field}={value} 应命中强制完成批次");
        }
    }

    /// <summary>
    /// 委外区间展开：多工段委外 [工位3, 工位5] 应覆盖中间工位 3/4/5（加工贯穿区间全部工位）。
    /// 展开后位置日期落在截止工位 5 且与全量同日 → 正常（强制完成/Normal 时原因应为 null）。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_委外区间展开覆盖中间工位不再误判()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-OUT-RANGE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new()
                {
                    ProcessName = ProcessKeys.ColdDraw,
                    ManufacturingSpec = "219×8",
                    ColdDraw = 1,
                    EndCutting = 2,
                    InspectionSpare1 = 3,
                    InspectionSpare2 = 4,
                    Chamfering = 5
                }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);
        var date = new DateTime(2026, 8, 10);

        // 生产记录：工位 1、2 已完工
        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
                SectionName = SectionKeys.ColdDraw, SequenceNumber = 1, ExecDate = date
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
                SectionName = SectionKeys.EndCutting, SequenceNumber = 2, ExecDate = date
            });

        // 委外：工位 3 → 工位 5，同日发出、未回收
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            SectionName = SectionKeys.InspectionSpare1,
            SequenceNumber = 3,
            EndProcessGroupId = pg.Id,
            EndProcessName = pg.ProcessName,
            EndSectionName = SectionKeys.Chamfering,
            EndSequenceNumber = 5,
            IsInternal = false,
            OutsourceVendor = "测试单位",
            SendOutDate = date
        });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-OUT-RANGE" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        result.Items.Single().FlowJudgmentReason.Should().BeNull();
    }

    /// <summary>
    /// 规则2（生产模式不跳档，2026-12-27 取代原工段级 N-1/N-2 缺档）：
    /// 模式1/模式3有记录、模式2无任何记录 → 疑问（旧工段级规则只看全局工位号，隔模式跳档可漏检）。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_跳生产模式判疑问()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var date = new DateTime(2026, 8, 10);
        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-SKIP-MODE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1 },
                new() { ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219×8", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "219×8", ColdRolling = 1 }
            }
        });

        var pgs = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id)
            .OrderBy(p => p.SequenceNumber).ToListAsync();
        pgs.Should().HaveCount(3);

        // 模式1（冷拔）与模式3（冷轧30）有记录；模式2（冷轧60）空
        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pgs[0].Id, ProcessName = pgs[0].ProcessName,
                SectionName = SectionKeys.ColdDraw, SequenceNumber = 1, ExecDate = date
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pgs[2].Id, ProcessName = pgs[2].ProcessName,
                SectionName = SectionKeys.ColdRolling, SequenceNumber = 1, ExecDate = date
            });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-SKIP-MODE" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Doubt);
        result.Items.Single().FlowJudgmentReason.Should().Be("跳生产模式：第2道「60冷轧」未执行");
    }

    /// <summary>
    /// 规则3（变形类无主工段，2026-12-27）：冷拔类模式有记录（定尺工段）但主工段「冷拔」无生产记录/委外覆盖 → 疑问。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_变形类无主工段判疑问()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-NO-MAIN",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, EndCutting = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);

        // 只有「定尺」生产记录，缺主工段「冷拔」记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.EndCutting, SequenceNumber = 2, ExecDate = new DateTime(2026, 8, 10)
        });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-NO-MAIN" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Doubt);
        result.Items.Single().FlowJudgmentReason.Should().Be("变形类无主工段：第1道「冷拔」缺「冷拔」记录");
    }

    /// <summary>
    /// 规则3 反面：变形类模式主工段被委外覆盖时，不算「无主工段」→ 正常（与前置校验同口径）。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_变形类主工段被委外覆盖不判疑问()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-MAIN-OUT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, EndCutting = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);
        var date = new DateTime(2026, 8, 10);

        // 主工段「冷拔」由委外覆盖；定尺由生产记录完成
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.EndCutting, SequenceNumber = 2, ExecDate = date
        });
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            SectionName = SectionKeys.ColdDraw,
            SequenceNumber = 1,
            EndProcessGroupId = pg.Id,
            EndProcessName = pg.ProcessName,
            EndSectionName = SectionKeys.ColdDraw,
            EndSequenceNumber = 1,
            IsInternal = false,
            OutsourceVendor = "测试单位",
            SendOutDate = date
        });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-MAIN-OUT" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        result.Items.Single().FlowJudgmentReason.Should().BeNull();
    }

    /// <summary>
    /// 规则1 纳入成品包装（2026-12-27）：批次生产模式含「包装入库」工段时，
    /// 包装记录最晚包装日按该工位全局序号参与序号/日期比较 —— 包装晚于生产记录 → 位置日期与全量一致 → 正常。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_成品包装晚于生产记录不判日期错位()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-PACK-LATER",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, Packing = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);
        var saved = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch.Id);

        // 生产记录 08-10，包装记录 08-12（更晚）
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.ColdDraw, SequenceNumber = 1, ExecDate = new DateTime(2026, 8, 10)
        });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261227-001",
            PackagingDate = new DateTime(2026, 8, 12),
            ProductionBatchNo = saved.ProductionBatchNo,
            PackagingDestination = PackagingDestination.FinishedGoods,
            Weight = 100m
        });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-PACK-LATER" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        result.Items.Single().FlowJudgmentReason.Should().BeNull();
    }

    /// <summary>
    /// 规则1 纳入成品包装（2026-12-27）：包装记录最晚包装日早于生产记录 →
    /// 位置日期（包装工位日期）≠ 全量 max 日期 → 日期错位疑问。
    /// 同时覆盖「附加批次」命中口径（主批号非本批、附加批次「；」拆分含本批号）。
    /// </summary>
    [Fact]
    public async Task GetPagedAsync_FlowJudgment_成品包装早于生产记录判日期错位()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "FLOW-PACK-EARLY",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, Packing = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);
        var saved = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch.Id);

        // 生产记录 08-15，包装记录 08-10（更早）；包装记录主批号为其它批号，经附加批次命中
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.ColdDraw, SequenceNumber = 1, ExecDate = new DateTime(2026, 8, 15)
        });
        ctx.FinishedPackagingRecords.Add(new FinishedPackagingRecord
        {
            PackagingNo = "P261227-002",
            PackagingDate = new DateTime(2026, 8, 10),
            ProductionBatchNo = "FLOW-PACK-OTHER",
            AdditionalBatchNos = "FLOW-PACK-OTHER；" + saved.ProductionBatchNo,
            PackagingDestination = PackagingDestination.FinishedGoods,
            Weight = 100m
        });
        await ctx.SaveChangesAsync();

        var result = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "FLOW-PACK-EARLY" });

        result.Items.Should().ContainSingle();
        result.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Doubt);
        result.Items.Single().FlowJudgmentReason.Should().Be("日期错位：进度位置日期 2026-08-10 早于最晚记录日期 2026-08-15");
    }

    // ========== 流转判定虚拟补账（规则2 缺生产模式 / 规则3 变形类无主工段） ==========

    /// <summary>
    /// 虚拟补账 规则2（缺生产模式，变形类）：缺失模式直接补主工段（即使主工段不是该模式第 1 个工段），
    /// 日期 = 批次开卡日期；预演不写库，执行写库（Remark="虚拟补账"、DataSource=MANUAL、Operator="系统"），
    /// 只补内部生产记录（不补工段委外）；执行后流转判定恢复正常、再次预演为空（幂等）。
    /// </summary>
    [Fact]
    public async Task VirtualBackfillFlowJudgmentAsync_缺生产模式_变形类补主工段并按开卡日期()
    {
        var ctx = CreateDbContext();
        var prodRecordMock = new Mock<IProductionRecordService>();
        var workOrderExecMock = new Mock<IWorkOrderExecutionService>();
        var listSummaryMock = new Mock<IWorkOrderListSummaryRefreshService>();
        var svc = CreateService(ctx, prodRecordMock, workOrderExecMock, listSummaryMock: listSummaryMock);

        var openingDate = new DateTime(2026, 8, 5);
        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "BACKFILL-SKIP-DEFORM",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            OpeningDate = openingDate,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 缺失模式（变形类冷拔）：主工段「冷拔」故意排第 2 位，验证补主工段而非第 1 个工段
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", EndCutting = 1, ColdDraw = 2 },
                new() { ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219×8", ColdRolling = 1 },
                new() { ProcessName = ProcessKeys.ColdRoll30, ManufacturingSpec = "219×8", ColdRolling = 1 }
            }
        });

        var pgs = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id)
            .OrderBy(p => p.SequenceNumber).ToListAsync();
        pgs.Should().HaveCount(3);
        var saved = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch.Id);

        // 模式2、模式3 有记录（08-10）；模式1（冷拔）无任何记录
        var execDate = new DateTime(2026, 8, 10);
        ctx.ProductionRecords.AddRange(
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pgs[1].Id, ProcessName = pgs[1].ProcessName,
                SectionName = SectionKeys.ColdRolling, SequenceNumber = 1, ExecDate = execDate
            },
            new ProductionRecord
            {
                ProductionBatchId = batch.Id, ProcessGroupId = pgs[2].Id, ProcessName = pgs[2].ProcessName,
                SectionName = SectionKeys.ColdRolling, SequenceNumber = 1, ExecDate = execDate
            });
        await ctx.SaveChangesAsync();

        // 预演：返回候选但不写库
        var preview = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        preview.DryRun.Should().BeTrue();
        preview.InsertedCount.Should().Be(0);
        preview.Items.Should().ContainSingle();
        var item = preview.Items.Single();
        item.ProductionBatchId.Should().Be(batch.Id);
        item.ProductionBatchNo.Should().Be(saved.ProductionBatchNo);
        item.ProcessGroupId.Should().Be(pgs[0].Id);
        item.ModeSequence.Should().Be(1);
        item.ProcessName.Should().Be("冷拔");
        item.ReasonType.Should().Be("缺生产模式");
        item.SectionName.Should().Be(SectionKeys.ColdDraw);
        item.SectionNameDisplay.Should().Be("冷拔");
        item.SequenceNumber.Should().Be(2);
        item.ExecDate.Should().Be(openingDate.Date);
        item.Quantity.Should().Be(100);
        item.Weight.Should().Be(1200m);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == batch.Id)).Should().Be(2);

        // 执行
        var executed = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: false);
        executed.DryRun.Should().BeFalse();
        executed.InsertedCount.Should().Be(1);
        executed.Items.Should().HaveCount(1);
        executed.Warnings.Should().BeEmpty();

        var inserted = await ctx.ProductionRecords.SingleAsync(r => r.Remark == "虚拟补账");
        inserted.ProductionBatchId.Should().Be(batch.Id);
        inserted.ProcessGroupId.Should().Be(pgs[0].Id);
        inserted.ProcessName.Should().Be(pgs[0].ProcessName);
        inserted.ManufacturingSpec.Should().Be("219×8");
        inserted.SectionName.Should().Be(SectionKeys.ColdDraw);
        inserted.SequenceNumber.Should().Be(2);
        inserted.ExecDate.Should().Be(openingDate.Date);
        inserted.Quantity.Should().Be(100);
        inserted.Weight.Should().Be(1200m);
        inserted.ProductStatus.Should().Be(ProductStatuses.Finished);
        inserted.ProductionBatchNo.Should().Be(saved.ProductionBatchNo);
        inserted.TagNo.Should().Be("BACKFILL-SKIP-DEFORM");
        inserted.PlantGrade.Should().Be("20#");
        inserted.DataSource.Should().Be(DataSourceKeys.Manual);
        inserted.Operator.Should().Be("系统");
        inserted.EquipmentName.Should().BeNull();
        inserted.Shift.Should().BeNull();

        // 只补内部生产记录，不补工段委外
        (await ctx.SectionOutsources.CountAsync(o => o.ProductionBatchId == batch.Id)).Should().Be(0);

        // 刷新链路：批次跟踪字段 + 工单执行读模型 + 用料计划总览
        prodRecordMock.Verify(x => x.BatchUpdateBatchTrackingAsync(
            It.Is<ICollection<int>>(ids => ids.Contains(batch.Id))), Times.Once);
        workOrderExecMock.Verify(x => x.RefreshAllAsync(), Times.Once);
        listSummaryMock.Verify(x => x.RefreshAllAsync(), Times.Once);

        // 执行后流转判定恢复正常；再次预演为空（幂等）
        var paged = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "BACKFILL-SKIP-DEFORM" });
        paged.Items.Should().ContainSingle();
        paged.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        paged.Items.Single().FlowJudgmentReason.Should().BeNull();

        var second = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        second.Items.Should().BeEmpty();
    }

    /// <summary>
    /// 虚拟补账 规则2（缺生产模式，非变形类）：补该生产模式第 1 个工段（按工段序号升序），日期 = 开卡日期。
    /// </summary>
    [Fact]
    public async Task VirtualBackfillFlowJudgmentAsync_缺生产模式_非变形类补第1个工段()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var openingDate = new DateTime(2026, 8, 6);
        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "BACKFILL-SKIP-NORMAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            OpeningDate = openingDate,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                // 荒管处理在测试配置中无主工段映射（非变形类），含两个工段：去油(1) / 外抛(2)
                new() { ProcessName = ProcessKeys.RoughTubeProcessing, ManufacturingSpec = "219×8", Degrease = 1, OuterPolish = 2 },
                new() { ProcessName = ProcessKeys.ColdRoll60, ManufacturingSpec = "219×8", ColdRolling = 1 }
            }
        });

        var pgs = await ctx.ProcessGroups.Where(p => p.ProductionBatchId == batch.Id)
            .OrderBy(p => p.SequenceNumber).ToListAsync();
        pgs.Should().HaveCount(2);

        // 模式2 有记录；模式1（荒管处理）无任何记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pgs[1].Id, ProcessName = pgs[1].ProcessName,
            SectionName = SectionKeys.ColdRolling, SequenceNumber = 1, ExecDate = new DateTime(2026, 8, 10)
        });
        await ctx.SaveChangesAsync();

        var preview = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        preview.Items.Should().ContainSingle();
        var item = preview.Items.Single();
        item.ProcessGroupId.Should().Be(pgs[0].Id);
        item.ProcessName.Should().Be("荒管处理");
        item.ReasonType.Should().Be("缺生产模式");
        item.SectionName.Should().Be(SectionKeys.Degrease);
        item.SectionNameDisplay.Should().Be("去油");
        item.SequenceNumber.Should().Be(1);
        item.ExecDate.Should().Be(openingDate.Date);
    }

    /// <summary>
    /// 虚拟补账 规则3（变形类无主工段）：补主工段生产记录，日期取「同一生产模式内主工段之后工段」的最近日期
    /// （不跨到后续生产模式）；执行后流转判定恢复正常、再次预演为空。
    /// </summary>
    [Fact]
    public async Task VirtualBackfillFlowJudgmentAsync_缺主工段_取同模式下游最近日期()
    {
        var ctx = CreateDbContext();
        var prodRecordMock = new Mock<IProductionRecordService>();
        var workOrderExecMock = new Mock<IWorkOrderExecutionService>();
        var svc = CreateService(ctx, prodRecordMock, workOrderExecMock);

        var openingDate = new DateTime(2026, 8, 5);
        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "BACKFILL-NO-MAIN",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            OpeningDate = openingDate,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, EndCutting = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);

        // 只有「定尺」生产记录（08-10），缺主工段「冷拔」记录
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.EndCutting, SequenceNumber = 2, ExecDate = new DateTime(2026, 8, 10)
        });
        await ctx.SaveChangesAsync();

        // 补账前判疑问
        var before = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "BACKFILL-NO-MAIN" });
        before.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Doubt);

        var preview = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        preview.Items.Should().ContainSingle();
        var item = preview.Items.Single();
        item.ReasonType.Should().Be("缺主工段");
        item.SectionName.Should().Be(SectionKeys.ColdDraw);
        item.SectionNameDisplay.Should().Be("冷拔");
        item.SequenceNumber.Should().Be(1);
        item.ExecDate.Should().Be(new DateTime(2026, 8, 10));
        item.ProcessName.Should().Be("冷拔");
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == batch.Id)).Should().Be(1);

        var executed = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: false);
        executed.InsertedCount.Should().Be(1);
        executed.Warnings.Should().BeEmpty();

        var inserted = await ctx.ProductionRecords.SingleAsync(r => r.Remark == "虚拟补账");
        inserted.SectionName.Should().Be(SectionKeys.ColdDraw);
        inserted.SequenceNumber.Should().Be(1);
        inserted.ExecDate.Should().Be(new DateTime(2026, 8, 10));
        (await ctx.SectionOutsources.CountAsync(o => o.ProductionBatchId == batch.Id)).Should().Be(0);

        var after = await svc.GetPagedAsync(new BatchQueryParams { PageIndex = 1, PageSize = 20, Keyword = "BACKFILL-NO-MAIN" });
        after.Items.Single().FlowJudgment.Should().Be(ProductionFlowKeys.Normal);
        after.Items.Single().FlowJudgmentReason.Should().BeNull();

        var second = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        second.Items.Should().BeEmpty();
    }

    /// <summary>
    /// 虚拟补账 规则3 日期回退：同模式内主工段之后无任何工段证据时，回退「同模式最大证据日期」。
    /// 构造：冷拔模式工段顺序 表检(1) → 冷拔(2)，仅有一条「表检」检验记录(08-08) → 补「冷拔」取 08-08。
    /// </summary>
    [Fact]
    public async Task VirtualBackfillFlowJudgmentAsync_缺主工段_无下游证据回退同模式最大证据日期()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "BACKFILL-NO-DOWNSTREAM",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            OpeningDate = new DateTime(2026, 8, 5),
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", Inspection = 1, ColdDraw = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);

        // 仅「表检」检验记录（08-08，主工段之前），无主工段生产记录、无下游工段证据
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = pg.ProcessName,
            ManufacturingSpec = pg.ManufacturingSpec,
            SectionName = SectionKeys.Inspection,
            SequenceNumber = 1,
            InspectionDate = new DateTime(2026, 8, 8),
            Quantity = 100,
            DefectTotalQuantity = 0
        });
        await ctx.SaveChangesAsync();

        var preview = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        preview.Items.Should().ContainSingle();
        var item = preview.Items.Single();
        item.ReasonType.Should().Be("缺主工段");
        item.SectionName.Should().Be(SectionKeys.ColdDraw);
        item.SequenceNumber.Should().Be(2);
        // 无下游证据 → 回退同模式最大证据日期（表检 08-08），而非开卡日期 08-05
        item.ExecDate.Should().Be(new DateTime(2026, 8, 8));
    }

    /// <summary>
    /// 虚拟补账 强制完成批次跳过：人控短路（流转判定视为正常、不产生任何补账候选、不写库）。
    /// </summary>
    [Fact]
    public async Task VirtualBackfillFlowJudgmentAsync_强制完成批次跳过()
    {
        var ctx = CreateDbContext();
        var prodRecordMock = new Mock<IProductionRecordService>();
        var svc = CreateService(ctx, prodRecordMock);

        var batch = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "BACKFILL-FORCE-DONE",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            OpeningDate = new DateTime(2026, 8, 5),
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = ProcessKeys.ColdDraw, ManufacturingSpec = "219×8", ColdDraw = 1, EndCutting = 2 }
            }
        });

        var pg = await ctx.ProcessGroups.SingleAsync(p => p.ProductionBatchId == batch.Id);
        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id, ProcessGroupId = pg.Id, ProcessName = pg.ProcessName,
            SectionName = SectionKeys.EndCutting, SequenceNumber = 2, ExecDate = new DateTime(2026, 8, 10)
        });
        var saved = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch.Id);
        saved.IsForceCompleted = true;
        await ctx.SaveChangesAsync();

        var preview = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: true);
        preview.Items.Should().BeEmpty();
        preview.Warnings.Should().BeEmpty();

        var executed = await svc.VirtualBackfillFlowJudgmentAsync(dryRun: false);
        executed.InsertedCount.Should().Be(0);
        (await ctx.ProductionRecords.CountAsync(r => r.ProductionBatchId == batch.Id)).Should().Be(1);
        prodRecordMock.Verify(x => x.BatchUpdateBatchTrackingAsync(It.IsAny<ICollection<int>>()), Times.Never);
    }

    #region 制造状态 / 制态附录 业务规则（CreateAsync）

    /// <summary>
    /// 构造一个可通过统一必填校验的请求（非工单路径），
    /// 仅用于「制造状态 / 制态附录」规则测试；调用方按用例改写物品/状态/附录。
    /// </summary>
    private static CreateProductionBatchRequest BuildRuleCheckRequest(OrderMatch item,
        DeliveryState? status, string? deliveryAppendix, string? mfgAppendix)
        => new()
        {
            WorkOrderNo = "非工单",
            TagNo = $"TAG-RULE-{Guid.NewGuid():N}".Substring(0, 20),
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = item,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            DeliveryState = DeliveryState.Hard,
            DeliveryStateAppendix = deliveryAppendix,
            ManufacturingStatus = status,
            ManufacturingStatusAppendix = mfgAppendix,
            LengthStatus = LengthStatus.NonFixed,
            TechnicalRequirements = RequirementType.Normal,
            PlantGrade = "304",
            Specification = "50×5",
            SourcePlantGrade = "304",
            SourceSpecification = "50×5",
            SourceLengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            InputWeight = 1200m,
            InputQuantity = 100,
        };

    [Fact]
    public async Task CreateAsync_订单成品_制造状态不等于交货状态_被拒()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Order, DeliveryState.SolutionAnnealedAndPickled, null, null));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单成品*制造状态必须等于交货状态*");
    }

    [Fact]
    public async Task CreateAsync_订单成品_制态附录不等于交态附录_被拒()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        // 制造状态=交货状态（Hard），但附录不等
        var act = () => svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Order, DeliveryState.Hard, "U型管", "盘管"));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*订单成品*制态附录必须等于交态附录*");
    }

    [Fact]
    public async Task CreateAsync_订单成品_状态与附录均相等_通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Order, DeliveryState.Hard, "U型管", "U型管"));

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAsync_订单成品_附录空对空_视为相等_通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Order, DeliveryState.Hard, null, ""));

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAsync_临界成品_状态与附录均相等_被拒()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Critical, DeliveryState.Hard, "U型管", "U型管"));

        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("*临界成品*不能同时等于*");
    }

    [Fact]
    public async Task CreateAsync_临界成品_仅制造状态不等_通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Critical, DeliveryState.SolutionAnnealedAndPickled, "U型管", "U型管"));

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAsync_临界成品_仅附录不等_通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Critical, DeliveryState.Hard, "U型管", "盘管"));

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task CreateAsync_备料_状态与附录均不等_不校验_通过()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.CreateAsync(
            BuildRuleCheckRequest(OrderMatch.Stock, DeliveryState.SolutionAnnealedAndPickled, "U型管", "盘管"));

        result.Should().NotBeNull();
    }

    #endregion

    #region 制造状态 / 制态附录 业务规则（SaveAllAsync）

    /// <summary>
    /// 回归（2026-12-09 真库批次 2612-0007）：编辑页是整单快照保存，
    /// 用户把「制态附录」清空为「（无）」并改为「临界成品」时，
    /// 旧逻辑用「?? 实体原值」把清空值复活成原附录 → 两维被误判为同时相等 → 无法保存。
    /// 修复后：附录以请求值为准，清空即生效，临界成品只要求「至少一维不等」。
    /// </summary>
    [Fact]
    public async Task SaveAllAsync_临界成品_清空制态附录_视为附录不等_保存成功且落空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var created = await svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-SAVE-CRIT",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            SettlementMethod = SettlementMethod.Theoretical,
            DeliveryState = DeliveryState.Hard,
            DeliveryStateAppendix = "U型管",
            ManufacturingStatus = DeliveryState.Hard,
            ManufacturingStatusAppendix = "U型管",
            LengthStatus = LengthStatus.NonFixed,
            TechnicalRequirements = RequirementType.Normal,
            PlantGrade = "304",
            Specification = "50×5",
            SourcePlantGrade = "304",
            SourceSpecification = "50×5",
            SourceLengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            InputWeight = 1200m,
            InputQuantity = 100,
        });

        var rowVersion = (await ctx.ProductionBatches.AsNoTracking()
            .SingleAsync(b => b.Id == created.Id)).RowVersion;

        // 制造物品改「临界成品」+ 制态附录清空（null），状态仍相等 → 附录不等即合法
        await svc.SaveAllAsync(created.Id, new SaveBatchRequest
        {
            RowVersion = rowVersion,
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Critical,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            DeliveryState = DeliveryState.Hard,
            DeliveryStateAppendix = "U型管",
            ManufacturingStatus = DeliveryState.Hard,
            ManufacturingStatusAppendix = null,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "304",
            SourceSpecification = "50×5",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
        });

        var saved = await ctx.ProductionBatches.AsNoTracking().SingleAsync(b => b.Id == created.Id);
        saved.ManufacturingItem.Should().Be(OrderMatch.Critical);
        saved.ManufacturingStatusAppendix.Should().BeNull();      // 清空必须落库，不能被复活
        saved.DeliveryStateAppendix.Should().Be("U型管");
    }

    #region 生产模式配置显示名双口径（2026-12-29）

    /// <summary>
    /// 2026-12-29：批次生产模式统一存配置显示名（如「成检」「拉机」），
    /// 成检唯一性 / 拉机禁冷轧 / 成检工段默认填充等判定必须兼容显示名，不能再只比英文 Key。
    /// </summary>
    private static Mock<IProcessDefinitionService> CreateDisplayNameProcessDefMock()
    {
        var map = new Dictionary<string, string>(ProcessKeys.KeyToChinese, StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.ColdDraw] = "拉机",
            [ProcessKeys.AdditionalFinalInspection] = "成检"
        };
        var mock = new Mock<IProcessDefinitionService>();
        mock.Setup(x => x.GetProcessNameMapAsync()).ReturnsAsync(map);
        mock.Setup(x => x.GetEnabledProcessesAsync()).ReturnsAsync(new List<ProcessInfoDto>());
        return mock;
    }

    [Fact]
    public async Task CreateAsync_配置显示名成检重复_仍拦截()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx, processDefService: CreateDisplayNameProcessDefMock().Object);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DISPLAY-FINAL",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "成检", ManufacturingSpec = "219×8", Inspection = 1 },
                new() { ProcessName = "成检", ManufacturingSpec = "273×10", Inspection = 1 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*仅允许一条*");
    }

    [Fact]
    public async Task CreateAsync_配置显示名拉机错填冷轧_仍拦截()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx, processDefService: CreateDisplayNameProcessDefMock().Object);

        var act = () => svc.CreateAsync(new CreateProductionBatchRequest
        {
            WorkOrderNo = "非工单",
            TagNo = "TAG-DISPLAY-DRAW",
            ProductionType = ProductionType.RoughTube,
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "20#",
            Specification = "219×8",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            ManufacturingStatus = DeliveryState.SolutionAnnealedAndPickled,
            MaterialName = PipeManufacturingType.SeamlessPipe,
            LengthStatus = LengthStatus.NonFixed,
            TotalWeight = 1000m,
            ProductionRatio = 1,
            SourcePlantGrade = "20#",
            SourceSpecification = "219×8",
            SourceLengthStatus = LengthStatus.NonFixed,
            InputWeight = 1200m,
            InputQuantity = 100,
            ProcessGroups = new List<CreateProcessGroupRequest>
            {
                new() { ProcessName = "拉机", ManufacturingSpec = "219×8", ColdRolling = 1 }
            }
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许填写*");
    }

    #endregion

    #endregion

}
