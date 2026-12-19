using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Order;
using MES.Core.Enums;
using MES.Services.Printing;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services.Printing;

/// <summary>
/// 销售订单打印模板回归（2026-10-15 改版）：
/// 1) 销售订单：标题「销 售 订 单」、页眉去「状态」、项次 21 列、汇总行去理算重量；
/// 2) 技术要求：标题「技 术 要 求」、项次按「技术要求内容一致 + 标准牌号/外径/壁厚一致」连续区间合并为
///    「N」/「N~M」分组（组标题后缀该组牌号与规格，如「项次 1~2：304  60*6.2」），
///    每组按 成检项目 / 表检明细 / 理化要求 / 附加要求 / 其它要求 五档分行。
/// 覆盖：能否稳定出 PDF（不抛 DocumentLayoutException）、区间合并分组口径、
/// 以及打印配置（OrderPrintSetting / OrderPrintColumnDefinition）对默认列权重与版式的覆盖。
/// </summary>
public class SalesOrderPrintHelperTests
{
    static SalesOrderPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    // ========== 销售订单 ==========

    [Fact]
    public void GenerateBatchOrderPdf_含金额_生成非空PDF()
    {
        var pdf = SalesOrderPrintHelper.GenerateBatchOrderPdf(new List<SalesOrderDetailDto> { BuildOrder() }, includeAmounts: true);

        pdf.Should().NotBeEmpty();
        PrintTestAssets.CountPdfPages(pdf).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void GenerateBatchOrderPdf_不含金额_生成非空PDF()
    {
        var pdf = SalesOrderPrintHelper.GenerateBatchOrderPdf(new List<SalesOrderDetailDto> { BuildOrder() }, includeAmounts: false);

        pdf.Should().NotBeEmpty();
        PrintTestAssets.CountPdfPages(pdf).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void GenerateOrderPdf_单项次订单_生成非空PDF()
    {
        var pdf = SalesOrderPrintHelper.GenerateOrderPdf(BuildOrder());

        pdf.Should().NotBeEmpty();
    }

    [Fact]
    public void GenerateBatchOrderPdf_多订单批量_生成非空PDF()
    {
        var orders = new List<SalesOrderDetailDto> { BuildOrder(), BuildOrder() };
        orders[1].OrderNumber = "SO20261015-002";

        var pdf = SalesOrderPrintHelper.GenerateBatchOrderPdf(orders);

        pdf.Should().NotBeEmpty();
    }

    [Fact]
    public void GenerateBatchOrderPdf_空项次_不抛异常()
    {
        var order = BuildOrder();
        order.Items.Clear();

        var pdf = SalesOrderPrintHelper.GenerateOrderPdf(order);

        pdf.Should().NotBeEmpty();
    }

    // ========== 技术要求：区间合并分组 ==========

    [Fact]
    public void BuildRequirementGroups_三项次内容完全一致_合并为1至3()
    {
        var reqs = new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            BuildRequirement(2),
            BuildRequirement(3),
        };

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(reqs);

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1~3");
        groups[0].Items.Should().HaveCount(3);
    }

    [Fact]
    public void BuildRequirementGroups_单项次_标签为项次号本身()
    {
        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto> { BuildRequirement(1) });

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1");
    }

