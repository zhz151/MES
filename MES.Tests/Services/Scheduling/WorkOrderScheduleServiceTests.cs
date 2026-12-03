using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Scheduling;
using MES.Services.Scheduling;
using MES.Tests.Tests;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;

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
        string? productionAttentionProcess = null)
    {
        ctx.Set<WorkOrderExecutionSummary>().Add(new WorkOrderExecutionSummary
        {
            Id = workOrderId,
            WorkOrderId = workOrderId,
            WorkOrderNo = workOrderNo,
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
            ScheduleStage = scheduleStage,
            UrgencyLevel = urgencyLevel,
            ProductionFlowProperty = productionFlowProperty,
            ProductionAttentionProcess = productionAttentionProcess,
            FlowOutputRatio = 85m,
            FlowStatus = 1,
        });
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
    public async Task 一致性_工单状态覆盖与系统不一致_为错误()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent, productionFlowProperty: ProductionFlowKeys.Waiting);
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 3, // 映射档4=成品检验，系统是档2 → 不一致（原"值存疑"，现并入"错误"）
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var item = result.Items.Single();
        item.ConsistencyStatus.Should().Be("错误");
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
        // 已有计划：生产关注被人工调为 60冷轧（进度调整档），其余 3 对与系统一致（ScheduleStage=1→生产执行、紧急性空、流转正常）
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

        // 更新后仍为「进度调整」档（生产关注与系统不一致、其余 3 对一致）
        var result = await svc.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 20 });
        result.Items.Single().ConsistencyStatus.Should().Be("进度调整");
    }

    [Fact]
    public async Task PlanScheduleKeepAdjustmentAsync_非进度调整工单_生产关注照常覆盖()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO001", 1, scheduleStage: 2, productionFlowProperty: ProductionFlowKeys.Normal,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        // 已有计划：工单状态与系统不一致（ScheduleStage=3→成品检验，系统生产执行）→ 「错误」档而非进度调整
        ctx.Set<WorkOrderPlan>().Add(new WorkOrderPlan
        {
            WorkOrderId = 1,
            ScheduleStage = 3,
            UrgencyLevel = null,
            ProductionAttentionProcess = ProcessKeys.ColdRoll60,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanScheduleKeepAdjustmentAsync(new QueryParams { PageIndex = 1, PageSize = 20 });

        var plan = ctx.Set<WorkOrderPlan>().Single();
        plan.ProductionAttentionProcess.Should().Be(ProcessKeys.RoughTubeProcessing); // 非进度调整 → 生产关注覆盖为系统值
        plan.ScheduleStage.Should().Be(1); // 成品检验档同步为系统生产执行档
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

}
