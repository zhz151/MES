using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MES.Services.Printing;

/// <summary>
/// 通用表格打印帮助类，根据列定义动态生成PDF
/// </summary>
public static class TablePrintHelper
{
    /// <summary>页脚字号（固定）</summary>
    private const float FooterFontSize = 8f;
    /// <summary>表头 / 数据 / 序号列默认字号（配置空值兜底）</summary>
    private const float DefaultBodyFontSize = 10f;

    // 「系统-打印配置」列表打印约定由 PrintLayoutResolver 快照驱动：
    // 方向/最小字号/序号列/字体族/标题字号/表头字号/数据字号/表头对齐/数据对齐/页边距/空值占位符；
    // 默认值与既有硬编码一致（横向 / FangSong / 标题 16 / 正文 10 / 表头居中 / 数据自动(数值中·文本左) / 页边距 20 / 空值空白）

    /// <summary>
    /// 生成通用表格PDF
    /// </summary>
    /// <param name="title">PDF 标题</param>
    /// <param name="items">数据行</param>
    /// <param name="columns">列定义</param>
    /// <param name="valueResolvers">可选：列值自定义解析器（Key=列名, Func=原始值→显示文本），用于枚举转中文等场景</param>
    /// <param name="autoWidth">是否按内容自适应列宽</param>
    /// <param name="alignCenter">数据单元格是否居中</param>
    /// <param name="headerMaxLines">表头最大行数（0 = 不限）</param>
    /// <param name="applyTitleConfig">是否走「系统-打印配置」标题解析（false = 标题原样输出，如质量证明书豁免）</param>
    public static byte[] GeneratePdf<T>(string title, List<T> items, List<PrintColumnDef> columns,
        Dictionary<string, Func<object?, string>>? valueResolvers = null,
        bool autoWidth = true,
        bool alignCenter = true,
        int headerMaxLines = 0,
        bool applyTitleConfig = true)
    {
        return CreateDocument(title, items, columns, valueResolvers, autoWidth, alignCenter, headerMaxLines, applyTitleConfig).GeneratePdf();
    }

