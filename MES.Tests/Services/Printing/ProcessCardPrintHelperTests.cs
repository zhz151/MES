using MES.Core.DTOs.Batch;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Data.Entities.Batch;
using MES.Services.Printing;
using QuestPDF.Infrastructure;

namespace MES.Tests;

/// <summary>
/// 工艺流转卡打印版式回归（2026-10-14）：
/// 生产模式列数最多可达 32 列（8 基础 + 16 启用工段 + 8 检验项），窄列按权重分到的宽可能放不下一个汉字，
/// 该情形下 QuestPDF 会抛 DocumentLayoutException（conflicting size constraints）致整页打印失败。
/// 本组用例以「与真库 ProcessCardColumnDefinitions 完全一致的列集 + 真库版式配置」锁定该回归。
/// </summary>
public class ProcessCardPrintHelperTests
{
    static ProcessCardPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    /// <summary>真库 ProcessCardStyleDefinitions 实测值（2026-12-22：正文字号 18 / 数据字号 12 / 表头 10 / 主标题 2 行）</summary>
    private static Dictionary<string, string> RealStyle(int pageFontSize = 18, int tableHeaderFontSize = 10) => new()
    {
        ["BatchNoFontSize"] = "16",
        ["BlockTitleFontSize"] = "10",
        ["CellFontSize"] = "12",
        ["HeaderFontFamily"] = "SimSun",
        ["HeaderFontSize"] = "18",
        ["HeaderTitle"] = "常州神能金属制品有限公司\n工艺流转卡",
        ["PageFontFamily"] = "华文仿宋",
        ["PageFontSize"] = pageFontSize.ToString(),
        ["TableHeaderFontSize"] = tableHeaderFontSize.ToString(),
    };

    private static ProcessCardColumnDef C(string block, string key, string label, int col, int w, int row = 1)
        => new() { BlockKey = block, Key = key, Label = label, ColumnIndex = col, ColumnWeight = w, RowIndex = row, Visible = true };

