using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Scheduling;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Scheduling;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 段落流转分析服务测试：段落由 3 类配置驱动，聚合按段落类别直接匹配待在产三维行
/// （冷轧拔=生产模式直接命中且工段=冷轧拔 / 普通工段=工段命中 / 表检=按批次「下一待执行工段」流水线解析并按所在生产模式判定产类）；
/// 冷轧互替按合并产能池计算（两行同值）；仅显示三项参数（日流转设定 / 偏少天数 / 过多天数）齐备的行。
/// </summary>
public class SectionParagraphFlowAnalysisServiceTests : TestBase
{
    private SectionParagraphFlowAnalysisService CreateService(
        AppDbContext ctx,
        List<SectionProductionStatusDto>? statusRows = null,
        List<SectionParagraphConfigDto>? paragraphs = null)
    {
        var statusMock = new Mock<ISectionProductionStatusService>();
        statusMock.Setup(x => x.GetStatusAsync())
            .ReturnsAsync(statusRows ?? new List<SectionProductionStatusDto>());

        var paragraphMock = new Mock<ISectionParagraphConfigService>();
        paragraphMock.Setup(x => x.GetSettingsAsync())
            .ReturnsAsync(paragraphs ?? new List<SectionParagraphConfigDto>());

        return new SectionParagraphFlowAnalysisService(ctx, statusMock.Object, paragraphMock.Object);
    }

