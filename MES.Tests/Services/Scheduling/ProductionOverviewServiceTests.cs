using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Services.Scheduling;
using MES.Tests.Tests;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 产检负荷总览（GetInspectionLoadAsync）测试：按生产模式统计当前快照、
/// 紧急性六档 + 无紧急性档、主工段待在产（下一待执行工段正好是主工段）、
/// 累加待在产（主工段尚未完成）、合并产能池预产天数。
/// </summary>
public class ProductionOverviewServiceTests : TestBase
{
    private ProductionOverviewService CreateService(
        AppDbContext ctx,
        List<ProcessInfoDto>? processDefs = null,
        List<SectionParagraphConfigDto>? paragraphs = null)
    {
        var paragraphMock = new Mock<ISectionParagraphConfigService>();
        paragraphMock.Setup(x => x.GetSettingsAsync())
            .ReturnsAsync(paragraphs ?? new List<SectionParagraphConfigDto>());
        var defMock = new Mock<IProcessDefinitionService>();
        defMock.Setup(x => x.GetEnabledProcessesAsync())
            .ReturnsAsync(processDefs ?? new List<ProcessInfoDto>());
        return new ProductionOverviewService(ctx, paragraphMock.Object, defMock.Object);
    }

    private static WorkOrderExecutionSummary SeedSummary(AppDbContext ctx, string workOrderNo,
        int scheduleStage, decimal totalWeight = 0m,
        decimal finishPlanWeight = 0m, decimal finishInWeight = 0m,
        decimal inputWeight = 0m, decimal flowOutputRatio = 0m,
        string? rawMaterialLockRemark = null,
        DateTime? deliveryDate = null, DateTime? estimatedProcessCompletionDate = null,
        // 非 0 即表示「非单一成品采购」工单（不被待投料口径排除）；默认 0 = 模拟纯成品外购单
        decimal piercingPlanWeight = 0m,
        // 其余字段（用料计划态 MaterialPlanStatus / 「原料未至」分解所需的计划与到位量）按需覆写
        Action<WorkOrderExecutionSummary>? configure = null)
    {
        var s = new WorkOrderExecutionSummary
        {
            PiercingPlanWeight = piercingPlanWeight,
            WorkOrderNo = workOrderNo,
            Salesman = "业务员",
            CustomerShortName = "客户",
            SettlementMethod = "Theoretical",
            SalesOrderNo = "SO001",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            DeliveryDate = deliveryDate ?? DateTime.Today,
            EstimatedProcessCompletionDate = estimatedProcessCompletionDate,
            ScheduleStage = scheduleStage,
            TotalWeight = totalWeight,
            FinishPlanWeight = finishPlanWeight,
            FinishInWeight = finishInWeight,
            InputWeight = inputWeight,
            FlowOutputRatio = flowOutputRatio,
            RawMaterialLockRemark = rawMaterialLockRemark,
        };
        configure?.Invoke(s);
        ctx.Set<WorkOrderExecutionSummary>().Add(s);
        return s;
    }

    private static ProductionBatch SeedBatch(AppDbContext ctx, string batchNo,
        BatchStatus status, int currentValidWeight, DateTime? deliveryDate = null,
        string? workOrderNo = null, int? theoreticalOutputWeight = null,
        OrderMatch? manufacturingItem = null, string? specification = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = specification ?? "219*8",
            Status = status,
            ProductionType = "Internal",
            ManufacturingItem = manufacturingItem ?? OrderMatch.Order,
            WorkOrderNo = workOrderNo ?? "WO-B1",
            SalesOrderNo = "SO-B1",
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "无",
            SignDate = DateTime.Today,
            DeliveryDate = deliveryDate ?? DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.3m,
            TotalQuantity = 100,
            TotalMeters = 1000m,
            TotalWeight = 5000m,
            TotalItemCount = 1,
            CurrentValidWeight = currentValidWeight,
            TheoreticalOutputWeight = theoreticalOutputWeight
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private static void SeedProcessGroupFull(AppDbContext ctx, ProductionBatch batch, int seq, string processName, Action<ProcessGroup>? configure = null)
    {
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            SequenceNumber = seq,
            ProcessName = processName
        };
        configure?.Invoke(pg);
        ctx.ProcessGroups.Add(pg);
    }

    // ========== 产检负荷总览（GetInspectionLoadAsync） ==========