    /// <summary>真库 ProcessCardColumnDefinitions 当前可见列的快照（32 列生产模式 + 其它区块）</summary>
    private static List<ProcessCardColumnDef> RealColumns()
    {
        var list = new List<ProcessCardColumnDef>
        {
            // 批次基本信息（行1 + 行3 备注2/备注3）
            C("BatchInfo", "ProductionBatchNo", "生产批号", 1, 4),
            C("BatchInfo", "TagNo", "挂牌号", 2, 2),
            C("BatchInfo", "ManufacturingItem", "制造物品", 4, 4),
            C("BatchInfo", "ProductionRatio", "制成倍数", 6, 3),
            C("BatchInfo", "Remark", "备注", 7, 8),
            C("BatchInfo", "CreatedTime", "创建时间", 9, 4),
            C("BatchInfo", "Remark2", "备注2", 21, 2, 3),
            C("BatchInfo", "Remark3", "备注3", 22, 10, 3),
            // 投料信息
            C("Warehouse", "SourceMaterialType", "原料类型", 2, 4),
            C("Warehouse", "SourceHeatNo", "炉号", 4, 5),
            C("Warehouse", "SourcePlantGrade", "工厂牌号", 5, 4),
            C("Warehouse", "SourceSpecification", "名义规格", 6, 4),
            C("Warehouse", "SourceLengthStatus", "长度状态", 7, 4),
            C("Warehouse", "SourceUnitWeight", "单支重(kg)", 8, 4),
            C("Warehouse", "InputQuantity", "领料支数", 9, 4),
            C("Warehouse", "InputWeight", "领料重量(kg)", 10, 4),
            // 工单信息
            C("WorkOrder", "SalesOrderNo", "源订单号", 2, 4),
            C("WorkOrder", "DeliveryDate", "交货日期", 9, 4),
            C("WorkOrder", "DelayPenalty", "延期罚款", 10, 3),
            C("WorkOrder", "SettlementMethod", "结算方式", 12, 3),
            C("WorkOrder", "StandardCode", "标准编码", 13, 5),
            C("WorkOrder", "PlantGrade", "工厂牌号", 15, 4, 2),
            C("WorkOrder", "Specification", "规格", 16, 6, 2),
            C("WorkOrder", "LengthStatus", "长度状态", 17, 4, 2),
            C("WorkOrder", "TotalQuantity", "总支数", 18, 4, 2),
            C("WorkOrder", "TotalMeters", "总米数(m)", 19, 4, 2),
            C("WorkOrder", "TotalWeight", "总重量(kg)", 20, 4, 2),
            C("WorkOrder", "DeliveryState", "交货状态", 21, 6, 2),
            C("WorkOrder", "DeliveryStateAppendix", "交态附录", 22, 4, 2),
            // 技术要求
            C("TechReq", "OuterDiameterNegative", "外径下差", 1, 3),
            C("TechReq", "OuterDiameterPositive", "外径上差", 2, 3),
            C("TechReq", "WallThicknessNegative", "壁厚下差", 3, 3),
            C("TechReq", "WallThicknessPositive", "壁厚上差", 4, 3),
            C("TechReq", "LengthDeviation", "长度偏差", 6, 5),
            C("TechReq", "Roughness", "粗糙度", 9, 5),
            C("TechReq", "PipeCap", "管帽", 10, 5),
            C("TechReq", "PmiInspection", "PMI检验", 11, 3, 2),
            C("TechReq", "Endoscopy", "内窥", 13, 3, 2),
            C("TechReq", "HydrostaticTest", "液压检验", 14, 3, 2),
            C("TechReq", "UnderwaterPressure", "水下气压", 15, 3, 2),
            C("TechReq", "EddyCurrent", "涡流探伤", 16, 3, 2),
            C("TechReq", "UltrasonicTest", "超声波检验", 17, 3, 2),
            C("TechReq", "PortColoring", "渗透", 18, 3, 2),
            C("TechReq", "PrintingContent", "喷印内容", 20, 8, 3),
            C("TechReq", "ColorMarkRequirement", "色标要求", 21, 6, 3),
            C("TechReq", "OtherRequirement", "其他要求", 22, 8, 3),
        };

        // 生产模式：真库当前 32 个可见列（8 基础 + 16 启用工段 + 8 检验项）
        var processGroup = new (string Key, string Label, int ColumnIndex, int Weight)[]
        {
            ("ProcessName", "生产模式", 1, 4),
            ("ManufacturingSpec", "制造规格", 2, 4),
            ("InnerDieSpec", "内模规", 3, 3),
            ("OuterDiameterTolerance", "外径公差", 4, 3),
            ("WallThicknessTolerance", "壁厚公差", 5, 3),
            ("CuttingTreatment", "断切倍率", 6, 2),
            ("HeatTreatmentTemp", "热处理温度", 7, 3),
            ("HeatTreatmentSoak", "保温时长", 8, 3),
            ("ColdRolling", "冷轧", 11, 1),
            ("ColdDraw", "冷拔", 12, 1),
            ("OtherDeformation", "其它变形", 13, 1),
            ("OilPipeCut", "断切", 14, 1),
            ("Degrease", "去油", 15, 1),
            ("Solution", "固溶", 19, 1),
            ("Straighten", "矫直", 21, 1),
            ("EndCutting", "切头尾", 23, 1),
            ("CutToLength", "定尺", 24, 1),
            ("Pickle", "酸洗", 25, 1),
            ("OuterPolish", "外抛", 26, 1),
            ("OuterSpotGrinding", "修磨", 28, 1),
            ("InnerGrinding", "内修", 29, 1),
            ("Welding", "焊头", 31, 1),
            ("Lubrication", "润", 32, 1),
            ("Warehouse", "入库", 36, 1),
            ("PMIInspection", "PMI检验", 39, 1),
            ("Inspection", "表检", 40, 1),
            ("Endoscopy", "内窥", 42, 1),
            ("HydrostaticPressure", "水压", 43, 1),
            ("UnderwaterPneumatic", "水下气压", 44, 1),
            ("EddyCurrent", "涡流", 45, 1),
            ("Ultrasonic", "超声波", 46, 1),
            ("PortColoring", "渗透", 47, 1),
        };
        foreach (var (key, label, columnIndex, weight) in processGroup)
            list.Add(C("ProcessGroup", key, label, columnIndex, weight));

        return list;
    }

    private static ProductionBatch BuildBatch()
    {
        var batch = new ProductionBatch
        {
            Id = 1,
            ProductionBatchNo = "D26Z2159001-01",
            TagNo = "TAG-001",
            WorkOrderNo = "D26Z2159001:1",
            SalesOrderNo = "D26Z2159001",
            ProductionType = "RoughTube",
            ManufacturingItem = OrderMatch.Order,
            ManufacturingStatus = "SolutionAnnealedAndPickled",
            MaterialName = "SeamlessPipe",
            PlantGrade = "N4400",
            Specification = "219×8",
            LengthStatus = "NonFixed",
            DeliveryState = "SolutionAnnealedAndPickled",
            DeliveryStateAppendix = "附录内容",
            SettlementMethod = "ByWeight",
            StandardCode = "GB/T 14976",
            Salesman = "张三",
            CustomerShortName = "某某石化",
            TotalQuantity = 100,
            TotalMeters = 1200m,
            TotalWeight = 18000m,
            MinLength = 6000m,
            MaxLength = 12000m,
            TotalItemCount = 3,
            ItemDetails = "明细内容",
            Remark = "备注内容",
            Remark2 = "备注2内容",
            Remark3 = "备注3内容",
            InputQuantity = 120,
            InputWeight = 21000m,
            SourceHeatNo = "H240001",
            SourcePlantGrade = "N4400",
            SourceSpecification = "219×8",
            SourceLengthStatus = "NonFixed",
            SourceUnitWeight = 175.5m,
            SourceMaterialType = MaterialForm.RoughTube,
            CreatedBy = "admin",
            // 技术要求（开卡时从订单技术要求复制的快照，打印直接读批次实体）
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.1m,
            WallThicknessPositive = 0.1m,
            LengthDeviation = "±10mm",
            Roughness = "Ra1.6",
            PipeCap = "有",
            PmiInspection = InspectionRequirementStage.FinalOnly,
            Endoscopy = InspectionRequirementStage.FinalOnly,
            HydrostaticTest = InspectionRequirementStage.FinalOnly,
            UnderwaterPressure = InspectionRequirementStage.None,
            EddyCurrent = InspectionRequirementStage.FinalOnly,
            UltrasonicTest = InspectionRequirementStage.None,
            PortColoring = InspectionRequirementStage.FinalOnly,
            PrintingContent = "喷印内容内容",
            ColorMarkRequirement = "色标",
            OtherRequirement = "无",
        };
        batch.ProcessGroups = new List<ProcessGroup>
        {
            new() { SequenceNumber = 1, ProcessName = "ColdRolling", ManufacturingSpec = "219×8", InnerDieSpec = "Φ203", OuterDiameterTolerance = "+0.5/-0.5", WallThicknessTolerance = "+10%/-0%", CuttingTreatment = 2, HeatTreatmentTemp = "1050~1080", HeatTreatmentSoak = "30min", ColdRolling = 2 },
            new() { SequenceNumber = 2, ProcessName = "Solution", Solution = 1 },
            new() { SequenceNumber = 3, ProcessName = "Straighten", Straighten = 2 },
        };
        return batch;
    }

