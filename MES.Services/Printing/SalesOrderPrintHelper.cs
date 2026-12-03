using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 销售订单 PDF 打印模板（QuestPDF）
/// 页面方向：A4 横向（Landscape），因项次明细列数较多
/// </summary>
public static class SalesOrderPrintHelper
{
    // ==============================
    // 1. 订单确认单（单条/批量合并）
    // ==============================
    public static byte[] GenerateOrderPdf(SalesOrderDetailDto order, bool includeAmounts = true)
    {
        return GenerateBatchOrderPdf(new List<SalesOrderDetailDto> { order }, includeAmounts);
    }

    /// <summary>
    /// 批量订单合并打印（连续排版，每单独占区域）
    /// </summary>
    /// <param name="includeAmounts">true=含金额模式（显示结算方式/计价单位/单价/总价并合计订单总价）；false=不含金额模式（仅保留结算方式，供不同用户）</param>
    public static byte[] GenerateBatchOrderPdf(List<SalesOrderDetailDto> orders, bool includeAmounts = true)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("SimSun"));

                page.Header().Element(h => ComposeDocHeader(h, "销 售 订 单"));

                page.Content().Element(c => ComposeOrderContent(c, orders, includeAmounts));

                page.Footer().Element(ComposeDocFooter);
            });
        }).GeneratePdf();
    }

    // ==============================
    // 2. 技术要求确认单
    // ==============================
    public static byte[] GenerateRequirementsPdf(SalesOrderDetailDto order, List<ProductRequirementDto> requirements)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("SimSun"));

                page.Header().Element(h => ComposeDocHeader(h, "技 术 要 求"));

                page.Content().Element(c => ComposeRequirementsContent(c, order, requirements));

                page.Footer().Element(ComposeDocFooter);
            });
        }).GeneratePdf();
    }

    // ========== 页眉 ==========

    private static void ComposeDocHeader(IContainer container, string title)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(4).AlignCenter().Text(title)
                .FontSize(18).Bold();

            col.Item().PaddingVertical(3)
                .LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    // ========== 页脚 ==========

    private static void ComposeDocFooter(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().PaddingVertical(3)
                .LineHorizontal(1).LineColor(Colors.Black);

            col.Item().PaddingTop(5).Row(row =>
            {
                row.RelativeItem().Text($"打印日期：{DateTime.Now:yyyy-MM-dd}").FontSize(9);
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.CurrentPageNumber().FontSize(9);
                    t.Span("/").FontSize(9);
                    t.TotalPages().FontSize(9);
                });
            });
        });
    }

    // ========== 订单内容（单条或批量） ==========

    private static void ComposeOrderContent(IContainer container, List<SalesOrderDetailDto> orders, bool includeAmounts)
    {
        container.Column(col =>
        {
            for (int i = 0; i < orders.Count; i++)
            {
                var order = orders[i];

                if (i > 0)
                {
                    // 批量模式下，订单间用分隔线
                    col.Item().PaddingVertical(5).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                }

                // 订单头信息
                ComposeOrderHeader(col.Item(), order);

                col.Item().PaddingVertical(3);

                // 项次明细表
                ComposeOrderItemsTable(col.Item(), order.Items, includeAmounts);

                // 汇总行
                ComposeOrderSummary(col.Item(), order.Items, includeAmounts);
            }
        });
    }

    /// <summary>
    /// 订单概要行（销售订单 / 技术要求两模板共用）
    /// 权重按内容实际宽度分配：订单编号 / 签订日期 / 业务员 收紧，客户简称 放宽，
    /// 使整行 4 个字段恒能在一行内显示完。2026-11-08：原「客户名称 + 最终客户」两字段合并为「客户简称」单字段（权重 5+4 → 9）。
    /// </summary>
    private static void ComposeOrderHeader(IContainer container, SalesOrderDetailDto order)
    {
        container.Row(row =>
        {
            row.RelativeItem(3).Text(t =>
            {
                t.Span("订单编号：").Bold().FontSize(10);
                t.Span(order.OrderNumber).FontSize(10);
            });
            row.RelativeItem(3).Text(t =>
            {
                t.Span("签订日期：").Bold().FontSize(10);
                t.Span(order.SignDate.ToString("yyyy-MM-dd")).FontSize(10);
            });
            row.RelativeItem(2).Text(t =>
            {
                t.Span("业务员：").Bold().FontSize(10);
                t.Span(order.Salesman).FontSize(10);
            });
            row.RelativeItem(9).Text(t =>
            {
                t.Span("客户简称：").Bold().FontSize(10);
                t.Span(order.CustomerShortName ?? "-").FontSize(10);
            });
        });
    }

    /// <summary>
    /// 项次明细表（含金额模式在结算方式之后追加 计价单位/单价/总价 三列）
    /// </summary>
    private static void ComposeOrderItemsTable(IContainer container, List<OrderItemDto> items, bool includeAmounts)
    {
        // 列定义（顺序=输出顺序）。备注为唯一相对列，其余为常量列；
        // 常量列总宽须显著小于 A4 横向内容宽 ≈782pt（含金额模式常量合计 656pt），
        // 否则 RelativeColumn 分不到空间会抛 DocumentLayoutException
        var columns = BuildItemColumns(includeAmounts);

        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                foreach (var col in columns)
                {
                    if (col.Width.HasValue)
                        cols.ConstantColumn(col.Width.Value);
                    else
                        cols.RelativeColumn();
                }
            });

            foreach (var col in columns)
            {
                table.Cell().Element(CellHeaderStyle).Text(col.Header).FontSize(7).AlignCenter();
            }

            foreach (var item in items.OrderBy(i => i.Sequence))
            {
                foreach (var col in columns)
                {
                    table.Cell().Element(CellStyle).Text(d =>
                    {
                        d.Span(col.Render(item)).FontSize(col.FontSize);
                        if (col.AlignRight) d.AlignRight(); else d.AlignCenter();
                    });
                }
            }
        });
    }

    /// <summary>
    /// 汇总行（含金额模式追加 订单总价）
    /// </summary>
    private static void ComposeOrderSummary(IContainer container, List<OrderItemDto> items, bool includeAmounts)
    {
        var totalQty = items.Sum(i => i.Quantity ?? 0);
        var totalMeters = items.Sum(i => i.Meters ?? 0);
        var totalContractWeight = items.Sum(i => i.ContractWeight);

        container.AlignRight().Text(t =>
        {
            t.Span($"合计：{totalQty.ToString("G29")} 支  /  {FormatWeightRound1(totalMeters)} 米  /  合同重量 {FormatWeightRound1(totalContractWeight)} kg")
                .FontSize(9).Bold();

            if (includeAmounts)
            {
                var totalPrice = items.Sum(i => i.TotalPrice ?? 0);
                t.Span($"  /  估算总价 {FormatMoney2(totalPrice)} 元").FontSize(9).Bold();
            }
        });
    }

    /// <summary>
    /// 列规格（Width=null 表示相对列，须置于末尾）
    /// </summary>
    private sealed class OrderPrintColumn
    {
        public OrderPrintColumn(float? width, string header, Func<OrderItemDto, string> render, int fontSize = 7, bool alignRight = false)
        {
            Width = width;
            Header = header;
            Render = render;
            FontSize = fontSize;
            AlignRight = alignRight;
        }

        public float? Width { get; }
        public string Header { get; }
        public Func<OrderItemDto, string> Render { get; }
        public int FontSize { get; }
        public bool AlignRight { get; }
    }

    /// <summary>
    /// 订单项次列清单（含金额模式在结算方式后补 计价单位/单价/总价 三列；末尾并列 备注 相对列）
    /// </summary>
    private static List<OrderPrintColumn> BuildItemColumns(bool includeAmounts)
    {
        var columns = new List<OrderPrintColumn>
        {
            new(20, "项次", it => it.Sequence.ToString()),
            new(50, "交货日期", it => it.DeliveryDate.ToString("yyyy-MM-dd")),
            new(22, "延期罚款", it => it.DelayPenalty ? "是" : "否"),
            new(34, "物料名称", it => EnumHelper.GetDisplayName(it.PipeManufacturingType), fontSize: 6),
            new(46, "产品标准", it => it.StandardNo, fontSize: 6),
            new(34, "交货状态", it => EnumHelper.GetDisplayName(it.DeliveryState), fontSize: 6),
            new(50, "交态附录", it => TextOrDash(it.DeliveryStateAppendix), fontSize: 6),
            new(34, "标准牌号", it => it.StandardGrade, fontSize: 6),
            new(26, "外径", it => FormatDecimal(it.OuterDiameter), alignRight: true),
            new(26, "壁厚", it => FormatDecimal(it.WallThickness), alignRight: true),
            new(28, "长度状态", it => EnumHelper.GetDisplayName(it.LengthStatus), fontSize: 6),
            new(28, "最小长度", it => FormatNullableDecimal(it.MinLength)),
            new(28, "最大长度", it => FormatNullableDecimal(it.MaxLength)),
            new(20, "支数", it => it.Quantity.HasValue ? it.Quantity.Value.ToString("G29") : "-", alignRight: true),
            new(32, "米数", it => FormatWeightRound1(it.Meters), alignRight: true),
            new(40, "合同重量", it => FormatWeightRound1(it.ContractWeight), alignRight: true),
            new(30, "结算方式", it => EnumHelper.GetDisplayName(it.SettlementMethod), fontSize: 6),
        };

        if (includeAmounts)
        {
            columns.Add(new(32, "计价单位", it => it.PricingUnit.HasValue ? EnumHelper.GetDisplayName(it.PricingUnit.Value) : "-", fontSize: 6));
            columns.Add(new(30, "单价", it => it.UnitPrice.HasValue ? FormatMoney2(it.UnitPrice.Value) : "-", alignRight: true));
            columns.Add(new(46, "估算总价", it => it.TotalPrice.HasValue ? FormatMoney2(it.TotalPrice.Value) : "-", alignRight: true));
        }

        columns.Add(new(null, "备注", it => string.IsNullOrEmpty(it.Remark) ? "-" : it.Remark, fontSize: 6));
        return columns;
    }

    // ========== 技术要求内容 ==========

    /// <summary>档名列宽（左侧档名固定宽度，竖跨上下两行）</summary>
    private const float SectionNameColumnWidth = 40;

    /// <summary>附加要求「管帽」列宽（内容通常只有「是」）</summary>
    private const float PipeCapColumnWidth = 60;

    /// <summary>附加要求「色标要求」列宽（内容约十字）</summary>
    private const float ColorMarkColumnWidth = 78;

    /// <summary>
    /// 技术要求内容：按项次升序把「技术要求内容完全一致」且「标准牌号 + 外径 + 壁厚 一致」的相邻项次合并为一组
    /// （项次列显示 "N" 或 "N~M"，并在其后追加该组的牌号与规格，如 "项次 1~2：TP316L  21.3*3.73"），
    /// 每组内按 成检项目 / 表检明细 / 理化要求 / 附加要求 / 其它要求 五档各占一条带展示
    /// （每档一条带 = 上下结构两行：上行字段名、下行字段值，左侧档名竖跨两行）。
    /// 组内空值字段不打印；整组字段全为空时该组整体不打印。
    /// </summary>
    private static void ComposeRequirementsContent(IContainer container, SalesOrderDetailDto order, List<ProductRequirementDto> requirements)
    {
        container.Column(col =>
        {
            // 订单概要信息（与销售订单统一）
            ComposeOrderHeader(col.Item(), order);

            col.Item().PaddingVertical(5);

            if (requirements.Count == 0)
            {
                col.Item().PaddingTop(8).AlignCenter().Text("暂无技术要求数据").FontSize(10).FontColor(Colors.Grey.Medium);
                return;
            }

            var itemInfos = BuildOrderItemInfos(order);

            foreach (var group in BuildRequirementGroups(requirements, itemInfos))
            {
                var req = group.Items[0];

                // 组标题：项次 1~3：TP316L  21.3*3.73（无牌号规格信息时只显示项次区间）
                var title = string.IsNullOrEmpty(group.ItemLabel)
                    ? $"项次 {group.SequenceLabel}"
                    : $"项次 {group.SequenceLabel}：{group.ItemLabel}";

                col.Item().PaddingTop(8).Element(SectionHeaderStyle)
                    .Text(title).FontSize(8).Bold().AlignCenter();

                // (1) 成检项目
                ComposeSection(col, "成检项目", BuildFinalInspectionFields(req));

                // (2) 表检明细
                ComposeSection(col, "表检明细", BuildInspectionFields(req));

                // (3) 理化要求
                ComposeSection(col, "理化要求", BuildPhysicochemicalFields(req));

                // (4) 附加要求（管帽/色标要求 内容短 → 固定窄列；喷印内容 内容长 → 相对列吃剩余）
                ComposeSection(col, "附加要求", new List<(string Label, string Value)>
                {
                    ("管帽", TextOrDash(req.PipeCap)),
                    ("色标要求", TextOrDash(req.ColorMarkRequirement)),
                    ("喷印内容", TextOrDash(req.PrintingContent)),
                }, widths: new float?[] { PipeCapColumnWidth, ColorMarkColumnWidth, null });

                // (5) 其它要求（单字段组，省略字段名行；不含「要求类型」）
                ComposeSection(col, "其它要求", new List<(string Label, string Value)>
                {
                    ("其他要求", TextOrDash(req.OtherRequirement)),
                }, hideFieldNames: true);
            }
        });
    }

    /// <summary>要求分组（项次标签 + 该组代表的项次集合，取首项渲染即代表全组）</summary>
    internal sealed class RequirementGroup
    {
        public string SequenceLabel { get; init; } = "";

        /// <summary>该组项次对应的「标准牌号 + 规格」文字，如 "TP316L  21.3*3.73"（无对应项次信息时为空）</summary>
        public string ItemLabel { get; init; } = "";

        public List<ProductRequirementDto> Items { get; init; } = new();
    }

    /// <summary>
    /// 按项次升序扫描，把「打印字段全部一致」且「标准牌号 + 外径 + 壁厚 一致」的相邻项次合并为一组：
    /// 单项次显示 "N"，多项次显示 "首~末"（如 "1~3"）。
    /// <paramref name="itemInfos"/> 按项次序号提供「牌号规格签名 + 牌号规格文字」；
    /// 传 null 时不启用该项合并条件（仅按要求内容合并）；
    /// 传了但某序号查不到时，该组视为不可合并（每项次各自成组）。
    /// </summary>
    internal static List<RequirementGroup> BuildRequirementGroups(
        List<ProductRequirementDto> requirements,
        IReadOnlyDictionary<int, (string Signature, string Label)>? itemInfos = null)
    {
        var ordered = requirements.OrderBy(r => r.Sequence).ToList();
        var groups = new List<RequirementGroup>();

        // 传了项次信息但该序号查不到 → 用「序号唯一签名」，保证该组恒单独成组、不会与相邻项次误合并
        string MergeSignature(ProductRequirementDto r)
        {
            if (itemInfos == null) return BuildRequirementSignature(r);
            return itemInfos.TryGetValue(r.Sequence, out var info)
                ? $"{BuildRequirementSignature(r)}|item:{info.Signature}"
                : $"{BuildRequirementSignature(r)}|item:#{r.Sequence}";
        }

        var i = 0;
        while (i < ordered.Count)
        {
            var signature = MergeSignature(ordered[i]);
            var run = new List<ProductRequirementDto> { ordered[i] };

            var j = i + 1;
            while (j < ordered.Count && MergeSignature(ordered[j]) == signature)
            {
                run.Add(ordered[j]);
                j++;
            }

            var first = run[0].Sequence;
            var last = run[^1].Sequence;
            groups.Add(new RequirementGroup
            {
                SequenceLabel = run.Count == 1 ? first.ToString() : $"{first}~{last}",
                ItemLabel = itemInfos != null && itemInfos.TryGetValue(first, out var firstInfo) ? firstInfo.Label : "",
                Items = run
            });

            i = j;
        }

        return groups;
    }

    /// <summary>
    /// 按项次序号建立「标准牌号 + 外径 + 壁厚」查表：
    /// Signature 用于合并判等（忽略大小写与首尾空格），Label 用于组标题展示（如 "TP316L  21.3*3.73"）。
    /// </summary>
    internal static IReadOnlyDictionary<int, (string Signature, string Label)> BuildOrderItemInfos(SalesOrderDetailDto order)
    {
        var map = new Dictionary<int, (string Signature, string Label)>();

        foreach (var item in order.Items)
        {
            var grade = (item.StandardGrade ?? string.Empty).Trim();
            var outerDiameter = FormatDecimal(item.OuterDiameter);
            // 圆棒等无壁厚产品只显示外径
            var size = item.WallThickness > 0
                ? $"{outerDiameter}*{FormatDecimal(item.WallThickness)}"
                : outerDiameter;

            var label = grade.Length > 0 ? $"{grade}  {size}" : size;
            map[item.Sequence] = ($"{grade.ToUpperInvariant()}|{outerDiameter}|{FormatDecimal(item.WallThickness)}", label);
        }

        return map;
    }

    /// <summary>分组判等签名：按实际打印出来的全部字段值拼接（不含「要求类型」）</summary>
    private static string BuildRequirementSignature(ProductRequirementDto r)
    {
        var values = new List<string>();

        foreach (var (_, value) in BuildInspectionFields(r)) values.Add(value);
        foreach (var (_, value) in BuildFinalInspectionFields(r)) values.Add(value);
        foreach (var (_, value) in BuildPhysicochemicalFields(r)) values.Add(value);

        values.Add(TextOrDash(r.PipeCap));
        values.Add(TextOrDash(r.ColorMarkRequirement));
        values.Add(TextOrDash(r.PrintingContent));
        values.Add(TextOrDash(r.OtherRequirement));

        return string.Join("|", values);
    }

    /// <summary>表检 9 项（4 个上下差 + 表面质量/长度偏差/直线度/椭圆度/粗糙度）</summary>
    private static List<(string Label, string Value)> BuildInspectionFields(ProductRequirementDto r) => new()
    {
        ("外径下差", FormatDecimal(r.OuterDiameterNegative)),
        ("外径上差", FormatDecimal(r.OuterDiameterPositive)),
        ("壁厚下差", FormatDecimal(r.WallThicknessNegative)),
        ("壁厚上差", FormatDecimal(r.WallThicknessPositive)),
        ("表面质量", TextOrDash(r.SurfaceQuality)),
        ("长度偏差", TextOrDash(r.LengthDeviation)),
        ("直线度", TextOrDash(r.Straightness)),
        ("椭圆度", TextOrDash(r.Ovality)),
        ("粗糙度", TextOrDash(r.Roughness)),
    };

    /// <summary>成品检验 9 项（检验阶段：是 / -）</summary>
    private static List<(string Label, string Value)> BuildFinalInspectionFields(ProductRequirementDto r) => new()
    {
        ("PMI检验", StageText(r.PmiInspection)),
        ("表检", StageText(r.SurfaceInspection)),
        ("内窥", StageText(r.Endoscopy)),
        ("液压检验", StageText(r.HydrostaticTest)),
        ("水下气压", StageText(r.UnderwaterPressure)),
        ("涡流探伤", StageText(r.EddyCurrent)),
        ("超声波检验", StageText(r.UltrasonicTest)),
        ("渗透", StageText(r.PortColoring)),
        ("射线探伤", StageText(r.RadiographicTest)),
    };

    /// <summary>理化要求 19 项（是 / -）</summary>
    private static List<(string Label, string Value)> BuildPhysicochemicalFields(ProductRequirementDto r) => new()
    {
        ("化学分析(成品)", BoolText(r.ChemicalComposition)),
        ("硬度(洛氏)", BoolText(r.HardnessRockwell)),
        ("硬度(布氏)", BoolText(r.HardnessBrinell)),
        ("硬度(维氏)", BoolText(r.HardnessVickers)),
        ("拉伸(室温)", BoolText(r.TensileRoomTemp)),
        ("拉伸(高温)", BoolText(r.TensileHighTemp)),
        ("焊接接头拉伸", BoolText(r.WeldJointTensile)),
        ("冲击试验", BoolText(r.ImpactTest)),
        ("焊接接头冲击", BoolText(r.WeldJointImpact)),
        ("压扁试验", BoolText(r.FlatteningTest)),
        ("卷边试验", BoolText(r.FlaringTest)),
        ("扩口试验", BoolText(r.ExpandingTest)),
        ("弯曲试验", BoolText(r.BendTest)),
        ("焊接接头弯曲", BoolText(r.WeldJointBend)),
        ("晶粒度", BoolText(r.GrainSize)),
        ("晶间腐蚀", BoolText(r.IntergranularCorrosion)),
        ("点腐蚀", BoolText(r.PittingCorrosion)),
        ("金相检验", BoolText(r.FerriteContent)),
        ("低倍组织", BoolText(r.Macrostructure)),
    };

    /// <summary>
    /// 单个档（分组）的「上下结构」单条带：左侧档名竖跨两行，右侧每字段一列
    /// —— 上行字段名、下行字段值；<paramref name="hideFieldNames"/> = true 时省略字段名行（单字段组用）。
    /// <paramref name="widths"/> 与 <paramref name="fields"/> 按下标一一对应（null = 相对列，吃剩余宽度）。
    /// 空值字段（`-` 或空白）不打印；该组字段全为空时整组不渲染。
    /// </summary>
    private static void ComposeSection(ColumnDescriptor col, string sectionName, List<(string Label, string Value)> fields, float?[]? widths = null, bool hideFieldNames = false)
    {
        var effective = fields
            .Select((f, index) => (f.Label, f.Value, Width: widths != null && index < widths.Length ? widths[index] : null))
            .Where(f => !IsEmptyValue(f.Value))
            .ToList();
        if (effective.Count == 0) return;

        var rowSpan = hideFieldNames ? 1u : 2u;

        col.Item().PaddingTop(2).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(SectionNameColumnWidth);
                foreach (var field in effective)
                {
                    if (field.Width.HasValue) columns.ConstantColumn(field.Width.Value);
                    else columns.RelativeColumn();
                }
            });

            // 档名
            table.Cell().RowSpan(rowSpan).Element(SectionHeaderStyle)
                .Text(sectionName).FontSize(7).Bold().AlignCenter();

            // 上行：字段名（单字段组可省略）
            if (!hideFieldNames)
            {
                foreach (var (label, _, _) in effective)
                    table.Cell().Element(SectionHeaderStyle).Text(label).FontSize(6).AlignCenter();
            }

            // 下行：字段值
            foreach (var (_, value, _) in effective)
                table.Cell().Element(CellStyle).Text(value).FontSize(6).AlignCenter();
        });
    }

    /// <summary>空值判据：空白或占位符 `-` 视为「无内容」</summary>
    private static bool IsEmptyValue(string? value) => string.IsNullOrWhiteSpace(value) || value == "-";

    private static string BoolText(bool value) => value ? "是" : "-";

    /// <summary>
    /// 检验阶段枚举中文文本（是/预/预+终/-）
    /// </summary>
    private static string StageText(InspectionRequirementStage value) => EnumHelper.GetDisplayName(value);

    /// <summary>文本打印：空白显示 "-"</summary>
    private static string TextOrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    // ========== 表格单元格样式 ==========

    private static IContainer CellHeaderStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Black)
            .Background(Colors.Grey.Lighten3)
            .PaddingVertical(3).PaddingHorizontal(2)
            .AlignMiddle();
    }

    /// <summary>技术要求模板的无底色表头框（档名 / 字段名 / 组标题，不灰显）</summary>
    private static IContainer SectionHeaderStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Black)
            .PaddingVertical(3).PaddingHorizontal(2)
            .AlignMiddle();
    }

    private static IContainer CellStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .PaddingVertical(2).PaddingHorizontal(2)
            .AlignMiddle();
    }

    // ========== 辅助方法 ==========

    private static string FormatDecimal(decimal value) => value == 0 ? "0" : value.ToString("G29");
    private static string FormatNullableDecimal(decimal? value) => value.HasValue && value.Value != 0 ? value.Value.ToString("G29") : "-";

    /// <summary>
    /// 重量/米数打印收敛：四舍五入保留 1 位小数并去尾零（与前端 DisplayHelper.FormatWeight1 一致）
    /// </summary>
    private static string FormatWeightRound1(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("G29");

    /// <summary>
    /// 重量/米数打印收敛（可空版），空值或 0 显示 "-"
    /// </summary>
    private static string FormatWeightRound1(decimal? value) => value.HasValue && value.Value != 0 ? FormatWeightRound1(value.Value) : "-";

    /// <summary>
    /// 金额打印收敛：四舍五入保留 ≤2 位小数并去尾零（与前端 DisplayHelper.FormatMoney2 一致）
    /// </summary>
    private static string FormatMoney2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("G29");
}
