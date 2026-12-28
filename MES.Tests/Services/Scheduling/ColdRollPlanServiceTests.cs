using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Enums;
using MES.Data;
using MES.Services.Scheduling;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Configuration;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 冷轧计划看板服务测试：按规格维度的生产批次时间桶重量分布聚合
/// </summary>
public class ColdRollPlanServiceTests : TestBase
{
    private ColdRollPlanService CreateService(AppDbContext ctx)
    {
        SeedMachineGroupConfigs(ctx);
        return new(ctx, CreateProcessDefinitionServiceMock(), new MemoryCache(new MemoryCacheOptions()));
    }

    /// <summary>
    /// 预置 6 条冷轧段落（SectionParagraphConfig.CategoryType=Cold）：替代关系仅 60←50、30←20 两条有向边，
    /// 引擎按替代关系建池 → {冷轧60,冷轧50}、{冷轧30,冷轧20}、{冷轧三辊}、{冷拔} 共 4 组（供货链已整体移除）。
    /// 无种子则 GetMachineEstimateAsync 全过滤、GetScheduleSuggestionAsync 崩溃。
    /// </summary>
    private static void SeedMachineGroupConfigs(AppDbContext ctx)
    {
        if (ctx.SectionParagraphConfigs.Any(p => p.CategoryType == ParagraphCategoryTypes.Cold)) return;
        ctx.SectionParagraphConfigs.AddRange(
            new SectionParagraphConfig { ParagraphName = "冷轧60", ParagraphKey = ProcessKeys.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 1 },
            new SectionParagraphConfig { ParagraphName = "冷轧50", ParagraphKey = ProcessKeys.ColdRoll50, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 2, SubstituteByMode = ProcessKeys.ColdRoll60 },
            new SectionParagraphConfig { ParagraphName = "冷轧30", ParagraphKey = ProcessKeys.ColdRoll30, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 3 },
            new SectionParagraphConfig { ParagraphName = "冷轧20", ParagraphKey = ProcessKeys.ColdRoll20, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 4, SubstituteByMode = ProcessKeys.ColdRoll30 },
            new SectionParagraphConfig { ParagraphName = "冷轧三辊", ParagraphKey = ProcessKeys.ThreeRollColdRoll, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 5 },
            new SectionParagraphConfig { ParagraphName = "冷拔", ParagraphKey = ProcessKeys.ColdDraw, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 6 });
        ctx.SaveChanges();
    }

