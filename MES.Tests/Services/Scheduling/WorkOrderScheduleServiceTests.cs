using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.WorkOrder;
using MES.Services.Scheduling;
using MES.Tests.Tests;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 工单排程服务测试：分页查询、筛选条件、关键词搜索
/// </summary>
public class WorkOrderScheduleServiceTests : TestBase
{
    private WorkOrderScheduleService CreateService(AppDbContext ctx) => new(ctx);

    private void SeedSummary(AppDbContext ctx, string workOrderNo, int workOrderId,
        int scheduleStage = 2,
        string? urgencyLevel = null,
        string? productionFlowProperty = ProductionFlowKeys.Normal,
        string? productionAttentionProcess = null,
        string salesman = "业务员",
        bool isUrging = false,
        string customerShortName = "客户")
    {
        ctx.Set<WorkOrderExecutionSummary>().Add(new WorkOrderExecutionSummary
        {
            Id = workOrderId,
            WorkOrderId = workOrderId,
            WorkOrderNo = workOrderNo,
            Salesman = salesman,
            CustomerShortName = customerShortName,
            SettlementMethod = "Theoretical",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SalesOrderNo = "SO001",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            ScheduleStage = scheduleStage,
            UrgencyLevel = urgencyLevel,
            IsUrging = isUrging,
            EstimatedProcessCompletionDate = DateTime.Today.AddDays(5),
            DaysDiffFromDelivery = -3,
            ProductionFlowProperty = productionFlowProperty,
            ProductionAttentionProcess = productionAttentionProcess,
            FlowOutputRatio = 85m,
            FlowStatus = 1,
        });
    }