    [Fact]
    public void BuildRequirementGroups_前两项一致第三项不同_分为1至2与3()
    {
        var third = BuildRequirement(3);
        third.OtherRequirement = "特殊要求：逐支打钢印";

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            BuildRequirement(2),
            third,
        });

        groups.Should().HaveCount(2);
        groups[0].SequenceLabel.Should().Be("1~2");
        groups[1].SequenceLabel.Should().Be("3");
    }

    [Fact]
    public void BuildRequirementGroups_相同内容被不同内容隔断_不跨断点合并()
    {
        var middle = BuildRequirement(2);
        middle.Straightness = "≤1.5mm/M";

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            middle,
            BuildRequirement(3),
        });

        groups.Should().HaveCount(3);
        groups.Select(g => g.SequenceLabel).Should().Equal("1", "2", "3");
    }

    [Fact]
    public void BuildRequirementGroups_项次乱序_按项次升序输出区间()
    {
        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(3),
            BuildRequirement(1),
            BuildRequirement(2),
        });

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1~3");
    }

    [Fact]
    public void BuildRequirementGroups_成品检验阶段不同_不合并()
    {
        var second = BuildRequirement(2);
        second.PmiInspection = InspectionRequirementStage.None;

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            second,
        });

        groups.Should().HaveCount(2);
    }

    [Fact]
    public void BuildRequirementGroups_理化项不同_不合并()
    {
        var second = BuildRequirement(2);
        second.HardnessVickers = true;

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            second,
        });

        groups.Should().HaveCount(2);
    }

    [Fact]
    public void BuildRequirementGroups_要求类型不同_仍合并()
    {
        // 「要求类型」有意不参与判等、也不打印
        var second = BuildRequirement(2);
        second.RequirementType = RequirementType.Special;

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            second,
        });

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1~2");
    }

    // ========== 技术要求：合并条件含「标准牌号 + 外径 + 壁厚」 ==========

    [Fact]
    public void BuildRequirementGroups_技术要求一致且牌号规格一致_合并并带牌号规格标签()
    {
        var order = BuildOrder();

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(
            new List<ProductRequirementDto> { BuildRequirement(1), BuildRequirement(2) },
            SalesOrderPrintHelper.BuildOrderItemInfos(order));

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1~2");
        groups[0].ItemLabel.Should().Be("304  60*6.2");
    }

    [Fact]
    public void BuildRequirementGroups_技术要求一致但标准牌号不同_不合并()
    {
        var order = BuildOrder();
        order.Items[1].StandardGrade = "316L";

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(
            new List<ProductRequirementDto> { BuildRequirement(1), BuildRequirement(2) },
            SalesOrderPrintHelper.BuildOrderItemInfos(order));

        groups.Should().HaveCount(2);
        groups.Select(g => g.ItemLabel).Should().Equal("304  60*6.2", "316L  60*6.2");
    }

    [Fact]
    public void BuildRequirementGroups_技术要求一致但外径或壁厚不同_不合并()
    {
        var order = BuildOrder();
        order.Items[1].OuterDiameter = 76m;
        order.Items[1].WallThickness = 8m;

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(
            new List<ProductRequirementDto> { BuildRequirement(1), BuildRequirement(2) },
            SalesOrderPrintHelper.BuildOrderItemInfos(order));

        groups.Should().HaveCount(2);
        groups.Select(g => g.ItemLabel).Should().Equal("304  60*6.2", "304  76*8");
    }

    [Fact]
    public void BuildRequirementGroups_无壁厚产品_标签只显示外径()
    {
        var order = BuildOrder();
        order.Items[0].WallThickness = 0;

        var groups = SalesOrderPrintHelper.BuildRequirementGroups(
            new List<ProductRequirementDto> { BuildRequirement(1) },
            SalesOrderPrintHelper.BuildOrderItemInfos(order));

        groups.Should().HaveCount(1);
        groups[0].ItemLabel.Should().Be("304  60");
    }

    [Fact]
    public void BuildRequirementGroups_未传项次信息_仅按要求内容合并()
    {
        var groups = SalesOrderPrintHelper.BuildRequirementGroups(new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            BuildRequirement(2),
        });

        groups.Should().HaveCount(1);
        groups[0].SequenceLabel.Should().Be("1~2");
        groups[0].ItemLabel.Should().BeEmpty();
    }

    // ========== 技术要求：出 PDF ==========

    [Fact]
    public void GenerateRequirementsPdf_无技术要求_生成占位PDF()
    {
        var pdf = SalesOrderPrintHelper.GenerateRequirementsPdf(BuildOrder(), new List<ProductRequirementDto>());

        pdf.Should().NotBeEmpty();
    }

    [Fact]
    public void GenerateRequirementsPdf_多组区间_生成非空PDF()
    {
        var second = BuildRequirement(2);
        second.Roughness = null;
        second.PrintingContent = "喷印内容较长的一段文字，用于验证放大数据框不会撑破版面";

        var pdf = SalesOrderPrintHelper.GenerateRequirementsPdf(BuildOrder(), new List<ProductRequirementDto>
        {
            BuildRequirement(1),
            second,
        });

        pdf.Should().NotBeEmpty();
        PrintTestAssets.CountPdfPages(pdf).Should().BeGreaterThanOrEqualTo(1);
    }

    // ========== 可配置列布局（OrderPrintColumnDefinition / OrderPrintSetting） ==========

    [Fact]
    public void BuildItemColumns_含金额默认_21列且备注权重为交货日期的1点5倍()
    {
        var columns = SalesOrderPrintHelper.BuildItemColumns(includeAmounts: true);

        columns.Should().HaveCount(21);
        var delivery = columns.Single(c => c.Key == "DeliveryDate");
        var remark = columns.Single(c => c.Key == "Remark");
        remark.Weight.Should().Be((int)(delivery.Weight * 1.5));
        columns.Last().Key.Should().Be("Remark");
    }

    [Fact]
    public void BuildItemColumns_不含金额_18列且无金额列()
    {
        var columns = SalesOrderPrintHelper.BuildItemColumns(includeAmounts: false);

        columns.Should().HaveCount(18);
        columns.Select(c => c.Key).Should().NotContain(new[] { "PricingUnit", "UnitPrice", "TotalPrice" });
    }

    [Fact]
    public void BuildItemColumns_配置覆盖_隐藏改表头改权重改顺序()
    {
        var columnMap = new Dictionary<string, OrderPrintColumnDefinitionDto>
        {
            ["OrderItems|Remark"] = new() { BlockKey = "OrderItems", FieldKey = "Remark", Visible = false },
            ["OrderItems|StandardNo"] = new() { BlockKey = "OrderItems", FieldKey = "StandardNo", Visible = true, Label = "执行标准", ColumnWeight = 120, ColumnIndex = 1 },
        };

        var columns = SalesOrderPrintHelper.BuildItemColumns(includeAmounts: true, columnMap);

        columns.Should().HaveCount(20);
        columns.Should().NotContain(c => c.Key == "Remark");
        var std = columns.Single(c => c.Key == "StandardNo");
        std.Header.Should().Be("执行标准");
        std.Weight.Should().Be(120);
        // ColumnIndex=1 与默认第 1 列（项次）同位，同序按默认序排；列被提到第 2 位
        columns[1].Key.Should().Be("StandardNo");
    }

    [Fact]
    public void GenerateOrderPdf_带配置_隐藏备注与改字号仍生成非空PDF()
    {
        var styleMap = new Dictionary<string, string>
        {
            [OrderPrintStyleKeys.OrderTableCellFontSize] = "10",
            [OrderPrintStyleKeys.OrderTableHeaderFontSize] = "11",
            [OrderPrintStyleKeys.OrderTitle] = "销售订单（测试）",
        };
        var columnMap = new Dictionary<string, OrderPrintColumnDefinitionDto>
        {
            ["OrderItems|Remark"] = new() { BlockKey = "OrderItems", FieldKey = "Remark", Visible = false },
        };

        var pdf = SalesOrderPrintHelper.GenerateOrderPdf(BuildOrder(), styleMap: styleMap, columnMap: columnMap);

        pdf.Should().NotBeEmpty();
    }

    [Fact]
    public void GenerateRequirementsPdf_带配置_隐藏字段改标签仍生成非空PDF()
    {
        var styleMap = new Dictionary<string, string>
        {
            [OrderPrintStyleKeys.ReqFieldValueFontSize] = "10",
            [OrderPrintStyleKeys.ReqSectionNameWidth] = "60",
        };
        var columnMap = new Dictionary<string, OrderPrintColumnDefinitionDto>
        {
            ["ReqSurfaceInspection|Roughness"] = new() { BlockKey = "ReqSurfaceInspection", FieldKey = "Roughness", Visible = false },
            ["ReqAdditional|PrintingContent"] = new() { BlockKey = "ReqAdditional", FieldKey = "PrintingContent", Visible = true, Label = "喷印要求", ColumnWeight = 400 },
        };

        var pdf = SalesOrderPrintHelper.GenerateRequirementsPdf(
            BuildOrder(),
            new List<ProductRequirementDto> { BuildRequirement(1) },
            styleMap,
            columnMap);

        pdf.Should().NotBeEmpty();
        PrintTestAssets.CountPdfPages(pdf).Should().BeGreaterThanOrEqualTo(1);
    }

    // ========== 测试数据 ==========

    private static SalesOrderDetailDto BuildOrder() => new()
    {
        Id = 1,
        OrderNumber = "SO20261015-001",
        SignDate = new DateTime(2026, 10, 15),
        CustomerShortName = "示例客户有限公司",
        Salesman = "张业务",
        Status = SalesOrderStatus.Confirmed,
        Items = new List<OrderItemDto>
        {
            BuildItem(1),
            BuildItem(2),
        }
    };

    private static OrderItemDto BuildItem(int sequence) => new()
    {
        Id = sequence,
        Sequence = sequence,
        DeliveryDate = new DateTime(2026, 11, 20),
        DelayPenalty = sequence == 1,
        SettlementMethod = SettlementMethod.Weighing,
        PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
        StandardNo = "GB/T 14976-2012",
        DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
        DeliveryStateAppendix = "酸洗",
        StandardGrade = "304",
        PlantGrade = "304",
        Density = 7.93m,
        OuterDiameter = 60m,
        WallThickness = 6.2m,
        Specification = "60*6.2",
        OuterDiameterNegative = -0.3m,
        OuterDiameterPositive = 0.3m,
        WallThicknessNegative = -0.1m,
        WallThicknessPositive = 0.1m,
        LengthStatus = LengthStatus.Range,
        MinLength = 5000m,
        MaxLength = 7500m,
        Quantity = 100,
        Meters = 620.5m,
        ContractWeight = 5120.8m,
        TheoreticalWeight = 5100.2m,
        Remark = sequence == 1 ? "随货附质保书" : null,
        PricingUnit = PricingUnit.PerKg,
        UnitPrice = 18.5m,
        TotalPrice = 94734.8m,
    };

    private static ProductRequirementDto BuildRequirement(int sequence) => new()
    {
        Id = sequence,
        OrderItemId = sequence,
        Sequence = sequence,
        RequirementType = RequirementType.Normal,
        ChemicalComposition = true,
        PmiInspection = InspectionRequirementStage.FinalOnly,
        SurfaceInspection = InspectionRequirementStage.FinalOnly,
        Endoscopy = InspectionRequirementStage.None,
        HydrostaticTest = InspectionRequirementStage.FinalOnly,
        UnderwaterPressure = InspectionRequirementStage.None,
        EddyCurrent = InspectionRequirementStage.FinalOnly,
        UltrasonicTest = InspectionRequirementStage.None,
        PortColoring = InspectionRequirementStage.None,
        RadiographicTest = InspectionRequirementStage.None,
        OuterDiameterNegative = -0.3m,
        OuterDiameterPositive = 0.3m,
        WallThicknessNegative = -0.1m,
        WallThicknessPositive = 0.1m,
        SurfaceQuality = "内外表面不得有裂纹",
        LengthDeviation = "+10/0",
        Straightness = "≤1.5",
        Ovality = "≤0.8%",
        Roughness = "Ra≤3.2",
        PipeCap = "塑料管帽",
        HardnessRockwell = true,
        TensileRoomTemp = true,
        FlatteningTest = true,
        GrainSize = true,
        PrintingContent = "牌号 304 炉号 批号",
        ColorMarkRequirement = "红漆三道",
        OtherRequirement = "按标准执行",
    };
}