    private ProductionBatch CreateBatch(AppDbContext ctx, string batchNo, string workOrderNo,
        string processName, int seqNumber,
        int weight = 1000,
        string? currentGroupName = null,
        string? currentSectionName = null,
        bool? currentSectionCompleted = null,
        BatchStatus status = BatchStatus.InProgress,
        string? spec = "219*8",
        string? sourceSpec = null)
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
            Specification = spec!,
            SourceSpecification = sourceSpec,
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = weight,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = weight,
            CurrentGroupName = currentGroupName,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = currentSectionCompleted,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                new()
                {
                    ProcessName = processName,
                    SequenceNumber = seqNumber,
                    ColdRolling = 1,
                    ManufacturingSpec = spec,
                }
            }
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private void SeedSummary(AppDbContext ctx, string workOrderNo,
        int scheduleStage = 1, string? urgencyLevel = null,
        string? productionFlowProperty = null,
        string? productionAttentionProcess = null,
        bool isPaused = false)
    {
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
            ProductionFlowProperty = productionFlowProperty,
            ProductionAttentionProcess = productionAttentionProcess,
            IsPaused = isPaused,
        });
    }

    /// <summary>排程设置：按 (ProcessType, BilletSpec, RollingSpec, ProductStatus) 键记录，CompletionType/RollType 任一非 None 即视为已排程</summary>
    private void SeedSchedule(AppDbContext ctx, string processType, string billetSpec, string rollingSpec,
        string productStatus = ProductStatuses.InProgress,
        string? completionType = "All", string? rollType = "All", decimal? dailyOutput = null)
    {
        ctx.ColdRollSpecSchedules.Add(new ColdRollSpecSchedule
        {
            ProcessType = processType,
            BilletSpec = billetSpec,
            RollingSpec = rollingSpec,
            ProductStatus = productStatus,
            CompletionType = string.IsNullOrEmpty(completionType) ? "None" : completionType,
            RollType = string.IsNullOrEmpty(rollType) ? "None" : rollType,
            DailyOutput = dailyOutput,
        });
    }

    // ==================== GetPlanAsync 测试 ====================

    [Fact]
    public async Task GetPlanAsync_冷轧批次聚合为正确时间桶()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: null, currentSectionName: null, weight: 2000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().HaveCount(1);
        var row = result[0];
        row.ProcessType.Should().Be(ProcessKeys.ColdRoll60);
        row.BilletSpec.Should().Be(""); // 无前序生产模式
        row.RollingSpec.Should().Be("219*8");
        row.ProductStatus.Should().Be(ProductStatuses.Finished); // 只有单个生产模式 → 产类=成品
        row.BatchCount.Should().Be(1);
        // CurrentGroupName=null → diff=0 但不满足 isProducing → positionDiff=1 → 今日待轧
        row.WeightToday.Should().Be(2000m);
        row.WeightTotal.Should().Be(2000m);
    }

    [Fact]
    public async Task GetPlanAsync_非冷轧生产模式被忽略()
    {
        using var ctx = CreateDbContext();
        var batch = new ProductionBatch
        {
            ProductionBatchNo = "B001",
            Status = BatchStatus.InProgress,
            WorkOrderNo = "WO001",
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
            TotalWeight = 1000m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = 1000,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                new() { ProcessName = "酸洗", SequenceNumber = 1, Pickle = 1, ManufacturingSpec = "219*8" }
            }
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        // 酸洗不是冷轧/冷拔生产模式，应被忽略
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlanAsync_工单暂停批次被排除()
    {
        using var ctx = CreateDbContext();
        // 两个批次同规格（同桶），仅 WO002 的工单暂停 → 暂停批次不参与冷轧排程
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 2000);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 1500);
        SeedSummary(ctx, "WO001");
        SeedSummary(ctx, "WO002", scheduleStage: 0, urgencyLevel: UrgencyLevelKeys.EPaused, isPaused: true);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().HaveCount(1);
        var row = result[0];
        row.BatchCount.Should().Be(1);       // 仅未暂停批次计入
        row.WeightTotal.Should().Be(2000m);  // 暂停批次 1500 被排除
    }

    [Fact]
    public async Task GetPlanAsync_近日在轧批次()
    {
        using var ctx = CreateDbContext();
        // 批次当前正在做 60冷轧 的 冷轧拔 且未完成
        var batch = CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single();
        row.WeightProd.Should().Be(3000m);
        row.WeightToday.Should().Be(0);
    }

    [Fact]
    public async Task GetPlanAsync_工段筛选()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 1000);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll50, 1, weight: 2000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync("60冷轧");

        result.Should().HaveCount(1);
        result[0].ProcessType.Should().Be(ProcessKeys.ColdRoll60);
        result[0].WeightTotal.Should().Be(1000m);
    }

    [Fact]
    public async Task GetPlanAsync_空数据返回空列表()
    {
        using var ctx = CreateDbContext();
        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlanAsync_已完成批次被排除()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, status: BatchStatus.Completed);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlanAsync_急件标记()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: null, currentSectionName: null, weight: 2000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single();
        row.WeightWaitNearUrgent.Should().Be(2000m);
    }

    /// <summary>
    /// 三组批次：荒管处理(1) → 三辊冷轧(2) → 附加成检(3)，规格 18*1.5
    /// </summary>
    private ProductionBatch CreateBatchMultiGroups(AppDbContext ctx, string batchNo, string workOrderNo,
        string? currentGroupName = null, string? currentSectionName = null, int weight = 1000)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = BatchStatus.InProgress,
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
            Specification = "18*1.5",
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = weight,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = weight,
            CurrentGroupName = currentGroupName,
            CurrentSectionName = currentSectionName,
            CurrentSectionCompleted = false,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                new() { ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, Inspection = 1, ManufacturingSpec = "18*1.5" },
                new() { ProcessName = ProcessKeys.ThreeRollColdRoll, SequenceNumber = 2, ColdRolling = 1, ManufacturingSpec = "18*1.5" },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, SequenceNumber = 3, Inspection = 1, ManufacturingSpec = "18*1.5" },
            }
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    [Fact]
    public async Task GetPlanAsync_批次已过冷轧生产模式_不显示待轧()
    {
        using var ctx = CreateDbContext();
        // 批次已轧完三辊冷轧，当前在后续的附加成检生产模式 → 三辊冷轧不应再显示待轧
        CreateBatchMultiGroups(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.AdditionalFinalInspection,
            currentSectionName: SectionKeys.Inspection);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPlanAsync_批次在冷轧生产模式之前_显示今日待轧()
    {
        using var ctx = CreateDbContext();
        // 批次当前在荒管处理（三辊冷轧之前，生产模式序号差=1），三辊冷轧应显示为待轧今日桶
        CreateBatchMultiGroups(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.RoughTubeProcessing,
            currentSectionName: SectionKeys.Inspection);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single();
        row.ProcessType.Should().Be(ProcessKeys.ThreeRollColdRoll);
        row.WeightToday.Should().Be(1000m);
    }

    [Fact]
    public async Task GetPlanAsync_未投产批次_多冷轧组按生产模式序号差分桶()
    {
        using var ctx = CreateDbContext();
        // 未投产批次（无当前生产模式）→ 当前执行序号=0：三辊冷轧(seq=2) 序号差=2 → 明日桶
        CreateBatchMultiGroups(ctx, "B001", "WO001");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single();
        row.ProcessType.Should().Be(ProcessKeys.ThreeRollColdRoll);
        row.WeightTomorrow.Should().Be(1000m);
        row.WeightToday.Should().Be(0);
    }

    [Fact]
    public async Task GetPlanAsync_排程档位命中_在轧待轧要求标记在档()
    {
        using var ctx = CreateDbContext();
        // 在轧优先急批次（60冷轧）：正常流转、关注=当前冷轧，排程行 CrOnly → 在轧要求在档
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 3000,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.APlusUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "CrOnly");

        // 待轧优先急批次（三辊冷轧今日待轧 diff=1）：批次在荒管处理，排程行 CrOnly → 待轧要求在档
        CreateBatchMultiGroups(ctx, "B002", "WO002",
            currentGroupName: ProcessKeys.RoughTubeProcessing,
            currentSectionName: SectionKeys.Inspection);
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.APlusUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ThreeRollColdRoll);
        SeedSchedule(ctx, ProcessKeys.ThreeRollColdRoll, "18*1.5", "18*1.5", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "CrOnly");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        result.Should().HaveCount(2);
        var prodRow = result.Single(x => x.ProcessType == ProcessKeys.ColdRoll60);
        prodRow.ProdTierMatched.Should().BeTrue();   // 在轧优先急 命中 CrOnly
        prodRow.WaitTierMatched.Should().BeFalse();  // 该行无待轧批次
        var waitRow = result.Single(x => x.ProcessType == ProcessKeys.ThreeRollColdRoll);
        waitRow.WaitTierMatched.Should().BeTrue();   // 待轧优先急 命中 CrOnly
        waitRow.ProdTierMatched.Should().BeFalse();  // 该行无在轧批次
    }

    [Fact]
    public async Task GetPlanAsync_排程行档位None_在轧要求不标记()
    {
        using var ctx = CreateDbContext();
        // 在轧批次存在但排程行档位为 None（无排程计划）→ 「在轧要求」留空
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 3000,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.APlusUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "None", rollType: "None");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single();
        row.ProdTierMatched.Should().BeFalse();   // 排程行档位 None → 不标记
        row.WaitTierMatched.Should().BeFalse();
    }

    [Fact]
    public async Task GetPlanAsync_有待流转量但批次不命中档位_待轧要求不标记()
    {
        using var ctx = CreateDbContext();
        // 用户场景：某规格存在「待流转的量」，但未设入本次「流转计划」——即待轧批次存在、排程行档位也有
        // （如「优先急/顺位急」），但批次属性不命中该档位（如 B顺 非急）→ 该规格不在本次排程建议内，「待轧要求」留空
        CreateBatchMultiGroups(ctx, "B001", "WO001",
            currentGroupName: ProcessKeys.RoughTubeProcessing, // 三辊冷轧之前 → 今日待轧 diff=1
            currentSectionName: SectionKeys.Inspection);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.BOrder,
            productionFlowProperty: ProductionFlowKeys.Normal);
        SeedSchedule(ctx, ProcessKeys.ThreeRollColdRoll, "18*1.5", "18*1.5", productStatus: ProductStatuses.Finished,
            completionType: "Urgent", rollType: "Urgent");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetPlanAsync(null);

        var row = result.Single(x => x.ProcessType == ProcessKeys.ThreeRollColdRoll);
        row.WaitTierMatched.Should().BeFalse();   // 有待流转量+有档位，但批次(B顺)不命中「优先急/顺位急」→ 不在本次流转计划
        row.ProdTierMatched.Should().BeFalse();   // 该行无在轧批次
    }

    // ==================== GetScheduleSummaryAsync 测试 ====================

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧特急分档()
    {
        using var ctx = CreateDbContext();
        // 批次正在 60冷轧 做冷轧拔未完成 → 在轧(positionDiff=0)；A+急+正常+关注冷轧 → 优先急
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.ProcessType.Should().Be(ProcessKeys.ColdRoll60);
        row.ProdTotalWeight.Should().Be(3000m);
        row.ProdUrgentWeight.Should().Be(3000m); // 优先急 = 正常流转∧关注==当前冷轧
        row.ProdUrgentSubWeight.Should().Be(0m);
        row.ProdOtherWeight.Should().Be(0m);
        row.ProdRestWeight.Should().Be(0m);
        row.WaitTotalWeight.Should().Be(0m);
        row.TotalFlowWeight.Should().Be(3000m); // 总流转重量 = 在轧总量
        row.BatchCount.Should().Be(1);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧特急负分档_非冷轧关注()
    {
        using var ctx = CreateDbContext();
        // 在轧 + A+急+正常+关注非冷轧(荒管处理) → 顺位急（正常流转∧关注≠当前冷轧）
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.ProdTotalWeight.Should().Be(3000m);
        row.ProdUrgentWeight.Should().Be(0m);
        row.ProdUrgentSubWeight.Should().Be(3000m); // 顺位急 = 正常流转∧关注≠当前冷轧
        row.ProdOtherWeight.Should().Be(0m);
        row.ProdRestWeight.Should().Be(0m);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧余量分档_普通批次()
    {
        using var ctx = CreateDbContext();
        // 在轧 + 无紧急度 → 优先急/顺位急/待料急 均为 0，余量 = 在轧总量
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.ProdTotalWeight.Should().Be(3000m);
        row.ProdUrgentWeight.Should().Be(0m);
        row.ProdUrgentSubWeight.Should().Be(0m);
        row.ProdOtherWeight.Should().Be(0m);
        row.ProdRestWeight.Should().Be(3000m); // 余量 = 总量 − 优先急 − 顺位急 − 待料急
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_待轧特急与特急负分档()
    {
        using var ctx = CreateDbContext();
        // 未投产 → 今日待轧(positionDiff=1)
        // B001：A+急+正常+关注冷轧(60冷轧) → 待轧(优先急)；B002：关注非冷轧(荒管) → 待轧(顺位急)
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: null, currentSectionName: null, weight: 1000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1,
            currentGroupName: null, currentSectionName: null, weight: 2000);
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.WaitTotalWeight.Should().Be(3000m);
        row.WaitUrgentWeight.Should().Be(1000m);     // 待轧(优先急) = 正常流转∧关注==当前冷轧
        row.WaitUrgentSubWeight.Should().Be(2000m);  // 待轧(顺位急) = 正常流转∧关注≠当前冷轧
        row.WaitOtherWeight.Should().Be(0m);
        row.WaitRestWeight.Should().Be(0m);
        row.ProdTotalWeight.Should().Be(0m);
        row.BatchCount.Should().Be(2);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_maxDiff过滤待轧范围()
    {
        using var ctx = CreateDbContext();
        // 荒管处理(seq1) → 60冷轧(seq2) → 三辊冷轧(seq3) → 附加成检(seq4) → 50冷轧(seq5)
        // 批次当前在荒管处理做检验 → 当前执行工作序=1
        // 60冷轧 目标=2 → diff=1 → 今日；三辊 目标=3 → diff=2 → 明日；50冷轧 目标=5 → diff=4 → 延3
        var batch = new ProductionBatch
        {
            ProductionBatchNo = "B001",
            Status = BatchStatus.InProgress,
            WorkOrderNo = "WO001",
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
            TotalWeight = 1000m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = 1000,
            CurrentGroupName = ProcessKeys.RoughTubeProcessing,
            CurrentSectionName = "Inspection",
            CurrentSectionCompleted = false,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                new() { ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, Inspection = 1, ManufacturingSpec = "219*8" },
                new() { ProcessName = ProcessKeys.ColdRoll60, SequenceNumber = 2, ColdRolling = 1, ManufacturingSpec = "219*8" },
                new() { ProcessName = ProcessKeys.ThreeRollColdRoll, SequenceNumber = 3, ColdRolling = 1, ManufacturingSpec = "219*8" },
                new() { ProcessName = ProcessKeys.AdditionalFinalInspection, SequenceNumber = 4, Inspection = 1, ManufacturingSpec = "219*8" },
                new() { ProcessName = ProcessKeys.ColdRoll50, SequenceNumber = 5, ColdRolling = 1, ManufacturingSpec = "219*8" },
            }
        };
        ctx.ProductionBatches.Add(batch);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "219*8", "219*8", productStatus: ProductStatuses.Finished);
        SeedSchedule(ctx, ProcessKeys.ThreeRollColdRoll, "219*8", "219*8", productStatus: ProductStatuses.Finished);
        SeedSchedule(ctx, ProcessKeys.ColdRoll50, "219*8", "219*8", productStatus: ProductStatuses.Finished);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);

        var all = await svc.GetScheduleSummaryAsync(null, null);
        all.Select(r => r.ProcessType).Should().HaveCount(3);
        all.Select(r => r.ProcessType).Should().Contain(ProcessKeys.ColdRoll60)
            .And.Contain(ProcessKeys.ThreeRollColdRoll)
            .And.Contain(ProcessKeys.ColdRoll50);

        var near2 = await svc.GetScheduleSummaryAsync(null, 2);
        near2.Select(r => r.ProcessType).Should().Contain(ProcessKeys.ColdRoll60)
            .And.Contain(ProcessKeys.ThreeRollColdRoll);
        near2.Select(r => r.ProcessType).Should().NotContain(ProcessKeys.ColdRoll50);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_未排程规格_不计入汇总()
    {
        using var ctx = CreateDbContext();
        // 批次在轧 60冷轧，但排程设置中无该规格记录 → 汇总不显示该行
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_排程记录双None_不计入()
    {
        using var ctx = CreateDbContext();
        // 排程设置中存在该规格行但 CompletionType 与 RollType 均 None（明确不排程）→ 不计入汇总
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "", rollType: "");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧要求特急严格档_只统计特急批次()
    {
        using var ctx = CreateDbContext();
        // 同规格两在轧批次：B001 优先急(关注冷轧)、B002 顺位急(关注荒管)
        // 在轧要求=CrOnly(优先急严格档) → 仅 B001 计入，B002(顺位急)被严格档过滤
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 500);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 300);
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.ProdTotalWeight.Should().Be(500m);        // 仅优先急批次
        row.ProdUrgentWeight.Should().Be(500m);
        row.ProdUrgentSubWeight.Should().Be(0m);      // 顺位急批次被严格档过滤
        row.ProdOtherWeight.Should().Be(0m);
        row.ProdRestWeight.Should().Be(0m);
        row.TotalFlowWeight.Should().Be(500m);        // 总流转 = 实际执行的 500kg
        row.BatchCount.Should().Be(1);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧要求特急急_统计特急与特急负()
    {
        using var ctx = CreateDbContext();
        // 同上两批次（优先急500 + 顺位急300），在轧要求=Partial2(顺位急/待料急档) → 两者都计入
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 500);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 300);
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.RoughTubeProcessing);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "Partial2", rollType: "");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        var row = result.Single();
        row.ProdTotalWeight.Should().Be(800m);
        row.ProdUrgentWeight.Should().Be(500m);       // 优先急档
        row.ProdUrgentSubWeight.Should().Be(300m);    // 顺位急档
        row.ProdOtherWeight.Should().Be(0m);
        row.ProdRestWeight.Should().Be(0m);
        row.BatchCount.Should().Be(2);
    }

    [Fact]
    public async Task GetScheduleSummaryAsync_在轧要求None_在轧批次不计入()
    {
        using var ctx = CreateDbContext();
        // 在轧批次，排程设置 CompletionType=None(在轧要求未排)、RollType=All(仅待轧侧排程)
        // → 在轧侧不统计，汇总为空
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60,
            currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false,
            weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "", rollType: "All");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSummaryAsync(null, null);

        result.Should().BeEmpty();
    }

    // ==================== GetMachineEstimateAsync 测试 ====================

    [Fact]
    public async Task GetMachineEstimateAsync_按轧机类型归并_在制与成品拆分()
    {
        using var ctx = CreateDbContext();
        // 同一批次含 60冷轧(seq2,非最后=在制) + 50冷轧(seq5,最后=成品)，两生产模式均归入「冷轧60/冷轧50」
        var batch = new ProductionBatch
        {
            ProductionBatchNo = "B001",
            Status = BatchStatus.InProgress,
            WorkOrderNo = "WO001",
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
            TotalWeight = 1000m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = 1000,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                // 60冷轧制造规格 273*10 ≠ 成品规格 219*8 → 产类=在制；50冷轧制造规格=成品规格 → 产类=成品
                new() { ProcessName = ProcessKeys.ColdRoll60, SequenceNumber = 2, ColdRolling = 1, ManufacturingSpec = "273*10" },
                new() { ProcessName = ProcessKeys.ColdRoll50, SequenceNumber = 5, ColdRolling = 1, ManufacturingSpec = "219*8" },
            }
        };
        ctx.ProductionBatches.Add(batch);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "273*10", productStatus: ProductStatuses.InProgress);
        SeedSchedule(ctx, ProcessKeys.ColdRoll50, "273*10", "219*8", productStatus: ProductStatuses.Finished);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        result.Should().HaveCount(4); // 固定返回 4 行
        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(2000m);   // 60在制 + 50成品 归并
        row.FinishedWeight.Should().Be(1000m);    // 50冷轧产类=成品（制造规格=成品规格）
        row.InProcessWeight.Should().Be(1000m);   // 60冷轧产类=在制（制造规格≠成品规格）
        // 批次未在轧（无当前工段）→ 两行均待轧
        row.InRollWeight.Should().Be(0m);
        row.WaitRollWeight.Should().Be(2000m);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_机台需求_每日台数四舍五入()
    {
        using var ctx = CreateDbContext();
        // 15000kg / (5000×6) = 0.5；3000kg / (5000×6) = 0.1；合计 0.6 → AwayFromZero 四舍五入 = 1
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 15000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll50, 1, weight: 3000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll50, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.MachineCount.Should().Be(1);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_未排程规格不计入()
    {
        using var ctx = CreateDbContext();
        // 批次无排程设置记录 → 各轧机类型行均为 0
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 3000);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        result.Should().HaveCount(4);
        result.Should().OnlyContain(r => r.FlowTotalWeight == 0m && r.FinishedWeight == 0m
            && r.InProcessWeight == 0m && r.MachineCount == 0);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_DailyOutput为空_机台数不计入该量()
    {
        using var ctx = CreateDbContext();
        // 有排程记录但单机单日量为空 → 流转量计入，但机台需求不计入该规格
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 12000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(12000m);
        row.MachineCount.Should().Be(0);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_参数表单机单日量优先于排程小表()
    {
        using var ctx = CreateDbContext();
        // 小表 4000，参数表 12000；批次 48000kg → 参数表:48000/12000/6=0.67→1；若误读小表:48000/4000/6=2→2
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 48000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 4000m);
        ctx.ColdRollCapacities.Add(new ColdRollCapacity
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "",
            RollingSpec = "219*8",
            ProductStatus = ProductStatuses.Finished,
            MachineNo = "60-1#",
            DailyOutput = 12000m,
            SampleCount = 1,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(48000m);
        row.MachineCount.Should().Be(1);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_参数表缺该维度_回退排程小表()
    {
        using var ctx = CreateDbContext();
        // 参数表无该规格 → 用小表 5000；批次 60000 → 60000/5000/6=2 → 2
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 60000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(60000m);
        row.MachineCount.Should().Be(2);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_参数表日产能为空_回退排程小表()
    {
        using var ctx = CreateDbContext();
        // 参数表有该维度但单机单日量为空 → 回退小表 5000；批次 30000 → 30000/5000/6=1 → 1
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 30000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        ctx.ColdRollCapacities.Add(new ColdRollCapacity
        {
            ProcessType = ProcessKeys.ColdRoll60,
            BilletSpec = "",
            RollingSpec = "219*8",
            ProductStatus = ProductStatuses.Finished,
            DailyOutput = null,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(30000m);
        row.MachineCount.Should().Be(1);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_在制成品合并整组一次取整()
    {
        using var ctx = CreateDbContext();
        // 供货链已整体移除 → 所有组一律整组一次取整（不再有供给方组拆档）
        // 在制 156000/(10000×6)=2.6；成品 78000/(5000×6)=2.6 → Round(2.6+2.6)=Round(5.2)=5
        // B001 成品规格取下游最终规格 180*8（≠60冷轧制造规格 219*8）→ 60冷轧产类=在制
        var b1 = CreateBatch60Chain(ctx, "B001", "WO001", "219*8", ProcessKeys.ColdRoll30, "180*8", weight: 156000);
        b1.Specification = "180*8";
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 78000, spec: "273*8");
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.InProgress, dailyOutput: 10000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(234000m);
        row.InProcessWeight.Should().Be(156000m);
        row.FinishedWeight.Should().Be(78000m);
        row.MachineCount.Should().Be(5);
        // B001 正在 60冷轧（在轧）→ 156000；B002 待轧 → 78000
        row.InRollWeight.Should().Be(156000m);
        row.WaitRollWeight.Should().Be(78000m);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_单机单日量全空_回退机台数配置估算单机日产()
    {
        using var ctx = CreateDbContext();
        // 产能档案、排程小表 DailyOutput 均为空 → 按冷轧类型回退机台数配置 EstimatedDailyOutput=5000；
        // 60000/(5000×6)=2 → 2
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 60000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 2, minMachines: 1, maxMachines: 3, estimatedDailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.FlowTotalWeight.Should().Be(60000m);
        row.MachineCount.Should().Be(2);
    }

    [Fact]
    public async Task GetMachineEstimateAsync_排程小表优先于机台数配置兜底()
    {
        using var ctx = CreateDbContext();
        // 小表 10000、机台配置估算 2000；批次 60000 → 60000/10000/6=1 → 1（若误用兜底则 60000/2000/6=5）
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 60000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 10000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 1, minMachines: 1, maxMachines: 10, estimatedDailyOutput: 2000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetMachineEstimateAsync();

        var row = result.Single(r => r.MachineType == "冷轧60/冷轧50");
        row.MachineCount.Should().Be(1);
    }

    // ==================== GetScheduleSuggestionAsync 测试 ====================

    /// <summary>机台数配置：按单冷轧类型（排程建议产能平衡输入）</summary>
    private void SeedMachineConfig(AppDbContext ctx, string processType,
        int ownedCount, int minMachines, int maxMachines, decimal? estimatedDailyOutput = null)
    {
        ctx.ColdRollMachineConfigs.Add(new ColdRollMachineConfig
        {
            ProcessType = processType,
            OwnedCount = ownedCount,
            MinMachines = minMachines,
            MaxMachines = maxMachines,
            EstimatedDailyOutput = estimatedDailyOutput,
        });
    }

    /// <summary>5060 → 下游链批次：60冷轧(在制) → 下一冷轧/冷拔生产模式，用于方式B流转折算</summary>
    private ProductionBatch CreateBatch60Chain(AppDbContext ctx, string batchNo, string workOrderNo,
        string firstSpec, string nextProcess, string nextSpec, int weight)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = BatchStatus.InProgress,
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
            Specification = firstSpec,
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = weight,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = weight,
            CurrentGroupName = ProcessKeys.ColdRoll60,
            CurrentSectionName = SectionKeys.ColdRolling,
            CurrentSectionCompleted = false,
            RowVersion = new byte[8],
            ProcessGroups = new List<ProcessGroup>
            {
                new() { ProcessName = ProcessKeys.ColdRoll60, SequenceNumber = 1, ColdRolling = 1, ManufacturingSpec = firstSpec },
                new() { ProcessName = nextProcess, SequenceNumber = 2, ColdRolling = 1, ManufacturingSpec = nextSpec },
            }
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_特急锁定_无配置默认Partial2且急加锁定()
    {
        using var ctx = CreateDbContext();
        // B001：优先急批次（A急/正常/关注=60冷轧）待轧 spec 219*8 → 无配置默认「优先急/顺位急/待料急」，优先急行标记锁定
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 3000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        // B002：普通批次 spec 273*8 → 无优先急不标记锁定
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 2000, spec: "273*8");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.HasUrgentPlus.Should().BeTrue();
        group.Status.Should().Be("OK");
        group.SuggestedTier.Should().Be("优先急/顺位急/待料急"); // 无配置无机台数区间 → 保持默认原始档
        // 组「本次计划流转量」= 明细行计划量之和（锁定行待轧 3000 + 新增行 0，建议档位口径）
        group.PlannedFlowWeight.Should().Be(3000m);

        var urgentItem = group.Items.Single(i => i.RollingSpec == "219*8");
        urgentItem.HasUrgentPlus.Should().BeTrue();
        urgentItem.SuggestedCompletionType.Should().Be("Partial2");
        urgentItem.SuggestedRollType.Should().Be("Partial2");
        urgentItem.RowStatus.Should().Be("锁定");
        urgentItem.InProdExists.Should().BeFalse(); // 无在轧批次，在制档位仍必须设
        // 锁定行：实际流转档两侧均按建议填入（即使在轧侧计划量 0，锁定优先两侧非空）
        urgentItem.PlannedInProdWeight.Should().Be(0);
        urgentItem.PlannedInWaitWeight.Should().Be(3000m); // 待轧优先急 命中 Partial2
        urgentItem.ActualCompletionTier.Should().Be("Partial2");
        urgentItem.ActualRollTier.Should().Be("Partial2");

        var normalItem = group.Items.Single(i => i.RollingSpec == "273*8");
        normalItem.HasUrgentPlus.Should().BeFalse();
        normalItem.SuggestedCompletionType.Should().Be("Partial2");
        normalItem.SuggestedRollType.Should().Be("Partial2");
        normalItem.RowStatus.Should().Be("新增");
        // 非锁定新增行：批次不命中档位 → 计划量 0 → 实际档留空（不在本次流转计划，不写入排程设置）
        normalItem.PlannedInWaitWeight.Should().Be(0);
        normalItem.ActualCompletionTier.Should().Be("");
        normalItem.ActualRollTier.Should().Be("");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_实际流转档_计划量为0侧留空_有量侧填建议()
    {
        using var ctx = CreateDbContext();
        // 有排程行（现有行）无优先急：产能平衡放宽到 All（min1 max3），全部批次命中 → 建议 All/All
        // B001 在轧（spec 219*8）、B002 待轧（spec 273*8），均非急非锁定 → 现有 OK 行
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 30000,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 6000, spec: "273*8");
        // 单生产模式批次 allocation 产类=成品；产能档案 5000/日（机台数计算依赖排程日产量）
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 2, minMachines: 1, maxMachines: 3);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.SuggestedTier.Should().Be("全量");

        // 在轧行：计划在轧量=30000（命中 All）→ 实际在轧流转档=All；无待轧批次 → 实际待轧留空
        var inProdRow = group.Items.Single(i => i.RollingSpec == "219*8");
        inProdRow.RowStatus.Should().Be("OK");
        inProdRow.PlannedInProdWeight.Should().Be(30000m);
        inProdRow.PlannedInWaitWeight.Should().Be(0);
        inProdRow.ActualCompletionTier.Should().Be("All");
        inProdRow.ActualRollTier.Should().Be("");

        // 待轧行：计划待轧量=6000（命中 All）→ 实际待轧流转档=All；无在轧批次 → 实际在轧留空
        var waitRow = group.Items.Single(i => i.RollingSpec == "273*8");
        waitRow.RowStatus.Should().Be("OK");
        waitRow.PlannedInProdWeight.Should().Be(0);
        waitRow.PlannedInWaitWeight.Should().Be(6000m);
        waitRow.ActualCompletionTier.Should().Be("");
        waitRow.ActualRollTier.Should().Be("All");

        // 组「本次计划流转量」= 明细行计划量之和（建议档位口径，与组头显示一致）
        group.PlannedFlowWeight.Should().Be(30000m + 6000m);
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_自动分配_不考虑人工已设档位()
    {
        using var ctx = CreateDbContext();
        // B001：优先急 spec 219*8，现有排程 None/None → 无配置默认档 Partial2（覆盖）
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 3000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "", rollType: "");
        // B002：优先急 spec 273*8，现有排程 Urgent/Urgent → 自动分配覆盖为 Partial2（不考虑人工已设档位）
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 3000, spec: "273*8");
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "273*8", productStatus: ProductStatuses.Finished, completionType: "Urgent", rollType: "Urgent");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.Items.Single(i => i.RollingSpec == "219*8")
            .Should().Match<ColdRollScheduleSuggestionItemDto>(i =>
                i.SuggestedCompletionType == "Partial2" && i.SuggestedRollType == "Partial2" && i.RowStatus == "锁定");
        group.Items.Single(i => i.RollingSpec == "273*8")
            .Should().Match<ColdRollScheduleSuggestionItemDto>(i =>
                i.SuggestedCompletionType == "Partial2" && i.SuggestedRollType == "Partial2");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_产能平衡_逐档放宽至满足最小机台数()
    {
        using var ctx = CreateDbContext();
        // 冷轧30 min=3 max=4；三批各 30000/(5000×6)=1 台
        // B001 顺位急(正常∧关注≠30) → 命中 Urgent 起；B002 待料急(非正常) → 命中 Partial2 起；B003 普通 → 仅 All
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll30, 1, weight: 30000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll30, 1, weight: 30000, spec: "273*8");
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        CreateBatch(ctx, "B003", "WO003", ProcessKeys.ColdRoll30, 1, weight: 30000, spec: "325*8");
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "219*8", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "CrOnly", dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "273*8", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "CrOnly", dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "325*8", productStatus: ProductStatuses.Finished, completionType: "CrOnly", rollType: "CrOnly", dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll30, ownedCount: 3, minMachines: 3, maxMachines: 4);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧30/冷轧20");
        group.CurrentTier.Should().Be("优先急");
        group.SuggestedTier.Should().Be("全量");
        group.TierChanged.Should().BeTrue();
        group.MachineCount.Should().Be(3);
        group.Status.Should().Be("OK");
        group.Items.Should().OnlyContain(i => i.SuggestedCompletionType == "All" && i.SuggestedRollType == "All");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_现状达标_保持现档()
    {
        using var ctx = CreateDbContext();
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 2, minMachines: 1, maxMachines: 3);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        // 建议档=现状档（All/全量），始终显示档位名（不显示「保持」，语义即建议值）
        group.SuggestedTier.Should().Be("全量");
        group.TierChanged.Should().BeFalse();
        group.MachineCount.Should().Be(1); // 30000/(5000×6)=1 ∈ [1,3]
        group.Status.Should().Be("OK");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_单机单日量全空_回退机台数配置估算单机日产()
    {
        using var ctx = CreateDbContext();
        // 排程行 DailyOutput 为空、无产能档案 → 按冷轧类型回退机台配置估算 5000；
        // 30000/(5000×6)=1 台 ∈ [1,3]
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 1, minMachines: 1, maxMachines: 3, estimatedDailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.MachineCount.Should().Be(1);
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_覆盖关系_机台需求按组聚合()
    {
        using var ctx = CreateDbContext();
        // 60/50/30/20 各一在轧 30000，配置各 min1 max3
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll50, 1,
            currentGroupName: ProcessKeys.ColdRoll50, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000, spec: "273*8");
        CreateBatch(ctx, "B003", "WO003", ProcessKeys.ColdRoll30, 1,
            currentGroupName: ProcessKeys.ColdRoll30, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000, spec: "180*8");
        CreateBatch(ctx, "B004", "WO004", ProcessKeys.ColdRoll20, 1,
            currentGroupName: ProcessKeys.ColdRoll20, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000, spec: "356*8");
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll50, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "180*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll20, "", "356*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 2, minMachines: 1, maxMachines: 3);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll50, ownedCount: 2, minMachines: 1, maxMachines: 3);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll30, ownedCount: 2, minMachines: 1, maxMachines: 3);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll20, ownedCount: 2, minMachines: 1, maxMachines: 3);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group5060 = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group5060.MinMachines.Should().Be(2); // 50+60
        group5060.MaxMachines.Should().Be(6);
        group5060.MachineCount.Should().Be(2);
        group5060.Items.Should().HaveCount(2);
        group5060.MemberProcessTypes.Should().Contain(ProcessKeys.ColdRoll50).And.Contain(ProcessKeys.ColdRoll60);

        var group2030 = result.Single(g => g.MachineType == "冷轧30/冷轧20");
        group2030.MinMachines.Should().Be(2); // 20+30
        group2030.Items.Should().HaveCount(2);
        group2030.MachineCount.Should().Be(2);
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_不足最小机台数_一律建议全量()
    {
        using var ctx = CreateDbContext();
        // 全量仅 1 台 < 最小 3 台 → 不再报矛盾，直接建议全量（1 台 ≤ 最大 5 台）
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 3, minMachines: 3, maxMachines: 5);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.Status.Should().Be("OK");
        group.SuggestedTier.Should().Be("全量");
        group.MachineCount.Should().Be(1);
        group.Conflicts.Should().BeEmpty();
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_不足最小机台数_无规格排程行_仍建议全量且行标新增()
    {
        using var ctx = CreateDbContext();
        // 有在产批次但 ColdRollSpecSchedule 无对应规格行 → 全量算出 0 台 ≤ 最大 5 台 → 建议全量，规格行标「新增」
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 3, minMachines: 1, maxMachines: 5);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.Status.Should().Be("OK");
        group.SuggestedTier.Should().Be("全量");
        group.Conflicts.Should().BeEmpty();
        var item = group.Items.Single(i => i.RollingSpec == "219*8");
        item.RowStatus.Should().Be("新增");
        item.SuggestedCompletionType.Should().Be("All");
        item.SuggestedRollType.Should().Be("All");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_矛盾A_不足最小机台数且全量超最大机台数()
    {
        using var ctx = CreateDbContext();
        // 普通批次在轧 90000 → 全量 90000/(5000×6)=3 台；最小 1 台（默认档 0 台不足）→ 全量 3 台 > 最大 2 台 → 交人工
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ThreeRollColdRoll, 1, weight: 90000);
        SeedSchedule(ctx, ProcessKeys.ThreeRollColdRoll, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ThreeRollColdRoll, ownedCount: 4, minMachines: 1, maxMachines: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧三辊");
        group.Status.Should().Be("A");
        group.SuggestedTier.Should().Be("-");
        group.Conflicts.Should().ContainSingle().Which.Should().Contain("全量排程需 3 台超最大机台数 2 台");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_矛盾A_急加锁定超最大机台数()
    {
        using var ctx = CreateDbContext();
        // 两优先急批次在轧，各 60000/(5000×6)=2 台 → CrOnly=4 台 > 最大 1 台
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 60000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 60000, spec: "273*8");
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 1, minMachines: 1, maxMachines: 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.Status.Should().Be("A'");
        group.Conflicts.Should().Contain(c => c.Contains("优先急锁定已超最大机台数"));
        group.HasUrgentPlus.Should().BeTrue();
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_四维合并_现有行保批新增行提()
    {
        using var ctx = CreateDbContext();
        // 现有行 A：219*8 无批次（suggested=existing 原样保留）
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        // 现有行 C + 批次：325*8
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "325*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false, weight: 30000, spec: "325*8");
        // 新增行：273*8 有批次无排程
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll60, 1, weight: 6000, spec: "273*8");
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 2, minMachines: 1, maxMachines: 3);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.Items.Should().HaveCount(3);

        var row219 = group.Items.Single(i => i.RollingSpec == "219*8");
        row219.RowStatus.Should().Be("OK");
        row219.SuggestedCompletionType.Should().Be("All");
        row219.SuggestedRollType.Should().Be("All");
        row219.InProdExists.Should().BeFalse();

        var row325 = group.Items.Single(i => i.RollingSpec == "325*8");
        row325.RowStatus.Should().Be("OK");

        var row273 = group.Items.Single(i => i.RollingSpec == "273*8");
        row273.RowStatus.Should().Be("新增");
        row273.SuggestedCompletionType.Should().Be("All"); // 组目标档位 All 叠加到新增行
        row273.SuggestedRollType.Should().Be("All");
        row273.InWaitExists.Should().BeTrue();
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_2030过度_收窄至急加急档()
    {
        using var ctx = CreateDbContext();
        // B001 优先急（正常∧关注=30）、B002/B003 待料急（非正常）各在轧 30000
        // cPartial2=3 > max2 → 向窄收 Urgent：仅优先急命中 → 1 ∈ [1,2] → 「优先急/顺位急」
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll30, 1, weight: 30000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll30);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll30, 1, weight: 30000, spec: "273*8");
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        CreateBatch(ctx, "B003", "WO003", ProcessKeys.ColdRoll30, 1, weight: 30000, spec: "325*8");
        SeedSummary(ctx, "WO003", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "325*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll30, ownedCount: 2, minMachines: 1, maxMachines: 2);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧30/冷轧20");
        group.SuggestedTier.Should().Be("优先急/顺位急");
        group.TierChanged.Should().BeTrue();
        group.MachineCount.Should().Be(1);
        group.Status.Should().Be("OK");
        group.Items.Single(i => i.RollingSpec == "219*8").SuggestedCompletionType.Should().Be("Urgent");
        group.Items.Single(i => i.RollingSpec == "273*8").SuggestedCompletionType.Should().Be("Urgent");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_2030区间内_保持默认档()
    {
        using var ctx = CreateDbContext();
        // B001/B002 待料急（非正常）各在轧 30000 → cPartial2=2 ∈ [1,3] → 保持「优先急/顺位急/待料急」原始档
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll30, 1, weight: 30000);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        CreateBatch(ctx, "B002", "WO002", ProcessKeys.ColdRoll30, 1, weight: 30000, spec: "273*8");
        SeedSummary(ctx, "WO002", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedSchedule(ctx, ProcessKeys.ColdRoll30, "", "273*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll30, ownedCount: 3, minMachines: 1, maxMachines: 3);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧30/冷轧20");
        group.SuggestedTier.Should().Be("优先急/顺位急/待料急");
        group.MachineCount.Should().Be(2);
        group.Status.Should().Be("OK");
        group.Items.Should().OnlyContain(i => i.SuggestedCompletionType == "Partial2" && i.SuggestedRollType == "Partial2");
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_三辊配了机台数上限_不足最小机台数_一律建议全量()
    {
        using var ctx = CreateDbContext();
        // 统一产能平衡：三辊普通批次在轧 30000，配了机台数上限（min3 max5）也走产能平衡——
        // cPartial2=0（普通批次不命中优先急/顺位急/待料急）< min3 → 一律建议全量（全量 1 台 ≤ max5）
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ThreeRollColdRoll, 1, weight: 30000);
        SeedSchedule(ctx, ProcessKeys.ThreeRollColdRoll, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        SeedMachineConfig(ctx, ProcessKeys.ThreeRollColdRoll, ownedCount: 4, minMachines: 3, maxMachines: 5);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧三辊");
        group.SuggestedTier.Should().Be("全量");
        group.MachineCount.Should().Be(1); // 30000/(5000×6)=1 台，全量档命中普通批次
        group.Status.Should().Be("OK");
        group.Conflicts.Should().BeEmpty();
        group.InProdTier.Should().BeNull();
        group.FinishedTier.Should().BeNull();
    }

    [Fact]
    public async Task GetScheduleSuggestionAsync_5060取消供给目标组_超上限矛盾A_受机台数上限约束()
    {
        using var ctx = CreateDbContext();
        // 供货链已整体移除：池 {冷轧60,冷轧50} 独立无供给目标；配了机台数上限（组 min2 max2）仍须受约束。
        // 优先急批次 60 在轧 90000（daily 5000 → 机台需求 3 台）> 组 max2 → 收窄 Urgent/CrOnly 仍 3 台 > 2 → 矛盾 A'
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll50, ownedCount: 1, minMachines: 1, maxMachines: 1);
        SeedMachineConfig(ctx, ProcessKeys.ColdRoll60, ownedCount: 1, minMachines: 1, maxMachines: 1);
        CreateBatch(ctx, "B001", "WO001", ProcessKeys.ColdRoll60, 1, weight: 90000,
            currentGroupName: ProcessKeys.ColdRoll60, currentSectionName: SectionKeys.ColdRolling,
            currentSectionCompleted: false);
        SeedSummary(ctx, "WO001", scheduleStage: 2, urgencyLevel: UrgencyLevelKeys.AUrgent,
            productionFlowProperty: ProductionFlowKeys.Normal, productionAttentionProcess: ProcessKeys.ColdRoll60);
        SeedSchedule(ctx, ProcessKeys.ColdRoll60, "", "219*8", productStatus: ProductStatuses.Finished, dailyOutput: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetScheduleSuggestionAsync();

        var group = result.Single(g => g.MachineType == "冷轧60/冷轧50");
        group.InProdTier.Should().BeNull();     // 未配置 30/20 目标池 → 不拆档
        group.FinishedTier.Should().BeNull();
        group.Status.Should().Be("A'");         // 优先急锁定已超最大机台数（不再静默绕过）
        group.SuggestedTier.Should().Be("-");
        group.Conflicts.Should().ContainSingle().Which.Should().Contain("优先急锁定已超最大机台数");
    }
}