    /// <summary>
    /// 建批次 + 单个生产模式（含「酸洗」序号 1、「表检」序号 2），当前工段=酸洗。
    /// 供表检流水线解析：当前工段完成 → 组内下一工段=表检，据此验证产类落位。
    /// </summary>
    private void AddBatchWithInspection(
        AppDbContext ctx,
        string batchNo,
        string processKey,
        string? manufacturingSpec,
        string specification,
        OrderMatch manufacturingItem = OrderMatch.Order,
        int weight = 1000)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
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
            ManufacturingItem = manufacturingItem,
            PlantGrade = "304",
            Specification = specification,
            TotalQuantity = 100,
            TotalMeters = 600,
            TotalWeight = 2500m,
            TotalItemCount = 1,
            TechnicalRequirements = "NORMAL",
            CurrentValidWeight = weight,
            CurrentGroupName = processKey,
            CurrentSectionName = SectionKeys.Pickle,
            CurrentSectionCompleted = true, // 当前工段（酸洗）已完成 → 组内下一工段=表检
            RowVersion = new byte[8],
        };
        ctx.ProductionBatches.Add(batch);
        ctx.SaveChanges();

        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProcessName = processKey,
            SequenceNumber = 1,
            ManufacturingSpec = manufacturingSpec,
            Pickle = 1,
            Inspection = 2,
        });
        ctx.SaveChanges();
    }

    [Fact]
    public async Task GetAnalysisAsync_冷轧拔按生产模式与工段限定匹配_非冷轧拔工段批次归普通工段()
    {
        using var ctx = CreateDbContext();

        var statusRows = new List<SectionProductionStatusDto>
        {
            // 生产模式=冷轧60 且 工段=冷轧拔 → 命中「冷轧60」段落（与批次计划冷轧 Tab 同口径）
            new() { ProcessGroupName = ProcessKeys.ColdRoll60, SectionName = SectionKeys.ColdRolling, ProductStatus = ProductStatuses.InProgress, Total = 2500m, TotalCount = 1 },
            // 生产模式=冷轧60 但工段=酸洗：冷轧拔段落按工段限定不吸收 → 归普通工段「酸洗」，不丢失
            new() { ProcessGroupName = ProcessKeys.ColdRoll60, SectionName = SectionKeys.Pickle, ProductStatus = ProductStatuses.InProgress, Total = 3000m, TotalCount = 1 },
            // 其它生产模式 → 命中普通工段「酸洗」
            new() { ProcessGroupName = ProcessKeys.RoughTubeProcessing, SectionName = SectionKeys.Pickle, ProductStatus = ProductStatuses.InProgress, Total = 4000m, TotalCount = 2 },
        };

        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { Id = 1, CategoryType = ParagraphCategoryTypes.Cold, ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = "冷轧60", DailyFlowTarget = 13m, LowerLimitDays = 3m, UpperLimitDays = 6m },
            new() { Id = 2, CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = SectionKeys.Pickle, ParagraphName = "酸洗", DailyFlowTarget = 40m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
        };

        var svc = CreateService(ctx, statusRows, paragraphs);
        var result = await svc.GetAnalysisAsync();

        result.Should().HaveCount(2);
        var cold = result.Single(x => x.ParagraphName == "冷轧60");
        cold.PendingTotal.Should().Be(2.5m);   // 2500/1000 = 2.5（仅冷轧拔工段行，精确吨值）
        cold.PendingBatchCount.Should().Be(1);
        var section = result.Single(x => x.ParagraphName == "酸洗");
        section.PendingTotal.Should().Be(7m);  // (3000+4000)/1000 = 7（非冷轧拔工段行归普通工段）
        section.PendingBatchCount.Should().Be(3);
    }

    [Fact]
    public async Task GetAnalysisAsync_表检固定段落按下一待执行工段流水线解析并分产类()
    {
        using var ctx = CreateDbContext();

        // 荒管：生产模式=穿孔（产类荒管，制造规格≠成品规格）
        AddBatchWithInspection(ctx, "B-ROUGH", ProcessKeys.RoughTubeProcessing,
            manufacturingSpec: "荒管规格", specification: "219*8", weight: 5000);
        // 成品：制造规格==成品规格 且 制造物品=订单成品
        AddBatchWithInspection(ctx, "B-FIN", ProcessKeys.ColdRoll30,
            manufacturingSpec: "219*8", specification: "219*8", manufacturingItem: OrderMatch.Order, weight: 7000);
        // 在制：制造规格≠成品规格 且 非荒管
        AddBatchWithInspection(ctx, "B-WIP", ProcessKeys.ColdRoll30,
            manufacturingSpec: "其它规格", specification: "219*8", manufacturingItem: OrderMatch.Order, weight: 6000);

        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { Id = 1, CategoryType = ParagraphCategoryTypes.Fixed, ParagraphKey = BatchPlanSectionTabs.RoughTubeInspection, ParagraphName = BatchPlanSectionTabs.RoughTubeInspection, DailyFlowTarget = 12m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
            new() { Id = 2, CategoryType = ParagraphCategoryTypes.Fixed, ParagraphKey = BatchPlanSectionTabs.InProcessInspection, ParagraphName = BatchPlanSectionTabs.InProcessInspection, DailyFlowTarget = 12m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
            new() { Id = 3, CategoryType = ParagraphCategoryTypes.Fixed, ParagraphKey = BatchPlanSectionTabs.FinishedInspection, ParagraphName = BatchPlanSectionTabs.FinishedInspection, DailyFlowTarget = 12m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
        };

        var svc = CreateService(ctx, paragraphs: paragraphs);
        var result = await svc.GetAnalysisAsync();

        var rough = result.Single(x => x.ParagraphName == BatchPlanSectionTabs.RoughTubeInspection);
        rough.PendingTotal.Should().Be(5m);
        rough.PendingBatchCount.Should().Be(1);

        var wip = result.Single(x => x.ParagraphName == BatchPlanSectionTabs.InProcessInspection);
        wip.PendingTotal.Should().Be(6m);
        wip.PendingBatchCount.Should().Be(1);

        var fin = result.Single(x => x.ParagraphName == BatchPlanSectionTabs.FinishedInspection);
        fin.PendingTotal.Should().Be(7m);
        fin.PendingBatchCount.Should().Be(1);
    }

    [Fact]
    public async Task GetAnalysisAsync_合并产能池_互替两行重量批次天数判定相同()
    {
        using var ctx = CreateDbContext();

        var statusRows = new List<SectionProductionStatusDto>
        {
            new() { ProcessGroupName = ProcessKeys.ColdRoll60, SectionName = SectionKeys.ColdRolling, ProductStatus = ProductStatuses.InProgress, Total = 7000m, TotalCount = 3 },
            new() { ProcessGroupName = ProcessKeys.ColdRoll50, SectionName = SectionKeys.ColdRolling, ProductStatus = ProductStatuses.InProgress, Total = 3000m, TotalCount = 2 },
        };

        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { Id = 1, CategoryType = ParagraphCategoryTypes.Cold, ParagraphKey = ProcessKeys.ColdRoll60, ParagraphName = "冷轧60", DailyFlowTarget = 7m, LowerLimitDays = 3m, UpperLimitDays = 6m },
            // 50→60（有向替代）：合并产能池 = {50,60}
            new() { Id = 2, CategoryType = ParagraphCategoryTypes.Cold, ParagraphKey = ProcessKeys.ColdRoll50, ParagraphName = "冷轧50", DailyFlowTarget = 5.5m, LowerLimitDays = 3m, UpperLimitDays = 6m, SubstituteByMode = ProcessKeys.ColdRoll60 },
        };

        var svc = CreateService(ctx, statusRows, paragraphs);
        var result = await svc.GetAnalysisAsync();

        result.Should().HaveCount(2);
        var lg60 = result.Single(x => x.ParagraphName == "冷轧60");
        var lg50 = result.Single(x => x.ParagraphName == "冷轧50");

        // 合并池：重量=10000kg=10t、批次数=5、日产=7+5.5=12.5 → 天数=Round(10/12.5,1)=0.8
        foreach (var row in new[] { lg60, lg50 })
        {
            row.PendingTotal.Should().Be(10m);
            row.PendingBatchCount.Should().Be(5);
            row.SustainableDays.Should().Be(0.8m);
            row.StatusJudgment.Should().Be(SustainStatusKeys.Insufficient); // 0.8 < 3 偏少
        }
    }

    [Fact]
    public async Task GetAnalysisAsync_仅显示三项参数齐备的段落()
    {
        using var ctx = CreateDbContext();

        var paragraphs = new List<SectionParagraphConfigDto>
        {
            // 齐备 → 显示
            new() { Id = 1, CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = SectionKeys.Pickle, ParagraphName = "酸洗", DailyFlowTarget = 40m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
            // 缺过多天数 → 不显示
            new() { Id = 2, CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = SectionKeys.Straighten, ParagraphName = "矫直", DailyFlowTarget = 40m, LowerLimitDays = 0.5m, UpperLimitDays = null },
            // 缺日流转设定 → 不显示
            new() { Id = 3, CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = SectionKeys.CutToLength, ParagraphName = "定尺", DailyFlowTarget = null, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
        };

        var svc = CreateService(ctx, paragraphs: paragraphs);
        var result = await svc.GetAnalysisAsync();

        result.Should().HaveCount(1);
        result.Single().ParagraphName.Should().Be("酸洗");
    }

    [Fact]
    public async Task GetAnalysisAsync_可持续天数在上限时判定过多()
    {
        using var ctx = CreateDbContext();

        var statusRows = new List<SectionProductionStatusDto>
        {
            new() { ProcessGroupName = ProcessKeys.RoughTubeProcessing, SectionName = SectionKeys.Pickle, ProductStatus = ProductStatuses.InProgress, Total = 100000m, TotalCount = 8 },
        };

        var paragraphs = new List<SectionParagraphConfigDto>
        {
            new() { Id = 1, CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = SectionKeys.Pickle, ParagraphName = "酸洗", DailyFlowTarget = 40m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
        };

        var svc = CreateService(ctx, statusRows, paragraphs);
        var result = await svc.GetAnalysisAsync();

        var row = result.Single(x => x.ParagraphName == "酸洗");
        row.PendingTotal.Should().Be(100);       // 100000/1000 = 100
        row.PendingBatchCount.Should().Be(8);
        row.SustainableDays.Should().Be(2.5m);   // Round(100/40, 1) = 2.5
        row.StatusJudgment.Should().Be("过多");    // 2.5 > 2
    }
}