    private static byte[] Generate(Dictionary<string, string> style) =>
        ProcessCardPrintHelper.GeneratePdf(
            new List<ProductionBatch> { BuildBatch() },
            RealColumns(),
            companyName: null,
            style: style);

    [Fact]
    public void GeneratePdf_真库列集与版式_不抛布局异常()
    {
        // 32 列生产模式 + 真库字号 10：窄列可用宽仅约 12pt，回归「conflicting size constraints」
        var pdf = Generate(RealStyle());

        Assert.True(pdf.Length > 0);
        Assert.Equal((byte)'%', pdf[0]);
    }

    [Fact]
    public void GeneratePdf_字号放大到14_自适应缩字号不抛异常()
    {
        // 字号 14 远超窄列可用宽（约 12pt）→ 必须靠字号自适应兜住，否则同样抛布局异常
        var pdf = Generate(RealStyle(pageFontSize: 14, tableHeaderFontSize: 14));

        Assert.True(pdf.Length > 0);
    }

    [Fact]
    public void GeneratePdf_页眉主标题配置_单行与两行换行均可正常生成()
    {
        var style1 = RealStyle();
        style1[ProcessCardStyleKeys.HeaderTitle] = "XXXX公司-工艺流转卡";
        var pdf1 = Generate(style1);
        Assert.True(pdf1.Length > 0);

        var style2 = RealStyle();
        style2[ProcessCardStyleKeys.HeaderTitle] = "XXXX公司\n工艺流转卡";
        var pdf2 = Generate(style2);
        Assert.True(pdf2.Length > 0);
    }

    [Fact]
    public void GeneratePdf_长主标题叠加统一前缀_自适应缩字号不抛布局异常()
    {
        // 2026-12-22 线上实证：真库版式 + 「神能-」统一前缀叠加后首行 15 字 × 18pt ≈ 266pt，
        // 页眉中间区（左右二维码占位后）标题可用宽仅约 242.7pt → 不缩字号会撑爆 Row 抛 DocumentLayoutException
        var style = RealStyle();
        style[ProcessCardStyleKeys.HeaderTitle] = "神能-常州神能金属制品有限公司\n工艺流转卡";

        var pdf = Generate(style);

        Assert.True(pdf.Length > 0);
        Assert.Equal((byte)'%', pdf[0]);
    }

    [Fact]
    public void ResolveDisplayTitle_系统打印配置有覆盖_工艺流转卡仍原样输出不受影响()
    {
        // 2026-12-23：工艺流转卡标题由 ProcessCardStyleDefinition.HeaderTitle 独立维护，不受「系统-打印配置」细类覆盖影响
        PrintTitleResolver.Update(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["list.production-record"] = "生产记录-定制",
        });
        try
        {
            var style = RealStyle();
            style[ProcessCardStyleKeys.HeaderTitle] = "工艺流转卡";

            Assert.Equal("工艺流转卡", ProcessCardPrintHelper.ResolveDisplayTitle(style, null));
        }
        finally
        {
            PrintTitleResolver.Reset();
        }
    }

    [Fact]
    public void GeneratePdf_极端权重列_窄列固定最小宽度不抛布局异常()
    {
        // 单列权重 9999、其余列权重 1：旧逻辑按比例分配会把其余列压到近 0 宽 → 布局异常；
        // 新逻辑由最小宽度保护把窄列固定，宽列吃剩余空间
        var columns = RealColumns();
        columns.First(c => c.BlockKey == "BatchInfo" && c.Key == "Remark").ColumnWeight = 9999;
        var style = RealStyle();

        var pdf = ProcessCardPrintHelper.GeneratePdf(
            new List<ProductionBatch> { BuildBatch() }, columns, companyName: null, style: style);

        Assert.True(pdf.Length > 0);
        Assert.Equal((byte)'%', pdf[0]);
    }
}
