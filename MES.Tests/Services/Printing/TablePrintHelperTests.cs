using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using MES.Core.DTOs.Shared;
using MES.Services.Printing;
using QuestPDF.Infrastructure;

namespace MES.Tests.Services.Printing;

/// <summary>
/// 通用表格打印 Helper 测试：autoWidth（内容自适应列宽）模式下列保底宽度导致总宽超限抛 QuestPDF 布局冲突的回归保护。
/// </summary>
[Collection("PrintTitleConfig")]
public class TablePrintHelperTests : IDisposable
{
    static TablePrintHelperTests()
    {
        // QuestPDF 社区版许可（测试环境需要手动设置）
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public void Dispose()
    {
        PrintLayoutResolver.Reset();
        PrintTitleResolver.Reset();
    }

    [Fact]
    public void GeneratePdf_autoWidth_真实列规模JsonElement值_不抛布局冲突()
    {
        // 模拟前端「打印选中列表」GetPrintValue 返回的可见列（WorkOrders 全列规模约 25 列）
        var keys = new[]
        {
            "WorkOrderNo", "SalesOrderNo", "SignDate",
            "Salesman", "CustomerShortName", "DeliveryDate", "DelayPenalty", "SettlementMethod",
            "PlantGrade", "MaterialName", "Specification", "LengthStatus", "MinLength",
            "MaxLength", "TotalQuantity", "TotalWeight", "DeliveryState", "TotalItemCount",
            "Status", "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime"
        };

        var raw = new List<Dictionary<string, object>>
        {
            new()
            {
                ["WorkOrderNo"] = "WO20260801-001-01", ["SalesOrderNo"] = "SO2026-00315",
                ["SignDate"] = "2026-08-01", ["Salesman"] = "张伟",
                ["CustomerShortName"] = "华润电力工程有限公司", ["DeliveryDate"] = "2026-09-30",
                ["DelayPenalty"] = "否", ["SettlementMethod"] = "承兑汇票",
                ["PlantGrade"] = "304", ["MaterialName"] = "冷轧无缝管",
                ["Specification"] = "60*6.2*8000-L80ST16-304", ["LengthStatus"] = "定尺6米",
                ["MinLength"] = "6000", ["MaxLength"] = "8000",
                ["TotalQuantity"] = "2", ["TotalWeight"] = "4250",
                ["DeliveryState"] = "未交付", ["TotalItemCount"] = "1",
                ["Status"] = "执行中", ["CreatedBy"] = "admin",
                ["CreatedTime"] = "2026-08-01 09:30", ["UpdatedBy"] = "admin",
                ["UpdatedTime"] = "2026-08-02 10:00"
            }
        };

        // 模拟 MVC JSON 模型绑定：序列化后反序列化 → object 值变 JsonElement
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        items[0]["Specification"]!.GetType().Name.Should().Be("JsonElement");

        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "列" + k }).ToList();

        var bytes = TablePrintHelper.GeneratePdf("工单", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        bytes.Should().NotBeNullOrEmpty();
        System.Text.Encoding.ASCII.GetString(bytes.Take(4).ToArray()).Should().Be("%PDF");
    }

