using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 销售订单 PDF 打印模板（QuestPDF）
/// 页面方向：A4 横向（Landscape），因项次明细列数较多
/// 版式固定走内置默认值（原 OrderPrintSetting / OrderPrintColumnDefinition 配置已整套删除，默认值即原库内现值）；
/// 标题走「系统-打印配置」细类配置标题（doc.sales-order / doc.requirement）。
/// </summary>
public static class SalesOrderPrintHelper
{
    /// <summary>内容区可用宽（pt）：A4 横向页宽 841.89 − 左右页边距 30×2</summary>
    private const float PageContentWidth = 841.89f - 60f;

    // ========== 内置默认版式（原 OrderPrintSetting 库内现值） ==========

    private const string DefaultPageFontFamily = "SimSun";
    private const float DefaultTitleFontSize = 18f;
    private const float DefaultDocumentHeaderFontSize = 10f;
    private const float DefaultOrderTableHeaderFontSize = 9f;
    private const float DefaultOrderTableCellFontSize = 9f;
    private const float DefaultOrderSummaryFontSize = 9f;
    private const float DefaultFooterFontSize = 9f;
    private const float DefaultReqGroupTitleFontSize = 9f;
    private const float DefaultReqSectionNameFontSize = 9f;
    private const float DefaultReqFieldNameFontSize = 9f;
    private const float DefaultReqFieldValueFontSize = 9f;
    private const float DefaultReqSectionNameWidth = 50f;

    // ========== 列布局区块 Key ==========

    public const string BlockOrderItems = "OrderItems";
    public const string BlockReqFinalInspection = "ReqFinalInspection";
    public const string BlockReqSurfaceInspection = "ReqSurfaceInspection";
    public const string BlockReqPhysicochemical = "ReqPhysicochemical";
    public const string BlockReqAdditional = "ReqAdditional";
    public const string BlockReqOther = "ReqOther";

    // ==============================
    // 1. 订单确认单（单条/批量合并）
    // ==============================
    public static byte[] GenerateOrderPdf(
        SalesOrderDetailDto order,
        bool includeAmounts = true)
    {
        return GenerateBatchOrderPdf(new List<SalesOrderDetailDto> { order }, includeAmounts);
    }

    /// <summary>
    /// 批量订单合并打印（连续排版，每单独占区域）
    /// </summary>
    /// <param name="orders">订单详情列表（批量连续排版）</param>
    /// <param name="includeAmounts">true=含金额模式（显示结算方式/计价单位/单价/总价并合计订单总价）；false=不含金额模式（仅保留结算方式，供不同用户）</param>
    public static byte[] GenerateBatchOrderPdf(
        List<SalesOrderDetailDto> orders,
        bool includeAmounts = true)
    {
        var title = PrintTitleResolver.ResolveByKey("doc.sales-order", "销售订单");

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(DefaultOrderTableCellFontSize).FontFamily(DefaultPageFontFamily));

                page.Header().Element(h => ComposeDocHeader(h, title));

                page.Content().Element(c => ComposeOrderContent(c, orders, includeAmounts));

