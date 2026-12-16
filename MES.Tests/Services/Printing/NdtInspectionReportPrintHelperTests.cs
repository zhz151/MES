using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Services.Printing;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services.Printing;

/// <summary>
/// 无损检验报告（单据式）打印版式回归：每条记录独立成页；参数信息空值字段逐条跳过。
/// </summary>
public class NdtInspectionReportPrintHelperTests
{
    static NdtInspectionReportPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void GenerateReportPdf_单条记录_输出一页()
    {
        var pdf = NdtInspectionReportPrintHelper.GenerateReportPdf(new List<NdtInspectionReportDto> { BuildEntity() });

        pdf.Should().NotBeEmpty();
        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GenerateReportPdf_两条不同检验项目记录_各占一页()
    {
        var items = new List<NdtInspectionReportDto>
        {
            BuildEntity(1, nameof(SectionKeys.EddyCurrent)),
            BuildEntity(2, nameof(SectionKeys.Ultrasonic)),
        };

        var pdf = NdtInspectionReportPrintHelper.GenerateReportPdf(items);

        PrintTestAssets.CountPdfPages(pdf).Should().Be(2);
    }

    [Fact]
    public void GenerateReportPdf_参数信息全空或部分为空_不抛异常且单页()
    {
        var noParams = BuildEntity(3, nameof(SectionKeys.EddyCurrent));
        noParams.InstrumentModel = null;
        noParams.NdtMethod = null;
        noParams.StandardSampleSize = null;
        noParams.StandardSampleDefect = null;
        noParams.ProbeType = null;
        noParams.Couplant = null;
        noParams.CalibrationFrequency = null;
        noParams.DetectionFrequency = null;
        noParams.DetectionSensitivity = null;
        noParams.DetectionPhase = null;
        noParams.DetectionSpeed = null;

        var partial = BuildEntity(4, nameof(SectionKeys.Ultrasonic));
        partial.NdtMethod = "   ";
        partial.DetectionSpeed = null;

        var pdf = NdtInspectionReportPrintHelper.GenerateReportPdf(new List<NdtInspectionReportDto> { noParams, partial });

        PrintTestAssets.CountPdfPages(pdf).Should().Be(2);
    }

    private static NdtInspectionReportDto BuildEntity(int id = 1, string inspectionType = nameof(SectionKeys.EddyCurrent)) => new()
    {
        Id = id,
        ProductionBatchNo = "2612-0001",
        InspectionDate = new DateTime(2026, 12, 16),
        InspectionType = inspectionType,
        Inspector = "刘桂芳(YG041)",
        QualificationLevel = "Ⅰ",
        ProductStandard = "GB/T 14976",
        InspectionStandard = "GB/T 5777",
        InspectionGrade = "B",
        WorkOrderNo = "WO-001",
        FurnaceNo = "H001",
        PlantGrade = "304",
        StandardGrade = "06Cr19Ni10",
        ProductStatus = ProductStatuses.Finished,
        ManufacturingSpec = "19*2",
        IsFixedLength = true,
        FixedLength = "6000mm",
        Quantity = 154,
        QualifiedQuantity = 150,
        DefectTotalQuantity = 4,
        DefectDescription = "局部信号超限",
        InstrumentModel = "ECT-3000",
        NdtMethod = "穿过式",
        StandardSampleSize = "19*2*3000mm",
        StandardSampleDefect = "Φ0.5mm 通孔",
        ProbeType = "差动",
        Couplant = "无",
        CalibrationFrequency = "每班",
        DetectionFrequency = "10kHz",
        DetectionSensitivity = "0.3mm",
        DetectionPhase = "90°",
        DetectionSpeed = "1.5m/s",
    };
}
