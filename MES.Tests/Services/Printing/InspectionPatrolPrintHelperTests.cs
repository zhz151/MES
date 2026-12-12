using FluentAssertions;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data.Entities.Quality;
using MES.Services.Printing;
using QuestPDF.Infrastructure;
using Xunit;

namespace MES.Tests.Services.Printing;

/// <summary>
/// 巡检单打印版式回归（2026-09-12 拍板，二次版式「单列每页 2 张 / 290pt」）：
/// 字段页（含巡检内容/现场处理/结果判定）恒为单页；巡检照片统一另起第 2 页，
/// 单列每页 2 张 → 满载 <see cref="QualityPhotoLimits.PerType"/> 张占 2 页照片。
/// </summary>
public class InspectionPatrolPrintHelperTests
{
    static InspectionPatrolPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void GeneratePdf_不合格_无照片_单页()
    {
        var pdf = InspectionPatrolPrintHelper.GeneratePdf(
            BuildEntity(InspectionResultJudgment.Fail), NoImages);

        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GeneratePdf_巡检照片满张_字段页加两页照片()
    {
        var pdf = InspectionPatrolPrintHelper.GeneratePdf(
            BuildEntity(InspectionResultJudgment.Fail), BuildImages(QualityPhotoLimits.PerType));

        PrintTestAssets.CountPdfPages(pdf).Should().Be(3);
    }

    [Fact]
    public void GeneratePdf_合格_无照片_单页()
    {
        var pdf = InspectionPatrolPrintHelper.GeneratePdf(
            BuildEntity(InspectionResultJudgment.Pass), NoImages);

        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    private static readonly IReadOnlyList<InspectionPatrolPrintHelper.PrintImage> NoImages =
        Array.Empty<InspectionPatrolPrintHelper.PrintImage>();

    private static InspectionPatrol BuildEntity(InspectionResultJudgment judgment) => new()
    {
        Id = 5,
        PatrolDate = new DateTime(2026, 9, 12),
        Inspector = "张三",
        DataSource = "SCAN",
        ProductionBatchNo = "M26-09-001-01",
        WorkOrderNo = "WO20260901-001-01",
        ProcessName = "ColdRolling",
        ManufacturingSpec = "60*6.2*8000",
        SectionName = "ColdRoll",
        SequenceNumber = 3,
        PlantGrade = "304",
        ProductionUnit = "冷轧车间",
        InspectionContent = "外径 60.1mm，壁厚 6.2mm，表面无划伤",
        ResultJudgment = judgment,
        OnSiteAction = judgment == InspectionResultJudgment.Fail ? "降速复核，调整辊缝" : null,
        NeedReportToNcr = judgment == InspectionResultJudgment.Fail
    };

    private static IReadOnlyList<InspectionPatrolPrintHelper.PrintImage> BuildImages(int count)
        => Enumerable.Range(1, count)
            .Select(i => new InspectionPatrolPrintHelper.PrintImage
            {
                FileName = $"patrol-{i}.png",
                Data = PrintTestAssets.CreatePng()
            })
            .ToList();
}