    /// <summary>
    /// 生成通用表格 PDF 文档（列表显示模式：内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）。
    /// 返回 Document 供多文档 Merge（如按类型汇总一页一表后合并为一个 PDF）。
    /// </summary>
    public static Document CreateDocument<T>(string title, List<T> items, List<PrintColumnDef> columns,
        Dictionary<string, Func<object?, string>>? valueResolvers = null,
        bool autoWidth = true,
        bool alignCenter = true,
        int headerMaxLines = 0,
        bool applyTitleConfig = true)
    {
        // 「系统-打印配置」统一标题解析：细类覆盖（按默认标题匹配）→ 统一前缀叠加。
        // 必须在 CreateDocument 内解析（合并文档路径 GeneratePdf 委托此处，标题已画入页眉）。
        // 质量证明书列表打印传 applyTitleConfig=false 豁免（标题固定「质量证明书」）。
        if (applyTitleConfig) title = PrintTitleResolver.Resolve(title);

        // 「系统-打印配置」列表打印全局约定：纸张方向 / 页边距 / 最小字号 / 序号列 / 字体族 / 字号 / 对齐 / 空值占位符
        var isPortrait = PrintLayoutResolver.IsPortrait;
        var margin = (float)PrintLayoutResolver.ListPageMargin;
        var availableWidth = (isPortrait ? A4PortraitWidth : A4LandscapeWidth) - 2f * margin;
        var showSeq = PrintLayoutResolver.ListShowSequenceColumn;
        var seqWidth = showSeq ? SeqColumnWidth : 0f;
        var minFontSize = PrintLayoutResolver.ListMinFontSize;
        var dataBaseFontSize = PrintLayoutResolver.ListDataFontSize;
        var headerBaseFontSize = PrintLayoutResolver.ListHeaderFontSize;
        var titleFontSize = PrintLayoutResolver.ListTitleFontSize;
        var fontFamily = PrintLayoutResolver.ListFontFamily;
        var headerAlign = PrintLayoutResolver.ListHeaderAlign;
        var dataAlign = PrintLayoutResolver.ListDataAlign;
        var nullDisplayText = PrintLayoutResolver.ListNullDisplayText;

        // 有效字号下限：最小字号与起始字号的较小者（配置矛盾时以较小者为准，避免放大字号）
        var dataFloorFontSize = (float)Math.Min(minFontSize, dataBaseFontSize);
        var headerFloorFontSize = (float)Math.Min(minFontSize, headerBaseFontSize);
        var overallFloorFontSize = Math.Min(dataFloorFontSize, headerFloorFontSize);
        var maxPrintColumns = MaxColumnsAtFontSize(overallFloorFontSize, availableWidth, seqWidth);

        // 列数超限：列过多时各列被压缩到单字符放不下的宽度 → QuestPDF 抛 DocumentLayoutException(裸500)，统一转友好业务异常提示精简列
        if (columns.Count > maxPrintColumns)
            throw new BusinessException($"打印列数过多（{columns.Count} 列），超出 {(isPortrait ? "纵向" : "横向")} A4 可显示列数上限 {maxPrintColumns} 列（每列最窄需 {MinColumnWidthAt(overallFloorFontSize):0.##}pt 容纳内容），请通过列显隐精简后再打印，或在「系统-打印配置」中调整列表打印最小字号/序号列");

        // 数据（表头/数据/序号）字号：从数据基准字号起，列数超出容量时逐 1pt 退回至下限；表头字号随回退差同降
        var dataFontSize = ResolveBodyFontSize(columns.Count, availableWidth, seqWidth, dataFloorFontSize, dataBaseFontSize);
        var shrinkDelta = dataBaseFontSize - dataFontSize;
        var headerFontSize = Math.Max(headerFloorFontSize, headerBaseFontSize - shrinkDelta);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(isPortrait ? PageSizes.A4 : PageSizes.A4.Landscape());
                page.Margin(margin);
                page.DefaultTextStyle(x => x.FontSize(FooterFontSize).FontFamily(fontFamily));

                page.Header().Element(h => ComposeHeader(h, title, titleFontSize));
                page.Content().Element(c => ComposeContent(c, items, columns, valueResolvers, autoWidth, alignCenter, headerMaxLines, dataFontSize,
                    showSeq, seqWidth, availableWidth, headerFontSize, headerAlign, dataAlign, nullDisplayText));
                page.Footer().Element(ComposeFooter);
            });
        });
    }

    private static void ComposeHeader(IContainer container, string title, float titleFontSize)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(4).AlignCenter().Text(title).FontSize(titleFontSize).Bold();
            col.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    private static void ComposeFooter(IContainer container)
        => PrintFooterHelper.Compose(container, FooterFontSize);

    private static void ComposeContent<T>(IContainer container, List<T> items, List<PrintColumnDef> columns,
        Dictionary<string, Func<object?, string>>? valueResolvers = null,
        bool autoWidth = false, bool alignCenter = false, int headerMaxLines = 0,
        float bodyFontSize = DefaultBodyFontSize, bool showSeq = true, float seqWidth = SeqColumnWidth,
        float availableWidth = AvailableWidthLandscape,
        float headerFontSize = DefaultBodyFontSize, string? headerAlign = null, string? dataAlign = null,
        string? nullDisplayText = null)
    {
        if (items.Count == 0)
        {
            container.AlignCenter().Text("暂无数据").FontSize(12);
            return;
        }

        // getters 提前计算（autoWidth 估算列宽需要）
        var getters = GetValueGetters<T>(columns, valueResolvers);
        // 列对齐（Auto 档）：数值列（全部非空值均为数字）居中，文本列左对齐
        var numericColumns = DetectNumericColumns(items, columns, getters);

        container.Table(table =>
        {
            // 列定义：序号（固定，可配置关闭）+ 动态列（autoWidth=按内容估算固定宽；否则按比例分配）
            table.ColumnsDefinition(columnsDef =>
            {
                if (showSeq) columnsDef.ConstantColumn(seqWidth); // 序号
                if (autoWidth)
                {
                    foreach (var w in EstimateColumnWidths(items, columns, getters, headerMaxLines, bodyFontSize, headerFontSize, availableWidth - seqWidth))
                        columnsDef.ConstantColumn(w);
                }
                else
                {
                    foreach (var col in columns)
                        columnsDef.RelativeColumn(col.Width ?? 1); // 用 Width 作为比例权重
                }
            });

            // 表头（序号列固定居中；字段列按「表头对齐」配置）
            var headerAlignKey = PrintHeaderAligns.Normalize(headerAlign);
            table.Header(header =>
            {
                if (showSeq)
                    header.Cell().Element(CellHeaderStyle).Text("序号").FontSize(headerFontSize).AlignCenter();
                foreach (var col in columns)
                {
                    var headerCell = header.Cell().Element(CellHeaderStyle).Text(col.Label).FontSize(headerFontSize);
                    switch (headerAlignKey)
                    {
                        case PrintHeaderAligns.Left:
                            headerCell.AlignLeft();
                            break;
                        case PrintHeaderAligns.Right:
                            headerCell.AlignRight();
                            break;
                        default:
                            headerCell.AlignCenter();
                            break;
                    }
                }
            });

            // 数据行（序号列固定居中；数据列按「数据对齐」配置，Auto = 数值列居中 / 文本列左对齐）
            var dataAlignKey = PrintDataAligns.Normalize(dataAlign);
            var placeholder = nullDisplayText ?? string.Empty;
            int seq = 0;
            foreach (var item in items)
            {
                seq++;
                if (showSeq)
                    table.Cell().Element(CellStyle).Text(seq.ToString()).FontSize(bodyFontSize).AlignCenter();
                foreach (var col in columns)
                {
                    var value = getters[col.Key](item);
                    if (string.IsNullOrEmpty(value) && placeholder.Length > 0)
                        value = placeholder;
                    var cell = table.Cell().Element(CellStyle).Text(value).FontSize(bodyFontSize);
                    switch (dataAlignKey)
                    {
                        case PrintDataAligns.Left:
                            cell.AlignLeft();
                            break;
                        case PrintDataAligns.Center:
                            cell.AlignCenter();
                            break;
                        case PrintDataAligns.Right:
                            cell.AlignRight();
                            break;
                        default:
                            if (alignCenter && numericColumns.Contains(col.Key))
                                cell.AlignCenter();
                            else
                                cell.AlignLeft();
                            break;
                    }
                }
            }
        });
    }

    private static Dictionary<string, Func<T, string>> GetValueGetters<T>(List<PrintColumnDef> columns,
        Dictionary<string, Func<object?, string>>? valueResolvers = null)
    {
        var dict = new Dictionary<string, Func<T, string>>();
        var type = typeof(T);

        // 处理 Dictionary<string, object> 类型
        if (typeof(System.Collections.IDictionary).IsAssignableFrom(type) ||
            type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>)))
        {
            foreach (var col in columns)
            {
                dict[col.Key] = item =>
                {
                    // 有自定义解析器则优先使用
                    if (valueResolvers != null && valueResolvers.TryGetValue(col.Key, out var resolver))
                    {
                        var dictItem = (IDictionary<string, object>)item!;
                        dictItem.TryGetValue(col.Key, out var raw);
                        return resolver(raw);
                    }
                    var dictItem2 = (IDictionary<string, object>)item!;
                    if (dictItem2.TryGetValue(col.Key, out var raw2) && raw2 != null && raw2 != DBNull.Value)
                        return FormatValue(raw2);
                    return "";
                };
            }
        }
        else
        {
            // 处理普通模型类
            foreach (var col in columns)
            {
                var prop = type.GetProperty(col.Key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop != null)
                {
                    dict[col.Key] = item =>
                    {
                        // 有自定义解析器则优先使用
                        if (valueResolvers != null && valueResolvers.TryGetValue(col.Key, out var resolver))
                        {
                            var raw = prop.GetValue(item);
                            return resolver(raw);
                        }
                        var raw2 = prop.GetValue(item);
                        if (raw2 == null || raw2 == DBNull.Value) return "";
                        return FormatValue(raw2);
                    };
                }
                else
                {
                    dict[col.Key] = _ => "";
                }
            }
        }

        return dict;
    }

    private static string FormatValue(object raw)
    {
        return raw switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd"),
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd"),
            bool b => b ? "是" : "否",
            decimal d => d.ToString("G29"),
            int i => i.ToString(),
            long l => l.ToString(),
            // HTTP 请求反序列化后 object 值为 JsonElement：取原始值（字符串去引号），避免输出 JSON 文本
            JsonElement je => je.ValueKind switch
            {
                JsonValueKind.String => je.GetString() ?? "",
                JsonValueKind.Null or JsonValueKind.Undefined => "",
                JsonValueKind.True => "是",
                JsonValueKind.False => "否",
                _ => je.GetRawText()
            },
            _ when raw.GetType().IsEnum => EnumHelper.GetDisplayName(raw.GetType(), raw),
            _ => raw.ToString() ?? ""
        };
    }

    private static IContainer CellHeaderStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Black)
            .Background(Colors.Grey.Lighten3)
            .PaddingVertical(3).PaddingHorizontal(3)
            .AlignMiddle();
    }

    private static IContainer CellStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .PaddingVertical(2).PaddingHorizontal(3)
            .AlignMiddle();
    }

    // ========== 内容自适应列宽（autoWidth 模式） ==========

    /// <summary>A4 页宽(pt)：横向 842 / 纵向 595（可用宽 = 页宽 − 页边距×2；默认页边距 20 → 802 / 555）</summary>
    private const float A4LandscapeWidth = 842f;
    private const float A4PortraitWidth = 595f;
    /// <summary>默认页边距 20pt 时的可用宽度常量（ComposeContent 默认参数 / 测试基准）</summary>
    private const float AvailableWidthLandscape = 802f;
    private const float SeqColumnWidth = 28f;

    /// <summary>按数据内容估算每列宽度权重(pt)；表头不撑宽列（窄于表头时自动换行多行显示，headerMaxLines>0 时保证不超过 N 行）；整列为空时以表头宽度保底；列总宽始终铺满页面可用宽度（内容长则宽、短则窄）</summary>
    private static List<float> EstimateColumnWidths<T>(List<T> items, List<PrintColumnDef> columns,
        Dictionary<string, Func<T, string>> getters, int headerMaxLines, float bodyFontSize, float headerFontSize, float maxTotalWidth)
    {
        var minColWidth = MinColumnWidthAt(Math.Max(bodyFontSize, headerFontSize));
        var n = columns.Count;
        var raw = new List<float>(n);
        var floors = new List<float>(n);
        for (var i = 0; i < n; i++)
        {
            var col = columns[i];

            // 数据最长内容
            float maxData = 0f;
            foreach (var item in items)
                maxData = Math.Max(maxData, EstimateTextWidth(getters[col.Key](item), bodyFontSize));

            // 列宽依据数据值；表头仅在整列为空时作为保底宽度（否则不撑宽列，由单元格自动换行多行显示）
            float baseWidth;
            if (maxData > 0f)
            {
                baseWidth = maxData;
            }
            else
            {
                baseWidth = headerMaxLines > 0
                    ? EstimateTextWidth(col.Label, headerFontSize) / headerMaxLines
                    : EstimateTextWidth(col.Label, headerFontSize);
            }

            // 指定表头最多 N 行时：列宽至少容纳表头按 N 行折行（均分字符取最大行宽）
            var headerMinContent = headerMaxLines > 0 ? EstimateHeaderMinWidth(col.Label, headerFontSize, headerMaxLines) : 0f;
            baseWidth = Math.Max(baseWidth, headerMinContent);

            // 内容宽 + 水平Padding(3*2) + 边框(0.5*2) + 余量
            raw.Add(baseWidth + 7f);
            // 列宽下限：最小可读宽度（两个中文字符）/ 表头折行下限 / 显式 MinWidth
            var floor = Math.Max(minColWidth, headerMinContent + 7f);
            if (col.MinWidth is > 0f) floor = Math.Max(floor, col.MinWidth.Value);
            floors.Add(floor);
        }

        // 列总宽始终铺满页面：内容自然宽作为分配权重整体等比缩放（不足铺满则放大、超出则压缩）
        var totalRaw = raw.Sum();
        if (totalRaw <= 0) return raw;

        var maxTotal = maxTotalWidth;
        var widths = raw.Select(w => w * (maxTotal / totalRaw)).ToList();

        // 显式 MaxWidth 上限：被截顶的列固定在上限，剩余宽度按原始内容权重分给其余列（迭代至稳定）
        var capped = new bool[n];
        for (var i = 0; i < n; i++)
        {
            if (columns[i].MaxWidth is > 0f && widths[i] > columns[i].MaxWidth!.Value)
            {
                widths[i] = columns[i].MaxWidth!.Value;
                capped[i] = true;
            }
        }
        if (capped.Any(c => c))
        {
            for (var iter = 0; iter < n; iter++)
            {
                var remain = maxTotal;
                var activeRaw = 0f;
                for (var i = 0; i < n; i++)
                {
                    if (capped[i]) remain -= widths[i];
                    else activeRaw += raw[i];
                }
                if (activeRaw <= 0f) break;

                var scale = remain / activeRaw;
                var changed = false;
                for (var i = 0; i < n; i++)
                {
                    if (capped[i]) continue;
                    var w = raw[i] * scale;
                    if (columns[i].MaxWidth is > 0f && w > columns[i].MaxWidth!.Value)
                    {
                        widths[i] = columns[i].MaxWidth!.Value;
                        capped[i] = true;
                        changed = true;
                    }
                    else
                    {
                        widths[i] = w;
                    }
                }
                if (!changed) break;
            }
        }

        // 下限保底（最小可读宽度 / 表头折行下限 / 显式 MinWidth）
        for (var i = 0; i < n; i++)
            widths[i] = Math.Max(widths[i], floors[i]);

        // 保底抬升导致总宽超限（列多场景）时，从各列按可压缩空间等比收回，确保不抛 QuestPDF 布局冲突
        var overflow = widths.Sum() - maxTotal;
        if (overflow > 0)
        {
            var compressible = 0f;
            for (var i = 0; i < n; i++)
                compressible += Math.Max(0f, widths[i] - floors[i]);
            if (compressible > 0)
            {
                var factor = Math.Clamp(1 - overflow / compressible, 0f, 1f);
                for (var i = 0; i < n; i++)
                    widths[i] = floors[i] + (widths[i] - floors[i]) * factor;
            }
            // 极端情况：所有列均已压到下限仍超限 → 按比例硬压（保持既有不抛布局异常的兜底）
            if (widths.Sum() > maxTotal)
            {
                var hardScale = maxTotal / widths.Sum();
                widths = widths.Select(w => w * hardScale).ToList();
            }
        }
        return widths;
    }

    /// <summary>表头按最多 maxLines 行折行时，单行所需的最大内容宽度(pt)（字符均分，中文≈1字宽、半角≈4/7字宽）</summary>
    private static float EstimateHeaderMinWidth(string? label, float fontSize, int maxLines)
    {
        if (string.IsNullOrEmpty(label) || maxLines <= 0) return 0f;
        var charsPerLine = (int)Math.Ceiling(label.Length / (double)maxLines);
        float maxLine = 0f;
        for (var i = 0; i < label.Length; i += charsPerLine)
        {
            var len = Math.Min(charsPerLine, label.Length - i);
            maxLine = Math.Max(maxLine, EstimateTextWidth(label.Substring(i, len), fontSize));
        }
        return maxLine;
    }

    /// <summary>指定字号下单列最小宽度：两个中文字符 + 水平 Padding/边框/余量</summary>
    private static float MinColumnWidthAt(float fontSize) => 2f * fontSize + 8f;

    /// <summary>单个字号下按保底列宽可容纳的最大列数</summary>
    private static int MaxColumnsAtFontSize(float fontSize, float availableWidth, float seqWidth) =>
        (int)Math.Floor((availableWidth - seqWidth) / MinColumnWidthAt(fontSize));

    /// <summary>正文（表头/数据/序号）字号：从基准字号（baseFontSize，默认 10pt）起，列数超出容量时逐 1pt 退回至下限（minFontSize，默认 8pt；超最大字号容量由调用前上限拦截）</summary>
    private static float ResolveBodyFontSize(int columnCount, float availableWidth, float seqWidth, float minFontSize, float baseFontSize = DefaultBodyFontSize)
    {
        var lower = Math.Min(minFontSize, baseFontSize);
        var upper = Math.Max(baseFontSize, lower);
        for (var size = upper; size > lower; size -= 1f)
        {
            if (columnCount <= MaxColumnsAtFontSize(size, availableWidth, seqWidth)) return size;
        }
        return lower;
    }

    /// <summary>识别数值列：所有非空值（忽略 "-" 占位）均为数字（允许千分位逗号、正负号、小数、百分号）</summary>
    private static HashSet<string> DetectNumericColumns<T>(List<T> items, List<PrintColumnDef> columns,
        Dictionary<string, Func<T, string>> getters)
    {
        var numeric = new HashSet<string>();
        foreach (var col in columns)
        {
            var hasValue = false;
            var allNumeric = true;
            foreach (var item in items)
            {
                var value = getters[col.Key](item);
                if (string.IsNullOrWhiteSpace(value)) continue;
                var text = value.Trim();
                if (text == "-") continue;
                hasValue = true;
                if (!IsNumericText(text))
                {
                    allNumeric = false;
                    break;
                }
            }
            if (hasValue && allNumeric) numeric.Add(col.Key);
        }
        return numeric;
    }

    private static bool IsNumericText(string text)
    {
        var t = text.Trim();
        if (t.EndsWith('%')) t = t[..^1].Trim();
        t = t.Replace(",", "");
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out _);
    }

    private static float EstimateTextWidth(string? text, float fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float w = 0f;
        foreach (var c in text)
            w += c > 0xFF ? fontSize : fontSize * (4f / 7f); // 中文≈1 字宽(pt)，半角≈4/7 字宽
        return w;
    }
}