                page.Footer().Element(ComposeDocFooter);
            });
        }).GeneratePdf();
    }

    // ==============================
    // 2. 技术要求确认单
    // ==============================
    public static byte[] GenerateRequirementsPdf(
        SalesOrderDetailDto order,
        List<ProductRequirementDto> requirements)
    {
        var title = PrintTitleResolver.ResolveByKey("doc.requirement", "技术要求");

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(DefaultReqFieldValueFontSize).FontFamily(DefaultPageFontFamily));

                page.Header().Element(h => ComposeDocHeader(h, title));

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
                .FontSize(DefaultTitleFontSize).Bold();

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
                row.RelativeItem().Text($"打印日期：{DateTime.Now:yyyy-MM-dd}").FontSize(DefaultFooterFontSize);
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.CurrentPageNumber().FontSize(DefaultFooterFontSize);
                    t.Span("/").FontSize(DefaultFooterFontSize);
                    t.TotalPages().FontSize(DefaultFooterFontSize);
                });
            });
        });
    }

    // ========== 订单内容（单条或批量） ==========

    private static void ComposeOrderContent(
        IContainer container,
        List<SalesOrderDetailDto> orders,
        bool includeAmounts)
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
                var columns = BuildItemColumns(includeAmounts);
                if (columns.Count > 0)
                    ComposeOrderItemsTable(col.Item(), order.Items, columns);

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
        var fontSize = DefaultDocumentHeaderFontSize;

        container.Row(row =>
        {
            row.RelativeItem(3).Text(t =>
            {
                t.Span("订单编号：").Bold().FontSize(fontSize);
                t.Span(order.OrderNumber).FontSize(fontSize);
            });
            row.RelativeItem(3).Text(t =>
            {
                t.Span("签订日期：").Bold().FontSize(fontSize);
                t.Span(order.SignDate.ToString("yyyy-MM-dd")).FontSize(fontSize);
            });
            row.RelativeItem(2).Text(t =>
            {
                t.Span("业务员：").Bold().FontSize(fontSize);
                t.Span(order.Salesman).FontSize(fontSize);
            });
            row.RelativeItem(9).Text(t =>
            {
                t.Span("客户简称：").Bold().FontSize(fontSize);
                t.Span(order.CustomerShortName ?? "-").FontSize(fontSize);
            });
        });
    }

    /// <summary>
    /// 项次明细表（含金额模式在结算方式之后追加 计价单位/单价/总价 三列）
    /// 全部列使用相对权重（ColumnWeight）按比例铺满内容宽。
    /// </summary>
    private static void ComposeOrderItemsTable(
        IContainer container,
        List<OrderItemDto> items,
        List<OrderPrintColumn> columns)
    {
        var headerFontSize = DefaultOrderTableHeaderFontSize;
        var cellFontSize = DefaultOrderTableCellFontSize;

        // 权重总和很大时小权重列会被压到不足「单字符 + 内边距 + 边框」→ 分不到的列固定为最小宽，其余按原权重分剩余宽度
        var weights = columns.Select(c => (float)Math.Max(1, c.Weight)).ToList();
        var minColWidth = PrintColumnWidthHelper.MinColumnWidth(Math.Max(headerFontSize, cellFontSize), 2f, 0.5f);
        var columnPlan = PrintColumnWidthHelper.Resolve(weights, columns.Select(_ => minColWidth).ToList(), PageContentWidth);

        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (int i = 0; i < columns.Count; i++)
                {
                    if (columnPlan[i] is float fixedWidth) cols.ConstantColumn(fixedWidth);
                    else cols.RelativeColumn(weights[i]);
                }
            });

            foreach (var col in columns)
            {
                table.Cell().Element(CellHeaderStyle).Text(col.Header).FontSize(headerFontSize).AlignCenter();
            }

            foreach (var item in items.OrderBy(i => i.Sequence))
            {
                foreach (var col in columns)
                {
                    table.Cell().Element(CellStyle).Text(d =>
                    {
                        d.Span(col.Render(item)).FontSize(cellFontSize);
                        if (col.AlignRight) d.AlignRight(); else d.AlignCenter();
                    });
                }
            }
        });
    }

    /// <summary>
    /// 汇总行（含金额模式追加 订单总价）
    /// </summary>
    private static void ComposeOrderSummary(
        IContainer container,
        List<OrderItemDto> items,
        bool includeAmounts)
    {
        var fontSize = DefaultOrderSummaryFontSize;
        var totalQty = items.Sum(i => i.Quantity ?? 0);
        var totalMeters = items.Sum(i => i.Meters ?? 0);
        var totalContractWeight = items.Sum(i => i.ContractWeight);

        container.AlignRight().Text(t =>
        {
            t.Span($"合计：{totalQty.ToString("G29")} 支  /  {FormatWeightRound1(totalMeters)} 米  /  合同重量 {FormatWeightRound1(totalContractWeight)} kg")
                .FontSize(fontSize).Bold();

            if (includeAmounts)
            {
                var totalPrice = items.Sum(i => i.TotalPrice ?? 0);
                t.Span($"  /  估算总价 {FormatMoney2(totalPrice)} 元").FontSize(fontSize).Bold();
            }
        });
    }

    /// <summary>
    /// 列规格（相对权重列）
    /// </summary>
    internal sealed class OrderPrintColumn
    {
        public OrderPrintColumn(string key, string header, Func<OrderItemDto, string> render, int weight, bool alignRight = false)
        {
            Key = key;
            Header = header;
            Render = render;
            Weight = weight;
            AlignRight = alignRight;
        }

        public string Key { get; }
        public string Header { get; }
        public Func<OrderItemDto, string> Render { get; }
        public int Weight { get; }
        public bool AlignRight { get; }
    }

    /// <summary>
    /// 订单项次列清单（默认权重 = 原 OrderPrintColumnDefinition 库内现值）。
    /// </summary>
    internal static List<OrderPrintColumn> BuildItemColumns(bool includeAmounts = true)
    {
        // (Key, 默认权重, 表头, 取值, 右对齐)
        var columns = new List<(string Key, int Weight, string Header, Func<OrderItemDto, string> Render, bool AlignRight)>
        {
            ("Sequence", 2, "项次", it => it.Sequence.ToString(), false),
            ("DeliveryDate", 5, "交货日期", it => it.DeliveryDate.ToString("yyyy-MM-dd"), false),
            ("DelayPenalty", 2, "延期罚款", it => it.DelayPenalty ? "是" : "否", false),
            ("PipeManufacturingType", 4, "物料名称", it => EnumHelper.GetDisplayName(it.PipeManufacturingType), false),
            ("StandardNo", 8, "产品标准", it => it.StandardNo, false),
            ("DeliveryState", 5, "交货状态", it => EnumHelper.GetDisplayName(it.DeliveryState), false),
            ("DeliveryStateAppendix", 4, "交态附录", it => TextOrDash(it.DeliveryStateAppendix), false),
            ("StandardGrade", 6, "标准牌号", it => it.StandardGrade, false),
            ("OuterDiameter", 3, "外径", it => FormatDecimal(it.OuterDiameter), true),
            ("WallThickness", 3, "壁厚", it => FormatDecimal(it.WallThickness), true),
            ("LengthStatus", 4, "长度状态", it => EnumHelper.GetDisplayName(it.LengthStatus), false),
            ("MinLength", 4, "最小长度", it => FormatNullableDecimal(it.MinLength), false),
            ("MaxLength", 4, "最大长度", it => FormatNullableDecimal(it.MaxLength), false),
            ("Quantity", 2, "支数", it => it.Quantity.HasValue ? it.Quantity.Value.ToString("G29") : "-", true),
            ("Meters", 2, "米数", it => FormatWeightRound1(it.Meters), true),
            ("ContractWeight", 4, "合同重量", it => FormatWeightRound1(it.ContractWeight), true),
            ("SettlementMethod", 3, "结算方式", it => EnumHelper.GetDisplayName(it.SettlementMethod), false),
        };

        if (includeAmounts)
        {
            columns.Add(("PricingUnit", 3, "计价单位", it => it.PricingUnit.HasValue ? EnumHelper.GetDisplayName(it.PricingUnit.Value) : "-", false));
            columns.Add(("UnitPrice", 3, "单价", it => it.UnitPrice.HasValue ? FormatMoney2(it.UnitPrice.Value) : "-", true));
            columns.Add(("TotalPrice", 3, "估算总价", it => it.TotalPrice.HasValue ? FormatMoney2(it.TotalPrice.Value) : "-", true));
        }

        columns.Add(("Remark", 4, "备注", it => string.IsNullOrEmpty(it.Remark) ? "-" : it.Remark, false));

        return columns
            .Select(c => new OrderPrintColumn(c.Key, c.Header, c.Render, Math.Max(1, c.Weight), c.AlignRight))
            .ToList();
    }

    // ========== 技术要求内容 ==========

    /// <summary>默认隐藏字段（原 OrderPrintColumnDefinition 库内 Visible=False 现值，不打印）</summary>
    private static readonly HashSet<string> HiddenReqFieldKeys = new(StringComparer.Ordinal)
    {
        $"{BlockReqFinalInspection}|PortColoring",
        $"{BlockReqFinalInspection}|RadiographicTest",
        $"{BlockReqPhysicochemical}|TensileHighTemp",
        $"{BlockReqPhysicochemical}|WeldJointTensile",
        $"{BlockReqPhysicochemical}|ImpactTest",
        $"{BlockReqPhysicochemical}|WeldJointImpact",
        $"{BlockReqPhysicochemical}|WeldJointBend",
        $"{BlockReqPhysicochemical}|Macrostructure",
    };

    /// <summary>技术要求字段默认相对权重（原 OrderPrintColumnDefinition 库内现值：附加要求 管帽 1 / 色标 4 / 喷印 8，其余统一 1）</summary>
    private static int DefaultReqFieldWeight(string blockKey, string fieldKey)
    {
        if (blockKey == BlockReqAdditional)
        {
            return fieldKey switch
            {
                "PipeCap" => 1,
                "ColorMarkRequirement" => 4,
                "PrintingContent" => 8,
                _ => 1
            };
        }
        return 1;
    }

    /// <summary>
    /// 技术要求内容：按项次升序把「技术要求内容完全一致」且「标准牌号 + 外径 + 壁厚 一致」的相邻项次合并为一组
    /// （项次列显示 "N" 或 "N~M"，并在其后追加该组的牌号与规格，如 "项次 1~2：TP316L  21.3*3.73"），
    /// 每组内按 成检项目 / 表检明细 / 理化要求 / 附加要求 / 其它要求 五档各占一条带展示
    /// （每档一条带 = 上下结构两行：上行字段名、下行字段值，左侧档名竖跨两行）。
    /// 组内空值字段不打印；整组字段全为空时该组整体不打印。
    /// 档内字段的默认显隐/权重对齐原 OrderPrintColumnDefinition 库内现值（区块 Key 见 BlockReq* 常量）。
    /// </summary>
    private static void ComposeRequirementsContent(
        IContainer container,
        SalesOrderDetailDto order,
        List<ProductRequirementDto> requirements)
    {
        var groupTitleFontSize = DefaultReqGroupTitleFontSize;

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
                    .Text(title).FontSize(groupTitleFontSize).Bold().AlignCenter();

                // (1) 成检项目
                ComposeSection(col, "成检项目", BlockReqFinalInspection, BuildFinalInspectionFields(req));

                // (2) 表检明细
                ComposeSection(col, "表检明细", BlockReqSurfaceInspection, BuildInspectionFields(req));

                // (3) 理化要求
                ComposeSection(col, "理化要求", BlockReqPhysicochemical, BuildPhysicochemicalFields(req));

                // (4) 附加要求（管帽/色标要求 内容短 → 权重小；喷印内容 内容长 → 吃剩余）
                ComposeSection(col, "附加要求", BlockReqAdditional, new List<(string Key, string Label, string Value)>
                {
                    ("PipeCap", "管帽", TextOrDash(req.PipeCap)),
                    ("ColorMarkRequirement", "色标要求", TextOrDash(req.ColorMarkRequirement)),
                    ("PrintingContent", "喷印内容", TextOrDash(req.PrintingContent)),
                });

                // (5) 其它要求（单字段组，省略字段名行；不含「要求类型」）
                ComposeSection(col, "其它要求", BlockReqOther, new List<(string Key, string Label, string Value)>
                {
                    ("OtherRequirement", "其他要求", TextOrDash(req.OtherRequirement)),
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

        foreach (var (_, _, value) in BuildInspectionFields(r)) values.Add(value);
        foreach (var (_, _, value) in BuildFinalInspectionFields(r)) values.Add(value);
        foreach (var (_, _, value) in BuildPhysicochemicalFields(r)) values.Add(value);

        values.Add(TextOrDash(r.PipeCap));
        values.Add(TextOrDash(r.ColorMarkRequirement));
        values.Add(TextOrDash(r.PrintingContent));
        values.Add(TextOrDash(r.OtherRequirement));

        return string.Join("|", values);
    }

    /// <summary>表检 9 项（4 个上下差 + 表面质量/长度偏差/直线度/椭圆度/粗糙度）</summary>
    private static List<(string Key, string Label, string Value)> BuildInspectionFields(ProductRequirementDto r) => new()
    {
        ("OuterDiameterNegative", "外径下差", FormatDecimal(r.OuterDiameterNegative)),
        ("OuterDiameterPositive", "外径上差", FormatDecimal(r.OuterDiameterPositive)),
        ("WallThicknessNegative", "壁厚下差", FormatDecimal(r.WallThicknessNegative)),
        ("WallThicknessPositive", "壁厚上差", FormatDecimal(r.WallThicknessPositive)),
        ("SurfaceQuality", "表面质量", TextOrDash(r.SurfaceQuality)),
        ("LengthDeviation", "长度偏差", TextOrDash(r.LengthDeviation)),
        ("Straightness", "直线度", TextOrDash(r.Straightness)),
        ("Ovality", "椭圆度", TextOrDash(r.Ovality)),
        ("Roughness", "粗糙度", TextOrDash(r.Roughness)),
    };

    /// <summary>成品检验 9 项（检验阶段：是 / -）</summary>
    private static List<(string Key, string Label, string Value)> BuildFinalInspectionFields(ProductRequirementDto r) => new()
    {
        ("PmiInspection", "PMI检验", StageText(r.PmiInspection)),
        ("SurfaceInspection", "表检", StageText(r.SurfaceInspection)),
        ("Endoscopy", "内窥", StageText(r.Endoscopy)),
        ("HydrostaticTest", "液压检验", StageText(r.HydrostaticTest)),
        ("UnderwaterPressure", "水下气压", StageText(r.UnderwaterPressure)),
        ("EddyCurrent", "涡流探伤", StageText(r.EddyCurrent)),
        ("UltrasonicTest", "超声波检验", StageText(r.UltrasonicTest)),
        ("PortColoring", "渗透", StageText(r.PortColoring)),
        ("RadiographicTest", "射线探伤", StageText(r.RadiographicTest)),
    };

    /// <summary>理化要求 19 项（是 / -）</summary>
    private static List<(string Key, string Label, string Value)> BuildPhysicochemicalFields(ProductRequirementDto r) => new()
    {
        ("ChemicalComposition", "化学分析(成品)", BoolText(r.ChemicalComposition)),
        ("HardnessRockwell", "硬度(洛氏)", BoolText(r.HardnessRockwell)),
        ("HardnessBrinell", "硬度(布氏)", BoolText(r.HardnessBrinell)),
        ("HardnessVickers", "硬度(维氏)", BoolText(r.HardnessVickers)),
        ("TensileRoomTemp", "拉伸(室温)", BoolText(r.TensileRoomTemp)),
        ("TensileHighTemp", "拉伸(高温)", BoolText(r.TensileHighTemp)),
        ("WeldJointTensile", "焊接接头拉伸", BoolText(r.WeldJointTensile)),
        ("ImpactTest", "冲击试验", BoolText(r.ImpactTest)),
        ("WeldJointImpact", "焊接接头冲击", BoolText(r.WeldJointImpact)),
        ("FlatteningTest", "压扁试验", BoolText(r.FlatteningTest)),
        ("FlaringTest", "卷边试验", BoolText(r.FlaringTest)),
        ("ExpandingTest", "扩口试验", BoolText(r.ExpandingTest)),
        ("BendTest", "弯曲试验", BoolText(r.BendTest)),
        ("WeldJointBend", "焊接接头弯曲", BoolText(r.WeldJointBend)),
        ("GrainSize", "晶粒度", BoolText(r.GrainSize)),
        ("IntergranularCorrosion", "晶间腐蚀", BoolText(r.IntergranularCorrosion)),
        ("PittingCorrosion", "点腐蚀", BoolText(r.PittingCorrosion)),
        ("FerriteContent", "金相检验", BoolText(r.FerriteContent)),
        ("Macrostructure", "低倍组织", BoolText(r.Macrostructure)),
    };

    /// <summary>
    /// 单个档（分组）的「上下结构」单条带：左侧档名竖跨两行，右侧每字段一列
    /// —— 上行字段名、下行字段值；<paramref name="hideFieldNames"/> = true 时省略字段名行（单字段组用）。
    /// 空值字段（`-` 或空白）不打印；库内默认隐藏字段（HiddenReqFieldKeys）不打印；该组字段全为空时整组不渲染。
    /// </summary>
    private static void ComposeSection(
        ColumnDescriptor col,
        string sectionName,
        string blockKey,
        List<(string Key, string Label, string Value)> fields,
        bool hideFieldNames = false)
    {
        var sectionNameFontSize = DefaultReqSectionNameFontSize;
        var fieldNameFontSize = DefaultReqFieldNameFontSize;
        var fieldValueFontSize = DefaultReqFieldValueFontSize;

        var effective = new List<(string Label, string Value, int Weight)>();
        foreach (var f in fields)
        {
            if (HiddenReqFieldKeys.Contains($"{blockKey}|{f.Key}")) continue;
            if (IsEmptyValue(f.Value)) continue;
            effective.Add((f.Label, f.Value, Math.Max(1, DefaultReqFieldWeight(blockKey, f.Key))));
        }
        if (effective.Count == 0) return;

        var rowSpan = hideFieldNames ? 1u : 2u;

        // 档名列宽钳制在合理范围：至少 20pt，且给字段列留足最小宽，防止档名列把字段列挤成 0 宽触发布局异常
        var minFieldColWidth = PrintColumnWidthHelper.MinColumnWidth(Math.Max(fieldNameFontSize, fieldValueFontSize), 2f, 0.5f);
        var maxSectionNameWidth = Math.Max(20f, PageContentWidth - effective.Count * minFieldColWidth);
        var sectionNameWidth = Math.Clamp(DefaultReqSectionNameWidth, 20f, maxSectionNameWidth);
        var availableFieldWidth = PageContentWidth - sectionNameWidth;

        // 字段列按权重分宽，分不到最小宽的列固定为最小宽，其余按原权重分剩余宽度
        var fieldWeights = effective.Select(x => (float)Math.Max(1, x.Weight)).ToList();
        var fieldPlan = PrintColumnWidthHelper.Resolve(fieldWeights, effective.Select(_ => minFieldColWidth).ToList(), availableFieldWidth);

        col.Item().PaddingTop(2).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(sectionNameWidth);
                for (int i = 0; i < effective.Count; i++)
                {
                    if (fieldPlan[i] is float fixedWidth) columns.ConstantColumn(fixedWidth);
                    else columns.RelativeColumn(fieldWeights[i]);
                }
            });

            // 档名
            table.Cell().RowSpan(rowSpan).Element(SectionHeaderStyle)
                .Text(sectionName).FontSize(sectionNameFontSize).Bold().AlignCenter();

            // 上行：字段名（单字段组可省略）
            if (!hideFieldNames)
            {
                foreach (var field in effective)
                    table.Cell().Element(SectionHeaderStyle).Text(field.Label).FontSize(fieldNameFontSize).AlignCenter();
            }

            // 下行：字段值
            foreach (var field in effective)
                table.Cell().Element(CellStyle).Text(field.Value).FontSize(fieldValueFontSize).AlignCenter();
        });
    }

    /// <summary>空值判据：空白或占位符 `-` 视为「无内容」</summary>
    private static bool IsEmptyValue(string? value) => string.IsNullOrWhiteSpace(value) || value == "-";

    private static string BoolText(bool value) => value ? "是" : "-";

    /// <summary>
    /// 检验阶段枚举中文文本（是/-）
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

    /// <summary>技术要求模板的表头框（档名 / 字段名 / 组标题，浅灰底，与订单项次表头一致）</summary>
    private static IContainer SectionHeaderStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Black)
            .Background(Colors.Grey.Lighten3)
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
