using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.WorkOrder;
using MES.Services.Scheduling;
using MES.Tests.Tests;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 批次计划薄表（BatchPlanSchedule）计划安排测试：PlanAllAsync 三规则
/// 规则(1) 冷轧排程优先 → 规则(2) 重点生产批次兜底 → 规则(3) 降级
/// </summary>
public class BatchPlanScheduleServiceTests : TestBase
{
    private BatchPlanScheduleService CreateService(AppDbContext ctx) => new(ctx, CreateProcessDefinitionServiceMock());

    private ProductionBatch CreateBatch(AppDbContext ctx, string batchNo, string workOrderNo,
        BatchStatus status = BatchStatus.InProgress,
        string? currentGroupName = null, string? currentSectionName = null,
        bool? currentSectionCompleted = null,
        string? currentSpec = null, string? correspondingSpec = null,
        string? currentEquipmentName = null, string? currentOutsource = null,
        string? nextProcess = null, string? nextSectionName = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = status,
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
            CurrentValidWeight = 1000,
            CurrentGroupName = currentGroupName,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = currentSectionCompleted,
            CurrentSpec = currentSpec,
            CorrespondingSpec = correspondingSpec,
            CurrentEquipmentName = currentEquipmentName,
            CurrentOutsource = currentOutsource,
            NextProcess = nextProcess,
            NextSectionName = nextSectionName,
            RowVersion = new byte[8],
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private void SeedSummary(AppDbContext ctx, string workOrderNo,
        int scheduleStage = 1, string? urgencyLevel = null,
        string? productionAttentionProcess = null, string? productionFlowProperty = null,
        bool isPaused = false, bool isUrging = false)
    {
        int wid = Math.Abs(workOrderNo.GetHashCode());
        var summary = new WorkOrderExecutionSummary
        {
            Id = wid,
            WorkOrderId = wid,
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
            ProductionAttentionProcess = productionAttentionProcess,
            ProductionFlowProperty = productionFlowProperty,
            IsPaused = isPaused,
            IsUrging = isUrging,
        };
        ctx.Set<WorkOrderExecutionSummary>().Add(summary);
    }

    private static ProcessGroup AddProcessGroup(AppDbContext ctx, int batchId, string processName,
        int sequenceNumber, string? manufacturingSpec = null,
        int? coldRollDraw = null, int? inspection = null,
        int? cut = null, int? oilPipeCut = null, int? outerPolish = null)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batchId,
            ProcessName = processName,
            SequenceNumber = sequenceNumber,
            ManufacturingSpec = manufacturingSpec,
            ColdRolling = coldRollDraw,
            Inspection = inspection,
            CutToLength = cut,
            OilPipeCut = oilPipeCut,
            OuterPolish = outerPolish,
        };
        ctx.ProcessGroups.Add(pg);
        return pg;
    }

    private async Task<BatchPlanSchedule> SinglePlanAsync(AppDbContext ctx)
    {
        // EF InMemory 跟踪实体字段可能不即时，用 AsNoTracking 再读一遍保证断言准确
        return await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync();
    }

    private async Task<BatchPlanSchedule> SinglePlanAsync(AppDbContext ctx, int batchId)
        => await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchId);

    // ==================== 规则(3) 降级 ====================

    [Fact]
    public async Task PlanAllAsync_规则3_无冷轧排程非重点_降级()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        // BOrder 非急单：既无冷轧排程命中（无小表），重点判定前置条件（A+急/A急）也不满足
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var ok = await svc.PlanAllAsync(null);
        ok.Should().BeTrue();

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeFalse();
        plan.FlowLevel.Should().Be(5);   // 略
        plan.FlowSection.Should().BeNull();
        plan.FlowCRType.Should().BeNull();
        plan.PlanOuterDiameterSpan.Should().BeNull();
        plan.FlowExecSpec.Should().BeNull();
        plan.TargetSequence.Should().Be(0);
        plan.ExecutionSequence.Should().BeNull();
    }

    [Fact]
    public async Task PlanAllAsync_工单暂停批次照常生成薄表_暂停字段默认是()
    {
        using var ctx = CreateDbContext();
        var b1 = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var b2 = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        // WO002 工单暂停 → 批次照常纳入计划，薄表暂停字段默认=是（未暂停批默认=否）
        SeedSummary(ctx, "WO002", scheduleStage: 0, urgencyLevel: UrgencyLevelKeys.EPaused, isPaused: true);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var ok = await svc.PlanAllAsync(null);
        ok.Should().BeTrue();

        var plans = await ctx.BatchPlanSchedules.AsNoTracking().ToListAsync();
        plans.Should().HaveCount(2);
        plans.Single(x => x.BatchId == b1.Id).IsPaused.Should().BeFalse();
        plans.Single(x => x.BatchId == b2.Id).IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task PlanAllAsync_暂停按工单暂停重置_未暂停工单重置为否()
    {
        using var ctx = CreateDbContext();
        var b1 = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var b2 = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        SeedSummary(ctx, "WO002", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder, isPaused: true);
        // 预置旧值：A 手工暂停（工单未暂停）→ 全量计划重置为否；B 未暂停（工单暂停）→ 重置为是
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule { BatchId = b1.Id, IsPaused = true, FlowLevel = 5 });
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule { BatchId = b2.Id, IsPaused = false, FlowLevel = 5 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        (await SinglePlanAsync(ctx, b1.Id)).IsPaused.Should().BeFalse();
        (await SinglePlanAsync(ctx, b2.Id)).IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task PlanAllAsync_抢单统一由等级判定_优先急为是其余为否()
    {
        using var ctx = CreateDbContext();
        // 批次 A：规则2′ 冷轧排程命中（等级 2 顺位急 非优先急），催单=是 → 抢单=否（催单不再驱动抢单）
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal,
            isUrging: true);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        // 批次 B：降级（非急单），催单=是 → 抢单=否
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO002",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal,
            isUrging: true);
        // 批次 C：规则1′ 荒管处理重点批次（等级 1 优先急）→ 抢单=是
        var batchC = CreateBatch(ctx, "B003", "WO003", BatchStatus.InProgress);
        AddProcessGroup(ctx, batchC.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "219*8", cut: 1, outerPolish: 2);
        SeedSummary(ctx, "WO003",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing,
            productionFlowProperty: ProductionFlowKeys.Normal,
            isUrging: false);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var planA = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id);
        planA.IsFlow.Should().BeTrue();
        planA.FlowLevel.Should().Be(2);
        planA.IsGrabOrder.Should().BeFalse();   // 等级=顺位急(2) 非优先急 → 抢单=否（即使催单=是）

        var planB = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchB.Id);
        planB.IsFlow.Should().BeFalse();
        planB.IsGrabOrder.Should().BeFalse();   // 降级且催单=是 → 抢单=否

        var planC = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchC.Id);
        planC.IsFlow.Should().BeTrue();
        planC.FlowLevel.Should().Be(1);         // 规则1′ 恒优先急
        planC.IsGrabOrder.Should().BeTrue();    // 等级=优先急(1) → 抢单=是
    }

    [Fact]
    public async Task PlanAllAsync_成品检验状态批次也生成薄表()
    {
        using var ctx = CreateDbContext();
        // 成品检验阶段批次状态为 InFinalInspection（≠ None/InProgress）→ 计划安排必须纳入（与列表 Status != Completed 同口径）
        var b1 = CreateBatch(ctx, "B001", "WO001", BatchStatus.InFinalInspection,
            currentSectionName: SectionKeys.Inspection, currentSectionCompleted: false);
        CreateBatch(ctx, "B002", "WO002", BatchStatus.Completed);
        SeedSummary(ctx, "WO001", scheduleStage: 4, urgencyLevel: UrgencyLevelKeys.BOrder);
        SeedSummary(ctx, "WO002", scheduleStage: 4, urgencyLevel: UrgencyLevelKeys.BOrder);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var ok = await svc.PlanAllAsync(null);
        ok.Should().BeTrue();

        var plans = await ctx.BatchPlanSchedules.AsNoTracking().ToListAsync();
        plans.Should().HaveCount(1);
        plans[0].BatchId.Should().Be(b1.Id);
    }

    [Fact]
    public async Task PlanAllAsync_规则3_在产降级批次_执行序按现执行序填入()
    {
        using var ctx = CreateDbContext();
        // 在产批次：当前生产模式冷轧60、冷轧拔工段未完成 → 现执行序 = 冷轧拔工段序 1 - 0.5（工段完工=否）
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2, coldRollDraw: 1);
        // BOrder 非急单：既无冷轧排程命中，重点判定也不满足 → 规则3 降级
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeFalse();
        plan.FlowLevel.Should().Be(5);   // 略
        plan.TargetSequence.Should().Be(0);
        // 即使流转=否，执行序仍按状态跟踪"现执行序"填入（供执行反馈「达标」快照对比与列表展示；工段未完工 → 半档 0.5）
        plan.ExecutionSequence.Should().Be(0.5m);
    }

    // ==================== 规则(2) 重点生产批次兜底 ====================

    [Fact]
    public async Task PlanAllAsync_规则2_荒管处理重点批次_兜底填充()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        // 未产批次（无当前生产模式）：执行序视为 0，0 < 相应工段序(2) → 重点
        // 相应工段序按配置表主工段推导：荒管处理 → 外抛（真库配置），本组 CutToLength=1 → OuterPolish=2
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "219*8", cut: 1, outerPolish: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        // 2026-12-03 兜底分两档：后续已无冷轧/冷拔 → 优先急(1)（本组仅外抛/定尺，无冷轧拔工段）
        plan.FlowLevel.Should().Be(1);
        plan.IsGrabOrder.Should().BeTrue();   // 流转=是且等级=优先急 → 默认抢单=是
        plan.FlowSection.Should().Be(SectionKeys.OuterPolish);          // 反套：目标工段=主工段「外抛」
        plan.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);   // 反套：目标生产模式=荒管处理
        plan.PlanOuterDiameterSpan.Should().BeNull();
        plan.FlowExecSpec.Should().Be("219*8");   // 反套：命中生产模式的制造规格
        plan.TargetSequence.Should().Be(2);        // 相应工段序 = 检验工段序
        plan.ExecutionSequence.Should().BeNull();
    }

    [Fact]
    public async Task PlanAllAsync_规则2_在制检重点批次_流转目标在制检()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        // 未产批次：执行序视为 0，0 < 相应工段序(2) → 重点
        AddProcessGroup(ctx, batch.Id, ProcessKeys.InProcessRepair, 1,
            manufacturingSpec: "219*8", inspection: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.InProcessRepair,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        // 2026-12-03 兜底分两档：后续已无冷轧/冷拔 → 优先急(1)（本组仅表检工段）
        plan.FlowLevel.Should().Be(1);
        plan.FlowSection.Should().Be(SectionKeys.Inspection);           // 反套：目标工段=主工段「表检」
        plan.FlowCRType.Should().Be(ProcessKeys.InProcessRepair);        // 反套：目标生产模式=在制检
    }

    [Fact]
    public async Task PlanAllAsync_规则2_冷轧类关注生产模式_流转目标冷轧()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 1,
            manufacturingSpec: "219*8", coldRollDraw: 1);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(2);   // 急
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);   // 反套：目标工段=冷轧拔
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);     // 反套：目标生产模式=冷轧60
    }

    // ==================== 规则(1) 冷轧排程优先 ====================

    [Fact]
    public async Task PlanAllAsync_规则1_冷轧排程命中_按实时值填充()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        // 冷轧拔(1) 后接表检(2)：2026-12-03 起完工冷轧目标序取冷轧拔自身工位号，工段=冷轧
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        // 关注生产模式 ≠ 命中冷轧排程行生产模式 → AttentionMatchesCurrentCR=false → 排程档位 2 急
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(2);                    // 实时档位 2 急 → 薄表 2 急
        plan.IsGrabOrder.Should().BeFalse();              // 非优先急 → 默认抢单=否
        // 完工冷轧：目标序=冷轧拔自身工位号 1 → 反套到冷轧工段（2026-12-03 起不再 +1）
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        plan.PlanOuterDiameterSpan.Should().Be("110-89");
        plan.FlowExecSpec.Should().Be("89*8");
        plan.TargetSequence.Should().Be(1);               // 冷轧拔工位号
        plan.ExecutionSequence.Should().Be(0.5m);         // 当前生产模式冷轧拔工段序 1 - 0.5（工段未完工）
        plan.CompletionGoal.Should().BeTrue();            // 完工冷轧 → 完工目标
    }

    [Fact]
    public async Task PlanAllAsync_规则1_急加档位_映射薄表急加()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1);
        // 关注生产模式 == 命中冷轧排程行生产模式 → AttentionMatchesCurrentCR=true → 排程档位 1 优先急
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(1);   // 实时档位 1 优先急 → 薄表 1 优先急
        plan.IsGrabOrder.Should().BeTrue();   // 流转=是且等级=优先急 → 默认抢单=是
    }

    [Fact]
    public async Task PlanAllAsync_规则1_计划备注默认填充待轧设备号()
    {
        using var ctx = CreateDbContext();
        // 待轧批次：在轧设备为空 → 待轧要求场景1 匹配本层冷轧维度（命中冷轧排程 MachineNo）
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
            MachineNo = "60-1#；60-2#",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        // 计划备注默认 = 关联冷轧排程的待轧设备号
        plan.PlanRemark.Should().Be("60-1#；60-2#");
    }

    [Fact]
    public async Task PlanAllAsync_规则2_成品批次_按Finished产类命中冷轧排程()
    {
        using var ctx = CreateDbContext();
        // 回归（批次 2602-354 形态）：当前组已完成 → 待产=在制检（非冷轧）→ 下层 LG60 未轧。
        // 批次制造规格 == 冷轧行制造规格 且 制造物品=订单成品 → 产类=Finished，
        // 待轧匹配键必须是 ...|Finished 才能命中冷轧排程行。
        // （PlanAllAsync 曾漏赋值 ManufacturingItem/Specification → 产类恒 InProgress → 命不中 → 误入重点兜底）
        // 关注生产模式=ColdRoll50（非规则1′ 白名单且批次无该生产模式行 → 非重点批次 → 走规则2′ 冷轧排程）
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.RoughTubeProcessing,
            currentSectionName: SectionKeys.Inspection,
            currentSectionCompleted: true,
            nextProcess: ProcessKeys.InProcessRepair);
        batch.Specification = "89*8";
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "110*8", inspection: 1);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.InProcessRepair, 2,
            manufacturingSpec: "110*8", inspection: 1);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 3,
            manufacturingSpec: "89*8", coldRollDraw: 1);
        // 关注生产模式=ColdRoll50 ≠ 命中冷轧层 LG60 → 档位 2 顺位急
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.APlusUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",      // 下层坯料 = 在制检制造规格
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.Finished,   // 关键：成品产类
            CompletionType = "None",
            RollType = "Urgent",
            MachineNo = "LG60-1#",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(2);                                  // 顺位急
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);          // 反套：目标工段=冷轧拔
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        plan.PlanOuterDiameterSpan.Should().Be("110-89");
        plan.FlowExecSpec.Should().Be("89*8");
        plan.TargetSequence.Should().Be(2.5m);                          // 冷轧工段全局号 3 - 0.5（待轧 → 生产中目标半档）
        plan.PlanRemark.Should().Be("LG60-1#");
    }

    // ==================== 已有计划记录：自动字段重置覆盖（含抢单按默认重置） ====================

    [Fact]
    public async Task PlanAllAsync_已有计划记录_覆盖自动字段_抢单重置为默认_重置备注()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batch.Id,
            IsFlow = true,
            FlowLevel = 3,
            FlowSection = "手工目标",
            FlowCRType = ProcessKeys.ColdRoll60,
            PlanOuterDiameterSpan = "手工跨度",
            FlowExecSpec = "手工规格",
            TargetSequence = 99,
            ExecutionSequence = 88,
            IsGrabOrder = true,
            PlanRemark = "手工备注",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = ctx.BatchPlanSchedules.AsNoTracking().Single();
        // 降级覆盖自动字段
        plan.IsFlow.Should().BeFalse();
        plan.FlowLevel.Should().Be(5);
        plan.TargetSequence.Should().Be(0);
        plan.ExecutionSequence.Should().BeNull();
        // 抢单按自动规则重置为默认（降级 → 否）；备注被计划安排重置（本测试批次无排程匹配 → 待轧设备号空 → 清空）
        plan.IsGrabOrder.Should().BeFalse();
        plan.PlanRemark.Should().BeNull();
    }

    [Fact]
    public async Task PlanAllAsync_已有计划记录_计划安排重置备注为设备号()
    {
        using var ctx = CreateDbContext();
        // 批次 A：已有非空备注；批次 B：已有空备注；两者均待轧（在轧设备为空）命中冷轧排程设备号
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1);
        AddProcessGroup(ctx, batchB.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batchB.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSummary(ctx, "WO002",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
            MachineNo = "60-1#；60-2#",
        });
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batchA.Id,
            IsFlow = false,
            FlowLevel = 5,
            PlanRemark = "手工备注",
        });
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batchB.Id,
            IsFlow = false,
            FlowLevel = 5,
            PlanRemark = null,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        // 计划安排=重置备注：先清空再填充冷轧计划的待轧设备号（手工更改仅在未点计划安排时保留）
        var planA = ctx.BatchPlanSchedules.AsNoTracking().Single(x => x.BatchId == batchA.Id);
        planA.PlanRemark.Should().Be("60-1#；60-2#");   // 原有"手工备注"被重置为设备号
        var planB = ctx.BatchPlanSchedules.AsNoTracking().Single(x => x.BatchId == batchB.Id);
        planB.PlanRemark.Should().Be("60-1#；60-2#");   // 空备注同样填充设备号
    }

    [Fact]
    public async Task SaveAsync_暂停与恢复_保留原流转字段_不改DB原目标()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 1. 预置已有计划行（流转字段 + 目标组快照）
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batch.Id,
            IsFlow = true,
            FlowLevel = 1,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            PlanOuterDiameterSpan = "span",
            FlowExecSpec = "spec",
            TargetSequence = 5,
            ExecutionSequence = 3,
        });
        await ctx.SaveChangesAsync();

        // 2. 暂停=是：前端带真实目标组（无读时覆盖），目标组与 DB 一致 → 跳过目标应用，流转字段保留
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            IsPaused = true,
            IsFlow = false,
            FlowLevel = 5,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            CompletionGoal = null,
        });

        var paused = ctx.BatchPlanSchedules.AsNoTracking().Single(x => x.BatchId == batch.Id);
        paused.IsPaused.Should().BeTrue();
        paused.IsFlow.Should().BeTrue();      // 保留原流转
        paused.FlowLevel.Should().Be(1);
        paused.FlowSection.Should().Be("F");
        paused.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        paused.PlanOuterDiameterSpan.Should().Be("span");
        paused.FlowExecSpec.Should().Be("spec");
        paused.TargetSequence.Should().Be(5);
        paused.ExecutionSequence.Should().Be(3);

        // 3. 切回"否"：目标组未变 → 同样保留 DB 原目标与流转
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            IsPaused = false,
            IsFlow = false,
            FlowLevel = 5,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            CompletionGoal = null,
        });

        var resumed = ctx.BatchPlanSchedules.AsNoTracking().Single(x => x.BatchId == batch.Id);
        resumed.IsPaused.Should().BeFalse();
        resumed.IsFlow.Should().BeTrue();      // 保留原流转
        resumed.FlowLevel.Should().Be(1);
        resumed.FlowSection.Should().Be("F");
        resumed.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        resumed.PlanOuterDiameterSpan.Should().Be("span");
        resumed.FlowExecSpec.Should().Be("spec");
        resumed.TargetSequence.Should().Be(5);
        resumed.ExecutionSequence.Should().Be(3);

        // 抢单/备注仍可正常保存（目标组与 DB 一致 → 不触发目标校验/重算）
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            IsGrabOrder = true,
            PlanRemark = "备注",
        });
        var grab = ctx.BatchPlanSchedules.AsNoTracking().Single(x => x.BatchId == batch.Id);
        grab.IsGrabOrder.Should().BeTrue();
        grab.PlanRemark.Should().Be("备注");
        grab.IsFlow.Should().BeTrue(); // 流转字段依旧不受影响
        grab.FlowSection.Should().Be("F");
        grab.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
    }

    // ==================== 手工目标组 / 手工调整标记 ====================

    [Fact]
    public async Task SaveAsync_手工目标_重算派生字段并置手工标记()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            FlowSection = SectionKeys.ColdRolling,
            CompletionGoal = true,
        });

        var plan = await SinglePlanAsync(ctx);
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);
        plan.CompletionGoal.Should().BeTrue();
        plan.TargetSequence.Should().Be(1);              // ColdRoll60 冷轧拔工段全局工位号
        plan.FlowExecSpec.Should().Be("89*8");           // 目标生产模式制造规格
        plan.PlanOuterDiameterSpan.Should().Be("110-89"); // 冷轧类：前一工序坯料外径-轧制外径
        plan.IsManualAdjusted.Should().BeTrue();
    }

    [Fact]
    public async Task SaveAsync_手工目标_半套或非法组合_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 1,
            manufacturingSpec: "89*8", coldRollDraw: 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var noSection = () => svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            CompletionGoal = true,
        });
        var ex1 = await Assert.ThrowsAsync<BusinessException>(noSection);
        ex1.Message.Should().Contain("请先选择目标工段");

        var noProcess = () => svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowSection = SectionKeys.ColdRolling,
        });
        var ex2 = await Assert.ThrowsAsync<BusinessException>(noProcess);
        ex2.Message.Should().Contain("请先选择目标道次");

        var badProcess = () => svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll50,
            FlowSection = SectionKeys.ColdRolling,
        });
        var ex3 = await Assert.ThrowsAsync<BusinessException>(badProcess);
        ex3.Message.Should().Contain("不存在目标道次");

        var badSection = () => svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            FlowSection = SectionKeys.OuterPolish,
        });
        var ex4 = await Assert.ThrowsAsync<BusinessException>(badSection);
        ex4.Message.Should().Contain("不存在目标工段");
    }

    [Fact]
    public async Task SaveAsync_手工目标_不支持生产中的工段_抛业务异常()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        // 外抛工段不存在「生产中」状态（仅变形三工段 + 去油/酸洗支持）
        var ex = await Assert.ThrowsAsync<BusinessException>(() => svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = false,
        }));
        ex.Message.Should().Contain("不存在「生产中」状态");

        // 同一工段改选「完工」可通过
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
        });
        var plan = await SinglePlanAsync(ctx);
        plan.FlowSection.Should().Be(SectionKeys.OuterPolish);
        plan.CompletionGoal.Should().BeTrue();
    }

    [Fact]
    public async Task SaveAsync_手工目标_去油酸洗支持生产中_保存成功()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var pg = AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        pg.Degrease = 1;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.Degrease,
            CompletionGoal = false,
        });
        var plan = await SinglePlanAsync(ctx);
        plan.FlowSection.Should().Be(SectionKeys.Degrease);
        plan.CompletionGoal.Should().BeFalse();
        plan.TargetSequence.Should().Be(0.5m);   // 去油全局工位号 1 - 0.5（完工目标=生产中半档）
        plan.IsManualAdjusted.Should().BeTrue();
    }

    [Fact]
    public async Task SaveAsync_手工目标_改回系统自动值_标记为自动_备注不计入()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        // 规则1 命中冷轧排程：自动目标 = 冷轧60 / 冷轧拔 / 完工(true)
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 手工改成「生产中」(≠ 自动 完工) → 手工调整
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            FlowSection = SectionKeys.ColdRolling,
            CompletionGoal = false,
            PlanRemark = "手工备注",
        });
        var manual = await SinglePlanAsync(ctx);
        manual.IsManualAdjusted.Should().BeTrue();
        manual.PlanRemark.Should().Be("手工备注");

        // 改回系统自动值（完工）→ 自动；仅改备注不影响判定
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            FlowSection = SectionKeys.ColdRolling,
            CompletionGoal = true,
            PlanRemark = "另一条备注",
        });
        var auto = await SinglePlanAsync(ctx);
        auto.IsManualAdjusted.Should().BeFalse();
        auto.PlanRemark.Should().Be("另一条备注");
    }

    [Fact]
    public async Task SaveAsync_手工目标_暂停与恢复均不改DB原目标()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
        });
        var manual = await SinglePlanAsync(ctx);
        manual.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);
        manual.FlowSection.Should().Be(SectionKeys.OuterPolish);
        manual.TargetSequence.Should().Be(2);
        manual.IsManualAdjusted.Should().BeTrue();

        // 暂停：前端带真实手工目标组（无读时覆盖）→ 目标组不变、跳过目标应用，DB 原目标保留
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            IsPaused = true,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
        });
        var paused = await SinglePlanAsync(ctx);
        paused.IsPaused.Should().BeTrue();
        paused.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);
        paused.FlowSection.Should().Be(SectionKeys.OuterPolish);
        paused.CompletionGoal.Should().BeTrue();
        paused.IsManualAdjusted.Should().BeTrue();   // 暂停（与工单暂停自动默认不一致）计入手工

        // 恢复（原暂停 → 现未暂停）：同样带真实目标组 → 保留 DB 原目标
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            IsPaused = false,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
        });
        var resumed = await SinglePlanAsync(ctx);
        resumed.IsPaused.Should().BeFalse();
        resumed.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);
        resumed.FlowSection.Should().Be(SectionKeys.OuterPolish);
        resumed.CompletionGoal.Should().BeTrue();
        resumed.IsManualAdjusted.Should().BeTrue();   // 手工目标 ≠ 自动默认 → 仍为手工
    }

    [Fact]
    public async Task SaveAsync_手工目标_清空目标组恢复无目标()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
        });
        (await SinglePlanAsync(ctx)).FlowSection.Should().Be(SectionKeys.OuterPolish);

        // 三项目标全空 → 清空目标组与派生字段
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = null,
            FlowSection = null,
            CompletionGoal = null,
        });
        var cleared = await SinglePlanAsync(ctx);
        cleared.FlowCRType.Should().BeNull();
        cleared.FlowSection.Should().BeNull();
        cleared.CompletionGoal.Should().BeNull();
        cleared.TargetSequence.Should().BeNull();
        cleared.FlowExecSpec.Should().BeNull();
        cleared.PlanOuterDiameterSpan.Should().BeNull();
    }

    // ==================== 全量计划 / 进度调整保留计划 ====================

    [Fact]
    public async Task PlanAllAsync_全量_重置手工目标与备注_清手工标记_抢单重置为默认()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
            MachineNo = "60-1#",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        // 手工目标 + 手工备注 + 抢单
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
            IsGrabOrder = true,
            PlanRemark = "手工备注",
        });
        (await SinglePlanAsync(ctx)).IsManualAdjusted.Should().BeTrue();

        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        // 全量计划 = 重置覆盖：目标组/派生字段/备注/抢单按三规则重置，手工标记清空
        // （本场景 B顺 → 等级=一般(4)，非优先急 → 抢单默认=否，原手工 true 被重置）
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);
        plan.CompletionGoal.Should().BeTrue();
        plan.TargetSequence.Should().Be(3);   // 荒管处理占 1/2 号 → 冷轧拔全局工位号 3
        plan.FlowExecSpec.Should().Be("89*8");
        plan.PlanRemark.Should().BeNull();   // 在轧场景无待轧设备号 → 重置为空
        plan.IsManualAdjusted.Should().BeFalse();
        plan.IsGrabOrder.Should().BeFalse();
    }

    [Fact]
    public async Task SaveAsync_手动关闭抢单_置手工标记_改回自动默认_恢复自动()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        // 关注生产模式 == 命中冷轧排程行生产模式 → 排程档位 1 优先急 → 自动默认抢单=是
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);
        var auto = await SinglePlanAsync(ctx);
        auto.IsFlow.Should().BeTrue();
        auto.FlowLevel.Should().Be(1);
        auto.IsGrabOrder.Should().BeTrue();          // 自动默认抢单=是
        auto.IsManualAdjusted.Should().BeFalse();

        // 手动关闭抢单（目标组与自动一致 → 不触发目标重算）→ 手工调整
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = auto.FlowCRType,
            FlowSection = auto.FlowSection,
            CompletionGoal = auto.CompletionGoal,
            IsGrabOrder = false,
        });
        var manual = await SinglePlanAsync(ctx);
        manual.IsGrabOrder.Should().BeFalse();
        manual.IsManualAdjusted.Should().BeTrue();

        // 改回自动默认（是）→ 自动
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batch.Id,
            FlowCRType = auto.FlowCRType,
            FlowSection = auto.FlowSection,
            CompletionGoal = auto.CompletionGoal,
            IsGrabOrder = true,
        });
        var backToAuto = await SinglePlanAsync(ctx);
        backToAuto.IsGrabOrder.Should().BeTrue();
        backToAuto.IsManualAdjusted.Should().BeFalse();
    }

    [Fact]
    public async Task PlanKeepAdjustmentAsync_手工抢单保留_自动行抢单按默认刷新()
    {
        using var ctx = CreateDbContext();
        // 两批次均为优先急（流转=是且等级=1）→ 自动默认抢单=是
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        foreach (var bid in new[] { batchA.Id, batchB.Id })
        {
            AddProcessGroup(ctx, bid, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
            AddProcessGroup(ctx, bid, ProcessKeys.ColdRoll60, 2,
                manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        }
        foreach (var wo in new[] { "WO001", "WO002" })
        {
            SeedSummary(ctx, wo,
                scheduleStage: 3,
                urgencyLevel: UrgencyLevelKeys.AUrgent,
                productionAttentionProcess: ProcessKeys.ColdRoll60,
                productionFlowProperty: ProductionFlowKeys.Normal);
        }
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        // 批次 B 预置自动行（旧默认抢单=否，IsManualAdjusted=false）
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batchB.Id,
            IsFlow = true,
            FlowLevel = 1,
            FlowSection = SectionKeys.ColdRolling,
            FlowCRType = ProcessKeys.ColdRoll60,
            CompletionGoal = true,
            IsGrabOrder = false,
            IsManualAdjusted = false,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        // 批次 A 手工关闭抢单 → 手工调整行
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batchA.Id,
            FlowCRType = ProcessKeys.ColdRoll60,
            FlowSection = SectionKeys.ColdRolling,
            CompletionGoal = true,
            IsGrabOrder = false,
        });
        (await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id))
            .IsManualAdjusted.Should().BeTrue();

        await svc.PlanKeepAdjustmentAsync(null);

        // 批次 A：手工抢单保留（否），流转/等级照常刷新
        var planA = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id);
        planA.IsGrabOrder.Should().BeFalse();
        planA.IsManualAdjusted.Should().BeTrue();
        planA.IsFlow.Should().BeTrue();
        planA.FlowLevel.Should().Be(1);

        // 批次 B：自动行抢单按默认刷新为 是
        var planB = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchB.Id);
        planB.IsGrabOrder.Should().BeTrue();
        planB.IsManualAdjusted.Should().BeFalse();
    }

    [Fact]
    public async Task PlanKeepAdjustmentAsync_手工行暂停保留_自动行暂停按工单暂停重置()
    {
        using var ctx = CreateDbContext();
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        // A：工单未暂停，手工改暂停=是 → 手工行；B：工单暂停，自动行预置暂停=否
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        SeedSummary(ctx, "WO002", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder, isPaused: true);
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule { BatchId = batchB.Id, IsPaused = false, FlowLevel = 5, IsManualAdjusted = false });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batchA.Id,
            IsPaused = true,
        });
        (await SinglePlanAsync(ctx, batchA.Id)).IsManualAdjusted.Should().BeTrue();

        await svc.PlanKeepAdjustmentAsync(null);

        // A：手工暂停（手工行）保留
        (await SinglePlanAsync(ctx, batchA.Id)).IsPaused.Should().BeTrue();
        // B：自动行暂停按自动默认（工单暂停=是）重置
        (await SinglePlanAsync(ctx, batchB.Id)).IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task PlanKeepAdjustmentAsync_手工行保留目标与备注_自动行照常刷新()
    {
        using var ctx = CreateDbContext();
        // 批次 A：手工调整行
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        // 批次 B：自动行
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        foreach (var bid in new[] { batchA.Id, batchB.Id })
        {
            AddProcessGroup(ctx, bid, ProcessKeys.RoughTubeProcessing, 1,
                manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
            AddProcessGroup(ctx, bid, ProcessKeys.ColdRoll60, 2,
                manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        }
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSummary(ctx, "WO002",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
            MachineNo = "60-1#",
        });
        // 批次 B 预置自动行（带旧自动值 + 手工备注，但 IsManualAdjusted=false）
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batchB.Id,
            IsFlow = false,
            FlowLevel = 5,
            FlowSection = null,
            FlowCRType = null,
            TargetSequence = 0,
            PlanRemark = "自动行手工备注",
            IsManualAdjusted = false,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        // 批次 A 手工调整：目标改为 荒管处理 / 外抛，完工=完工
        await svc.SaveAsync(new BatchPlanScheduleDto
        {
            BatchId = batchA.Id,
            FlowCRType = ProcessKeys.RoughTubeProcessing,
            FlowSection = SectionKeys.OuterPolish,
            CompletionGoal = true,
            PlanRemark = "手工备注A",
        });
        (await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id))
            .IsManualAdjusted.Should().BeTrue();

        var ok = await svc.PlanKeepAdjustmentAsync(null);
        ok.Should().BeTrue();

        // 批次 A：目标组/备注/手工标记保留，目标序/执行规格/外径跨度按保留目标重算，流转/等级/执行序刷新
        var planA = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id);
        planA.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);
        planA.FlowSection.Should().Be(SectionKeys.OuterPolish);
        planA.CompletionGoal.Should().BeTrue();
        planA.PlanRemark.Should().Be("手工备注A");
        planA.IsManualAdjusted.Should().BeTrue();
        planA.TargetSequence.Should().Be(2);          // 荒管处理外抛工段全局工位号
        planA.FlowExecSpec.Should().Be("110*8");      // 荒管处理制造规格
        planA.PlanOuterDiameterSpan.Should().BeNull(); // 非冷轧/冷拔目标 → 无外径跨度
        planA.IsFlow.Should().BeTrue();               // 流转按三规则刷新
        planA.FlowLevel.Should().Be(2);               // 档位2 → 薄表2
        planA.ExecutionSequence.Should().Be(2.5m);    // 执行序按三规则刷新（冷轧拔全局工位号 3 - 0.5 未完工）

        // 批次 B：自动行照常全量刷新（目标/备注重置为自动值）
        var planB = await ctx.BatchPlanSchedules.AsNoTracking().SingleAsync(x => x.BatchId == batchB.Id);
        planB.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        planB.FlowSection.Should().Be(SectionKeys.ColdRolling);
        planB.CompletionGoal.Should().BeTrue();
        planB.PlanRemark.Should().BeNull();   // 在轧场景无待轧设备号 → 重置为空
        planB.TargetSequence.Should().Be(3);
        planB.PlanOuterDiameterSpan.Should().Be("110-89");
        planB.ExecutionSequence.Should().Be(2.5m);    // 冷轧拔全局工位号 3 - 0.5 未完工
        planB.IsManualAdjusted.Should().BeFalse();
        planB.IsGrabOrder.Should().BeFalse();   // 等级=顺位急(2) 非优先急 → 抢单默认=否
    }

    [Fact]
    public async Task PlanKeepAdjustmentAsync_手工目标组合失效_保留原快照不抛异常()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        // 手工标记行：目标组合在批次生产模式中已不存在（模拟生产模式调整），原快照保留
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule
        {
            BatchId = batch.Id,
            FlowCRType = ProcessKeys.ColdRoll50,
            FlowSection = SectionKeys.ColdRolling,
            CompletionGoal = true,
            TargetSequence = 7,
            FlowExecSpec = "旧规格",
            PlanOuterDiameterSpan = "旧跨度",
            PlanRemark = "手工备注",
            IsManualAdjusted = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var ok = await svc.PlanKeepAdjustmentAsync(null);
        ok.Should().BeTrue();

        var plan = await SinglePlanAsync(ctx);
        plan.FlowCRType.Should().Be(ProcessKeys.ColdRoll50);
        plan.FlowSection.Should().Be(SectionKeys.ColdRolling);
        plan.CompletionGoal.Should().BeTrue();
        plan.TargetSequence.Should().Be(7);
        plan.FlowExecSpec.Should().Be("旧规格");
        plan.PlanOuterDiameterSpan.Should().Be("旧跨度");
        plan.PlanRemark.Should().Be("手工备注");
        plan.IsManualAdjusted.Should().BeTrue();
    }

    // ==================== 规则(1′) 重点生产批次（关注模式 ∈ 荒抛检/在制检/成检/弯管/打波/打翅） ====================

    [Fact]
    public async Task PlanAllAsync_规则1_成检重点批次_目标包装入库优先急抢单()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var pg = AddProcessGroup(ctx, batch.Id, ProcessKeys.AdditionalFinalInspection, 1,
            manufacturingSpec: "89*8");
        pg.Packing = 1;
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.AdditionalFinalInspection,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(1);                                     // 规则1′ 恒优先急
        plan.IsGrabOrder.Should().BeTrue();                                // 优先急 → 抢单=是
        plan.FlowCRType.Should().Be(ProcessKeys.AdditionalFinalInspection); // 目标道次=关注的生产模式
        plan.FlowSection.Should().Be(SectionKeys.Packing);                 // 目标工段=配置表主工段 包装入库
        plan.FlowExecSpec.Should().Be("89*8");
        plan.TargetSequence.Should().Be(1);                                // 主工段全局工位号
        plan.CompletionGoal.Should().BeTrue();                             // 完工目标=完工
        plan.PlanOuterDiameterSpan.Should().BeNull();
        plan.PlanRemark.Should().BeNull();
    }

    [Fact]
    public async Task PlanAllAsync_规则1_弯管重点批次_目标其他变形()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var pg = AddProcessGroup(ctx, batch.Id, ProcessKeys.PipeBending, 1,
            manufacturingSpec: "76*3");
        pg.OtherDeformation = 1;
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.PipeBending,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(1);
        plan.IsGrabOrder.Should().BeTrue();
        plan.FlowCRType.Should().Be(ProcessKeys.PipeBending);
        plan.FlowSection.Should().Be(SectionKeys.OtherDeformation);        // 变形三模式 → 其他变形
        plan.FlowExecSpec.Should().Be("76*3");
        plan.TargetSequence.Should().Be(1);
        plan.CompletionGoal.Should().BeTrue();
        plan.PlanRemark.Should().BeNull();
    }

    [Fact]
    public async Task PlanAllAsync_规则1_优先于冷轧排程_重点批次走关注模式()
    {
        using var ctx = CreateDbContext();
        // 未产批次：规则1′ 命中（荒管处理重点）→ G13 走规则1′；同时批次有冷轧层（G11 兜底流转=是）
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var plan = await SinglePlanAsync(ctx);
        // 规则1′ 优先：目标组=荒管处理/外抛而非冷轧层
        plan.IsFlow.Should().BeTrue();
        plan.FlowLevel.Should().Be(1);
        plan.FlowSection.Should().Be(SectionKeys.OuterPolish);
        plan.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);
        plan.TargetSequence.Should().Be(2);
        // G11 薄表仍固化实时冷轧口径（重点兜底：流转=是、顺位急=2）
        var cold = await ctx.BatchColdRollPlans.AsNoTracking().SingleAsync(x => x.BatchId == batch.Id);
        cold.IsFlow.Should().BeTrue();
        cold.ScheduleTier.Should().Be(2);
    }

    // ==================== 动态切换：执行序到达关注工段完工 → 掉出重点批次落规则2′ ====================

    [Fact]
    public async Task RefreshBatchAsync_关注工段完工后_自动行切回规则2_半档仍重点()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.RoughTubeProcessing,
            currentSectionName: SectionKeys.OuterPolish,
            currentSectionCompleted: false);   // 半档：外抛工段序 2 - 0.5 = 1.5 < 2 仍重点
        AddProcessGroup(ctx, batch.Id, ProcessKeys.RoughTubeProcessing, 1,
            manufacturingSpec: "110*8", cut: 1, outerPolish: 2);
        AddProcessGroup(ctx, batch.Id, ProcessKeys.ColdRoll60, 2,
            manufacturingSpec: "89*8", coldRollDraw: 1);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.RoughTubeProcessing,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        // 半档（生产中）：仍属重点批次 → 规则1′
        var planBefore = await SinglePlanAsync(ctx);
        planBefore.IsFlow.Should().BeTrue();
        planBefore.FlowLevel.Should().Be(1);
        planBefore.FlowSection.Should().Be(SectionKeys.OuterPolish);
        planBefore.TargetSequence.Should().Be(2);

        // 关注工段完工（执行序 2 → 不再 < 2）→ 掉出重点批次 → 自动切回规则2′（无冷轧排程命中 → 降级）
        var entity = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch.Id);
        entity.CurrentSectionCompleted = true;
        await ctx.SaveChangesAsync();

        await svc.RefreshBatchAsync(batch.Id);

        var planAfter = await SinglePlanAsync(ctx);
        planAfter.IsFlow.Should().BeFalse();
        planAfter.FlowLevel.Should().Be(5);
        planAfter.TargetSequence.Should().Be(0);
        planAfter.IsManualAdjusted.Should().BeFalse();
        // G11 薄表快照同步刷新为降级档位 6 略
        var coldAfter = await ctx.BatchColdRollPlans.AsNoTracking().SingleAsync(x => x.BatchId == batch.Id);
        coldAfter.IsFlow.Should().BeFalse();
        coldAfter.ScheduleTier.Should().Be(6);
    }

    // ==================== G11「关联冷轧排程」薄表快照 ====================

    [Fact]
    public async Task PlanAllAsync_G11薄表_同批写入冷轧排程快照_降级写略档()
    {
        using var ctx = CreateDbContext();
        // 批次 A：规则2′ 冷轧排程命中（等级 2 顺位急）
        var batchA = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            currentSpec: "89*8",
            correspondingSpec: "76*8",
            currentEquipmentName: "M1");
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.RoughTubeProcessing, 1, manufacturingSpec: "110*8");
        AddProcessGroup(ctx, batchA.Id, ProcessKeys.ColdRoll60, 2, manufacturingSpec: "89*8", coldRollDraw: 1, inspection: 2);
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionAttentionProcess: ProcessKeys.ColdRoll50,
            productionFlowProperty: ProductionFlowKeys.Normal);
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "110*8",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        // 批次 B：降级
        var batchB = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO002",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.BOrder,
            productionAttentionProcess: ProcessKeys.ColdRoll60,
            productionFlowProperty: ProductionFlowKeys.Normal);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var coldA = await ctx.BatchColdRollPlans.AsNoTracking().SingleAsync(x => x.BatchId == batchA.Id);
        coldA.IsFlow.Should().BeTrue();
        coldA.ScheduleTier.Should().Be(2);
        coldA.TargetProcessType.Should().Be(ProcessKeys.ColdRoll60);
        coldA.TargetSection.Should().Be(SectionKeys.ColdRolling);
        coldA.TargetExecSpec.Should().Be("89*8");
        coldA.TargetSequence.Should().Be(1);
        coldA.CompletionGoal.Should().BeTrue();
        coldA.OuterDiameterSpan.Should().Be("110-89");

        var coldB = await ctx.BatchColdRollPlans.AsNoTracking().SingleAsync(x => x.BatchId == batchB.Id);
        coldB.IsFlow.Should().BeFalse();
        coldB.ScheduleTier.Should().Be(6);   // 降级 → 略
        coldB.TargetSequence.Should().BeNull();
        coldB.OuterDiameterSpan.Should().BeNull();
    }

    [Fact]
    public async Task RefreshBatchesAsync_已完成批次_同步清理两表孤儿行()
    {
        using var ctx = CreateDbContext();
        var batch1 = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var batch2 = CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        SeedSummary(ctx, "WO002", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);
        (await ctx.BatchPlanSchedules.AsNoTracking().CountAsync()).Should().Be(2);
        (await ctx.BatchColdRollPlans.AsNoTracking().CountAsync()).Should().Be(2);

        // 批次 2 完成 → 刷新增量只处理批次 1，批次 2 两表行按孤儿清理
        var entity2 = await ctx.ProductionBatches.SingleAsync(b => b.Id == batch2.Id);
        entity2.Status = BatchStatus.Completed;
        await ctx.SaveChangesAsync();

        await svc.RefreshBatchAsync(batch2.Id);

        var remaining = await ctx.BatchPlanSchedules.AsNoTracking().ToListAsync();
        remaining.Should().ContainSingle(x => x.BatchId == batch1.Id);
        var remainingCold = await ctx.BatchColdRollPlans.AsNoTracking().ToListAsync();
        remainingCold.Should().ContainSingle(x => x.BatchId == batch1.Id);
    }

    [Fact]
    public async Task PlanAllAsync_已完成批次遗留行_全量路径清理两表孤儿行()
    {
        using var ctx = CreateDbContext();
        var batch1 = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        var batch2 = CreateBatch(ctx, "B002", "WO002", BatchStatus.Completed);
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        SeedSummary(ctx, "WO002", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.BOrder);
        await ctx.SaveChangesAsync();

        // 模拟历史遗留：已完成批次在两表各留一行
        ctx.BatchPlanSchedules.Add(new BatchPlanSchedule { BatchId = batch2.Id, IsManualAdjusted = false });
        ctx.BatchColdRollPlans.Add(new BatchColdRollPlan { BatchId = batch2.Id, IsFlow = false, ScheduleTier = 6 });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        await svc.PlanAllAsync(null);

        var remaining = await ctx.BatchPlanSchedules.AsNoTracking().ToListAsync();
        remaining.Should().ContainSingle(x => x.BatchId == batch1.Id);
        var remainingCold = await ctx.BatchColdRollPlans.AsNoTracking().ToListAsync();
        remainingCold.Should().ContainSingle(x => x.BatchId == batch1.Id);
    }
}