    private ProductionBatch SeedBatch(AppDbContext ctx, string batchNo, string workOrderNo, string? currentGroupName, int? currentValidWeight, BatchStatus status = BatchStatus.InProgress, DateTime? execDate = null, string? currentSectionName = null, bool? currentSectionCompleted = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = status,
            CurrentExecDate = execDate,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = currentSectionCompleted,
            WorkOrderNo = workOrderNo,
            SalesOrderNo = "SO001",
            SignDate = DateTime.Today,
            Salesman = "业务员",
            DeliveryDate = DateTime.Today.AddMonths(1),
            MaterialName = "无缝管",
            SettlementMethod = "Theoretical",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            ManufacturingItem = OrderMatch.Order,
            PlantGrade = "304",
            Specification = "219*8",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            InputQuantity = 50,
            InputWeight = 1250m,
            CurrentValidQty = 50,
            CurrentValidWeight = currentValidWeight,
            CurrentGroupName = currentGroupName,
            ProductionRatio = 2,
            TheoreticalOutputQty = 100,
            TheoreticalOutputWeight = 1250,
            RealtimeTheoreticalOutputQty = 100,
            RealtimeTheoreticalOutputWeight = 1250,
            RowVersion = new byte[8],
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private WorkOrderScheduleService CreateServiceWithProcesses(AppDbContext ctx, List<ProcessInfoDto> processes)
    {
        var mock = new Mock<IProcessDefinitionService>();
        mock.Setup(s => s.GetEnabledProcessesAsync()).ReturnsAsync(processes);
        return new WorkOrderScheduleService(ctx, null, mock.Object);
    }

    // ==================== GetPagedAsync 测试 ====================

    [Fact]
    public async Task GetPagedAsync_仅返回ScheduleStage为2的工单()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 1, productionFlowProperty: null); // 应排除
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(1);
        result.Items.Single().WorkOrderNo.Should().Be("WO001");
    }

    [Fact]
    public async Task GetPagedAsync_原料锁定催单且分批交货也返回()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 1); // 需通过催单+分批交货条件
        ctx.Set<OrderDemandAdjustment>().Add(new OrderDemandAdjustment
        {
            WorkOrderId = 2,
            IsUrging = true,
            IsBatchDelivery = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPagedAsync_关键字搜索工单号()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "WO001" });

        result.TotalCount.Should().Be(1);
        result.Items.Single().WorkOrderNo.Should().Be("WO001");
    }

    [Fact]
    public async Task GetPagedAsync_关键字搜索规格()
    {
        using var ctx = CreateDbContext();
        // 添加不同规格的工单，直接调用 SaveChanges 后进行修改
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2);
        await ctx.SaveChangesAsync();

        // 手动更新规格后再次保存
        var toUpdate = ctx.Set<WorkOrderExecutionSummary>().First(w => w.WorkOrderNo == "WO001");
        toUpdate.Specification = "特殊规格-219";
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "特殊规格" });

        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetPagedAsync_关键字搜索需求调整备注()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2);
        var summary = ctx.Set<WorkOrderExecutionSummary>().Find(1);
        if (summary != null) summary.AdjustmentRemark = "紧急插单-测试";
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20, Keyword = "紧急插单" });

        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task GetPagedAsync_分页正确()
    {
        using var ctx = CreateDbContext();
        for (int i = 1; i <= 5; i++)
            SeedSummary(ctx, $"WO{i:D3}", i, scheduleStage: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var page1 = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 2, SortBy = "WorkOrderNo", IsDescending = false });
        var page2 = await svc.GetPagedAsync(new QueryParams { PageIndex = 2, PageSize = 2, SortBy = "WorkOrderNo", IsDescending = false });

        page1.TotalCount.Should().Be(5);
        page1.Items.Should().HaveCount(2);
        page2.Items.Should().HaveCount(2);
        page1.Items[0].WorkOrderNo.Should().Be("WO001");
    }

    [Fact]
    public async Task GetPagedAsync_G14字段映射()
    {
        using var ctx = CreateDbContext();
        var now = DateTime.UtcNow;
        ctx.Set<WorkOrderExecutionSummary>().Add(new WorkOrderExecutionSummary
        {
            Id = 1,
            WorkOrderId = 1,
            WorkOrderNo = "WO001",
            Salesman = "业务员",
            CustomerShortName = "客户",
            SettlementMethod = "Theoretical",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SalesOrderNo = "SO001",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            ScheduleStage = 2,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            PendingSections = new PendingSectionValues { RoughTubeProcessing = 10.5m, ColdRoll60 = 20m },
            CurrentProcess = ProcessKeys.ColdRoll60,
            NextProcess = ProcessKeys.ColdDraw,
            ProductionAttentionProcess = "荒管处理",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.RoughTubeProcessing.Should().Be(10.5m);
        item.ColdRoll60.Should().Be(20m);
        item.CurrentProcess.Should().Be(ProcessKeys.ColdRoll60);
        item.NextProcess.Should().Be(ProcessKeys.ColdDraw);
        item.ProductionAttentionProcess.Should().Be("荒管处理");
    }

    [Fact]
    public async Task GetPagedAsync_ProductionAttentionProcess直接返回存值()
    {
        using var ctx = CreateDbContext();
        ctx.Set<WorkOrderExecutionSummary>().Add(new WorkOrderExecutionSummary
        {
            Id = 1,
            WorkOrderId = 1,
            WorkOrderNo = "WO001",
            Salesman = "业务员",
            CustomerShortName = "客户",
            SettlementMethod = "Theoretical",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            SalesOrderNo = "SO001",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            ScheduleStage = 2,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            ProductionAttentionProcess = "AdditionalFinalInspection",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Single().ProductionAttentionProcess.Should().Be("AdditionalFinalInspection");
    }

    [Fact]
    public async Task GetPagedAsync_空表返回空()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.TotalCount.Should().Be(0);
        result.Items.Should().BeEmpty();
    }

    // ==================== GetFilterContextsAsync 测试 ====================

    [Fact]
    public async Task GetFilterContextsAsync_返回正确选项()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.BOrder);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetFilterContextsAsync();

        result.Should().ContainKeys("WorkOrderNo", "Salesman", "UrgencyLevel");
        result["UrgencyLevel"].Should().Contain(new[] { UrgencyLevelKeys.AUrgent, UrgencyLevelKeys.BOrder });
    }

    [Fact]
    public async Task GetFilterContextsAsync_无数据_返回空列表()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var result = await svc.GetFilterContextsAsync();

        foreach (var kvp in result)
            kvp.Value.Should().BeEmpty();
    }

    // ==================== PlanScheduleAllAsync 测试 ====================

    [Fact]
    public async Task PlanScheduleAllAsync_关注档位映射为排程5档()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 1, productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Waiting);
        SeedSummary(ctx, "WO003", 3, scheduleStage: 3, productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSummary(ctx, "WO004", 4, scheduleStage: 4, productionFlowProperty: ProductionFlowKeys.Doubt);
        SeedSummary(ctx, "WO005", 5, scheduleStage: 0, productionFlowProperty: ProductionFlowKeys.Paused);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.PlanScheduleAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Should().BeTrue();
        var plans = ctx.Set<WorkOrderPlan>().OrderBy(p => p.WorkOrderId).ToList();
        plans.Should().HaveCount(5);
        plans.Single(p => p.WorkOrderId == 1).ScheduleStage.Should().Be(0); // 工单完成→工单完成
        plans.Single(p => p.WorkOrderId == 2).ScheduleStage.Should().Be(1); // 原料锁定→原料锁定
        plans.Single(p => p.WorkOrderId == 3).ScheduleStage.Should().Be(2); // 生产执行→生产执行
        plans.Single(p => p.WorkOrderId == 4).ScheduleStage.Should().Be(3); // 成品检验→成品检验
        plans.Single(p => p.WorkOrderId == 5).ScheduleStage.Should().Be(4); // 工单暂停→工单暂停
    }

    [Fact]
    public async Task PlanScheduleAllAsync_工单暂停后_一致性判定为一致()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 0, productionFlowProperty: ProductionFlowKeys.Paused);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        var item = result.Items.Single();
        item.PlanScheduleStage.Should().Be(4); // 5 档：工单暂停
        item.ConsistencyStatus.Should().Be("一致");
    }

    [Fact]
    public async Task PlanScheduleAllAsync后_一致性判定为一致()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Waiting);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        var item = result.Items.Single();
        item.PlanScheduleStage.Should().Be(1); // 5 档：原料锁定
        item.ConsistencyStatus.Should().Be("一致");
    }

    [Fact]
    public async Task 一致性_薄表工单状态与系统不一致_显示系统值且不参与一致性判定()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent, productionFlowProperty: ProductionFlowKeys.Waiting);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 3, // 薄表存量值与系统不同（系统档2 → 4档映射 1）
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.PlanScheduleStage.Should().Be(1); // 工单状态只读 = 系统值映射（2 生产执行 → 排程档 1）
        item.ConsistencyStatus.Should().Be("一致"); // 工单状态不参与判定，其余 3 项一致
    }

    [Fact]
    public async Task 一致性_紧急性与系统不一致_为进度调整()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent, productionFlowProperty: ProductionFlowKeys.Waiting);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = UrgencyLevelKeys.BOrder, // 与系统 A 不一致
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Single().ConsistencyStatus.Should().Be("进度调整");
    }

    [Fact]
    public async Task 一致性_流转性与系统不一致_为进度调整()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent, productionFlowProperty: ProductionFlowKeys.Waiting);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal, // 与系统 Waiting 不一致
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        result.Items.Single().ConsistencyStatus.Should().Be("进度调整");
    }

    [Fact]
    public async Task PlanScheduleAllAsync_超出4档的存量值不再发生()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 4, productionFlowProperty: ProductionFlowKeys.Doubt);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ScheduleStage.Should().Be(3); // 成品检验(4) → 排程 3，绝不再存 5 档值 4
    }

    // ==================== PlanScheduleKeepAdjustmentAsync 测试 ====================

    [Fact]
    public async Task PlanScheduleKeepAdjustmentAsync_进度调整工单_保留生产关注不覆盖()
    {
        using var ctx = CreateDbContext();
        // 系统工单关注=荒管处理，生产执行档
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        // 已有计划：生产关注被人工调为 60冷轧（进度调整档），紧急性/流转性与系统一致（紧急性空、流转正常）
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = null,
            ProductionAttentionProcess = ProcessKeys.ColdRoll60,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleKeepAdjustmentAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ProductionAttentionProcess.Should().Be(ProcessKeys.ColdRoll60); // 生产关注保留不覆盖
        plan.ScheduleStage.Should().Be(1);            // 工单状态照常覆盖
        plan.ProductionFlowProperty.Should().Be(ProductionFlowKeys.Normal); // 流转性照常覆盖

        // 更新后仍为「进度调整」档（生产关注与系统不一致）
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        result.Items.Single().ConsistencyStatus.Should().Be("进度调整");
    }

    [Fact]
    public async Task PlanScheduleKeepAdjustmentAsync_紧急性不同_判为进度调整_保留生产关注()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: null,
            productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        // 已有计划：紧急性与系统不一致 → 「进度调整」→ 生产关注保留不覆盖，其余 3 项重置为系统值
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ProductionAttentionProcess = ProcessKeys.ColdRoll60,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleKeepAdjustmentAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ProductionAttentionProcess.Should().Be(ProcessKeys.ColdRoll60); // 进度调整 → 生产关注保留
        plan.UrgencyLevel.Should().BeNull(); // 紧急性照常重置为系统值
        plan.ScheduleStage.Should().Be(1);
        plan.ProductionFlowProperty.Should().Be(ProductionFlowKeys.Normal);
    }

    [Fact]
    public async Task PlanScheduleKeepAdjustmentAsync_无历史计划_新建计划生产关注取系统值()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: null,
            productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleKeepAdjustmentAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ProductionAttentionProcess.Should().Be(ProcessKeys.RoughTubeProcessing); // 新建行不判为进度调整
        plan.ScheduleStage.Should().Be(1);
    }

    // ==================== SavePlanAsync 测试 ====================

    [Fact]
    public async Task SavePlanAsync_工单状态只读_忽略请求值按系统值写入()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SavePlanAsync(new MES.Core.DTOs.WorkOrder.SaveWorkOrderPlanRequest
        {
            WorkOrderId = 1,
            ScheduleStage = 3, // 传入值应被忽略
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ScheduleStage.Should().Be(1); // 系统档 2（生产执行）→ 排程档 1

        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        result.Items.Single().PlanScheduleStage.Should().Be(1);
    }

    [Fact]
    public async Task SavePlanAsync_三个覆盖字段全空_删除记录()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SavePlanAsync(new MES.Core.DTOs.WorkOrder.SaveWorkOrderPlanRequest
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = null,
            ProductionAttentionProcess = null,
            ProductionFlowProperty = null,
        });

        ctx.Set<WorkOrderPlan>().Should().BeEmpty();
    }

    [Fact]
    public async Task PlanScheduleKeepAdjustmentAsync_与全量计划差异_仅进度调整档保留()
    {
        using var ctx = CreateDbContext();
        // 工单1：进度调整档（生产关注被人工调），工单2：一致档（生产关注=系统值）
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.ColdRoll60);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 1,
            UrgencyLevel = null,
            ProductionAttentionProcess = ProcessKeys.ColdRoll60, // 人工调整（进度调整档）
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 2,
            ScheduleStage = 1,
            UrgencyLevel = null,
            ProductionAttentionProcess = ProcessKeys.ColdRoll60, // 与系统一致
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        await ctx.SaveChangesAsync();

        // 全量计划：两个工单的生产关注均被系统值覆盖
        var svc = CreateService(ctx);
        await svc.PlanScheduleAllAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        ctx.Set<WorkOrderPlan>().Single(p => p.WorkOrderId == 1).ProductionAttentionProcess
            .Should().Be(ProcessKeys.RoughTubeProcessing); // 进度调整档也被覆盖
        ctx.Set<WorkOrderPlan>().Single(p => p.WorkOrderId == 2).ProductionAttentionProcess
            .Should().Be(ProcessKeys.ColdRoll60);

        // 恢复进度调整档后，进度调整保留计划：仅工单1保留生产关注
        var plan1 = ctx.Set<WorkOrderPlan>().Single(p => p.WorkOrderId == 1);
        plan1.ProductionAttentionProcess = ProcessKeys.ColdRoll60;
        await ctx.SaveChangesAsync();

        await svc.PlanScheduleKeepAdjustmentAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        ctx.Set<WorkOrderPlan>().Single(p => p.WorkOrderId == 1).ProductionAttentionProcess
            .Should().Be(ProcessKeys.ColdRoll60); // 进度调整档保留
        ctx.Set<WorkOrderPlan>().Single(p => p.WorkOrderId == 2).ProductionAttentionProcess
            .Should().Be(ProcessKeys.ColdRoll60);
    }

    // ==================== GetUrgentInspectionOrdersAsync 测试 ====================

    [Fact]
    public async Task GetUrgentInspectionOrdersAsync_筛选生产执行及成品检验_叠加紧急或催单_按业务员客户简称工单号排序()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent, salesman: "张三", customerShortName: "B客户");
        SeedSummary(ctx, "WO002", 2, scheduleStage: 4, urgencyLevel: UrgencyLevelKeys.AUrgent, salesman: "张三", customerShortName: "A客户");
        SeedSummary(ctx, "WO003", 3, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder, isUrging: true, salesman: "李四");
        SeedSummary(ctx, "WO007", 7, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent, salesman: "张三", customerShortName: "A客户");
        SeedSummary(ctx, "WO004", 4, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent, salesman: "张三"); // 执行阶段不符
        SeedSummary(ctx, "WO005", 5, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder, salesman: "张三"); // 非紧急且未催单
        SeedSummary(ctx, "WO006", 6, scheduleStage: 1, urgencyLevel: UrgencyLevelKeys.APlusUrgent, isUrging: true, salesman: "张三"); // 执行阶段不符
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetUrgentInspectionOrdersAsync();

        // 业务员升序（李四 < 张三）+ 客户简称升序（A客户 < B客户）+ 工单号升序
        result.Select(x => x.WorkOrderNo).Should().Equal("WO003", "WO002", "WO007", "WO001");

        var wo1 = result.Single(x => x.WorkOrderNo == "WO001");
        wo1.Salesman.Should().Be("张三");
        wo1.CustomerShortName.Should().Be("B客户");
        wo1.PlantGrade.Should().Be("304");
        wo1.Specification.Should().Be("219*8");
        wo1.LengthStatus.Should().Be("Fixed");
        wo1.TotalQuantity.Should().Be(100);
        wo1.TotalWeight.Should().Be(2500m);
        wo1.ScheduleStage.Should().Be(3);
        wo1.ScheduleStageText.Should().Be("生产执行");
        wo1.EstimatedProcessCompletionDate.Should().Be(DateTime.Today.AddDays(5));
    }

    [Fact]
    public async Task GetUrgentInspectionOrdersAsync_模式分组排序_只含在产批次_包装重量仅成品库方向()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 4, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();

        var d1 = new DateTime(2026, 12, 12, 15, 30, 0);
        var d2 = new DateTime(2026, 12, 14, 8, 0, 0);
        SeedBatch(ctx, "B1", "WO001", ProcessKeys.ColdRoll60, 100, execDate: d1);
        SeedBatch(ctx, "B2", "WO001", ProcessKeys.ColdRoll60, 50, execDate: d2);
        SeedBatch(ctx, "B3", "WO001", ProcessKeys.ColdRoll30, 200, execDate: d1);
        SeedBatch(ctx, "B4", "WO001", null, 10, execDate: d1);
        SeedBatch(ctx, "B5", "WO001", ProcessKeys.ColdRoll60, 500, BatchStatus.Completed, d2); // 已完结排除
        SeedBatch(ctx, "B6", "WO001", ProcessKeys.AdditionalFinalInspection, 30, execDate: d1);
        SeedBatch(ctx, "B7", "WO001", "UnknownKey", 5, execDate: d1);
        SeedBatch(ctx, "B8", "WO002", ProcessKeys.ColdDraw, 88, execDate: d1);

        var d3 = new DateTime(2026, 12, 20, 9, 0, 0);
        ctx.FinishedPackagingRecords.AddRange(
            new FinishedPackagingRecord { PackagingNo = "P1", PackagingDate = d1, ProductionBatchNo = "B1", PackagingDestination = PackagingDestination.FinishedGoods, Weight = 120m, WorkOrderNo = "WO001" },
            new FinishedPackagingRecord { PackagingNo = "P2", PackagingDate = d2, ProductionBatchNo = "B2", PackagingDestination = PackagingDestination.FinishedGoods, Weight = 80m, WorkOrderNo = "WO001" },
            new FinishedPackagingRecord { PackagingNo = "P3", PackagingDate = d3, ProductionBatchNo = "B1", PackagingDestination = PackagingDestination.FinishedStock, Weight = 300m, WorkOrderNo = "WO001" },
            new FinishedPackagingRecord { PackagingNo = "P4", PackagingDate = d1, ProductionBatchNo = "B8", PackagingDestination = PackagingDestination.FinishedGoods, Weight = 999m, WorkOrderNo = "WO002" },
            new FinishedPackagingRecord { PackagingNo = "P5", PackagingDate = d3, ProductionBatchNo = "B1", PackagingDestination = PackagingDestination.FinishedGoods, Weight = 77m, WorkOrderNo = null });
        await ctx.SaveChangesAsync();

        var svc = CreateServiceWithProcesses(ctx, SampleProcessDefinitions());
        var result = await svc.GetUrgentInspectionOrdersAsync();

        var wo1 = result.Single(x => x.WorkOrderNo == "WO001");
        wo1.ProductionModes.Select(m => m.ProcessName).Should().Equal("未产", "LG60", "LG30", "UnknownKey", "成检");
        wo1.ProductionModes.Select(m => (m.BatchCount, m.WeightKg))
            .Should().Equal((1, 10m), (2, 150m), (1, 200m), (1, 5m), (1, 30m));
        // 生产批号升序 + 无当前工段时兜底取该模式在产批次 CurrentExecDate 最大值
        var lg60 = wo1.ProductionModes.Single(m => m.ProcessKey == ProcessKeys.ColdRoll60);
        lg60.BatchNos.Should().Equal("B1", "B2");
        lg60.CurrentSectionName.Should().BeNull();
        lg60.CurrentSectionCompleted.Should().BeNull();
        lg60.ExecTime.Should().Be(d2);
        var notStarted = wo1.ProductionModes.Single(m => m.ProcessKey == "NotStarted");
        notStarted.BatchNos.Should().Equal("B4");
        // 未产时间取批次系统更新时间（UpdatedTime 由 SaveChanges 写为当前时间）
        notStarted.ExecTime.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(2));
        wo1.PackagingWeight.Should().Be(200m);
        // 包装入库日期取成品库方向记录 PackagingDate 最大值（P3 非成品库方向、P5 无工单号均不计）
        wo1.PackagingDate.Should().Be(d2);

        var wo2 = result.Single(x => x.WorkOrderNo == "WO002");
        wo2.ProductionModes.Should().ContainSingle();
        wo2.ProductionModes[0].ProcessKey.Should().Be(ProcessKeys.ColdDraw);
        wo2.ProductionModes[0].ProcessName.Should().Be("冷拔");
        wo2.PackagingWeight.Should().Be(999m);
        wo2.PackagingDate.Should().Be(d1);
    }

    [Fact]
    public async Task GetUrgentInspectionOrdersAsync_同模式多批次取工序号最小的最滞后工段_状态与时间同工段聚合()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        SeedSummary(ctx, "WO002", 2, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();

        var d1 = new DateTime(2026, 12, 10, 8, 0, 0);
        var d2 = new DateTime(2026, 12, 12, 15, 0, 0);
        var d3 = new DateTime(2026, 12, 20, 9, 0, 0); // 去油批次时间更晚，但不该被选中

        var b1 = SeedBatch(ctx, "B1", "WO001", ProcessKeys.ColdRoll60, 100, execDate: d1, currentSectionName: SectionKeys.ColdRolling, currentSectionCompleted: true);
        var b2 = SeedBatch(ctx, "B2", "WO001", ProcessKeys.ColdRoll60, 50, execDate: d2, currentSectionName: "冷轧", currentSectionCompleted: false);
        var b3 = SeedBatch(ctx, "B3", "WO001", ProcessKeys.ColdRoll60, 80, execDate: d3, currentSectionName: SectionKeys.Degrease, currentSectionCompleted: false);
        var b4 = SeedBatch(ctx, "B4", "WO002", ProcessKeys.ColdRoll60, 60, execDate: d1, currentSectionName: SectionKeys.ColdRolling, currentSectionCompleted: true);
        await ctx.SaveChangesAsync();

        foreach (var batch in new[] { b1, b2, b3, b4 })
        {
            ctx.ProcessGroups.Add(new ProcessGroup
            {
                ProductionBatchId = batch.Id,
                ProductionBatchNo = batch.ProductionBatchNo,
                SequenceNumber = 1,
                ProcessName = "LG60",
                ColdRolling = 1,
                Degrease = 2,
            });
        }
        await ctx.SaveChangesAsync();

        var svc = CreateServiceWithProcesses(ctx, SampleProcessDefinitions());
        var result = await svc.GetUrgentInspectionOrdersAsync();

        var mode1 = result.Single(x => x.WorkOrderNo == "WO001").ProductionModes.Single();
        // 冷轧(1) 工序号小于去油(2)：取冷轧；B1 完工 + B2 生产中 → 任一未完工即生产中
        mode1.CurrentSectionName.Should().Be("冷轧");
        mode1.CurrentSectionCompleted.Should().BeFalse();
        // 时间只取冷轧两批的 CurrentExecDate 最大值（不被去油批次 d3 拉高）
        mode1.ExecTime.Should().Be(d2);

        var mode2 = result.Single(x => x.WorkOrderNo == "WO002").ProductionModes.Single();
        mode2.CurrentSectionName.Should().Be("冷轧");
        mode2.CurrentSectionCompleted.Should().BeTrue();
        mode2.ExecTime.Should().Be(d1);
    }

    [Fact]
    public async Task GetUrgentInspectionOrdersAsync_批次当前模式存配置显示名_按配置DisplayOrder排序()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();

        var d1 = new DateTime(2026, 12, 12, 15, 30, 0);
        // CurrentGroupName 存配置显示名（LG30/LG60），须归一为 ProcessKey 后才对得上配置 DisplayOrder；
        // 直比显示名字符串序会把 LG30 排到 LG60 前
        SeedBatch(ctx, "B1", "WO001", "LG30", 100, execDate: d1);
        SeedBatch(ctx, "B2", "WO001", "LG60", 200, execDate: d1);
        SeedBatch(ctx, "B3", "WO001", ProcessKeys.ColdRoll60, 50, execDate: d1); // 同模式 Key 混存并入 LG60 折
        await ctx.SaveChangesAsync();

        var svc = CreateServiceWithProcesses(ctx, SampleProcessDefinitions());
        var result = await svc.GetUrgentInspectionOrdersAsync();

        var wo = result.Single(x => x.WorkOrderNo == "WO001");
        wo.ProductionModes.Select(m => m.ProcessName).Should().Equal("LG60", "LG30");
        wo.ProductionModes.Select(m => m.ProcessKey).Should().Equal(ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll30);
        wo.ProductionModes[0].BatchNos.Should().Equal("B2", "B3");
        wo.ProductionModes[0].WeightKg.Should().Be(250m);
    }

}