    [Fact]
    public async Task GetInspectionLoadAsync_按生产模式统计快照主工段累加与合并天数()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.RoughTubeProcessing, ProcessName = "荒管处理", DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.OuterSpotGrinding },
            new() { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = ProcessNames.ColdRoll60, DisplayOrder = 2, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
            new() { ProcessKey = ProcessKeys.ColdRoll50, ProcessName = ProcessNames.ColdRoll50, DisplayOrder = 3, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = ProcessNames.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 1, DailyFlowTarget = 10m },
            new() { ParagraphKey = ProcessKeys.ColdRoll50, ParagraphName = ProcessNames.ColdRoll50, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 2, DailyFlowTarget = 5m, SubstituteByMode = ProcessKeys.ColdRoll60 },
        };

        // 批次 A：当前正处 60冷轧 主工段（未完成）6000kg
        var a = SeedBatch(ctx, "B-A", BatchStatus.InProgress, 6000, workOrderNo: "WO-A");
        a.CurrentGroupName = ProcessNames.ColdRoll60;
        a.CurrentSectionName = SectionKeys.ColdRolling;
        a.CurrentSectionCompleted = false;
        // 批次 B：当前正处 50冷轧 主工段（未完成）4000kg
        var b = SeedBatch(ctx, "B-B", BatchStatus.InProgress, 4000, workOrderNo: "WO-B");
        b.CurrentGroupName = ProcessNames.ColdRoll50;
        b.CurrentSectionName = SectionKeys.ColdRolling;
        b.CurrentSectionCompleted = false;
        SeedSummary(ctx, "WO-A", 3, configure: s => s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent);
        SeedSummary(ctx, "WO-B", 3, configure: s => s.UrgencyLevel = UrgencyLevelKeys.AUrgent);
        await ctx.SaveChangesAsync();

        // 每个批次均含 60冷轧(seq1) → 50冷轧(seq2) 两道组
        SeedProcessGroupFull(ctx, a, 1, ProcessNames.ColdRoll60, pg => pg.ColdRolling = 1);
        SeedProcessGroupFull(ctx, a, 2, ProcessNames.ColdRoll50, pg => pg.ColdRolling = 1);
        SeedProcessGroupFull(ctx, b, 1, ProcessNames.ColdRoll60, pg => pg.ColdRolling = 1);
        SeedProcessGroupFull(ctx, b, 2, ProcessNames.ColdRoll50, pg => pg.ColdRolling = 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        // 荒管处理无批次/无待在产 → 隐藏；剩冷轧60、冷轧50 两行并重排号
        result.Rows.Should().HaveCount(2);
        var r60 = result.Rows.Single(r => r.ModeKey == ProcessKeys.ColdRoll60);
        var r50 = result.Rows.Single(r => r.ModeKey == ProcessKeys.ColdRoll50);
        r60.RowNo.Should().Be(1);
        r50.RowNo.Should().Be(2);

        // 冷轧60：快照=A；主工段=A；累加=A（B 已越过冷轧60）
        r60.CurrentBatchCount.Should().Be(1);
        r60.CurrentWeightKg.Should().Be(6000m);
        r60.CurrentBatchNos.Should().BeEquivalentTo("B-A");
        r60.UrgencyCells[UrgencyLevelKeys.APlusUrgent].Count.Should().Be(1);
        r60.UrgencyCells[UrgencyLevelKeys.APlusUrgent].WeightKg.Should().Be(6000m);
        r60.UrgencyCells[UrgencyLevelKeys.APlusUrgent].BatchNos.Should().BeEquivalentTo("B-A");
        r60.MainSectionPendingCount.Should().Be(1);
        r60.MainSectionPendingKg.Should().Be(6000m);
        r60.MainSectionPendingBatchNos.Should().BeEquivalentTo("B-A");
        r60.CumulativePendingCount.Should().Be(1);
        r60.CumulativePendingKg.Should().Be(6000m);
        r60.CumulativePendingBatchNos.Should().BeEquivalentTo("B-A");

        // 冷轧50：快照=B；主工段=B；累加=A(未到达6000)+B(4000)=10000
        r50.CurrentBatchCount.Should().Be(1);
        r50.CurrentWeightKg.Should().Be(4000m);
        r50.CurrentBatchNos.Should().BeEquivalentTo("B-B");
        r50.UrgencyCells[UrgencyLevelKeys.AUrgent].WeightKg.Should().Be(4000m);
        r50.UrgencyCells[UrgencyLevelKeys.AUrgent].BatchNos.Should().BeEquivalentTo("B-B");
        r50.MainSectionPendingCount.Should().Be(1);
        r50.MainSectionPendingKg.Should().Be(4000m);
        r50.MainSectionPendingBatchNos.Should().BeEquivalentTo("B-B");
        r50.CumulativePendingCount.Should().Be(2);
        r50.CumulativePendingKg.Should().Be(10000m);
        r50.CumulativePendingBatchNos.Should().BeEquivalentTo("B-A", "B-B");

        // 合并产能池：50↔60 两行同值 ceil((6000+10000)/((10+5)*1000)) = ceil(16/15) = 2
        r60.EstDays.Should().Be(2);
        r50.EstDays.Should().Be(2);
    }

    [Fact]
    public async Task GetInspectionLoadAsync_主工段之前的工段未完成_不计主工段但计累加()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = ProcessNames.ColdRoll60, DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = ProcessNames.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 1, DailyFlowTarget = 10m },
        };

        // 批次当前在直条工段（序号1）未完成 → 下一待执行工段=直条，≠ 冷轧主工段 → 不计主工段待在产，但主工段尚未完成 → 计累加
        var b = SeedBatch(ctx, "B-D", BatchStatus.InProgress, 3000, workOrderNo: "WO-D");
        b.CurrentGroupName = ProcessNames.ColdRoll60;
        b.CurrentSectionName = SectionKeys.Straighten;
        b.CurrentSectionCompleted = false;
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, b, 1, ProcessNames.ColdRoll60, pg => { pg.Straighten = 1; pg.ColdRolling = 2; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var row = result.Rows.Single();
        row.MainSectionPendingCount.Should().Be(0);
        row.MainSectionPendingKg.Should().Be(0m);
        row.CumulativePendingCount.Should().Be(1);
        row.CumulativePendingKg.Should().Be(3000m);
        row.EstDays.Should().Be(1); // ceil(3000/(10*1000))
    }

    [Fact]
    public async Task GetInspectionLoadAsync_上一生产模式完成后进入下一模式首工段即主工段_计入主工段待在产()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.RoughTubeProcessing, ProcessName = "荒抛检", DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.OuterPolish },
            new() { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = ProcessNames.ColdRoll60, DisplayOrder = 2, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = SectionKeys.OuterPolish, ParagraphName = "外抛", CategoryType = ParagraphCategoryTypes.Section, DisplayOrder = 1, DailyFlowTarget = 10m },
            new() { ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = ProcessNames.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 2, DailyFlowTarget = 10m },
        };

        // 荒抛检工段已完成、流水线走完 → 下一待执行工段 = 冷轧60 组的最小工段（冷轧）= 主工段
        var b = SeedBatch(ctx, "B-L60", BatchStatus.InProgress, 6000, workOrderNo: "WO-L60");
        b.CurrentGroupName = ProcessKeys.RoughTubeProcessing;
        b.CurrentSectionName = SectionKeys.OuterPolish;
        b.CurrentSectionCompleted = true;
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, b, 1, ProcessKeys.RoughTubeProcessing, pg => { pg.Pickle = 1; pg.OuterPolish = 2; });
        SeedProcessGroupFull(ctx, b, 2, ProcessNames.ColdRoll60, pg => { pg.ColdRolling = 1; pg.Straighten = 2; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var r60 = result.Rows.Single(r => r.ModeKey == ProcessKeys.ColdRoll60);
        r60.MainSectionPendingCount.Should().Be(1);
        r60.MainSectionPendingKg.Should().Be(6000m);
        r60.CumulativePendingCount.Should().Be(1);
        r60.CumulativePendingKg.Should().Be(6000m);
    }

    [Fact]
    public async Task GetInspectionLoadAsync_主工段已完成_不计累加但快照仍显示()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = ProcessNames.ColdRoll60, DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = ProcessNames.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 1, DailyFlowTarget = 10m },
        };

        var b = SeedBatch(ctx, "B-E", BatchStatus.InProgress, 2000, workOrderNo: "WO-E");
        b.CurrentGroupName = ProcessNames.ColdRoll60;
        b.CurrentSectionName = SectionKeys.ColdRolling;
        b.CurrentSectionCompleted = true; // 主工段已完成
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, b, 1, ProcessNames.ColdRoll60, pg => pg.ColdRolling = 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var row = result.Rows.Single();
        row.CurrentBatchCount.Should().Be(1);
        row.MainSectionPendingCount.Should().Be(0);
        row.MainSectionPendingKg.Should().Be(0m);
        row.CumulativePendingCount.Should().Be(0);
        row.CumulativePendingKg.Should().Be(0m);
        row.EstDays.Should().Be(0);
    }

    [Fact]
    public async Task GetInspectionLoadAsync_成检行_锚包装入库_取成检状态批次()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.AdditionalFinalInspection, ProcessName = "成检", DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.Packing },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = SectionKeys.Packing, ParagraphName = "包装入库", CategoryType = ParagraphCategoryTypes.Section, DisplayOrder = 1, DailyFlowTarget = 8m },
        };

        // 批次 C1：检验项已完成 → 下一待执行工段=内窥镜（≠ 主工段包装入库）→ 不计主工段
        var c1 = SeedBatch(ctx, "B-C1", BatchStatus.InFinalInspection, 8000, workOrderNo: "WO-C1");
        c1.CurrentGroupName = ProcessKeys.AdditionalFinalInspection;
        c1.CurrentSectionName = SectionKeys.Inspection;
        c1.CurrentSectionCompleted = true;
        SeedSummary(ctx, "WO-C1", 4, configure: s => s.UrgencyLevel = UrgencyLevelKeys.BOrder);
        // 批次 C2：内窥镜已完成 → 下一待执行工段=包装入库（= 主工段）→ 计入主工段
        var c2 = SeedBatch(ctx, "B-C2", BatchStatus.InFinalInspection, 4000, workOrderNo: "WO-C2");
        c2.CurrentGroupName = ProcessKeys.AdditionalFinalInspection;
        c2.CurrentSectionName = SectionKeys.Endoscopy;
        c2.CurrentSectionCompleted = true;
        SeedSummary(ctx, "WO-C2", 4, configure: s => s.UrgencyLevel = UrgencyLevelKeys.BOrder);
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, c1, 1, ProcessKeys.AdditionalFinalInspection, pg => { pg.Inspection = 1; pg.Endoscopy = 2; pg.Packing = 3; });
        SeedProcessGroupFull(ctx, c2, 1, ProcessKeys.AdditionalFinalInspection, pg => { pg.Inspection = 1; pg.Endoscopy = 2; pg.Packing = 3; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var row = result.Rows.Single();
        row.ModeKey.Should().Be(ProcessKeys.AdditionalFinalInspection);
        row.CurrentBatchCount.Should().Be(2);
        row.CurrentWeightKg.Should().Be(12000m);
        row.UrgencyCells[UrgencyLevelKeys.BOrder].Count.Should().Be(2);
        // 主工段待在产：仅 C2（下一待执行=包装入库）
        row.MainSectionPendingCount.Should().Be(1);
        row.MainSectionPendingKg.Should().Be(4000m);
        // 累加待在产：C1 尚未完成包装入库 + C2 → 2 批
        row.CumulativePendingCount.Should().Be(2);
        row.CumulativePendingKg.Should().Be(12000m);
        row.EstDays.Should().Be(2); // ceil(12000/(8*1000))
    }

    [Fact]
    public async Task GetInspectionLoadAsync_尚未到达后序模式的批次_计入后序累加但不计快照()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.RoughTubeProcessing, ProcessName = "荒抛检", DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.OuterPolish },
            new() { ProcessKey = ProcessKeys.AdditionalFinalInspection, ProcessName = "成检", DisplayOrder = 2, IsEnabled = true, MainSection = SectionKeys.Packing },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = SectionKeys.OuterPolish, ParagraphName = "外抛", CategoryType = ParagraphCategoryTypes.Section, DisplayOrder = 1, DailyFlowTarget = 10m },
            new() { ParagraphKey = SectionKeys.Packing, ParagraphName = "包装入库", CategoryType = ParagraphCategoryTypes.Section, DisplayOrder = 2, DailyFlowTarget = 5m },
        };

        // 批次处在荒抛检的 Pickle 且已完成 → 下一待执行工段=OuterPolish（主工段）→ 计入荒抛检主工段/累加；
        // 后续还有成检生产模式 → 亦计入成检累加，但不计入成检快照与成检主工段
        var b = SeedBatch(ctx, "B-F", BatchStatus.InProgress, 5000, workOrderNo: "WO-F");
        b.CurrentGroupName = ProcessKeys.RoughTubeProcessing;
        b.CurrentSectionName = SectionKeys.Pickle;
        b.CurrentSectionCompleted = true;
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, b, 1, ProcessKeys.RoughTubeProcessing, pg => { pg.Pickle = 3; pg.OuterPolish = 4; pg.Inspection = 5; });
        SeedProcessGroupFull(ctx, b, 2, ProcessKeys.AdditionalFinalInspection, pg => { pg.Inspection = 1; pg.Packing = 2; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var rough = result.Rows.Single(r => r.ModeKey == ProcessKeys.RoughTubeProcessing);
        rough.CurrentBatchCount.Should().Be(1);
        rough.MainSectionPendingCount.Should().Be(1);
        rough.MainSectionPendingKg.Should().Be(5000m);
        rough.CumulativePendingCount.Should().Be(1);
        rough.CumulativePendingKg.Should().Be(5000m);
        // 无工单摘要 → 计入「无紧急性」档
        rough.NoUrgencyCount.Should().Be(1);
        rough.NoUrgencyWeightKg.Should().Be(5000m);

        var finalRow = result.Rows.Single(r => r.ModeKey == ProcessKeys.AdditionalFinalInspection);
        finalRow.CurrentBatchCount.Should().Be(0);
        finalRow.MainSectionPendingCount.Should().Be(0);
        finalRow.CumulativePendingCount.Should().Be(1);
        finalRow.CumulativePendingKg.Should().Be(5000m);
        finalRow.EstDays.Should().Be(1); // ceil(5000/(5*1000))
    }

    [Fact]
    public async Task GetInspectionLoadAsync_无紧急性_非工单计入独立的无档()
    {
        using var ctx = CreateDbContext();

        var defs = new List<ProcessInfoDto>
        {
            new() { ProcessKey = ProcessKeys.ColdRoll60, ProcessName = ProcessNames.ColdRoll60, DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling },
        };
        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = ProcessNames.ColdRoll60, CategoryType = ParagraphCategoryTypes.Cold, DisplayOrder = 1, DailyFlowTarget = 10m },
        };

        // 正常工单：有 A+紧急性
        var a = SeedBatch(ctx, "B-N1", BatchStatus.InProgress, 7000, workOrderNo: "WO-N");
        a.CurrentGroupName = ProcessNames.ColdRoll60;
        a.CurrentSectionName = SectionKeys.ColdRolling;
        a.CurrentSectionCompleted = false;
        SeedSummary(ctx, "WO-N", 3, configure: s => s.UrgencyLevel = UrgencyLevelKeys.APlusUrgent);
        // 非工单：无工单摘要 → 无紧急性
        var nb = SeedBatch(ctx, "B-N2", BatchStatus.InProgress, 3000, workOrderNo: "非工单");
        nb.CurrentGroupName = ProcessNames.ColdRoll60;
        nb.CurrentSectionName = SectionKeys.ColdRolling;
        nb.CurrentSectionCompleted = false;
        await ctx.SaveChangesAsync();
        SeedProcessGroupFull(ctx, a, 1, ProcessNames.ColdRoll60, pg => pg.ColdRolling = 1);
        SeedProcessGroupFull(ctx, nb, 1, ProcessNames.ColdRoll60, pg => pg.ColdRolling = 1);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, processDefs: defs, paragraphs: paragraphs);
        var result = await svc.GetInspectionLoadAsync();

        var row = result.Rows.Single();
        row.CurrentBatchCount.Should().Be(2);
        row.CurrentWeightKg.Should().Be(10000m);
        row.UrgencyCells[UrgencyLevelKeys.APlusUrgent].Count.Should().Be(1);
        row.UrgencyCells[UrgencyLevelKeys.APlusUrgent].WeightKg.Should().Be(7000m);
        row.UrgencyCells[UrgencyLevelKeys.APlusUrgent].BatchNos.Should().BeEquivalentTo("B-N1");
        row.NoUrgencyCount.Should().Be(1);
        row.NoUrgencyWeightKg.Should().Be(3000m);
        row.NoUrgencyBatchNos.Should().BeEquivalentTo("B-N2");
    }
}
