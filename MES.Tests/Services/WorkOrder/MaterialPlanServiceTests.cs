using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Constants;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Services.WorkOrder;
using MES.Services.Order;
using MES.Tests.Tests;


using MES.Data;
using MES.Data.Entities.Warehouse;

namespace MES.Tests.Services;

/// <summary>
/// 用料计划服务测试：4种类型CRUD、测算、计划用料成品比计算、可用库存查询
/// </summary>
public class MaterialPlanServiceTests : TestBase
{
    private MaterialPlanService CreateService(AppDbContext ctx,
        Mock<IWorkOrderExecutionService>? workOrderExecMock = null)
    {
        var loggerMock = new Mock<ILogger<MaterialPlanService>>();
        var mockDaySvc = new Mock<IStandardWorkDayService>();
        mockDaySvc.Setup(s => s.GetStandardDaysMapAsync())
            .ReturnsAsync(() => SectionKeys.All.ToDictionary(s => s, s => 3.0));
        var mockConfigSvc = new Mock<IConfigParameterService>();
        mockConfigSvc.Setup(s => s.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(() => new Dictionary<string, decimal>());
        var mockCycleSvc = new Mock<IProcessCycleDefaultService>();
        mockCycleSvc.Setup(s => s.GetAsync())
            .ReturnsAsync(new ProcessCycleDefaultDto { StandardCycle = 3, DefaultProcessCycle = 22 });
        var mockRefreshSvc = new Mock<IWorkOrderListSummaryRefreshService>();
        workOrderExecMock ??= new Mock<IWorkOrderExecutionService>();
        return new MaterialPlanService(ctx, loggerMock.Object,
            mockDaySvc.Object, mockConfigSvc.Object, mockCycleSvc.Object,
            mockRefreshSvc.Object, workOrderExecMock.Object);
    }

    /// <summary>
    /// 种子一个已确认的订单并生成工单，返回工单ID
    /// </summary>
    private async Task<(int WorkOrderId, string WorkOrderNo)> SeedWorkOrderAsync(AppDbContext ctx,
        LengthStatus lengthStatus = LengthStatus.Fixed,
        decimal od = 219m, decimal wt = 8m)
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
                    OuterDiameter = od,
                    WallThickness = wt,
                    OuterDiameterNegative = 0.5m,
                    OuterDiameterPositive = 0.5m,
                    WallThicknessNegative = 0.5m,
                    WallThicknessPositive = 0.5m,
                    LengthStatus = lengthStatus,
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

        await orderSvc.UpdateAsync(order.Id, new UpdateSalesOrderRequest
        {
            Status = SalesOrderStatus.Confirmed,
            RowVersion = new byte[8]
        });

        // 生成工单
        var items = await ctx.OrderItems
            .Where(oi => oi.SalesOrderId == order.Id)
            .ToListAsync();
        var itemIds = items.Select(i => i.Sequence).ToList();

        var woLoggerMock = new Mock<ILogger<WorkOrderService>>();
        var woSvc = new WorkOrderService(ctx, woLoggerMock.Object, new Mock<IOperationLogService>().Object, new MemoryCache(new MemoryCacheOptions()));
        var result = await woSvc.GenerateWorkOrdersAsync(new CreateWorkOrderRequest
        {
            SalesOrderNo = order.OrderNumber,
            WorkOrders = new List<WorkOrderItemGroup>
            {
                new()
                {
                    OrderItemIds = itemIds
                }
            }
        });

        return (result[0].Id, result[0].WorkOrderNo);
    }

