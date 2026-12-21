using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Scheduling;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Batch;
using MES.Services.Scheduling;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.WorkOrder;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 在产明细计划服务测试：分页查询、工段筛选、关键词搜索、汇总
/// </summary>
public class BatchPlanServiceTests : TestBase
{
    private BatchPlanService CreateService(AppDbContext ctx) => new(ctx, CreateProcessDefinitionServiceMock(), CreateStandardWorkDayServiceMock(), new ProductionSummaryQueryService(ctx));

    private BatchPlanService CreateService(AppDbContext ctx, IStandardWorkDayService standardWorkDayService) => new(ctx, CreateProcessDefinitionServiceMock(), standardWorkDayService, new ProductionSummaryQueryService(ctx));

    private ProductionBatch CreateBatch(AppDbContext ctx, string batchNo, string workOrderNo,
        BatchStatus status = BatchStatus.InProgress,
        string? currentGroupName = null, string? currentSectionName = null,
        bool? currentSectionCompleted = null,
        string? nextProcess = null, string? nextSectionName = null,
        int currentValidWeight = 1000)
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
            CurrentValidWeight = currentValidWeight,
            CurrentGroupName = currentGroupName,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = currentSectionCompleted,
            NextProcess = nextProcess,
            NextSectionName = nextSectionName,
            RowVersion = new byte[8],
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private void SeedSummary(AppDbContext ctx, string workOrderNo,
        int scheduleStage = 1, string? urgencyLevel = null)
    {
        // Use a deterministic hash as WorkOrderId
        int wid = Math.Abs(workOrderNo.GetHashCode());
        ctx.Set<WorkOrderExecutionSummary>().Add(new WorkOrderExecutionSummary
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
        });
    }

    // ==================== GetAllByTabsAsync 测试 ====================

    [Fact]
    public async Task GetAllByTabsAsync_返回在产和待产批次()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        CreateBatch(ctx, "B002", "WO001", BatchStatus.None);
        CreateBatch(ctx, "B003", "WO001", BatchStatus.Completed); // 应排除
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetAllByTabsAsync_工单暂停批次纳入列表并标记暂停()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        SeedSummary(ctx, "WO001");
        CreateBatch(ctx, "B002", "WO002", BatchStatus.InProgress);
        SeedSummary(ctx, "WO002");
        await ctx.SaveChangesAsync();
        // 工单暂停：读模型 IsPaused=true → 批次照常显示，需求调整组暂停字段=是
        var pausedSummary = ctx.Set<WorkOrderExecutionSummary>().Single(s => s.WorkOrderNo == "WO002");
        pausedSummary.IsPaused = true;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        result.Should().HaveCount(2);
        result.Single(x => x.ProductionBatchNo == "B001").IsPaused.Should().BeFalse();
        result.Single(x => x.ProductionBatchNo == "B002").IsPaused.Should().BeTrue();
    }

    [Fact]
    public async Task GetAllByTabsAsync_计划状态哨兵_非工单为负2_无此工单为负1()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", WorkOrderNoSentinel.NotWorkOrder, BatchStatus.InProgress);
        CreateBatch(ctx, "B002", "WO404", BatchStatus.InProgress); // 有工单号但摘要表无记录
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 非工单=-2（不得与计划覆盖档位 4=工单暂停 冲突）；无此工单=-1
        result.Single(x => x.ProductionBatchNo == "B001").ScheduleStage.Should().Be(-2);
        result.Single(x => x.ProductionBatchNo == "B002").ScheduleStage.Should().Be(-1);
    }

    [Fact]
    public async Task GetAllByTabsAsync_空表返回空()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAllByTabsAsync_关联Summary数据()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001");
        SeedSummary(ctx, "WO001", scheduleStage: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        // summary 5 档(2=原料锁定) 映射为排程 4 档(1)
        item.ScheduleStage.Should().Be(1); // From WorkOrderExecutionSummary
    }

    [Fact]
    public async Task GetAllByTabsAsync_工段筛选冷轧类()
    {
        using var ctx = CreateDbContext();

        // 批次在60冷轧生产模式，冷轧拔工段，未完成
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        // 需要 ProcessGroup 数据支持检查
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SequenceNumber = 1,
            ColdRolling = 1,
        });

        await ctx.SaveChangesAsync();

        // 使用多值 Tab 接口按「60冷轧」进行工段筛选
        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(new[] { "60冷轧" });

        result.Should().HaveCount(1);
        result.Single().ProductionBatchNo.Should().Be("B001");
    }

    [Fact]
    public async Task GetAllByTabsAsync_断切筛选_不误匹配定尺()
    {
        using var ctx = CreateDbContext();
        // 断切工段批次（英文 Key "OilPipeCut" = 断切）
        CreateBatch(ctx, "B001", "WO001",
            currentSectionName: SectionKeys.OilPipeCut,
            currentSectionCompleted: false);
        // 定尺工段批次（英文 Key "CutToLength"），含 "CutToLength" 子串，不得被"断切"筛出
        CreateBatch(ctx, "B002", "WO002",
            currentSectionName: SectionKeys.CutToLength,
            currentSectionCompleted: false);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(new[] { "断切" });

        result.Should().HaveCount(1);
        result.Single().ProductionBatchNo.Should().Be("B001");
    }

    [Fact]
    public async Task GetSectionTabOptionsAsync_配置驱动组装_冷轧含新增110_普通去重_固定检验()
    {
        using var ctx = CreateDbContext();
        // 冷轧生产模式含新增 110（extraKeys）；普通工段启用 冷轧拔/断切/内抛/表检/入库
        // → 仅剔除冷轧拔与「表检」，其余（断切/内抛/普通入库）按普通工段列出
        var svc = new BatchPlanService(ctx,
            CreateProcessDefinitionServiceMock(new[] { "ColdRoll110" }),
            CreateStandardWorkDayServiceMock(
                new SectionInfoDto { SectionKey = SectionKeys.ColdRolling, SectionName = "冷轧拔", DisplayOrder = 1, IsEnabled = true },
                new SectionInfoDto { SectionKey = SectionKeys.OilPipeCut, SectionName = "断切", DisplayOrder = 2, IsEnabled = true },
                new SectionInfoDto { SectionKey = SectionKeys.InnerPolish, SectionName = "内抛", DisplayOrder = 3, IsEnabled = true },
                new SectionInfoDto { SectionKey = SectionKeys.Inspection, SectionName = "检验", DisplayOrder = 4, IsEnabled = true },
                new SectionInfoDto { SectionKey = SectionKeys.Warehouse, SectionName = "入库", DisplayOrder = 5, IsEnabled = true }),
            new ProductionSummaryQueryService(ctx));

        var tabs = await svc.GetSectionTabOptionsAsync();

        // 冷轧冷拔生产模式（含新增 110）：60/50/30/20/三辊/冷拔/110
        tabs.Take(7).Select(t => t.Key).Should().Equal(
            ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50, ProcessKeys.ColdRoll30,
            ProcessKeys.ColdRoll20, ProcessKeys.ThreeRollColdRoll, ProcessKeys.ColdDraw, "ColdRoll110");
        tabs.Take(7).Should().OnlyContain(t => t.Group == "cold");
        // 普通工段：剔除冷轧拔/表检 → 断切/内抛/普通入库
        tabs.Skip(7).Take(3).Select(t => t.Key).Should().Equal(SectionKeys.OilPipeCut, SectionKeys.InnerPolish, SectionKeys.Warehouse);
        tabs.Skip(7).Take(3).Should().OnlyContain(t => t.Group == "section");
        // 末尾固定 3 个表检产类页签（Key 不变，仅显示名区分产类）
        tabs.Skip(10).Select(t => t.Key).Should().Equal(
            BatchPlanSectionTabs.RoughTubeInspection,
            BatchPlanSectionTabs.InProcessInspection,
            BatchPlanSectionTabs.FinishedInspection);
        tabs.Skip(10).Select(t => t.Display).Should().Equal("表检-荒管", "表检-在制", "表检-成品");
    }

    [Fact]
    public async Task GetAllByTabsAsync_工段筛选冷轧110_配置驱动新增生产模式()
    {
        using var ctx = CreateDbContext();
        // 110冷轧批次（CurrentGroupName 存英文 Key "ColdRoll110"），冷轧拔工段未完成
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: "ColdRoll110",
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = "ColdRoll110",
            SequenceNumber = 1,
            ColdRolling = 1,
        });
        await ctx.SaveChangesAsync();

        // 前端配置驱动传英文 Key "ColdRoll110"（不在 ProcessKeys 常量内，靠配置驱动冷轧集合识别）
        var svc = new BatchPlanService(ctx,
            CreateProcessDefinitionServiceMock(new[] { "ColdRoll110" }),
            CreateStandardWorkDayServiceMock(),
            new ProductionSummaryQueryService(ctx));
        var result = await svc.GetAllByTabsAsync(new[] { "ColdRoll110" });

        result.Should().HaveCount(1);
        result.Single().ProductionBatchNo.Should().Be("B001");
    }

    // ==================== ComputeTargetSequence    // ==================== ComputeTargetSequence 测试（英文 Key 匹配） ====================

    [Fact]
    public void ComputeTargetSequence_英文Key_正确计算()
    {
        // 每行工段号从 1 连续（2026-10-18 起不再跨生产模式连续）
        var pgs = new List<ProcessGroup>
        {
            new() { ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, ColdRolling = 1, Inspection = 2 },
            new() { ProcessName = ProcessKeys.ColdRoll60, SequenceNumber = 2, ColdRolling = 1, Inspection = 2 },
        };

        // 成检：取全批 9 个检验项的「全局工位号」最大值（pg1 检验=2 → pg2 检验=4）
        BatchPlanService.ComputeTargetSequence(pgs, FlowTargetKeys.Inspection, null).Should().Be(4);
        // 完工冷轧：与冷轧同取冷轧拔全局工位号(3)，2026-12-03 起不再 +1（完工语义改由完工目标承载）
        BatchPlanService.ComputeTargetSequence(pgs, FlowTargetKeys.CompletionColdRoll, ProcessKeys.ColdRoll60).Should().Be(3);
        // 冷轧：匹配冷轧类型 + ColdRolling 全局工位号(3)
        BatchPlanService.ComputeTargetSequence(pgs, FlowTargetKeys.ColdRoll, ProcessKeys.ColdRoll60).Should().Be(3);
        // 中文 Key（迁移前存量）不再命中 → null（修复后只认英文 Key）
        BatchPlanService.ComputeTargetSequence(pgs, "成检", null).Should().BeNull();
        // flowTarget 为空 → null
        BatchPlanService.ComputeTargetSequence(pgs, null, null).Should().BeNull();
    }

    // ==================== ScheduleTier / 流转判定测试（英文紧急性 Key） ====================

    [Fact]
    public void BatchPlanDto_ScheduleTier_英文紧急性分级()
    {
        // A急 + 在轧要求=Partial2 → 流转，目标=完工冷轧，等级2
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ScheduleStage = 2,
            CR_CompletionType = "Partial2",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.CompletionColdRoll);
        dto.ScheduleTier.Should().Be(3); // A急 + 非正常流转（无 ProductionFlowProperty）→ 待料急

        // B顺 + 在轧要求=Partial3 → 流转，等级3
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.BOrder,
            ScheduleStage = 2,
            CR_CompletionType = "Partial3",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(4); // B顺 + Partial3 → 顺

        // C缓 + 在轧要求=Partial3 → 不满足 isPartial3 → 不流转，等级4(略)
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            CR_CompletionType = "Partial3",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略

        // 2026-12-03 删重点兜底特判：重点批次（IsKeyBatch）且冷轧排程未命中 → 仍按关注生产模式兜底流转，
        // 但档位改走通用公式（与冷轧排程同口径，不再固定 2）
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            IsKeyBatch = true,
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(5); // 非急 → 带（不再固定 2）
        dto.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        dto.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);

        // 兜底分两档（2026-12-03 用户决策）：后续仍有冷轧/冷拔 → 顺位急(2)；已无 → 优先急(1)
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            ScheduleStage = 2,
            IsKeyBatch = true,
            FallbackHasDeformationAhead = true,
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(2); // 兜底 + 后续仍有冷轧/冷拔 → 顺位急

        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            ScheduleStage = 2,
            IsKeyBatch = true,
            FallbackHasDeformationAhead = false,
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(1); // 兜底 + 后续已无冷轧/冷拔 → 优先急
    }

    [Fact]
    public void BatchPlanDto_ScheduleTier_四档合并与中文显示()
    {
        // B顺 + All 档 → 流转，档位顺(4)
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.BOrder,
            ScheduleStage = 2,
            CR_CompletionType = "All",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(4); // B顺 → 顺
        dto.ScheduleTierDisplay.Should().Be("顺");

        // C缓 + All 档 → 流转，档位带(5)
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            CR_CompletionType = "All",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(5); // C缓 + All → 带
        dto.ScheduleTierDisplay.Should().Be("带");

        // A急 + All 档 → 档位待料急(3)（非正常流转，无 ProductionFlowProperty）
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ScheduleStage = 2,
            CR_CompletionType = "All",
        };
        dto.ScheduleTier.Should().Be(3); // 待料急（非正常流转）
        dto.ScheduleTierDisplay.Should().Be("待料急");

        // 非流转 → 等级4(略)
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            CR_CompletionType = null,
        };
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略
        dto.ScheduleTierDisplay.Should().Be("略");

        // 重点批次（IsKeyBatch）+ 流转 + 非急单 → 档位带(5)，IsKeyBatch 不把档位拉高
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            IsKeyBatch = true,
            CR_CompletionType = "All",
            CurrentSectionCompleted = false,
            CurrentGroupName = ProcessKeys.ColdRoll60,
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(5); // C缓 + All → 带
        dto.ScheduleTierDisplay.Should().Be("带");

        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.CSlow,
            ScheduleStage = 2,
            IsKeyBatch = true,
            CR_CompletionType = "All",
            CurrentSectionCompleted = false,
            CurrentGroupName = ProcessKeys.ColdDraw,
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(5); // C缓 + All → 带
        dto.ScheduleTierDisplay.Should().Be("带");

        // 重点批次 + 流转 + 急单 → 档位待料急(3)，IsKeyBatch 不影响急档（非正常流转）
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ScheduleStage = 2,
            IsKeyBatch = true,
            CR_CompletionType = "All",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(3); // 待料急（非正常流转）
        dto.ScheduleTierDisplay.Should().Be("待料急");
    }

    [Fact]
    public void BatchPlanDto_PlanFlowLevelDisplay_薄表五档()
    {
        // 薄表 PlanFlowLevel（V5.28 五档：1=优先急 2=顺位急 3=待料急 4=一般 5=略，特急A/B 手工档已删除，优先急 直接透传实时档位）
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            PlanFlowLevel = 1,
            PlanFlowCRType = ProcessKeys.ColdRoll60,
        };
        dto.PlanFlowLevelDisplay.Should().Be("优先急");

        dto = new BatchPlanDto
        {
            PlanFlowLevel = 2,
        };
        dto.PlanFlowLevelDisplay.Should().Be("顺位急");

        dto = new BatchPlanDto
        {
            PlanFlowLevel = 3,
        };
        dto.PlanFlowLevelDisplay.Should().Be("待料急");

        dto = new BatchPlanDto
        {
            PlanFlowLevel = 4,
        };
        dto.PlanFlowLevelDisplay.Should().Be("一般");

        dto = new BatchPlanDto
        {
            PlanFlowLevel = 5,
        };
        dto.PlanFlowLevelDisplay.Should().Be("略");
    }

    [Fact]
    public void BatchPlanDto_IsFlow_中文紧急性Key不命中_安全兜底()
    {
        // 迁移前中文存量（"A急"）不命中英文 Key 判定 → 不流转，避免误判（存量应由读模型归一，此为兜底行为）
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = "A急",
            ScheduleStage = 2,
            CR_CompletionType = "Partial2",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略
    }

    [Fact]
    public void BatchPlanDto_IsFlow_关注生产模式为空_仅按冷轧排程档位判定()
    {
        // 收尾阶段（关注生产模式为空）不再兜底"流转-成检"；仅按冷轧排程档位判定（与排程保存判定一致）
        // 无排程档位 → 不流转
        var dto = new BatchPlanDto
        {
            AttentionProcess = null,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ScheduleStage = 2,
            CR_CompletionType = null,
            CR_RollType = null,
        };
        dto.IsFlow.Should().BeFalse();
        dto.FlowTarget.Should().BeNull();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略

        // 有排程档位（在轧要求=All）→ 仍按档位流转，目标=完工冷轧
        dto = new BatchPlanDto
        {
            AttentionProcess = null,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ScheduleStage = 2,
            CR_CompletionType = "All",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.CompletionColdRoll);
    }

    [Fact]
    public void BatchPlanDto_IsFlow_Urgent档_正常流转特急才流转()
    {
        // Urgent 档位 = isUrgent(优先急) && isNormal(正常流转)；不再认 IsKeyBatch/IsGeneralKeyBatch（Model B）
        // 在轧侧：A+急 + 非正常流转 → 不流转
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
            IsKeyBatch = false,
            CR_CompletionType = "Urgent",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略

        // 即使催单/分批交货为真，排程档位仍不触发（与冷轧计划排程选中口径一致）；但重点兜底：
        // 重点生产批次（IsKeyBatch）且排程档位未命中（Urgent 因非正常流转不生效）→ 实时按重点兜底流转；
        // 2026-12-03 删固定 2 特判后档位走通用公式：急 + 非正常流转 → 待料急(3)
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = null,
            ScheduleStage = 1,
            IsUrging = true,
            IsBatchDelivery = true,
            IsKeyBatch = true,
            CR_CompletionType = "Urgent",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(3); // 急 + 非正常流转 → 待料急
        dto.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        dto.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);

        // 在轧侧 Urgent 档：A+急 + 正常流转 → 流转（不论 IsKeyBatch），等级2急
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            IsKeyBatch = false,
            CR_CompletionType = "Urgent",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.CompletionColdRoll);
        dto.ScheduleTier.Should().Be(2); // A急 + 正常流转 → 顺位急

        // 待轧侧 Urgent 档：A+急 + 正常流转 → 流转（不论 IsGeneralKeyBatch，非冷轧关注也流转）
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.RoughTubeProcessing,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            CR_RollType = "Urgent",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);
        dto.ScheduleTier.Should().Be(2); // A急 + 正常流转 → 顺位急（非冷轧关注）
    }

    [Fact]
    public void BatchPlanDto_IsFlow_CrOnly严格档_关注当前冷轧才流转()
    {
        // CrOnly(优先急严格档) = isUrgent && isNormal && AttentionMatchesCurrentCR
        // 在轧侧：关注生产模式 == 当前冷轧行 → 流转
        var dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = true,
            CR_CompletionType = "CrOnly",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.CompletionColdRoll);
        dto.ScheduleTier.Should().Be(1); // CrOnly + 关注匹配 → 优先急

        // 在轧侧：关注生产模式 != 当前冷轧行 → 不流转
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = false,
            CR_CompletionType = "CrOnly",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略

        // 待轧侧 CrOnly 同理：关注 == 当前冷轧 → 流转
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = true,
            CR_RollType = "CrOnly",
        };
        dto.IsFlow.Should().BeTrue();
        dto.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);
        dto.ScheduleTier.Should().Be(1); // CrOnly + 关注匹配 → 优先急

        // 待轧侧 CrOnly：关注 != 当前冷轧 → 不流转
        dto = new BatchPlanDto
        {
            AttentionProcess = ProcessKeys.ColdRoll60,
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = false,
            CR_RollType = "CrOnly",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6); // 不流转 → 略
    }

    [Fact]
    public void BatchPlanDto_ScheduleTier_六档判定()
    {
        // 略（6）：不在排程内（IsFlow=false）——Urgent 档 + 非正常流转
        var dto = new BatchPlanDto
        {
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
            CR_CompletionType = "Urgent",
        };
        dto.IsFlow.Should().BeFalse();
        dto.ScheduleTier.Should().Be(6);
        dto.ScheduleTierDisplay.Should().Be("略");

        // 优先急（1）：正常流转∧关注==当前冷轧——CrOnly 档
        dto = new BatchPlanDto
        {
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = true,
            CR_CompletionType = "CrOnly",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(1);
        dto.ScheduleTierDisplay.Should().Be("优先急");

        // 顺位急（2）：正常流转∧关注≠当前冷轧——Urgent 档
        dto = new BatchPlanDto
        {
            UrgencyLevel = UrgencyLevelKeys.AUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            AttentionMatchesCurrentCR = false,
            CR_CompletionType = "Urgent",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(2);
        dto.ScheduleTierDisplay.Should().Be("顺位急");

        // 待料急（3）：非正常流转——Partial2 档（A+急/A急）
        dto = new BatchPlanDto
        {
            UrgencyLevel = UrgencyLevelKeys.APlusUrgent,
            ProductionFlowProperty = ProductionFlowKeys.Waiting,
            CR_CompletionType = "Partial2",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(3);
        dto.ScheduleTierDisplay.Should().Be("待料急");

        // 顺（4）：非急但流转（B顺）——Partial3 档
        dto = new BatchPlanDto
        {
            UrgencyLevel = UrgencyLevelKeys.BOrder,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            CR_CompletionType = "Partial3",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(4);
        dto.ScheduleTierDisplay.Should().Be("顺");

        // 带（5）：All 档下非急非顺的普通批次
        dto = new BatchPlanDto
        {
            UrgencyLevel = null,
            ProductionFlowProperty = ProductionFlowKeys.Normal,
            CR_RollType = "All",
        };
        dto.IsFlow.Should().BeTrue();
        dto.ScheduleTier.Should().Be(5);
        dto.ScheduleTierDisplay.Should().Be("带");
    }

    // ==================== 主列表 GetAllByTabsAsync 目标序计算测试 ====================

    [Fact]
    public async Task GetAllByTabsAsync_流转批次_目标序计算()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SequenceNumber = 1,
            ColdRolling = 1,
            ManufacturingSpec = "89*8",
        });
        // Summary：关注生产模式=ColdRoll60（冷轧）、流转性=正常；ScheduleStage=3 → 排程 4 档 2（生产执行）
        SeedSummary(ctx, "WO001",
            scheduleStage: 3,
            urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll60;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;

        // 冷轧排程小表：待轧要求=All（全量冷轧），匹配键 ColdRoll60||89*8|True
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.IsFlow.Should().BeTrue();
        item.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        item.TargetSequence.Should().Be(0.5m); // 半档：待轧（生产中目标）→ 1 - 0.5
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层冷轧无排程档位_下层有档位_在下层匹配流转()
    {
        using var ctx = CreateDbContext();
        // 生产模式：RoughTubeProcessing(67*5.5) → ColdRoll50(38*3.2) → ColdRoll30(25*2.5)
        // 当前已过 ColdRoll50 工段（CurrentSectionCompleted=true）→ 待轧生产模式=NextProcess=ColdRoll50（本层冷轧）
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: true,
            nextProcess: ProcessKeys.ColdRoll50,
            nextSectionName: SectionKeys.ColdRolling);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            ColdRolling = 2,
            ManufacturingSpec = "67*5.5",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 3,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        // A+急 + 非正常流转（Waiting）→ 待料急档；Partial2 档只需 isUrgent → 流转
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll50;
        summary.ProductionFlowProperty = ProductionFlowKeys.Waiting;
        await ctx.SaveChangesAsync();

        // 排程表：本层 ColdRoll50(67*5.5→38*3.2) 无档位；下层 ColdRoll30(38*3.2→25*2.5) 有待轧要求=Partial2
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "Partial2",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 本层无档位不锁死 → 在下层 ColdRoll30 匹配 Partial2 → 待料急批次正确流转
        var item = result.Single();
        item.CurrentCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.NextCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.CR_RollType.Should().Be("Partial2");
        item.IsFlow.Should().BeTrue();
        // 流转显示应指向实际匹配层（下层），而非本层
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll30);
        item.TargetExecSpec.Should().Be("25*2.5");
        item.OuterDiameterSpan.Should().Be("38-25");
    }

    [Fact]
    public async Task GetAllByTabsAsync_冷轧生产模式为显示名_归一为稳定Key并命中排程()
    {
        using var ctx = CreateDbContext();
        // 生产模式名存显示名（真库配置表为 LG50/LG30 等自定义显示名）→ 冷轧排程四维键仍须以稳定 Key 命中
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: "50冷轧",
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: true,
            nextProcess: "50冷轧",
            nextSectionName: SectionKeys.ColdRolling);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            ColdRolling = 2,
            ManufacturingSpec = "67*5.5",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = "50冷轧",
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = "30冷轧",
            SequenceNumber = 3,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();

        // 本层冷轧拔已完工 → 待轧匹配下层 ColdRoll30；排程表以稳定 Key 为键（与本层显示名不同）
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.CurrentCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.NextCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.CR_RollType.Should().Be("All");
        item.IsFlow.Should().BeTrue();
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层档位生效_停在生效层()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 1,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionFlowProperty = ProductionFlowKeys.Waiting;
        await ctx.SaveChangesAsync();

        // 本层与下层都有 Partial2 档位 → 本层档位对该批次生效即停（V5.34 去锁定：生效才停，不回退下层）
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll50,
            BilletSpec = "",
            RollingSpec = "38*3.2",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "Partial2",
        });
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "Partial2",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.CR_RollType.Should().Be("Partial2");
        item.IsFlow.Should().BeTrue();
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll50);
        item.TargetExecSpec.Should().Be("38*3.2");
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层冷轧拔已轧过_待轧跳下层_下层档位生效流转()
    {
        using var ctx = CreateDbContext();
        // 生产模式：RoughTubeProcessing(67*5.5) → ColdRoll50(38*3.2) → ColdRoll30(25*2.5)
        // 当前已过 ColdRoll50 冷轧拔工段（当前工段=冷轧拔已完工）→ 本层 ColdRoll50 不是下一个冷轧拔层
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: true,
            nextProcess: ProcessKeys.ColdRoll50,
            nextSectionName: SectionKeys.ColdRolling);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            ColdRolling = 2,
            ManufacturingSpec = "67*5.5",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 3,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        // 非急批次（CSlow）+ 正常流转 → Partial2/All 均不区分，All 全量命中
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.CSlow);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll50;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        // 排程表：本层 ColdRoll50(67*5.5→38*3.2) 有档位 Partial2——但本层冷轧拔已轧过，不是下一个冷轧拔层 → 跳过；
        // 下层 ColdRoll30(38*3.2→25*2.5) 有档位 All（全量）→ 在下层流转
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll50,
            BilletSpec = "67*5.5",
            RollingSpec = "38*3.2",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "Partial2",
        });
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 本层冷轧拔已轧过 → 本层档位（Partial2）不参与；待轧跳下层 ColdRoll30 → All 全量 → 流转
        var item = result.Single();
        item.CurrentCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50); // 本层显示仍=当前生产模式
        item.NextCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.CR_RollType.Should().Be("All");
        item.IsFlow.Should().BeTrue();
        // 流转显示指向实际匹配层（下层），而非本层
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll30);
        item.TargetExecSpec.Should().Be("25*2.5");
        // 变形序完成=完成（本层冷轧拔已轧过）→ 冷轧排程(实时)取下层的规格信息
        item.CurrentCR_DeformedSeqCompleted.Should().BeTrue();
        item.RealTimeCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.RealTimeCR_RollingSpec.Should().Be("25*2.5");
        item.RealTimeCR_BilletSpec.Should().Be("38*3.2");
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层冷轧拔已完工_本层在轧_不在轧匹配本层_转待轧下一冷轧拔层流转()
    {
        using var ctx = CreateDbContext();
        // 生产模式：ColdRoll50(38*3.2, 冷轧拔=1, 酸洗=2) → ColdRoll30(25*2.5, 冷轧拔=2)
        // 当前在 ColdRoll50 组内酸洗在轧（酸洗在冷轧拔之后）→ 本层冷轧拔已完工但本层仍在轧（PendingEquipment=M1）
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.Pickle,
            currentSectionCompleted: false);
        batch.CurrentEquipmentName = "M1";
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 1,
            ColdRolling = 1,
            Pickle = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        // 非急批次（CSlow）+ 正常流转 → Partial2 不生效、All 全量生效
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.CSlow);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll50;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        // 排程表：本层 ColdRoll50 有在轧要求 Partial2——但本层冷轧拔已完工（V5.35 在轧对齐），
        // 不在轧匹配本层 CompletionType，转待轧逐层 → 本层 IsColdRollPassDone=true 跳过 → 下层 ColdRoll30 All → 流转
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll50,
            BilletSpec = "76*6.5",
            RollingSpec = "38*3.2",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "Partial2",
            RollType = "None",
        });
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.CurrentCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        // 本层冷轧拔已完工且本层在轧 → 不在轧匹配本层 CompletionType（V5.35）
        item.CR_CompletionType.Should().BeNull();
        // 转待轧逐层 → 本层跳过、下层 ColdRoll30 All → 流转
        item.CR_RollType.Should().Be("All");
        item.IsFlow.Should().BeTrue();
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll30);
        item.TargetExecSpec.Should().Be("25*2.5");
        item.CurrentCR_DeformedSeqCompleted.Should().BeTrue();
        item.RealTimeCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.RealTimeCR_RollingSpec.Should().Be("25*2.5");
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层档位不生效_去锁定跳下层_下层生效流转()
    {
        using var ctx = CreateDbContext();
        // 生产模式：ColdRoll50(38*3.2, 酸洗=1, 冷轧拔=2) → ColdRoll30(25*2.5, 冷轧拔=2)
        // 当前在 ColdRoll50 组内酸洗（冷轧拔之前）→ 本层 ColdRoll50 就是批次的「下一个冷轧拔层」（未轧过）
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.Pickle,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 1,
            Pickle = 1,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        // 待料急批次（A+急 + Waiting）→ Urgent 档需正常流转，不生效
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.APlusUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll50;
        summary.ProductionFlowProperty = ProductionFlowKeys.Waiting;
        await ctx.SaveChangesAsync();

        // 排程表：本层 ColdRoll50 有档位 Urgent（对待料急不生效）；下层 ColdRoll30 有档位 All（全量）——
        // V5.34 去锁定：本层档位不生效 → 不锁定、继续下层 → All 全量命中 → 流转（与排程侧每层独立一致）
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll50,
            BilletSpec = "",
            RollingSpec = "38*3.2",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "Urgent",
        });
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 本层档位(Urgent)不生效 → 跳下层 ColdRoll30 → All 全量命中 → 流转
        var item = result.Single();
        item.CR_RollType.Should().Be("All");                  // 匹配层=下层（本层 Urgent 不生效被覆盖）
        item.IsFlow.Should().BeTrue();
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll50);  // 显示层=物理本层（V5.33，与实时组一致）
        item.TargetExecSpec.Should().Be("38*3.2");
        item.OuterDiameterSpan.Should().BeNull();             // 本层为第一道冷轧（无来料规格），跨度空
        item.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);
        item.TargetSequence.Should().Be(1.5m);                // 本层冷轧拔工段序 2 - 0.5（待轧 → 生产中目标半档）
        // 变形序完成=否（当前在酸洗、冷轧拔之前）→ 冷轧排程(实时)取本层的规格信息
        item.CurrentCR_DeformedSeqCompleted.Should().BeFalse();
        item.RealTimeCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.RealTimeCR_RollingSpec.Should().Be("38*3.2");
        item.RealTimeCR_BilletSpec.Should().BeNull(); // 本层为第一道冷轧（无前序生产模式），无来料规格
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层未轧过无档位_下层有档位_流转显示物理本层()
    {
        using var ctx = CreateDbContext();
        // 生产模式：ColdRoll50(38*3.2, 酸洗=1, 冷轧拔=2) → ColdRoll30(25*2.5, 冷轧拔=2)
        // 当前在 ColdRoll50 组内酸洗（冷轧拔之前）→ 本层 ColdRoll50 是「下一个冷轧拔层」（未轧过）
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll50,
            currentSectionName: SectionKeys.Pickle,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 1,
            Pickle = 1,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        // 非急批次（CSlow）+ 正常流转 → All 全量命中
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.CSlow);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll50;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        // 排程表：本层 ColdRoll50(38*3.2) 无档位记录；下层 ColdRoll30(25*2.5) 有待轧要求=All（全量）
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll30,
            BilletSpec = "38*3.2",
            RollingSpec = "25*2.5",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "None",
            RollType = "All",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 本层无档位 → 待轧跳下层 ColdRoll30 匹配 All → 流转；但显示层=「冷轧排程(实时)」物理本层（V5.33）
        var item = result.Single();
        item.CurrentCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.NextCR_ProcessType.Should().Be(ProcessKeys.ColdRoll30);
        item.CR_RollType.Should().Be("All");                  // 匹配层=下层（IsFlow/机台依据）
        item.IsFlow.Should().BeTrue();
        item.FlowCRType.Should().Be(ProcessKeys.ColdRoll50);  // 显示层=物理本层（与实时组一致）
        item.TargetExecSpec.Should().Be("38*3.2");
        item.OuterDiameterSpan.Should().BeNull();             // 本层为第一道冷轧（无来料规格），跨度空
        item.FlowTarget.Should().Be(FlowTargetKeys.ColdRoll);
        item.TargetSequence.Should().Be(1.5m);                // 本层冷轧拔工段序 2 - 0.5（待轧 → 生产中目标半档）
        // 变形序完成=否（当前在酸洗、冷轧拔之前）→ 冷轧排程(实时)取本层的规格信息
        item.CurrentCR_DeformedSeqCompleted.Should().BeFalse();
        item.RealTimeCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.RealTimeCR_RollingSpec.Should().Be("38*3.2");
        item.RealTimeCR_BilletSpec.Should().BeNull();
    }

    [Fact]
    public async Task GetAllByTabsAsync_本层非冷轧_变形序完成默认完成_实时取下层的规格()
    {
        using var ctx = CreateDbContext();
        // 生产模式：RoughTubeProcessing(67*5.5, 检验=2) → ColdRoll50(38*3.2) → ColdRoll30(25*2.5)
        // 当前在荒管组检验（非冷轧）→ 本层 CurrentCR 为空（无冷轧拔）→ 变形序完成默认完成 → 实时取下层 ColdRoll50
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.RoughTubeProcessing,
            currentSectionName: SectionKeys.Inspection,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            Inspection = 2,
            ManufacturingSpec = "67*5.5",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll50,
            SequenceNumber = 2,
            ColdRolling = 2,
            ManufacturingSpec = "38*3.2",
        });
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll30,
            SequenceNumber = 3,
            ColdRolling = 2,
            ManufacturingSpec = "25*2.5",
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.CSlow);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.CurrentCR_ProcessType.Should().BeNull(); // 本层（待产生产模式=荒管）非冷轧
        item.NextCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        // 无本层冷轧拔 → 变形序完成默认完成 → 实时组取下层（下一个冷轧拔层）规格
        item.CurrentCR_DeformedSeqCompleted.Should().BeNull();
        item.RealTimeCR_ProcessType.Should().Be(ProcessKeys.ColdRoll50);
        item.RealTimeCR_BilletSpec.Should().Be("67*5.5");
        item.RealTimeCR_RollingSpec.Should().Be("38*3.2");
        item.RealTimeCR_ProductStatus.Should().Be(ProductStatuses.InProgress);
    }

    // ==================== 重点生产批次（IsKeyBatch）判定测试 ====================

    [Fact]
    public async Task GetAllByTabsAsync_未产批次_重点生产批次纳入()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            CutToLength = 1,
            OuterPolish = 2,
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.RoughTubeProcessing;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 未产批次（无当前生产模式）：执行序视为 0，0 < 相应工段序(2，主工段「外抛」) → 重点
        var item = result.Single();
        item.ExecutionSequence.Should().BeNull();
        item.AttentionProcessSectionSequence.Should().Be(2);
        item.IsKeyBatch.Should().BeTrue();
    }

    [Fact]
    public async Task GetAllByTabsAsync_在产冷轧批次_序号比较_重点生产批次()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SequenceNumber = 1,
            ColdRolling = 1,
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll60;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        // 在产冷轧：执行序 0.5（工段未完工半档）< 相应工段序 1+1 → 重点（验证 ExecutionSequence 已提前计算，非变形完成也判定）
        var item = result.Single();
        item.ExecutionSequence.Should().Be(0.5m);
        item.AttentionProcessSectionSequence.Should().Be(1);
        item.IsKeyBatch.Should().BeTrue();
    }

    [Fact]
    public async Task GetAllByTabsAsync_在产冷轧批次_序号不满足_非重点生产批次()
    {
        using var ctx = CreateDbContext();
        // 在产冷轧执行序 2（定尺工段已完工整档），关注生产模式仍为冷轧60（相应工段序 1）：2 < 1+1 不成立 → 非重点
        // （2026-12-21 半档：未完工时执行序 1.5 < 2 会判重点，故此处须取已完工整档验证非重点边界）
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.CutToLength,
            currentSectionCompleted: true);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SequenceNumber = 1,
            ColdRolling = 1,
            CutToLength = 2,
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.ColdRoll60;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.ExecutionSequence.Should().Be(2m);
        item.AttentionProcessSectionSequence.Should().Be(1);
        item.IsKeyBatch.Should().BeFalse();
    }

    [Fact]
    public async Task GetAllByTabsAsync_重点批次排程未命中_实时重点兜底流转()
    {
        using var ctx = CreateDbContext();
        // 未产荒管批次（无当前生产模式，执行序视为 0）：0 < 相应工段序(2) → 重点
        // 相应工段序按配置表主工段推导：荒管处理 → 外抛（真库配置），本组 CutToLength=1 → OuterPolish=2
        var batch = CreateBatch(ctx, "B001", "WO001", BatchStatus.InProgress);
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SequenceNumber = 1,
            CutToLength = 1,
            OuterPolish = 2,
            ManufacturingSpec = "219*8",
        });
        SeedSummary(ctx, "WO001", scheduleStage: 3, urgencyLevel: UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();
        var summary = ctx.Set<WorkOrderExecutionSummary>().First(s => s.WorkOrderNo == "WO001");
        summary.ProductionAttentionProcess =ProcessKeys.RoughTubeProcessing;
        summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
        await ctx.SaveChangesAsync();

        // 无冷轧排程记录 → 排程未命中（_trigger=None）→ V5.35 实时重点兜底
        var svc = CreateService(ctx);
        var result = await svc.GetAllByTabsAsync(null);

        var item = result.Single();
        item.IsKeyBatch.Should().BeTrue();
        item.IsFlow.Should().BeTrue();                    // 重点兜底流转
        // 2026-12-03 兜底分两档：本批次后续已无冷轧/冷拔工段 → 优先急(1)
        item.ScheduleTier.Should().Be(1);
        item.FlowCRType.Should().Be(ProcessKeys.RoughTubeProcessing);   // 冷轧类型=关注生产模式（内部推导）
        item.FlowTarget.Should().Be(FlowTargetKeys.RoughTubeCheck);     // 荒管处理 → 荒管检（内部推导）
        item.TargetSequence.Should().Be(2);               // 相应工段序（主工段「外抛」的全局工位号）
        // 展示层：目标生产模式 / 工段 / 执行规格均由目标序反套（2026-12-03 整组统一）
        item.TargetProcessType.Should().Be(ProcessKeys.RoughTubeProcessing);
        item.TargetSection.Should().Be(SectionKeys.OuterPolish);
        item.TargetExecSpec.Should().Be("219*8");           // 命中生产模式的制造规格
    }

    // ==================== ComputeAttentionProcessSectionSequence 相应工段序测试 ====================

    [Fact]
    public void ComputeAttentionProcessSectionSequence_荒管处理_取配置表主工段序()
    {
        var pgs = new List<ProcessGroup>
        {
            new() { ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, CutToLength = 1, OuterPolish = 2 },
        };
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.RoughTubeProcessing] = SectionKeys.OuterPolish,
        };

        var result = BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, ProcessKeys.RoughTubeProcessing, map);
        result.Should().Be(2);   // 主工段「外抛」的全局工位号
    }

    [Fact]
    public void ComputeAttentionProcessSectionSequence_冷轧类_取主工段冷轧序()
    {
        var pgs = new List<ProcessGroup>
        {
            new() { ProcessName = ProcessKeys.ColdRoll60, SequenceNumber = 1, ColdRolling = 1 },
        };
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.ColdRoll60] = SectionKeys.ColdRolling,
        };

        var result = BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, ProcessKeys.ColdRoll60, map);
        result.Should().Be(1);
    }

    [Fact]
    public void ComputeAttentionProcessSectionSequence_冷拔_取冷拔主工段序()
    {
        // 冷拔类主工段是「冷拔」（不是冷轧），原硬编码按 ColdRolling 取导致恒 null，此处锁回归
        var pgs = new List<ProcessGroup>
        {
            new() { ProcessName = ProcessKeys.ColdDraw, SequenceNumber = 1, ColdDraw = 1 },
        };
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.ColdDraw] = SectionKeys.ColdDraw,
        };

        var result = BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, ProcessKeys.ColdDraw, map);
        result.Should().Be(1);
    }

    [Fact]
    public void ComputeAttentionProcessSectionSequence_未配置主工段或缺该生产模式行_返回null()
    {
        var pgs = new List<ProcessGroup>
        {
            new() { ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, CutToLength = 1 },
        };

        // 配置表无该生产模式 → null
        BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, ProcessKeys.RoughTubeProcessing,
            new Dictionary<string, string>()).Should().BeNull();

        // 主工段在该生产模式行中无序号 → null
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.RoughTubeProcessing] = SectionKeys.OuterPolish,
        };
        BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, ProcessKeys.RoughTubeProcessing, map).Should().BeNull();
    }

    // ========== 近日生产量数据 GetSummaryAsync ==========

    private static BatchPlanSummaryRowDto Row(List<BatchPlanSummaryRowDto> rows, string sectionName)
        => rows.Single(r => r.SectionName == sectionName);

    private static BatchPlanSummaryRowDto Row(List<BatchPlanSummaryRowDto> rows, string sectionName, string? processName)
        => rows.Single(r => r.SectionName == sectionName && r.ProcessName == processName);

    private static BatchPlanMonthlySummaryRowDto Row(List<BatchPlanMonthlySummaryRowDto> rows, string sectionName)
        => rows.Single(r => r.SectionName == sectionName);

    private static BatchPlanMonthlySummaryRowDto Row(List<BatchPlanMonthlySummaryRowDto> rows, string sectionName, string? processName)
        => rows.Single(r => r.SectionName == sectionName && r.ProcessName == processName);

    // —— 夹具 helper：生产记录 / 委外回收 / 去油酸洗完工 / 过程检验（InMemory 不校验外键，FK 用占位 1） ——

    private static async Task AddRecord(AppDbContext ctx, string processName, string sectionName,
        DateTime execDate, decimal weight)
    {
        ctx.Set<ProductionRecord>().Add(new ProductionRecord
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = processName,
            SectionName = sectionName,
            ExecDate = execDate,
            Weight = weight,
        });
        await ctx.SaveChangesAsync();
    }

    /// <summary>带产类的生产记录（检验项经报工登记后按产类归「检验-荒管 / 检验-在制」）。</summary>
    private static async Task AddRecordWithStatus(AppDbContext ctx, string processName, string sectionName,
        DateTime execDate, decimal weight, string productStatus)
    {
        ctx.Set<ProductionRecord>().Add(new ProductionRecord
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = processName,
            SectionName = sectionName,
            ExecDate = execDate,
            Weight = weight,
            ProductStatus = productStatus,
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task AddRecovery(AppDbContext ctx, string processName, string sectionName,
        DateTime recoveryDate, decimal recoveryWeight, decimal? unprocessedWeight = null)
    {
        var so = new SectionOutsource
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = processName,
            SectionName = sectionName,
            OutsourceVendor = "委外厂",
            SendOutDate = recoveryDate,
        };
        ctx.Set<SectionOutsource>().Add(so);
        await ctx.SaveChangesAsync(); // 先保存拿真实 Id 供回收记录 FK

        ctx.Set<OutsourceRecovery>().Add(new OutsourceRecovery
        {
            SectionOutsourceId = so.Id,
            RecoveryDate = recoveryDate,
            RecoveryWeight = recoveryWeight,
            UnprocessedWeight = unprocessedWeight,
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task AddPicklingOut(AppDbContext ctx, string sectionName,
        DateTime completeDate, decimal weight)
    {
        // 2026-10-18 合表：入缸/出缸同一行，出缸 = CompletedDate
        ctx.Set<ProductionRecord>().Add(new ProductionRecord
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SectionName = sectionName,
            ExecDate = completeDate,
            CompletedDate = completeDate,
            Weight = weight,
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task AddInspection(AppDbContext ctx, string productStatus,
        DateTime inspectionDate, decimal weight)
    {
        ctx.Set<QualityInspectionRecord>().Add(new QualityInspectionRecord
        {
            ProductionBatchId = 1,
            ProcessGroupId = 1,
            ProcessName = ProcessKeys.RoughTubeProcessing,
            SectionName = SectionKeys.Inspection,
            InspectionDate = inspectionDate,
            Weight = weight,
            ProductStatus = productStatus,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetSummaryAsync_冷轧按生产模式分化_普通工段按工段名()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        await AddRecord(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, today, 1000m); // 冷轧 | 60冷轧
        await AddRecord(ctx, ProcessKeys.ColdRoll50, SectionKeys.ColdRolling, today, 2000m); // 冷轧 | 50冷轧
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today, 3000m); // 断切

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        Row(rows, "冷轧", ProcessKeys.ColdRoll60).TodayWeight.Should().Be(1000m);
        Row(rows, "冷轧", ProcessKeys.ColdRoll50).TodayWeight.Should().Be(2000m);
        Row(rows, "断切").TodayWeight.Should().Be(3000m);
        Row(rows, "合计").TodayWeight.Should().Be(6000m);
    }

    [Fact]
    public async Task GetSummaryAsync_冷轧按生产模式分化_90冷轧兜底_非冷轧生产模式丢弃()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        await AddRecord(ctx, ProcessKeys.ColdRoll30, SectionKeys.ColdRolling, today, 500m);   // 冷轧 | 30冷轧
        await AddRecord(ctx, "90冷轧", SectionKeys.ColdRolling, today, 700m);                  // 冷轧 | 90冷轧（中文历史值 → 归一为 ColdRoll90）
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.ColdRolling, today, 999m); // 非冷轧生产模式 → 丢弃

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        Row(rows, "冷轧", ProcessKeys.ColdRoll30).TodayWeight.Should().Be(500m);
        Row(rows, "冷轧", ProcessKeys.ColdRoll90).TodayWeight.Should().Be(700m);
        Row(rows, "合计").TodayWeight.Should().Be(1200m);   // 999 丢弃不计入合计
    }

    [Fact]
    public async Task GetSummaryAsync_日期窗口_今日实时_前3日前6日不含今日()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today, 100m);
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today.AddDays(-2), 200m);
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today.AddDays(-5), 300m);
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today.AddDays(-7), 400m); // 窗口外

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        var cut = Row(rows, "断切");
        cut.TodayWeight.Should().Be(100m);       // 今日（实时），仅今日
        cut.Last3DaysWeight.Should().Be(200m);   // 前3日=[今天−3,今天)：仅前2天，不含今日
        cut.Last7DaysWeight.Should().Be(500m);   // 前6日=[今天−6,今天)：前2天+前5天，不含今日（前7天在窗口外）
    }

    [Fact]
    public async Task GetSummaryAsync_去油酸洗用完工记录_不含生产记录()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        // 去油/酸洗工段的生产记录不计入（走完工记录统计）
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.Degrease, today, 999m);
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.Pickle, today, 888m);
        await AddPicklingOut(ctx, SectionKeys.Degrease, today, 1000m);
        await AddPicklingOut(ctx, SectionKeys.Pickle, today, 2000m);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        Row(rows, "去油").TodayWeight.Should().Be(1000m);
        Row(rows, "酸洗").TodayWeight.Should().Be(2000m);
        Row(rows, "合计").TodayWeight.Should().Be(3000m);
    }

    /// <summary>
    /// 生产量汇总只统计生产工段，检验项（过程检验记录 / 报工登记的检验项）一律不入汇总；
    /// 「检验-荒管」「检验-在制」两行已随口径收敛删除，检验数据由质量上下文「检验记录」卡覆盖。
    /// </summary>
    [Fact]
    public async Task GetSummaryAsync_检验项与过程检验数据_不进入生产量汇总()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        await AddInspection(ctx, ProductStatuses.RoughTube, today, 1000m);
        await AddInspection(ctx, ProductStatuses.InProgress, today.AddDays(-1), 2000m);
        await AddInspection(ctx, ProductStatuses.Finished, today, 5000m);
        await AddRecordWithStatus(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.PMIInspection, today, 700m, ProductStatuses.RoughTube);
        await AddRecordWithStatus(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.Endoscopy, today, 300m, ProductStatuses.InProgress);
        await AddRecordWithStatus(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.EddyCurrent, today, 500m, ProductStatuses.Finished);
        // 同一批次里混入一条真实生产工段记录，用于确认汇总未被整体清零
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today, 400m);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        rows.Select(r => r.SectionName).Should().BeEquivalentTo(new[] { "断切", "合计" });
        Row(rows, "断切").TodayWeight.Should().Be(400m);
        Row(rows, "合计").TodayWeight.Should().Be(400m, "检验项与过程检验记录不计入生产量汇总");

        var monthly = await new ProductionSummaryQueryService(ctx).GetMonthlySummaryAsync();
        monthly.Select(r => r.SectionName).Should().BeEquivalentTo(new[] { "断切", "合计" });
    }

    [Fact]
    public async Task GetSummaryAsync_委外回收仅回收量_冷轧委外归冷轧拔行()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        // 冷轧委外回收按工段归冷轧拔行；未加工量不计入
        await AddRecovery(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, today, 1000m, unprocessedWeight: 500m);
        await AddRecovery(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today, 2000m);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        Row(rows, "冷轧", ProcessKeys.ColdRoll60).TodayWeight.Should().Be(1000m);
        Row(rows, "断切").TodayWeight.Should().Be(2000m);
        Row(rows, "合计").TodayWeight.Should().Be(3000m);
    }

    [Fact]
    public async Task GetSummaryAsync_委外回收子集_各窗口按日累加_未加工量不计()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        // 今日两条委外回收
        await AddRecovery(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, today, 1000m, unprocessedWeight: 500m);
        await AddRecovery(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today, 2000m);
        // 前3日窗口内（today-2）一条，未加工量 100 不计
        await AddRecovery(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling, today.AddDays(-2), 400m, unprocessedWeight: 100m);
        // 仅前6日窗口内（today-5）一条
        await AddRecovery(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut, today.AddDays(-5), 600m);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        var coldRoll = Row(rows, "冷轧", ProcessKeys.ColdRoll60);
        coldRoll.TodayOutsourceWeight.Should().Be(1000m, "今日回收量（子集）");
        coldRoll.Last3DaysOutsourceWeight.Should().Be(400m, "前3日不含今日，仅计 today-2");
        coldRoll.Last7DaysOutsourceWeight.Should().Be(400m, "前6日不含今日");
        coldRoll.TodayWeight.Should().Be(1000m);

        var cut = Row(rows, "断切");
        cut.TodayOutsourceWeight.Should().Be(2000m);
        cut.Last3DaysOutsourceWeight.Should().Be(0m);
        cut.Last7DaysOutsourceWeight.Should().Be(600m);

        var total = Row(rows, "合计");
        total.TodayOutsourceWeight.Should().Be(3000m);
        total.Last3DaysOutsourceWeight.Should().Be(400m);
        total.Last7DaysOutsourceWeight.Should().Be(1000m);
        // 子集不得超过总量
        total.TodayOutsourceWeight.Should().BeLessThanOrEqualTo(total.TodayWeight);
        total.Last3DaysOutsourceWeight.Should().BeLessThanOrEqualTo(total.Last3DaysWeight);
        total.Last7DaysOutsourceWeight.Should().BeLessThanOrEqualTo(total.Last7DaysWeight);
    }

    [Fact]
    public async Task GetSummaryAsync_内抛与内修磨合并归行()
    {
        using var ctx = CreateDbContext();
        var today = DateTime.Today;
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.InnerPolish, today, 1000m);
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.InnerGrinding, today, 2000m);

        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        var combo = Row(rows, "内抛+内修磨");
        combo.TodayWeight.Should().Be(3000m);
        Row(rows, "合计").TodayWeight.Should().Be(3000m);
    }

    // ========== 月度生产量数据 GetMonthlySummaryAsync（口径与 GetSummaryAsync 一致，按本年 1月~12月） ==========

    [Fact]
    public async Task GetMonthlySummaryAsync_按本年月份聚合_冷轧归冷轧拔行_合计()
    {
        using var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut,
            new DateTime(year, 1, 15), 1000m);                 // 断切 1月
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut,
            new DateTime(year, 6, 10), 2000m);                 // 断切 6月
        await AddRecord(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling,
            new DateTime(year, 12, 5), 3000m);                 // 冷轧拔 12月（原60冷轧行）

        var rows = await new ProductionSummaryQueryService(ctx).GetMonthlySummaryAsync();

        var cut = Row(rows, "断切");
        cut.MonthlyWeights[0].Should().Be(1000m);              // 1月
        cut.MonthlyWeights[5].Should().Be(2000m);              // 6月
        cut.MonthlyWeights[11].Should().Be(0m);                // 12月无断切
        Row(rows, "冷轧", ProcessKeys.ColdRoll60).MonthlyWeights[11].Should().Be(3000m); // 12月
        Row(rows, "合计").MonthlyWeights[0].Should().Be(1000m);
        Row(rows, "合计").MonthlyWeights[5].Should().Be(2000m);
        Row(rows, "合计").MonthlyWeights[11].Should().Be(3000m);
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_委外回收子集按月累加_未加工量不计()
    {
        using var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        await AddRecord(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut,
            new DateTime(year, 6, 10), 2000m);                       // 断切 6月生产记录
        await AddRecovery(ctx, ProcessKeys.RoughTubeProcessing, SectionKeys.OilPipeCut,
            new DateTime(year, 6, 12), 500m, unprocessedWeight: 300m); // 断切 6月委外回收（未加工量不计）
        await AddRecovery(ctx, ProcessKeys.ColdRoll60, SectionKeys.ColdRolling,
            new DateTime(year, 12, 3), 800m);                        // 冷轧拔 12月委外回收

        var rows = await new ProductionSummaryQueryService(ctx).GetMonthlySummaryAsync();

        var cut = Row(rows, "断切");
        cut.MonthlyWeights[5].Should().Be(2500m);
        cut.MonthlyOutsourceWeights[5].Should().Be(500m, "其中委外回收量是月总量的子集");
        cut.MonthlyOutsourceWeights[0].Should().Be(0m);

        Row(rows, "冷轧", ProcessKeys.ColdRoll60).MonthlyOutsourceWeights[11].Should().Be(800m);

        var total = Row(rows, "合计");
        total.MonthlyOutsourceWeights[5].Should().Be(500m);
        total.MonthlyOutsourceWeights[11].Should().Be(800m);
        total.MonthlyOutsourceWeights.Sum().Should().Be(1300m);
        total.MonthlyOutsourceWeights.Sum().Should().BeLessThanOrEqualTo(total.MonthlyWeights.Sum());
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_去油酸洗完工记录按月归桶()
    {
        using var ctx = CreateDbContext();
        var year = DateTime.Today.Year;
        await AddPicklingOut(ctx, SectionKeys.Degrease, new DateTime(year, 2, 1), 1000m);
        await AddPicklingOut(ctx, SectionKeys.Pickle, new DateTime(year, 3, 1), 2000m);

        var rows = await new ProductionSummaryQueryService(ctx).GetMonthlySummaryAsync();

        Row(rows, "去油").MonthlyWeights[1].Should().Be(1000m);   // 2月
        Row(rows, "酸洗").MonthlyWeights[2].Should().Be(2000m);   // 3月
        Row(rows, "合计").MonthlyWeights[1].Should().Be(1000m);
        Row(rows, "合计").MonthlyWeights[2].Should().Be(2000m);
    }

    [Fact]
    public async Task GetSummaryAsync_整行全0工段隐藏_仅保留合计()
    {
        using var ctx = CreateDbContext();
        // 无任何产量数据 → 全部工段行（含冷轧拔分化行/检验行）全 0，应默认隐藏，仅保留合计行
        var svc = CreateService(ctx);
        var rows = await svc.GetSummaryAsync();

        rows.Count.Should().Be(1);
        rows[0].SectionName.Should().Be("合计");
    }

    [Fact]
    public async Task GetMonthlySummaryAsync_整行全0工段隐藏_仅保留合计()
    {
        using var ctx = CreateDbContext();
        var rows = await new ProductionSummaryQueryService(ctx).GetMonthlySummaryAsync();

        rows.Count.Should().Be(1);
        rows[0].SectionName.Should().Be("合计");
    }

    [Fact]
    public async Task GetAllAsync_暂停批次_照常显示三规则流转与目标()
    {
        using var ctx = CreateDbContext();
        var b = CreateBatch(ctx, "B001", "WO001");
        await ctx.SaveChangesAsync(); // 先保存拿到真实 Id

        ctx.Set<BatchPlanSchedule>().Add(new BatchPlanSchedule
        {
            BatchId = b.Id,
            IsFlow = true,
            FlowLevel = 1,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            PlanOuterDiameterSpan = "span",
            FlowExecSpec = "spec",
            TargetSequence = 5,
            ExecutionSequence = 3,
            IsGrabOrder = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        // 未暂停：正常流转
        var normal = (await svc.GetAllAsync(null)).Single(x => x.BatchId == b.Id);
        normal.PlanIsPaused.Should().BeFalse();
        normal.PlanIsFlow.Should().BeTrue();
        normal.PlanFlowLevel.Should().Be(1);
        normal.PlanFlowSection.Should().Be("F");
        normal.PlanFlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        normal.PlanOuterDiameterSpan.Should().Be("span");
        normal.PlanFlowExecSpec.Should().Be("spec");
        normal.PlanExecutionSequence.Should().Be(3);
        normal.PlanTargetSequence.Should().Be(5);
        normal.IsGrabOrder.Should().BeTrue();

        // 暂停=是：照常显示薄表真实流转/目标（不做读时覆盖），仅暂停标记=是
        ctx.Set<BatchPlanSchedule>().Single(x => x.BatchId == b.Id).IsPaused = true;
        await ctx.SaveChangesAsync();

        var paused = (await svc.GetAllAsync(null)).Single(x => x.BatchId == b.Id);
        paused.PlanIsPaused.Should().BeTrue();
        paused.PlanIsFlow.Should().BeTrue();
        paused.PlanFlowLevel.Should().Be(1);
        paused.PlanFlowSection.Should().Be("F");
        paused.PlanFlowCRType.Should().Be(ProcessKeys.ColdRoll60);
        paused.PlanOuterDiameterSpan.Should().Be("span");
        paused.PlanFlowExecSpec.Should().Be("spec");
        paused.PlanExecutionSequence.Should().Be(3);
        paused.PlanTargetSequence.Should().Be(5);
        paused.IsGrabOrder.Should().BeTrue();
    }

    // ==================== 工段 Tab 多选并集 / Tab 计数（2026-12-10） ====================

    [Fact]
    public async Task GetAllByTabsAsync_多选并集_重复选择去重_单值口径不变()
    {
        using var ctx = CreateDbContext();
        // 在产内抛（当前工段未完成）
        CreateBatch(ctx, "B001", "WO001", currentSectionCompleted: false,
            currentSectionName: SectionKeys.InnerPolish);
        // 断切已完成，待产内修磨（下一工段）
        CreateBatch(ctx, "B002", "WO002", currentSectionCompleted: true,
            currentSectionName: SectionKeys.OilPipeCut, nextSectionName: SectionKeys.InnerGrinding);
        // 与两个页签均无关
        CreateBatch(ctx, "B003", "WO003", currentSectionCompleted: false,
            currentSectionName: SectionKeys.Packing);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var union = await svc.GetAllByTabsAsync(new[]
        {
            SectionKeys.InnerPolish, SectionKeys.InnerGrinding, SectionKeys.InnerPolish
        });
        union.Select(x => x.ProductionBatchNo).Should().BeEquivalentTo(new[] { "B001", "B002" });
        union.Count.Should().Be(2); // 重复页签不产生重复行

        (await svc.GetAllAsync(SectionKeys.InnerPolish)).Select(x => x.ProductionBatchNo).Should().Equal("B001");
        (await svc.GetAllAsync(null)).Select(x => x.ProductionBatchNo)
            .Should().BeEquivalentTo(new[] { "B001", "B002", "B003" });
    }

    [Fact]
    public async Task GetSectionTabCountsAsync_按各页签当前批次数_无数据为0()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", currentSectionCompleted: false, currentSectionName: SectionKeys.InnerPolish);
        CreateBatch(ctx, "B002", "WO002", currentSectionCompleted: false, currentSectionName: SectionKeys.InnerPolish);
        CreateBatch(ctx, "B003", "WO003", currentSectionCompleted: true,
            currentSectionName: SectionKeys.OilPipeCut, nextSectionName: SectionKeys.InnerGrinding);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, CreateStandardWorkDayServiceMock(
            new SectionInfoDto { SectionKey = SectionKeys.InnerPolish, SectionName = "内抛", DisplayOrder = 1, IsEnabled = true },
            new SectionInfoDto { SectionKey = SectionKeys.InnerGrinding, SectionName = "内修磨", DisplayOrder = 2, IsEnabled = true },
            new SectionInfoDto { SectionKey = SectionKeys.OilPipeCut, SectionName = "断切", DisplayOrder = 3, IsEnabled = true }));

        var counts = await svc.GetSectionTabCountsAsync();

        counts[SectionKeys.InnerPolish].Should().Be(2);
        counts[SectionKeys.InnerGrinding].Should().Be(1);
        counts[SectionKeys.OilPipeCut].Should().Be(0); // B003 当前断切已完成 → 不计断切
        counts[BatchPlanSectionTabs.RoughTubeInspection].Should().Be(0);
        counts[ProcessKeys.ColdRoll60].Should().Be(0);
    }

    // ==================== 完工目标（CompletionGoal）与达标判定（2026-12-03 改版） ====================

    [Fact]
    public async Task GetAllAsync_完工冷轧为全批次末道_目标序取冷轧工位号_完工目标为完工()
    {
        using var ctx = CreateDbContext();
        // 冷轧拔为全批次唯一/最后一道工位：全局工位号=1。
        // 2026-12-03 起「完工冷轧」目标序不再 +1，直接取冷轧拔自身工位号（原越界吞号的末道特例已删除）。
        var batch = CreateBatch(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        batch.CurrentEquipmentName = "M1"; // 在轧 → 走「在轧要求」匹配 CompletionType
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SequenceNumber = 1,
            ColdRolling = 1,
            ManufacturingSpec = "89*8",
        });
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "",
            RollingSpec = "89*8",
            ProductStatus = ProductStatuses.InProgress,
            CompletionType = "All",
            RollType = "None",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var item = (await svc.GetAllAsync(null)).Single();

        item.FlowTarget.Should().Be(FlowTargetKeys.CompletionColdRoll);
        item.TargetSequence.Should().Be(1);                                     // 取冷轧拔自身工位号，不再 +1
        item.TargetSection.Should().Be(SectionKeys.ColdRolling);                // 目标工段仍是冷轧
        item.TargetProcessType.Should().Be(ProcessKeys.ColdRoll60);
        item.TargetExecSpec.Should().Be("89*8");
        item.CompletionGoal.Should().BeTrue();                                  // 完工冷轧 → 完工目标
    }

    [Fact]
    public void CompletionGoal_在轧要求命中_为完工目标()
    {
        // 在轧要求（CompletionType）命中 → 完工目标 true
        new BatchPlanDto { CR_CompletionType = "All" }.CompletionGoal.Should().BeTrue();
        new BatchPlanDto { CR_CompletionType = "Subsequent" }.CompletionGoal.Should().BeTrue();

        // 待轧要求（RollType）命中 → 生产中目标 false
        new BatchPlanDto { CR_RollType = "All" }.CompletionGoal.Should().BeFalse();
        new BatchPlanDto { CR_RollType = "Subsequent" }.CompletionGoal.Should().BeFalse();

        // 重点兜底（重点生产批次 + 未命中排程）→ 完工目标 true
        new BatchPlanDto { IsKeyBatch = true }.CompletionGoal.Should().BeTrue();

        // 不流转 → 不适用 null
        new BatchPlanDto { CR_CompletionType = "None" }.CompletionGoal.Should().BeNull();
        new BatchPlanDto().CompletionGoal.Should().BeNull();
    }

    [Fact]
    public void IsCompliant_执行序大于等于目标序_达标()
    {
        // 执行序 == 目标序 → 达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 1,
            ExecutionSequence = 1,
        }.IsCompliant.Should().Be("达标");

        // 执行序越过目标序 → 达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 1,
            ExecutionSequence = 2,
        }.IsCompliant.Should().Be("达标");

        // 执行序未到目标序 → 未达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3,
            ExecutionSequence = 2,
        }.IsCompliant.Should().Be("未达标");

        // 执行序为 null（未产 / 无当前生产模式）按 0 比较
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 1,
            ExecutionSequence = null,
        }.IsCompliant.Should().Be("未达标");
    }

    [Fact]
    public void IsCompliant_半档边界_数字比较()
    {
        // 目标序 3.5（完工目标=生产中），执行序 3.5（工段完工=是）→ 达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3.5m,
            ExecutionSequence = 3.5m,
        }.IsCompliant.Should().Be("达标");

        // 目标序 3.5，执行序 3（工段已完工整档）→ 未达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3.5m,
            ExecutionSequence = 3m,
        }.IsCompliant.Should().Be("未达标");

        // 目标序 3（完工目标=完工），执行序 3.5（生产中半档）→ 达标
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3m,
            ExecutionSequence = 3.5m,
        }.IsCompliant.Should().Be("达标");
    }

    [Fact]
    public void IsCompliant_计划不流转或无有效目标序_返回空()
    {
        // 流转=否 → 不判（显示"-"）
        new BatchPlanDto
        {
            PlanIsFlow = false,
            PlanTargetSequence = 3,
            ExecutionSequence = 3,
        }.IsCompliant.Should().BeNull();

        // 计划无目标序（未一键计划）→ 不判
        new BatchPlanDto
        {
            PlanIsFlow = true,
            ExecutionSequence = 3,
        }.IsCompliant.Should().BeNull();

        // 降级目标序=0 → 不判
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 0,
            ExecutionSequence = 3,
        }.IsCompliant.Should().BeNull();
    }

    [Fact]
    public void SequenceDiff_计划目标序减实时执行序()
    {
        // 目标 3.5 − 执行 2.5 = 1
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3.5m,
            ExecutionSequence = 2.5m,
        }.SequenceDiff.Should().Be(1m);

        // 执行序为 null 按 0 → 目标 3 − 0 = 3
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 3m,
            ExecutionSequence = null,
        }.SequenceDiff.Should().Be(3m);

        // 执行序超过目标序 → 负值
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 1m,
            ExecutionSequence = 2m,
        }.SequenceDiff.Should().Be(-1m);

        // 目标序为 null / 降级 0 / 不流转 → null
        new BatchPlanDto
        {
            PlanIsFlow = true,
            ExecutionSequence = 2m,
        }.SequenceDiff.Should().BeNull();
        new BatchPlanDto
        {
            PlanIsFlow = true,
            PlanTargetSequence = 0m,
            ExecutionSequence = 2m,
        }.SequenceDiff.Should().BeNull();
        new BatchPlanDto
        {
            PlanIsFlow = false,
            PlanTargetSequence = 3m,
            ExecutionSequence = 2m,
        }.SequenceDiff.Should().BeNull();
    }

    // ==================== GetUrgentBatchBoardAsync 急批跟踪看板 ====================

    private static void SeedGrabPlan(AppDbContext ctx, int batchId, bool isGrabOrder = true, bool isPaused = false)
    {
        ctx.Set<BatchPlanSchedule>().Add(new BatchPlanSchedule
        {
            BatchId = batchId,
            IsFlow = true,
            FlowLevel = 1,
            FlowSection = "F",
            FlowCRType = ProcessKeys.ColdRoll60,
            TargetSequence = 5,
            ExecutionSequence = 3,
            IsGrabOrder = isGrabOrder,
            IsPaused = isPaused,
        });
    }

    [Fact]
    public async Task GetUrgentBatchBoardAsync_仅返回抢单批次_排除已完成与工单暂停()
    {
        using var ctx = CreateDbContext();
        var grab = CreateBatch(ctx, "B001", "WO001");
        var normal = CreateBatch(ctx, "B002", "WO002");
        var completed = CreateBatch(ctx, "B003", "WO003", BatchStatus.Completed);
        var paused = CreateBatch(ctx, "B004", "WO004");
        await ctx.SaveChangesAsync();

        SeedGrabPlan(ctx, grab.Id, isGrabOrder: true);
        SeedGrabPlan(ctx, normal.Id, isGrabOrder: false);
        SeedGrabPlan(ctx, completed.Id, isGrabOrder: true);
        SeedGrabPlan(ctx, paused.Id, isGrabOrder: true);
        SeedSummary(ctx, "WO004");
        await ctx.SaveChangesAsync();
        // 工单暂停：读模型 IsPaused=true → 该批次不参与看板
        ctx.Set<WorkOrderExecutionSummary>().Single(s => s.WorkOrderNo == "WO004").IsPaused = true;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetUrgentBatchBoardAsync();

        result.Should().ContainSingle();
        result.Single().ProductionBatchNo.Should().Be("B001");
        result.Single().WorkOrderNo.Should().Be("WO001");
    }

    [Fact]
    public async Task GetUrgentBatchBoardAsync_排序_按结构工段显示顺序_同序按当前道次_工单号_无下一工段排最后()
    {
        using var ctx = CreateDbContext();
        // 「系统参数 → 结构-工段」显示顺序：酸洗 1 < 冷轧 5（与 SectionKeys.All 规范序相反，验证按配置显示顺序）
        ctx.StandardWorkDays.AddRange(
            new StandardWorkDay { SectionName = "酸洗", SectionKey = SectionKeys.Pickle, DisplayOrder = 1, IsEnabled = true },
            new StandardWorkDay { SectionName = "冷轧", SectionKey = SectionKeys.ColdRolling, DisplayOrder = 5, IsEnabled = true });
        // 下一工段 = 冷轧（显示顺序 5）：同工段 → 当前道次相同 → 按关联工单号排：WO001 < WO002
        var first = CreateBatch(ctx, "B011", "WO002", currentGroupName: ProcessKeys.ColdRoll60,
            nextSectionName: SectionKeys.ColdRolling);
        var first2 = CreateBatch(ctx, "B013", "WO001", currentGroupName: ProcessKeys.ColdRoll60,
            nextSectionName: SectionKeys.ColdRolling);
        // 下一工段 = 酸洗（显示顺序 1）→ 排最前
        var later = CreateBatch(ctx, "B012", "WO009", currentGroupName: ProcessKeys.ColdRoll30,
            nextSectionName: SectionKeys.Pickle);
        // 下一工段 = 冷拔（未配置显示顺序 → 按规范序兜底，排在已配置项之后）
        var fallback = CreateBatch(ctx, "B014", "WO008", nextSectionName: SectionKeys.ColdDraw);
        // 下一工段 = 哨兵"-"（无下一工段）→ 排最后
        var none = CreateBatch(ctx, "B010", "WO000", nextSectionName: "-");
        await ctx.SaveChangesAsync();

        SeedGrabPlan(ctx, first.Id);
        SeedGrabPlan(ctx, first2.Id);
        SeedGrabPlan(ctx, later.Id);
        SeedGrabPlan(ctx, fallback.Id);
        SeedGrabPlan(ctx, none.Id);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetUrgentBatchBoardAsync();

        result.Select(x => x.ProductionBatchNo).Should().Equal("B012", "B013", "B011", "B014", "B010");
    }

    [Fact]
    public async Task GetUrgentBatchBoardAsync_延迟时间基准_取四表最大时间_无记录为null()
    {
        using var ctx = CreateDbContext();
        var grabbed = CreateBatch(ctx, "B021", "WO021");
        var empty = CreateBatch(ctx, "B022", "WO022");
        await ctx.SaveChangesAsync();

        SeedGrabPlan(ctx, grabbed.Id);
        SeedGrabPlan(ctx, empty.Id);

        var t1 = new DateTime(2026, 12, 1, 8, 0, 0);
        var t2 = new DateTime(2026, 12, 5, 9, 30, 0); // 最大：工段委外发出时间
        var t3 = new DateTime(2026, 12, 3, 10, 0, 0);
        var t4 = new DateTime(2026, 12, 2, 11, 0, 0);

        ctx.ProductionRecords.Add(new ProductionRecord
        {
            ProductionBatchId = grabbed.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1,
            ExecDate = t1,
        });
        ctx.SectionOutsources.Add(new SectionOutsource
        {
            ProductionBatchId = grabbed.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            SectionName = SectionKeys.ColdRolling,
            EndProcessName = ProcessKeys.ColdRoll60,
            EndSectionName = SectionKeys.ColdRolling,
            OutsourceVendor = "委外单位",
            SendOutDate = t2,
        });
        ctx.QualityInspectionRecords.Add(new QualityInspectionRecord
        {
            ProductionBatchId = grabbed.Id,
            SectionName = SectionKeys.Inspection,
            InspectionDate = t3,
        });
        ctx.BatchWeighings.Add(new BatchWeighing
        {
            ProductionBatchId = grabbed.Id,
            ProcessName = ProcessKeys.ColdRoll60,
            Quantity = 1,
            Weight = 100m,
            WeighDate = t4,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetUrgentBatchBoardAsync();

        result.Single(x => x.ProductionBatchNo == "B021").LastRecordTime.Should().Be(t2);
        result.Single(x => x.ProductionBatchNo == "B022").LastRecordTime.Should().BeNull();
    }

    [Fact]
    public async Task GetUrgentBatchBoardAsync_投影包含当前设备()
    {
        using var ctx = CreateDbContext();
        var batch = CreateBatch(ctx, "B031", "WO031");
        batch.CurrentEquipmentName = "冷轧机1#";
        await ctx.SaveChangesAsync();

        SeedGrabPlan(ctx, batch.Id);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetUrgentBatchBoardAsync();

        result.Should().ContainSingle();
        result.Single().CurrentEquipmentName.Should().Be("冷轧机1#");
    }
}