    [Fact]
    public void GeneratePdf_autoWidth_多列短内容保底抬升总宽_不抛布局冲突()
    {
        // 30 列短内容：多列保底抬升总宽，但仍在可显示列数上限 35 内，正常生成不抛布局冲突
        var keys = Enumerable.Range(1, 30).Select(i => "Col" + i).ToArray();
        var raw = new List<Dictionary<string, object>>
        {
            keys.ToDictionary(k => k, k => (object)"短值")
        };
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "字段" + k }).ToList();

        var bytes = TablePrintHelper.GeneratePdf("30列测试", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        bytes.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GeneratePdf_autoWidth_列数超可显示上限_抛友好业务异常而非布局冲突()
    {
        // 40 列长短混合内容（超过可显示列数上限 35）：应按可显示列数上限拦截为友好 BusinessException（提示精简列），而非裸 QuestPDF DocumentLayoutException(500)。
        var keys = Enumerable.Range(1, 40).Select(i => "Col" + i).ToArray();
        var raw = new List<Dictionary<string, object>>
        {
            keys.Select((k, idx) => new { k, idx })
                .ToDictionary(x => x.k, x => (object)(x.idx % 3 == 0 ? "是" : "这是一个较长的单元格内容示例"))
        };
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "字段" + k }).ToList();

        var act = () => TablePrintHelper.GeneratePdf("40列混合", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        act.Should().Throw<MES.Core.Exceptions.BusinessException>()
            .WithMessage("*打印列数过多*");
    }

    [Fact]
    public void GeneratePdf_autoWidth_临界列数_不抛布局冲突()
    {
        // 可显示列数上限（32，8pt 口径）内的长短混合内容：每列保底可容纳中文字符，正常生成不抛布局冲突
        var keys = Enumerable.Range(1, 32).Select(i => "Col" + i).ToArray();
        var raw = new List<Dictionary<string, object>>
        {
            keys.Select((k, idx) => new { k, idx })
                .ToDictionary(x => x.k, x => (object)(x.idx % 3 == 0 ? "是" : "这是一个较长的单元格内容示例"))
        };
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "字段" + k }).ToList();

        var bytes = TablePrintHelper.GeneratePdf("32列临界", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        bytes.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GeneratePdf_纵向布局_列数超上限抛异常提示纵向()
    {
        PrintLayoutResolver.Update(true, true, true, "Portrait", 8, true);
        var (items, columns) = BuildShortColumns(25);

        var act = () => TablePrintHelper.GeneratePdf("纵向超限", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        act.Should().Throw<MES.Core.Exceptions.BusinessException>()
            .WithMessage("*纵向*21*");
    }

    [Fact]
    public void GeneratePdf_纵向布局_上限内列数正常生成()
    {
        PrintLayoutResolver.Update(true, true, true, "Portrait", 8, true);
        var (items, columns) = BuildShortColumns(21);

        var bytes = TablePrintHelper.GeneratePdf("纵向临界", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        bytes.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GeneratePdf_最小字号7_列数上限提升至35()
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 7, true);

        var (items35, columns35) = BuildShortColumns(35);
        var bytes = TablePrintHelper.GeneratePdf("35列", items35, columns35,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        bytes.Should().NotBeNullOrEmpty();

        var (items36, columns36) = BuildShortColumns(36);
        var act = () => TablePrintHelper.GeneratePdf("36列", items36, columns36,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        act.Should().Throw<MES.Core.Exceptions.BusinessException>()
            .WithMessage("*打印列数过多*");
    }

    [Fact]
    public void GeneratePdf_关闭序号列_列数上限提升至33()
    {
        // 默认（带序号）33 列超上限 32
        var (items33, columns33) = BuildShortColumns(33);
        var actDefault = () => TablePrintHelper.GeneratePdf("33列默认", items33, columns33,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        actDefault.Should().Throw<MES.Core.Exceptions.BusinessException>();

        // 关闭序号列 → 省 28pt，上限 33，正常生成
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, false);
        var bytes = TablePrintHelper.GeneratePdf("33列无序号", items33, columns33,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        bytes.Should().NotBeNullOrEmpty();
    }

    private static (List<Dictionary<string, object>> Items, List<PrintColumnDef> Columns) BuildShortColumns(int count)
    {
        var keys = Enumerable.Range(1, count).Select(i => "Col" + i).ToArray();
        var raw = new List<Dictionary<string, object>>
        {
            keys.Select((k, idx) => new { k, idx })
                .ToDictionary(x => x.k, x => (object)(x.idx % 3 == 0 ? "是" : "这是一个较长的单元格内容示例"))
        };
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "字段" + k }).ToList();
        return (items, columns);
    }

    [Theory]
    [InlineData(10, 10f)]
    [InlineData(27, 10f)]
    [InlineData(28, 9f)]
    [InlineData(29, 9f)]
    [InlineData(30, 8f)]
    [InlineData(32, 8f)]
    public void ResolveBodyFontSize_按列数分档_10至8pt(int columnCount, float expected)
    {
        var method = typeof(TablePrintHelper).GetMethod("ResolveBodyFontSize", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, new object[] { columnCount, 802f, 28f, 8f, 10f }).Should().Be(expected);
    }

    [Theory]
    [InlineData(32, 802f, 28f, 8, 8f)]    // 最小字号 8：32 列仍落 8pt
    [InlineData(32, 802f, 28f, 9, 9f)]    // 最小字号 9：32 列超 9pt 容量（29 列）→ 返回最小字号 9
    [InlineData(33, 802f, 0f, 8, 8f)]     // 关闭序号列：可用宽 802，33 列落 8pt
    [InlineData(18, 555f, 28f, 8, 10f)]   // 纵向：18 列 ≤ 10pt 上限 floor((555-28)/28)=18
    [InlineData(21, 555f, 28f, 8, 8f)]    // 纵向：21 列超 9pt 上限 20 → 落最小字号 8
    public void ResolveBodyFontSize_可配最小字号与方向_分档正确(int columnCount, float availableWidth, float seqWidth, int minFontSize, float expected)
    {
        var method = typeof(TablePrintHelper).GetMethod("ResolveBodyFontSize", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, new object[] { columnCount, availableWidth, seqWidth, (float)minFontSize, 10f }).Should().Be(expected);
    }

    [Theory]
    [InlineData(21, 14f)]   // 14pt 容量 floor(774/36)=21
    [InlineData(22, 13f)]
    [InlineData(24, 12f)]
    [InlineData(25, 11f)]
    [InlineData(27, 10f)]
    [InlineData(29, 9f)]
    [InlineData(32, 8f)]
    [InlineData(33, 8f)]    // 超出 8pt 容量 → 落最小字号 8
    public void ResolveBodyFontSize_自定义基准字号_从基准逐1pt回退(int columnCount, float expected)
    {
        var method = typeof(TablePrintHelper).GetMethod("ResolveBodyFontSize", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, new object[] { columnCount, 802f, 28f, 8f, 14f }).Should().Be(expected);
    }

    [Fact]
    public void GeneratePdf_自定义字体字号对齐页边距与空值占位符_正常生成()
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true,
            listTitleFontSize: 20,
            listHeaderFontSize: 12,
            listDataFontSize: 11,
            listHeaderAlign: MES.Core.Constants.PrintHeaderAligns.Right,
            listDataAlign: MES.Core.Constants.PrintDataAligns.Left,
            listFontFamily: MES.Core.Constants.PrintLayoutFonts.SimSun,
            listPageMargin: 15,
            listNullDisplayText: "无");

        var (items, columns) = BuildShortColumns(8);
        items[0]["Col1"] = "";

        var bytes = TablePrintHelper.GeneratePdf("自定义样式", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);

        bytes.Should().NotBeNullOrEmpty();
        System.Text.Encoding.ASCII.GetString(bytes.Take(4).ToArray()).Should().Be("%PDF");
    }

    [Fact]
    public void GeneratePdf_页边距调大_列数上限相应收紧()
    {
        // 页边距 30pt → 可用宽 842-60=782，最小字号 8 的容量 floor((782-28)/24)=31 列（默认 20pt 时 32 列）
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true, listPageMargin: 30);
        var (items32, columns32) = BuildShortColumns(32);
        var act = () => TablePrintHelper.GeneratePdf("页边距上限", items32, columns32,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        act.Should().Throw<MES.Core.Exceptions.BusinessException>()
            .WithMessage("*打印列数过多*");

        var (items31, columns31) = BuildShortColumns(31);
        var bytes = TablePrintHelper.GeneratePdf("页边距上限内", items31, columns31,
            autoWidth: true, alignCenter: true, headerMaxLines: 3);
        bytes.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void GeneratePdf_列宽按数据值_长表头短数据_表头自动换行不抛布局冲突()
    {
        // 列宽按数据值估算，表头不再撑宽列（窄于表头时自动换行多行显示）
        var keys = Enumerable.Range(1, 12).Select(i => "Col" + i).ToArray();
        var raw = new List<Dictionary<string, object>>
        {
            keys.ToDictionary(k => k, k => (object)"1")
        };
        var json = JsonSerializer.Serialize(raw);
        var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json)!;
        var columns = keys.Select(k => new PrintColumnDef { Key = k, Label = "这是一个很长很长的字段标题名称用于验证多行显示" }).ToList();

        var bytes = TablePrintHelper.GeneratePdf("长表头短数据", items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);

        bytes.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("123", true)]
    [InlineData("-4.5", true)]
    [InlineData("1,234.50", true)]
    [InlineData("95%", true)]
    [InlineData("-", false)]
    [InlineData("2026-08-01", false)]
    [InlineData("10 支", false)]
    [InlineData("是", false)]
    public void IsNumericText_数值列判定(string text, bool expected)
    {
        var method = typeof(TablePrintHelper).GetMethod("IsNumericText", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, new object?[] { text }).Should().Be(expected);
    }

    [Fact]
    public void EstimateColumnWidths_MaxWidth截顶_MinWidth保底_总宽铺满页面()
    {
        // 模拟荒管/半成品采购计划：工单号内容长（20 字符）但上限 100pt；原料类型内容短但下限 50pt
        var columns = new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号", MaxWidth = 100f },
            new() { Key = "PlanDate", Label = "计划日期" },
            new() { Key = "RawMaterialType", Label = "原料类型", MinWidth = 50f },
            new() { Key = "PlantGrade", Label = "工厂牌号" },
            new() { Key = "RawMaterialSpec", Label = "原料规格" },
            new() { Key = "RequiredUnitWeight", Label = "需求单重" },
            new() { Key = "RequiredPieces", Label = "需求支数" },
            new() { Key = "RequiredWeight", Label = "需求重量" },
            new() { Key = "InputMultiple", Label = "投料制成倍" },
            new() { Key = "RequiredDate", Label = "要求到货日" },
            new() { Key = "Remark", Label = "备注" },
        };
        var items = new List<Dictionary<string, object>>
        {
            new()
            {
                ["WorkOrderNo"] = "D26Z2309001:11,14~15",
                ["PlanDate"] = "2026-11-23",
                ["RawMaterialType"] = "荒管",
                ["PlantGrade"] = "316L0",
                ["RawMaterialSpec"] = "67*5.5",
                ["RequiredUnitWeight"] = "35.6 kg/支",
                ["RequiredPieces"] = "1186 支",
                ["RequiredWeight"] = "42222 kg",
                ["InputMultiple"] = "4",
                ["RequiredDate"] = "2026-11-23",
                ["Remark"] = "-",
            }
        };

        var widths = EstimateWidths(items, columns, headerMaxLines: 2);

        widths.Should().HaveCount(columns.Count);
        widths[0].Should().BeLessThanOrEqualTo(100.01f);           // MaxWidth 截顶
        widths[0].Should().BeGreaterThan(90f);                     // 截顶后仍明显宽于平均值（未被压到下限）
        widths[2].Should().BeGreaterThanOrEqualTo(50f);            // MinWidth 保底
        widths.Sum().Should().BeApproximately(774f, 0.5f);         // A4 横向可用宽度（802 - 序号 28）铺满
    }

    [Fact]
    public void EstimateColumnWidths_表头最多2行_窄列表头宽度满足两行折行()
    {
        // 5 字表头「投料制成倍」按 2 行折行：单行最宽需 3 个中文字符 30pt + 7pt 边距 = 37pt
        var columns = new List<PrintColumnDef>
        {
            new() { Key = "InputMultiple", Label = "投料制成倍" },
        };
        var items = new List<Dictionary<string, object>> { new() { ["InputMultiple"] = "4" } };

        var widths = EstimateWidths(items, columns, headerMaxLines: 2);

        widths[0].Should().BeGreaterThanOrEqualTo(37f);
    }

    private static List<float> EstimateWidths(List<Dictionary<string, object>> items, List<PrintColumnDef> columns,
        int headerMaxLines, float bodyFontSize = 10f, float headerFontSize = 10f, float maxTotalWidth = 774f)
    {
        var getters = typeof(TablePrintHelper)
            .GetMethod("GetValueGetters", BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(Dictionary<string, object>))
            .Invoke(null, new object?[] { columns, null })!;
        return (List<float>)typeof(TablePrintHelper)
            .GetMethod("EstimateColumnWidths", BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(Dictionary<string, object>))
            .Invoke(null, new object?[] { items, columns, getters, headerMaxLines, bodyFontSize, headerFontSize, maxTotalWidth })!;
    }
}