    /// <summary>
    /// 种子一个库存批次
    /// </summary>
    private async Task<InventoryBatch> SeedInventoryBatchAsync(AppDbContext ctx,
        string plantGrade = "Q345B",
        string specification = "219*8",
        int quantity = 100, decimal weight = 10000m,
        decimal unitWeight = 250m)
    {
        // 批次按仓库口径过滤（2026-11-26）：种子落在「备料成品区 FG_STOCK」，
        //   同时满足可用库存查询（FG_STOCK/WIP）与改制查询（FG_STOCK 属 5 库之一）
        var warehouse = new Warehouse
        {
            Code = WarehouseCodes.FinishedStock,
            Name = "备料成品区",
            SortOrder = 0,
        };
        ctx.Warehouses.Add(warehouse);
        await ctx.SaveChangesAsync();

        var batch = new InventoryBatch
        {
            InventoryBatchNo = $"BATCH-{Guid.NewGuid():N}"[..20],
            WarehouseId = warehouse.Id,
            MaterialForm = MaterialForm.Finished, QualityStatus = QualityStatus.Qualified,
            PlantGrade = plantGrade,
            Specification = specification,
            InboundSource = "Purchase",
            SourceName = "测试供应商",
            InboundDate = DateTime.Today,
            LengthStatus = "Fixed",
            MinLength = 6000m,
            MaxLength = 6000m,
            InitialQuantity = quantity,
            InitialWeight = weight,
            UnitWeight = unitWeight,
            RemainingQuantity = quantity,
            RemainingWeight = weight,
        };
        ctx.InventoryBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    // ========== 原料采购计划 CRUD ==========

    [Fact]
    public async Task GetSemiPlansAsync_无计划_返回空列表()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var plans = await svc.GetSemiPlansAsync(woId);

        plans.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSemiPlanByIdAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GetSemiPlanByIdAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    private static List<SavePlanProcessGroupItem> GetTestProcessGroups()
    {
        return new List<SavePlanProcessGroupItem>
        {
            new()
            {
                ProcessName = "荒管处理",
                ColdRolling = 1,
                Inspection = 2,
                Warehouse = 3
            }
        };
    }

    [Fact]
    public async Task CreateSemiPlanAsync_定尺_成功创建()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var result = await svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredPieces = 10,
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = GetTestProcessGroups()
        });

        result.Should().NotBeNull();
        result.WorkOrderId.Should().Be(woId);
        result.RawMaterialSpec.Should().Be("245*10");
        result.Density.Should().Be(7.85m);
        result.UnitWeight.Should().BeGreaterThan(0);
        result.RequiredPieces.Should().Be(10);

        // 验证数据库中有记录
        var plans = await ctx.PurchaseSemiPlans.Where(p => p.WorkOrderId == woId).ToListAsync();
        plans.Should().HaveCount(1);
    }

    // ========== 8 个检验项（「表检」+ 7 项）提取与落库 ==========

    [Fact]
    public void ExtractSections_八项检验_提取为中文段名与序号()
    {
        var sections = MaterialPlanService.ExtractSections(
            null, null, null, null, null, null,   //  1-6   冷轧拔/切管/去油/乳化洗/超声洗/擦抛
            null, null, null, 1, null, null,      //  7-12  光亮退火/固溶/矫直/断切/测厚/酸洗
            null, null, null, null, null, null,   // 13-18  外抛/内抛/内修磨/外点磨/砂磨/抛丸
            2, null, null, null, null, null,      // 19-24  表检/焊头/焊接/润滑/包装/入库
            null, null,                           // 25-26  附加1/附加2
            null, null, null, null, null, null,   // 27-32  冷拔/二段断切/喷印/色标/倒角/其它变形
            3, 5, 6, 7,                           // 33-36  PMI/内窥/水压/水下气压
            8, 9, 10);                            // 37-39  涡流/超声/渗透

        sections.Select(s => (s.SectionName, s.Sequence)).Should().BeEquivalentTo(new[]
        {
            (SectionDefs.CutToLength, 1),
            (SectionDefs.Inspection, 2),
            (SectionDefs.PMIInspection, 3),
            (SectionDefs.Endoscopy, 5),
            (SectionDefs.HydrostaticPressure, 6),
            (SectionDefs.UnderwaterPneumatic, 7),
            (SectionDefs.EddyCurrent, 8),
            (SectionDefs.Ultrasonic, 9),
            (SectionDefs.PortColoring, 10)
        });
    }

    [Fact]
    public void ExtractSections_未填检验项_不产出检验段()
    {
        var sections = MaterialPlanService.ExtractSections(
            null, null, null, null, null, null,   //  1-6
            null, null, null, 1, null, null,      //  7-12  仅断切=1
            null, null, null, null, null, null,   // 13-18
            null, null, null, null, null, null,   // 19-24
            null, null,                           // 25-26
            null, null, null, null, null, null,   // 27-32
            null, null, null, null,               // 33-36
            null, null, null);                    // 37-39

        sections.Should().HaveCount(1);
        sections[0].SectionName.Should().Be(SectionDefs.CutToLength);
    }

    [Fact]
    public async Task CreateSemiPlanAsync_八项检验_落库往返()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        await svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredPieces = 10,
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = new List<SavePlanProcessGroupItem>
            {
                new()
                {
                    ProcessName = "荒管处理",
                    CutToLength = 1,
                    Inspection = 2,
                    PMIInspection = 3,
                    Endoscopy = 5,
                    HydrostaticPressure = 6,
                    UnderwaterPneumatic = 7,
                    EddyCurrent = 8,
                    Ultrasonic = 9,
                    PortColoring = 10
                }
            }
        });

        var pg = await ctx.SemiPlanProcessGroups.SingleAsync();
        pg.CutToLength.Should().Be(1);
        pg.Inspection.Should().Be(2);              // 「表检」
        pg.PMIInspection.Should().Be(3);
        pg.Endoscopy.Should().Be(5);
        pg.HydrostaticPressure.Should().Be(6);
        pg.UnderwaterPneumatic.Should().Be(7);
        pg.EddyCurrent.Should().Be(8);
        pg.Ultrasonic.Should().Be(9);
        pg.PortColoring.Should().Be(10);
    }

    [Fact]
    public async Task CreateSemiPlanAsync_工单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = 999,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1)
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task CreateSemiPlanAsync_非定尺无RequiredPieces_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var act = () => svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1)
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*非定尺*需求支数*");
    }

    [Fact]
    public async Task DeleteSemiPlanAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var created = await svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredPieces = 10,
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = GetTestProcessGroups()
        });

        await svc.DeleteSemiPlanAsync(created.Id);

        var act = () => svc.GetSemiPlanByIdAsync(created.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeleteSemiPlanAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeleteSemiPlanAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    // ========== 成品采购计划 CRUD ==========

    [Fact]
    public async Task GetFinishedPlansAsync_无计划_返回空列表()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var plans = await svc.GetFinishedPlansAsync(woId);

        plans.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateFinishedPlanAsync_定尺_成功创建()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var result = await svc.CreateFinishedPlanAsync(new CreatePurchaseFinishedPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            RequiredPiece = 10,
            RequiredWeight = 2500m,
            RequiredDate = DateTime.Today.AddMonths(1),
            PlantGrade = "Q345B",
            Specification = "89*10",
            OuterDiameterNegative = 0.3m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.5m,
            LengthStatus = LengthStatus.Fixed,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled
        });

        result.Should().NotBeNull();
        result.WorkOrderId.Should().Be(woId);
        result.RequiredPiece.Should().Be(10);

        var plans = await ctx.PurchaseFinishedPlans.Where(p => p.WorkOrderId == woId).ToListAsync();
        plans.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateFinishedPlanAsync_定尺无支数_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var act = () => svc.CreateFinishedPlanAsync(new CreatePurchaseFinishedPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            RequiredWeight = 2500m,
            PlantGrade = "Q345B",
            Specification = "89*10",
            OuterDiameterNegative = 0.3m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.5m,
            LengthStatus = LengthStatus.Fixed,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*采购支数*");
    }

    [Fact]
    public async Task DeleteFinishedPlanAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var created = await svc.CreateFinishedPlanAsync(new CreatePurchaseFinishedPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            RequiredWeight = 2500m,
            PlantGrade = "Q345B",
            Specification = "89*10",
            OuterDiameterNegative = 0.3m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.5m,
            LengthStatus = LengthStatus.Fixed,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled
        });

        await svc.DeleteFinishedPlanAsync(created.Id);

        var act = () => svc.GetFinishedPlanByIdAsync(created.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }


    // ========== 用料测算 ==========

    [Fact]
    public async Task CalculateAsync_定尺_完整计算()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var svc = CreateService(ctx);

        var result = await svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = woId,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m
        });

        result.Density.Should().Be(7.85m);
        result.UnitWeightPerMeter.Should().BeGreaterThan(0);
        result.UnitWeight.Should().NotBeNull().And.BeGreaterThan(0);
        result.RawUnitWeight.Should().NotBeNull().And.BeGreaterThan(0);
        result.RequiredPieces.Should().NotBeNull().And.BeGreaterThan(0);
        result.RequiredWeight.Should().NotBeNull().And.BeGreaterThan(0);
    }

    [Fact]
    public async Task CalculateAsync_需求单重保留1位小数_需求重量取整()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var svc = CreateService(ctx);

        var result = await svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = woId,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m
        });

        result.RawUnitWeight.Should().NotBeNull();
        result.RequiredWeight.Should().NotBeNull();

        // 需求单重：四舍五入只保留 1 位小数（页面字段「需求单重kg/支」）
        decimal.Round(result.RawUnitWeight!.Value, 1).Should().Be(
            result.RawUnitWeight.Value, "需求单重必须收敛到 1 位小数");

        // 需求重量：四舍五入无小数位（页面字段「需求重量」）
        decimal.Round(result.RequiredWeight!.Value, 0).Should().Be(
            result.RequiredWeight.Value, "需求重量必须取整、无小数位");

        // 需求重量 = 需求单重 × 需求支数（同口径再取整）
        Math.Round(result.RawUnitWeight.Value * result.RequiredPieces!.Value, 0, MidpointRounding.AwayFromZero)
            .Should().Be(result.RequiredWeight.Value);
    }

    [Fact]
    public async Task CalculateAsync_非定尺_不计算单重_需求重量按成材率与正品率自动回填()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var result = await svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = woId,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m
        });

        result.Density.Should().Be(7.85m);
        result.UnitWeightPerMeter.Should().BeGreaterThan(0);
        result.UnitWeight.Should().BeNull();
        result.RawUnitWeight.Should().BeNull();
        result.RequiredPieces.Should().BeNull();
        // 2026-12-30：非定尺原料需求重量 = 成品重量 ÷ 成材率 ÷ 正品率（2500 ÷ 0.85 ÷ 0.95 = 3095.98 → 3096，取整远离零）
        result.RequiredWeight.Should().Be(3096m);
    }

    [Fact]
    public async Task CalculateAsync_工单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = 999,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task CalculateAsync_默认牌号密度()
    {
        var ctx = CreateDbContext();
        // 先用有效牌号创建工单，再删除牌号映射，使默認密度生效
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);

        // 删除所有 StandardGradeMapping，让 CalculateAsync 找不到牌号
        ctx.StandardGradeMappings.RemoveRange(ctx.StandardGradeMappings);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var calc = await svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = woId,
            AdjustedWallThickness = 8m,
            YieldRate = 90m,
            InputMultiple = 1,
            QualifiedRate = 98m
        });

        calc.Density.Should().Be(7.93m); // 默认密度
    }

    // ========== 删除 ==========

    [Fact]
    public async Task DeleteSemiPlan_删除后计划不存在()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var created = await svc.CreateSemiPlanAsync(new CreatePurchaseSemiPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 7.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "Q345B",
            RawMaterialType = MaterialForm.RoughTube,
            RawMaterialSpec = "245*10",
            RequiredPieces = 10,
            RequiredWeight = 1000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = GetTestProcessGroups()
        });

        await svc.DeleteSemiPlanAsync(created.Id);

        (await ctx.PurchaseSemiPlans.AnyAsync(p => p.Id == created.Id)).Should().BeFalse();
    }

    // ========== 可用库存查询 ==========

    [Fact]
    public async Task GetAvailableInventoryAsync_返回可用批次()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var batch = await SeedInventoryBatchAsync(ctx, specification: "219*8");
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableInventoryAsync(woId);

        available.Should().NotBeEmpty();
        available[0].InventoryBatchNo.Should().Be(batch.InventoryBatchNo);
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_部分出库_批次剩余量正确()
    {
        var ctx = CreateDbContext();
        var (_, woNo) = await SeedWorkOrderAsync(ctx);
        var batch = await SeedInventoryBatchAsync(ctx);
        var svc = CreateService(ctx);

        // 部分出库（生产领用），并模拟出库副作用扣减批次剩余量
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = woNo,
            OutboundQuantity = 40,
            OutboundWeight = 4000m,
            OutboundDate = DateTime.Today,
            CreatedBy = "user1"
        });
        batch.RemainingQuantity -= 40;
        batch.RemainingWeight -= 4000m;
        await ctx.SaveChangesAsync();

        // 工单2 可用列表仍可见该批次（剩余 60 支）
        var (woId2, _) = await SeedWorkOrderAsync(ctx);
        var available = await svc.GetAvailableInventoryAsync(woId2);

        available.Should().Contain(a => a.Id == batch.Id);
        available.First(a => a.Id == batch.Id).RemainingQuantity.Should().Be(60);
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_非生产领用出库_批次仍可用()
    {
        var ctx = CreateDbContext();
        var batch = await SeedInventoryBatchAsync(ctx);
        var svc = CreateService(ctx);

        // 销售出库（非生产领用）不影响批次物理剩余 → 批次仍可用
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.SalesOut,
            OutboundQuantity = 2,
            OutboundWeight = 200m,
            OutboundDate = DateTime.Today,
            CreatedBy = "user1"
        });
        await ctx.SaveChangesAsync();

        var (woId2, _) = await SeedWorkOrderAsync(ctx);
        var available = await svc.GetAvailableInventoryAsync(woId2);

        available.Should().Contain(a => a.Id == batch.Id);
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_外径不匹配_排除()
    {
        var ctx = CreateDbContext();
        // 工单外径219，批次外径159——不匹配
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        await SeedInventoryBatchAsync(ctx, specification: "159*6");
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableInventoryAsync(woId);

        available.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_工单低级牌号_高级库存牌号可代()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        // 工单改为低级牌号 304，库存为高级牌号 304L → 高代低应可见
        var wo = await ctx.WorkOrders.FirstAsync(w => w.Id == woId);
        wo.PlantGrade = "304";
        await ctx.SaveChangesAsync();
        var batch = await SeedInventoryBatchAsync(ctx, plantGrade: "304L", specification: "219*8", unitWeight: 300m);
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableInventoryAsync(woId);

        available.Should().Contain(a => a.Id == batch.Id);
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_工单高级牌号_低级库存牌号不可代()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        // 工单改为高级牌号 304L，库存为低级牌号 304 → 不允许低代高
        var wo = await ctx.WorkOrders.FirstAsync(w => w.Id == woId);
        wo.PlantGrade = "304L";
        await ctx.SaveChangesAsync();
        await SeedInventoryBatchAsync(ctx, plantGrade: "304", specification: "219*8", unitWeight: 300m);
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableInventoryAsync(woId);

        available.Should().BeEmpty();
    }


    // ========== 可用改制库存查询 ==========

    [Fact]
    public async Task GetAvailableReworkInventoryAsync_空拉改制_返回匹配批次()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        // 空拉改制需要外径 >= 测算OD*1.05，壁厚在0.95~1.05倍之间
        await SeedInventoryBatchAsync(ctx, specification: "250*8",
            plantGrade: "Q345B", unitWeight: 270m);
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableReworkInventoryAsync(woId, ReworkType.EmptyDrawing);

        available.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetAvailableReworkInventoryAsync_部分出库_批次剩余量正确()
    {
        var ctx = CreateDbContext();
        var (_, woNo) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var batch = await SeedInventoryBatchAsync(ctx, specification: "250*8",
            plantGrade: "Q345B", unitWeight: 270m);
        var svc = CreateService(ctx);

        // 生产领用出库，并模拟出库副作用扣减批次剩余量
        ctx.OutboundRecords.Add(new OutboundRecord
        {
            InventoryBatchId = batch.Id,
            InventoryBatchNo = batch.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            WorkOrderNo = woNo,
            OutboundQuantity = 30,
            OutboundWeight = 3000m,
            OutboundDate = DateTime.Today,
            CreatedBy = "user1"
        });
        batch.RemainingQuantity -= 30;
        batch.RemainingWeight -= 3000m;
        await ctx.SaveChangesAsync();

        // 工单2 空拉改制可用列表仍可见该批次（剩余 70 支）
        var (woId2, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var available = await svc.GetAvailableReworkInventoryAsync(woId2, ReworkType.EmptyDrawing);

        available.Should().Contain(a => a.Id == batch.Id);
        available.First(a => a.Id == batch.Id).RemainingQuantity.Should().Be(70);
    }

    [Fact]
    public async Task GetAvailableReworkInventoryAsync_空拉改制外径过小_排除()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        // 外径219 * 1.05 ≈ 230，批次外径200太小，壁厚保持在合适范围内以排除外径因素
        await SeedInventoryBatchAsync(ctx, specification: "200*8",
            plantGrade: "Q345B", unitWeight: 270m);
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableReworkInventoryAsync(woId, ReworkType.EmptyDrawing);

        available.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAvailableReworkInventoryAsync_空拉改制不匹配规格_返回空()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        await SeedInventoryBatchAsync(ctx);
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableReworkInventoryAsync(woId, ReworkType.EmptyDrawing);

        available.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAvailableInventoryAsync_实际规格为空串_回退名义规格()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var batch = await SeedInventoryBatchAsync(ctx, specification: "219*8");
        // 仓库入库默认写入空串而非 NULL；旧写法 ActualSpecification ?? Specification 不回退 → 批次被静默滤掉
        batch.ActualSpecification = "";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableInventoryAsync(woId);

        available.Should().Contain(a => a.Id == batch.Id);
    }

    [Fact]
    public async Task GetAvailableReworkInventoryAsync_实际规格为空串_回退名义规格()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed, od: 219m, wt: 8m);
        var batch = await SeedInventoryBatchAsync(ctx, specification: "250*8",
            plantGrade: "Q345B", unitWeight: 270m);
        batch.ActualSpecification = "";
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var available = await svc.GetAvailableReworkInventoryAsync(woId, ReworkType.EmptyDrawing);

        available.Should().Contain(a => a.Id == batch.Id);
    }

    // ========== 圆棒穿孔计划 CRUD ==========

    [Fact]
    public async Task GetPiercingPlansAsync_无计划_返回空列表()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx);
        var svc = CreateService(ctx);

        var plans = await svc.GetPiercingPlansAsync(woId);

        plans.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePiercingPlanAsync_定尺_成功创建()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var result = await svc.CreatePiercingPlanAsync(new CreateRoundBarPiercingPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredUnitWeight = 300m,
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            Remark = "穿孔测试",
            ProcessGroups = GetTestProcessGroups()
        });

        result.Should().NotBeNull();
        result.WorkOrderId.Should().Be(woId);
        result.RoundBarSpec.Should().Be("250*8");
        result.PiercingSpec.Should().Be("230*7");
        result.Density.Should().Be(7.85m);
        result.RequiredPieces.Should().Be(10);
        result.Remark.Should().Be("穿孔测试");

        // 验证数据库中有记录
        var plans = await ctx.RoundBarPiercingPlans.Where(p => p.WorkOrderId == woId).ToListAsync();
        plans.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreatePiercingPlanAsync_非定尺_成功创建()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.NonFixed);
        var svc = CreateService(ctx);

        var result = await svc.CreatePiercingPlanAsync(new CreateRoundBarPiercingPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = GetTestProcessGroups()
        });

        result.Should().NotBeNull();
        result.Should().NotBeNull();
        // 非定尺：无 RequiredUnitWeight 但仍有支数/重量
        result.RequiredPieces.Should().Be(10);
        result.RequiredWeight.Should().Be(3000m);
    }

    [Fact]
    public async Task CreatePiercingPlanAsync_工单不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.CreatePiercingPlanAsync(new CreateRoundBarPiercingPlanRequest
        {
            WorkOrderId = 999,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1)
        });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeletePiercingPlanAsync_成功删除()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var created = await svc.CreatePiercingPlanAsync(new CreateRoundBarPiercingPlanRequest
        {
            WorkOrderId = woId,
            PlanDate = DateTime.Today,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m,
            PlantGrade = "20#",
            RawMaterialType = MaterialForm.RoundBar,
            RoundBarSpec = "250*8",
            PiercingSpec = "230*7",
            RequiredPieces = 10,
            RequiredWeight = 3000m,
            RequiredDate = DateTime.Today.AddMonths(1),
            ProcessGroups = GetTestProcessGroups()
        });

        await svc.DeletePiercingPlanAsync(created.Id);

        var act = () => svc.GetPiercingPlanByIdAsync(created.Id);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task DeletePiercingPlanAsync_不存在_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.DeletePiercingPlanAsync(999);
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不存在*");
    }

    [Fact]
    public async Task CalculateAsync_定尺_返回计算结果()
    {
        var ctx = CreateDbContext();
        var (woId, _) = await SeedWorkOrderAsync(ctx, LengthStatus.Fixed);
        var svc = CreateService(ctx);

        var result = await svc.CalculateAsync(new MaterialCalculateRequest
        {
            WorkOrderId = woId,
            AdjustedWallThickness = 8.5m,
            YieldRate = 85m,
            InputMultiple = 1,
            QualifiedRate = 95m
        });

        result.Should().NotBeNull();
        result.Density.Should().Be(7.85m);
    }

}
