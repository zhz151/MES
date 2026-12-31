using MES.Core.Helpers;
using MES.Data.Entities.Batch;
using MES.Services.Helpers;
using MES.Core.Constants;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MES.Services.Printing;

/// <summary>
/// 工艺流转卡 PDF 打印模板（QuestPDF）
/// A4 横向，表格行布局（区块顺序与 Excel「工艺流转卡」对齐）：
/// - 批次基本信息 → 多列多行（备注2/备注3 并入本区块）
/// - 投料信息 → 多列1行
/// - 工单信息 → 多列多行
/// - 技术要求 → 多列多行（批次技术要求快照，非工单批次不渲染）
/// - 生产模式 → 动态列表格
/// </summary>
public static class ProcessCardPrintHelper
{
    public static byte[] GeneratePdf(List<ProductionBatch> batches, List<ProcessCardColumnDef> columns, string? companyName = null, IReadOnlyDictionary<string, string>? sectionNameMap = null, IReadOnlyDictionary<string, string>? processNameMap = null, IReadOnlyDictionary<string, string>? style = null)
    {
        var visibleCols = columns.Where(c => c.Visible).ToList();

        return Document.Create(container =>
        {
            foreach (var batch in batches)
            {
                var groups = batch.ProcessGroups.OrderBy(pg => pg.SequenceNumber).ToList();

                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    // 页边距四边统一 12pt（≈4.2mm）：顶部留白覆盖打印机不可打印区，避免页眉二维码静区/顶行被裁
                    page.Margin(12);
                    page.DefaultTextStyle(x => x
                        .FontSize(GetStyleFloat(style, ProcessCardStyleKeys.PageFontSize, 18))
                        .FontFamily(GetStyleString(style, ProcessCardStyleKeys.PageFontFamily, "华文仿宋"))
                        .FontColor(Colors.Black));

                    // 页眉主标题取版式配置 HeaderTitle（可自由填写 / 支持 2 行），缺省回退默认主标题（与前端默认配置一致）。
                    // 工艺流转卡标题豁免「系统-打印配置」统一前缀（2026-12-23：标题由 ProcessCardStyleDefinition 独立维护，与质量证明书同口径）。
                    var displayTitle = ResolveDisplayTitle(style, companyName);
                    page.Header().Element(h => ComposeHeader(h, displayTitle, batch, style));
                    page.Content().Element(c => ComposeContent(c, batch, groups, visibleCols, style, sectionNameMap, processNameMap));
                });
            }
        }).GeneratePdf();
    }

    /// <summary>
    /// 页眉显示标题：版式配置 HeaderTitle（缺省回退默认主标题），可选叠加 companyName（保留 companyName - 拼接语义）。
    /// 不调用 PrintTitleResolver（工艺流转卡标题豁免「系统-打印配置」统一前缀）。
    /// </summary>
    internal static string ResolveDisplayTitle(IReadOnlyDictionary<string, string>? style, string? companyName)
    {
        var resolvedTitle = GetStyleString(style, ProcessCardStyleKeys.HeaderTitle, DefaultHeaderTitle);
        return string.IsNullOrEmpty(companyName) ? resolvedTitle : $"{companyName} - {resolvedTitle}";
    }

    // ========== 页眉 ==========

    private static void ComposeHeader(IContainer container, string title, ProductionBatch batch, IReadOnlyDictionary<string, string>? style)
    {
        var qrBytes = QRCodeHelper.GeneratePng(batch.ProductionBatchNo);
        var batchNoFontSize = GetStyleFloat(style, ProcessCardStyleKeys.BatchNoFontSize, 16);
        var headerFontSize = GetStyleFloat(style, ProcessCardStyleKeys.HeaderFontSize, 18);
        var headerFontFamily = GetStyleString(style, ProcessCardStyleKeys.HeaderFontFamily, "SimSun");

        // 主标题支持 1~2 行：按换行拆分后逐行居中渲染
        var titleLines = title.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (titleLines.Length == 0) titleLines = new[] { title };

        // 中间区可用宽 = (页宽 − 左右边距) × 3/5 − 左右二维码 − 标题两侧留白。
        // 主标题行超宽时（如较长自定义标题叠加后 15 字 × 18pt ≈ 266pt > 242.7pt）会把 Row 撑爆，
        // QuestPDF 抛 DocumentLayoutException（conflicting size constraints）致整页打印失败（2026-12-22 真库实证）→
        // 按可用宽同比缩小主标题字号（下限 6pt），同时标题容器改用 RelativeItem 由引擎兜底换行，双保险不溢出。
        const float pageContentWidth = 841.89f - 24f;
        var headerCenterWidth = pageContentWidth * 3f / 5f;
        var titleAvailableWidth = headerCenterWidth - HeaderQrSize * 2 - HeaderTitleGap * 2;
        var maxLineWidth = titleLines.Max(l => EstimateTextWidth(l, headerFontSize));
        if (maxLineWidth > titleAvailableWidth)
            headerFontSize = Math.Max(6f, headerFontSize * titleAvailableWidth / maxLineWidth);

        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                // 左占位：与右侧信息列等宽，保证中间内容视觉上整行居中
                row.RelativeItem();
                // 中间：左二维码 + 主标题 + 右二维码（88pt）与标题留出间距
                row.RelativeItem(3).AlignCenter().Row(inner =>
                {
                    inner.AutoItem().Width(HeaderQrSize).Height(HeaderQrSize).Image(qrBytes);
                    inner.RelativeItem().PaddingLeft(HeaderTitleGap).PaddingRight(HeaderTitleGap).AlignMiddle().Column(titleCol =>
                    {
                        foreach (var line in titleLines)
                        {
                            titleCol.Item().AlignCenter().Text(line)
                                .FontSize(headerFontSize).Bold().FontFamily(headerFontFamily)
                                .FontColor(Colors.Black);
                        }
                    });
                    // 标题右侧对称二维码
                    inner.AutoItem().Width(HeaderQrSize).Height(HeaderQrSize).Image(qrBytes);
                });
                // 右侧：生产批号 + 打印日期时间（上下两行，右对齐）
                row.RelativeItem().AlignRight().AlignMiddle().Column(infoCol =>
                {
                    infoCol.Item().AlignRight().Text(t =>
                    {
                        t.Span("生产批号：").Bold().FontSize(batchNoFontSize).FontColor(Colors.Black);
                        t.Span(batch.ProductionBatchNo).FontSize(batchNoFontSize).FontColor(Colors.Black);
                    });
                    infoCol.Item().AlignRight().PaddingTop(6).Text($"打印日期时间：{DateTime.Now:yyyy-MM-dd   HH:mm}")
                        .FontSize(9).FontColor(Colors.Black);
                });
            });

            col.Item().PaddingVertical(2)
                .LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    // ========== 内容 ==========

    private static void ComposeContent(IContainer container, ProductionBatch batch, List<ProcessGroup> groups, List<ProcessCardColumnDef> visibleCols, IReadOnlyDictionary<string, string>? style, IReadOnlyDictionary<string, string>? sectionNameMap = null, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        container.Column(col =>
        {
            bool anyBlockRendered = false;

            // 各区块行/列顺序/列宽权重全部由列定义（RowIndex/ColumnIndex/ColumnWeight）动态驱动，
            // 经格式设置（ProcessCardColumnDefinition 配置表）可调，不再硬编码 rows/rowCols/rowColRatios。

            // Block 1: 批次基本信息（多行；备注1/备注2/备注3 同区块）
            var batchInfoFields = GetBatchInfoFields(batch, visibleCols, sectionNameMap, processNameMap);
            if (batchInfoFields.Count > 0)
            {
                col.Item().Element(c => ComposeBlockTable(c, "批次基本信息", batchInfoFields, style));
                anyBlockRendered = true;
            }

            // Block 2: 投料信息
            var warehouseFields = GetWarehouseFields(batch, visibleCols);
            if (warehouseFields.Count > 0)
            {
                if (anyBlockRendered) col.Item().PaddingTop(BlockGap);
                col.Item().Element(c => ComposeBlockTable(c, "投料信息", warehouseFields, style));
                anyBlockRendered = true;
            }

            // Block 3: 工单信息（多行）
            var workOrderFields = GetWorkOrderFields(batch, visibleCols);
            if (workOrderFields.Count > 0)
            {
                if (anyBlockRendered) col.Item().PaddingTop(BlockGap);
                col.Item().Element(c => ComposeBlockTable(c, "工单信息", workOrderFields, style));
                anyBlockRendered = true;
            }

            // Block 4: 技术要求（批次快照；非工单批次（无源订单号）不渲染）
            var techReqFields = GetTechRequirementFields(batch, visibleCols);
            if (techReqFields.Count > 0)
            {
                if (anyBlockRendered) col.Item().PaddingTop(BlockGap);
                col.Item().Element(c => ComposeBlockTable(c, "技术要求", techReqFields, style));
                anyBlockRendered = true;
            }

            // Block 5: 生产模式（独立表格，列顺序/权重按配置动态）
            var pgColumns = GetProcessGroupColumns(visibleCols);
            if (pgColumns.Count > 0 && groups.Count > 0)
            {
                if (anyBlockRendered) col.Item().PaddingTop(BlockGap);
                col.Item().Element(c => ComposeBlockTitle(c, "生产模式", style));
                col.Item().Element(c => ComposeProcessGroupTable(c, groups, pgColumns, style, processNameMap));
            }

        });
    }

    // ========== 区块组件 ==========

    /// <summary>独立区块标题（用于生产模式）：白底 + 左侧黑色竖条 + 下框线，与下方表头/数据区分</summary>
    private static void ComposeBlockTitle(IContainer container, string title, IReadOnlyDictionary<string, string>? style)
    {
        container.BorderLeft(BlockTitleBarWidth).BorderBottom(BlockTitleRuleWidth).BorderColor(Colors.Black)
            .PaddingVertical(0.5f).PaddingLeft(6).PaddingRight(6)
            .Text(title).FontSize(GetStyleFloat(style, ProcessCardStyleKeys.BlockTitleFontSize, 10))
            .Bold().FontColor(Colors.Black);
    }

    /// <summary>
    /// 区块数据表格：标题行 + 按所属行（RowIndex）分组逐行渲染。
    /// 每行字段按列顺序（ColumnIndex）升序排列，列宽按列权重（ColumnWeight）比例分配。
    /// </summary>
    private static void ComposeBlockTable(IContainer container, string blockTitle, List<FieldEntry> fields, IReadOnlyDictionary<string, string>? style)
    {
        if (fields.Count == 0) return;

        var headerFontSize = GetStyleFloat(style, ProcessCardStyleKeys.TableHeaderFontSize, 10f);
        var cellFontSize = GetStyleFloat(style, ProcessCardStyleKeys.CellFontSize, 12f);
        var minColWidth = PrintColumnWidthHelper.MinColumnWidth(Math.Max(headerFontSize, cellFontSize), 6f, CellBorderWidth);

        container.Column(col =>
        {
            // 标题行
            col.Item().Element(TitleCellStyle)
                .Text(blockTitle).FontSize(GetStyleFloat(style, ProcessCardStyleKeys.BlockTitleFontSize, 10)).Bold();

            // 按所属行分组（RowIndex 升序），每行字段按 ColumnIndex 升序
            foreach (var rowFields in fields.GroupBy(f => f.RowIndex).OrderBy(g => g.Key))
            {
                var rowItems = rowFields.OrderBy(f => f.ColumnIndex).ToList();

                // 权重总和很大时小权重列会被压到不足「单字符 + 内边距 + 边框」→ 分不到的列固定为最小宽，其余按原权重分剩余宽度
                var weights = rowItems.Select(f => (float)Math.Max(1, f.ColumnWeight)).ToList();
                var columnPlan = PrintColumnWidthHelper.Resolve(weights, rowItems.Select(_ => minColWidth).ToList(), PageContentWidth);

                col.Item().Table(tb =>
                {
                    tb.ColumnsDefinition(cd =>
                    {
                        for (int i = 0; i < rowItems.Count; i++)
                        {
                            if (columnPlan[i] is float fixedWidth) cd.ConstantColumn(fixedWidth);
                            else cd.RelativeColumn(weights[i]);
                        }
                    });

                    // 表头子行
                    foreach (var f in rowItems)
                        tb.Cell().Element(HeaderCellStyle).Text(f.Label)
                            .FontSize(headerFontSize).Bold().AlignCenter();

                    // 数据子行
                    foreach (var f in rowItems)
                        tb.Cell().Element(DataCellStyle).Text(f.Value)
                            .FontSize(cellFontSize).AlignCenter();
                });
            }
        });
    }

    /// <summary>生产模式动态列表格（列顺序/权重按配置 ColumnIndex/ColumnWeight 动态）</summary>
    private static void ComposeProcessGroupTable(IContainer container, List<ProcessGroup> groups, List<(string Key, string Label, int ColumnIndex, int ColumnWeight)> columns, IReadOnlyDictionary<string, string>? style, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        if (groups.Count == 0 || columns.Count == 0) return;

        // 列数可达 33 列（8 基础 + 16 启用工段 + 9 检验项），窄列按权重分到的宽可能放不下一个汉字，
        // 此时 QuestPDF 直接抛 DocumentLayoutException（conflicting size constraints）致整页打印失败 →
        // 权重分不到最小宽的列固定为最小宽（其余按原权重分剩余宽度），必要时再同比缩小本表字号（下限 6pt）。
        var configuredHeaderFontSize = GetStyleFloat(style, ProcessCardStyleKeys.TableHeaderFontSize, 10f);
        var configuredCellFontSize = GetStyleFloat(style, ProcessCardStyleKeys.CellFontSize, 12f);
        var (columnPlan, narrowest) = ResolveProcessGroupColumns(columns, Math.Max(configuredHeaderFontSize, configuredCellFontSize));
        var headerFontSize = FitFontSize(configuredHeaderFontSize, narrowest);
        var cellFontSize = FitFontSize(configuredCellFontSize, narrowest);
        var weights = columns.Select(c => (float)Math.Max(1, c.ColumnWeight)).ToList();

        container.Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(SeqColumnWidth);
                for (int i = 0; i < columns.Count; i++)
                {
                    if (columnPlan[i] is float fixedWidth) cd.ConstantColumn(fixedWidth);
                    else cd.RelativeColumn(weights[i]);
                }
            });

            // 表头
            table.Header(header =>
            {
                header.Cell().Element(CellHeaderStyle).Text("#")
                    .FontSize(headerFontSize).Bold().AlignCenter();
                foreach (var (_, label, _, _) in columns)
                    header.Cell().Element(CellHeaderStyle).Text(label)
                        .FontSize(headerFontSize).Bold().AlignCenter();
            });

            // 数据行
            int seq = 0;
            foreach (var g in groups)
            {
                seq++;
                table.Cell().Element(CellStyle).Text(seq.ToString())
                    .FontSize(cellFontSize).AlignCenter();
                foreach (var (key, _, _, _) in columns)
                {
                    var value = GetProcessGroupFieldValue(g, key, processNameMap);
                    table.Cell().Element(CellStyle).Text(value)
                        .FontSize(cellFontSize).AlignCenter();
                }
            }
        });
    }

    /// <summary>页眉主标题默认值（真库 ProcessCardStyleDefinitions 当前配置；支持换行 1~2 行，与前端默认配置一致）</summary>
    private const string DefaultHeaderTitle = "工艺流转卡";

    /// <summary>页眉二维码边长（pt）：88 ≈ 31mm 见方，含静区每模块约 1.07mm（远高于扫码需求）；配合 12pt 顶部边距 QR 总高仍 ≈100pt 不挤正文</summary>
    private const float HeaderQrSize = 88f;

    /// <summary>页眉二维码与主标题之间的水平间距（pt）</summary>
    private const float HeaderTitleGap = 24f;

    /// <summary>内容区可用宽（pt）：A4 横向页宽 841.89 − 左右页边距 12×2</summary>
    private const float PageContentWidth = 841.89f - 24f;

    /// <summary>生产模式表格「#」序号固定列宽（pt）</summary>
    private const float SeqColumnWidth = 20f;

    /// <summary>生产模式表格单元格左右内边距（pt，单侧）；加宽会挤压窄列可用宽、可能重新触发布局异常</summary>
    private const float ProcessGroupCellPadding = 2f;

    /// <summary>表格单元格边框线宽（pt）；计算最窄列可用宽时须扣除左右边框</summary>
    private const float CellBorderWidth = 0.4f;

    /// <summary>区块标题左侧强调竖条宽度（pt）</summary>
    private const float BlockTitleBarWidth = 3f;

    /// <summary>区块标题下方分隔线宽度（pt）</summary>
    private const float BlockTitleRuleWidth = 0.8f;

    /// <summary>区块之间的垂直间距（pt）</summary>
    private const float BlockGap = 2f;

    /// <summary>
    /// 生产模式表格列宽分配：按配置字号求每列最小宽（单字符 + 内边距 + 边框），
    /// 权重分不到最小宽的列固定为最小宽（ConstantColumn），其余列保持相对权重（RelativeColumn）；
    /// 若所有列的最小宽合计已超可用宽（列数过多或配置字号过大），则不做固定、保持原比例，
    /// 并返回按比例计算的最窄列可用宽供字号自适应使用。
    /// 返回：列宽计划（null = 保持原相对权重）+ 最窄列内容可用宽（pt，用于 FitFontSize）。
    /// </summary>
    private static (float?[] ColumnPlan, float NarrowestContentWidth) ResolveProcessGroupColumns(
        List<(string Key, string Label, int ColumnIndex, int ColumnWeight)> columns, float configuredMaxFont)
    {
        var weights = columns.Select(c => (float)Math.Max(1, c.ColumnWeight)).ToList();
        var availableWidth = PageContentWidth - SeqColumnWidth;
        var minColWidth = PrintColumnWidthHelper.MinColumnWidth(configuredMaxFont, ProcessGroupCellPadding, CellBorderWidth);

        if (minColWidth * weights.Count >= availableWidth)
        {
            // 全部列都固定为最小宽也放不下：保持原权重比例，交给字号自适应（下限 6pt）兜底
            var totalWeight = weights.Sum();
            var narrowestColumnWidth = availableWidth * weights.Min() / totalWeight;
            return (new float?[weights.Count], Math.Max(0f, narrowestColumnWidth - ProcessGroupCellPadding * 2 - CellBorderWidth * 2));
        }

        var plan = PrintColumnWidthHelper.Resolve(weights, weights.Select(_ => minColWidth).ToList(), availableWidth);
        var fixedCount = plan.Count(p => p.HasValue);
        var remainingWidth = availableWidth - fixedCount * minColWidth;
        var remainingWeight = 0f;
        var minFreeWeight = float.MaxValue;
        for (int i = 0; i < weights.Count; i++)
        {
            if (plan[i].HasValue) continue;
            remainingWeight += weights[i];
            minFreeWeight = Math.Min(minFreeWeight, weights[i]);
        }

        // 固定列宽 = minColWidth；未固定列中最窄者 = 剩余宽 × 最小权重 / 剩余权重和
        var narrowestWidth = minColWidth;
        if (remainingWeight > 0f && minFreeWeight < float.MaxValue)
            narrowestWidth = Math.Min(minColWidth, remainingWidth * minFreeWeight / remainingWeight);

        return (plan, Math.Max(0f, narrowestWidth - ProcessGroupCellPadding * 2 - CellBorderWidth * 2));
    }

    /// <summary>
    /// 字号自适应：可用宽放得下配置字号时原样返回，否则缩到可用宽（不低于 6pt），
    /// 保证「任何列数 × 任何配置字号」都不会因单列放不下一个字符而整页打印失败。
    /// </summary>
    private static float FitFontSize(float configured, float availableWidth)
    {
        var floor = Math.Min(6f, configured);
        return Math.Clamp(Math.Min(configured, availableWidth), floor, configured);
    }

    /// <summary>
    /// 估算一行文本的渲染宽度（pt）：中文/全角字符按 1.02em、其余字符按 0.62em 保守估算，
    /// 用于页眉主标题按可用宽自适应缩字号，避免超宽撑爆 Row 触发布局异常。
    /// </summary>
    private static float EstimateTextWidth(string text, float fontSize)
    {
        float em = 0;
        foreach (var ch in text)
            em += ch >= 0x2E80 ? 1.02f : 0.62f;
        return em * fontSize;
    }

    // ========== 单元格样式 ==========

    private static IContainer TitleCellStyle(IContainer container)
    {
        // 方案 B：白底 + 左侧黑色竖条 + 下框线（区块标题与列名行不再同为浅灰）
        return container.BorderLeft(BlockTitleBarWidth).BorderBottom(BlockTitleRuleWidth).BorderColor(Colors.Black)
            .PaddingVertical(0.5f).PaddingLeft(6).PaddingRight(6)
            .AlignMiddle();
    }

    private static IContainer DataCellStyle(IContainer container)
    {
        return container.Border(CellBorderWidth).BorderColor(Colors.Grey.Darken1)
            .PaddingVertical(0.5f).PaddingHorizontal(6)
            .AlignMiddle();
    }

    private static IContainer HeaderCellStyle(IContainer container)
    {
        // 列名行用比标题更浅的一档灰，形成「白底标题条 → 浅灰列名 → 白底数据」三级层次
        return container.Border(CellBorderWidth).BorderColor(Colors.Grey.Darken1)
            .Background(Colors.Grey.Lighten3)
            .PaddingVertical(0.5f).PaddingHorizontal(6)
            .AlignMiddle();
    }

    private static IContainer CellStyle(IContainer container)
    {
        return container.Border(CellBorderWidth).BorderColor(Colors.Grey.Darken1)
            .PaddingVertical(0.5f).PaddingHorizontal(ProcessGroupCellPadding)
            .AlignMiddle();
    }

    private static IContainer CellHeaderStyle(IContainer container)
    {
        return container.Border(CellBorderWidth).BorderColor(Colors.Grey.Darken1)
            .Background(Colors.Grey.Lighten3)
            .PaddingVertical(0.5f).PaddingHorizontal(ProcessGroupCellPadding)
            .AlignMiddle();
    }

    // ========== 字段值提取 ==========

    private static List<FieldEntry> GetBatchInfoFields(ProductionBatch b, List<ProcessCardColumnDef> visibleCols, IReadOnlyDictionary<string, string>? sectionNameMap = null, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        var map = new Dictionary<string, (string Label, Func<string> Value)>
        {
            ["ProductionBatchNo"] = ("生产批号", () => b.ProductionBatchNo),
            ["Status"] = ("状态", () => EnumHelper.GetDisplayName(b.Status)),
            ["TagNo"] = ("挂牌号", () => b.TagNo ?? "-"),
            ["OpeningDate"] = ("开卡日期", () => FormatDate(b.OpeningDate)),
            ["ProductionType"] = ("生产类型", () => Enum.TryParse<ProductionType>(b.ProductionType, out var pt) ? EnumHelper.GetDisplayName(pt) : (b.ProductionType ?? "-")),
            ["ProductionRatio"] = ("制成倍数", () => b.ProductionRatio.ToString()),
            ["IsForceCompleted"] = ("强制完成", () => b.IsForceCompleted ? "是" : "否"),
            ["Remark"] = ("备注", () => b.Remark ?? "-"),
            ["CurrentExecDate"] = ("截止执行日", () => FormatDate(b.CurrentExecDate)),
            ["ManufacturingItem"] = ("制造物品", () => EnumHelper.GetDisplayName(b.ManufacturingItem)),
            ["ManufacturingStatus"] = ("制造状态", () => string.IsNullOrEmpty(b.ManufacturingStatus) ? "-" : (Enum.TryParse<DeliveryState>(b.ManufacturingStatus, out var ms) ? EnumHelper.GetDisplayName(ms) : b.ManufacturingStatus)),
            ["CurrentGroupName"] = ("当前生产模式", () => ProcessDisplayText(b.CurrentGroupName, processNameMap) ?? "-"),
            ["CurrentSectionName"] = ("当前工段", () => SectionDisplayText(b.CurrentSectionName, sectionNameMap) ?? "-"),
            ["CurrentEquipmentName"] = ("当前设备", () => b.CurrentEquipmentName ?? "-"),
            ["CurrentOutsource"] = ("当前委外", () => b.CurrentOutsource ?? "-"),
            ["CurrentSpec"] = ("当前规格", () => b.CurrentSpec ?? "-"),
            ["NextSectionName"] = ("下一工段", () => SectionDisplayText(b.NextSectionName, sectionNameMap) ?? "-"),
            ["CorrespondingSpec"] = ("对应规格", () => b.CorrespondingSpec ?? "-"),
            ["NextProcess"] = ("下一生产模式", () => ProcessDisplayText(b.NextProcess, processNameMap) ?? "-"),
            ["CreatedBy"] = ("创建人", () => b.CreatedBy ?? "-"),
            ["CreatedTime"] = ("创建时间", () => FormatDate(b.CreatedTime, "yyyy-MM-dd HH:mm")),
            // 备注2/备注3 原属独立「质量要求」区块，2026-10-14 起并入本区块（对齐 Excel 备注要求 5 行同区）
            ["Remark2"] = ("备注2", () => b.Remark2 ?? "-"),
            ["Remark3"] = ("备注3", () => b.Remark3 ?? "-"),
        };
        return BuildFieldList(visibleCols, "BatchInfo", map);
    }

    private static List<FieldEntry> GetWarehouseFields(ProductionBatch b, List<ProcessCardColumnDef> visibleCols)
    {
        var map = new Dictionary<string, (string Label, Func<string> Value)>
        {
            ["SourceInventoryBatchNo"] = ("入库号", () => b.SourceInventoryBatchNo ?? "-"),
            ["SourceMaterialType"] = ("原料类型", () => b.SourceMaterialType.HasValue ? EnumHelper.GetDisplayName(b.SourceMaterialType.Value) : "-"),
            ["SourceName"] = ("来料单位", () => b.SourceName ?? "-"),
            ["SourceHeatNo"] = ("炉号", () => b.SourceHeatNo ?? "-"),
            ["SourcePlantGrade"] = ("工厂牌号", () => b.SourcePlantGrade ?? "-"),
            ["SourceSpecification"] = ("名义规格", () => b.SourceSpecification ?? "-"),
            ["SourceLengthStatus"] = ("长度状态", () => Enum.TryParse<LengthStatus>(b.SourceLengthStatus, out var ls) ? EnumHelper.GetDisplayName(ls) : (b.SourceLengthStatus ?? "-")),
            ["SourceUnitWeight"] = ("单支重(kg)", () => b.SourceUnitWeight?.ToString("G29") ?? "-"),
            ["InputQuantity"] = ("领料支数", () => b.InputQuantity?.ToString() ?? "-"),
            ["InputWeight"] = ("领料重量(kg)", () => b.InputWeight?.ToString("G29") ?? "-"),
            ["InputType"] = ("投料类型", () => EnumHelper.GetDisplayName<BatchInputType>(b.InputType)),
            ["SourceProductionNo"] = ("源生产批号", () => b.SourceProductionNo ?? "-"),
            ["SourceRemark"] = ("原料备注", () => b.SourceRemark ?? "-"),
            ["CurrentValidQty"] = ("有效原料支数", () => b.CurrentValidQty?.ToString() ?? "-"),
            ["CurrentValidWeight"] = ("有效原料(kg)", () => b.CurrentValidWeight?.ToString("G29") ?? "-"),
        };
        return BuildFieldList(visibleCols, "Warehouse", map);
    }

    private static List<FieldEntry> GetWorkOrderFields(ProductionBatch b, List<ProcessCardColumnDef> visibleCols)
    {
        var map = new Dictionary<string, (string Label, Func<string> Value)>
        {
            ["WorkOrderNo"] = ("工单号", () => b.WorkOrderNo),
            ["SalesOrderNo"] = ("源订单号", () => b.SalesOrderNo),
            ["SignDate"] = ("签订日期", () => FormatDate(b.SignDate)),
            ["Salesman"] = ("业务员", () => b.Salesman),
            ["CustomerShortName"] = ("客户简称", () => b.CustomerShortName ?? "-"),
            ["DeliveryDate"] = ("交货日期", () => FormatDate(b.DeliveryDate)),
            ["DelayPenalty"] = ("延期罚款", () => b.DelayPenalty ? "是" : "否"),
            ["MaterialName"] = ("物料名称", () => Enum.TryParse<PipeManufacturingType>(b.MaterialName, out var pmt) ? EnumHelper.GetDisplayName(pmt) : (b.MaterialName ?? "-")),
            ["SettlementMethod"] = ("结算方式", () => Enum.TryParse<SettlementMethod>(b.SettlementMethod, out var sm) ? EnumHelper.GetDisplayName(sm) : (b.SettlementMethod ?? "-")),
            ["StandardCode"] = ("标准编码", () => b.StandardCode),
            ["DeliveryState"] = ("交货状态", () => Enum.TryParse<DeliveryState>(b.DeliveryState, out var ds) ? EnumHelper.GetDisplayName(ds) : (b.DeliveryState ?? "-")),
            ["DeliveryStateAppendix"] = ("交态附录", () => b.DeliveryStateAppendix ?? "-"),
            ["StandardGrade"] = ("标准牌号", () => b.StandardGrade ?? "-"),
            ["PlantGrade"] = ("工厂牌号", () => b.PlantGrade),
            ["Specification"] = ("规格", () => b.Specification),
            ["LengthStatus"] = ("长度状态", () => Enum.TryParse<LengthStatus>(b.LengthStatus, out var ls) ? EnumHelper.GetDisplayName(ls) : (b.LengthStatus ?? "-")),
            ["MinLength"] = ("最小长度(mm)", () => b.MinLength?.ToString("G29") ?? "-"),
            ["MaxLength"] = ("最大长度(mm)", () => b.MaxLength?.ToString("G29") ?? "-"),
            ["TotalQuantity"] = ("总支数", () => $"{b.TotalQuantity} 支"),
            ["TotalMeters"] = ("总米数(m)", () => b.TotalMeters.ToString("G29")),
            ["TotalWeight"] = ("总重量(kg)", () => b.TotalWeight.ToString("G29")),
            ["TotalItemCount"] = ("总项次数", () => b.TotalItemCount.ToString()),
            ["ItemDetails"] = ("明细", () => b.ItemDetails ?? "-"),
        };
        return BuildFieldList(visibleCols, "WorkOrder", map);
    }

    /// <summary>
    /// 技术要求区块字段：数据源为批次自身的技术要求快照（开卡时从订单技术要求 ProductRequirement 复制）。
    /// 非工单批次（无源订单号）返回空列表 → 整个区块不渲染。
    /// </summary>
    private static List<FieldEntry> GetTechRequirementFields(ProductionBatch b, List<ProcessCardColumnDef> visibleCols)
    {
        if (string.IsNullOrWhiteSpace(b.SalesOrderNo)) return new List<FieldEntry>();

        var map = new Dictionary<string, (string Label, Func<string> Value)>
        {
            // === 表检 ===
            ["OuterDiameterNegative"] = ("外径下差", () => b.OuterDiameterNegative.ToString("G29")),
            ["OuterDiameterPositive"] = ("外径上差", () => b.OuterDiameterPositive.ToString("G29")),
            ["WallThicknessNegative"] = ("壁厚下差", () => b.WallThicknessNegative.ToString("G29")),
            ["WallThicknessPositive"] = ("壁厚上差", () => b.WallThicknessPositive.ToString("G29")),
            ["SurfaceQuality"] = ("表面质量", () => b.SurfaceQuality ?? "-"),
            ["LengthDeviation"] = ("长度偏差", () => b.LengthDeviation ?? "-"),
            ["Straightness"] = ("直线度", () => b.Straightness ?? "-"),
            ["Ovality"] = ("椭圆度", () => b.Ovality ?? "-"),
            ["Roughness"] = ("粗糙度", () => b.Roughness ?? "-"),
            ["PipeCap"] = ("管帽", () => b.PipeCap ?? "-"),
            // === 成品检验 ===
            ["PmiInspection"] = ("PMI检验", () => EnumHelper.GetDisplayName(b.PmiInspection)),
            ["SurfaceInspection"] = ("表检", () => EnumHelper.GetDisplayName(b.SurfaceInspection)),
            ["Endoscopy"] = ("内窥", () => EnumHelper.GetDisplayName(b.Endoscopy)),
            ["HydrostaticTest"] = ("液压检验", () => EnumHelper.GetDisplayName(b.HydrostaticTest)),
            ["UnderwaterPressure"] = ("水下气压", () => EnumHelper.GetDisplayName(b.UnderwaterPressure)),
            ["EddyCurrent"] = ("涡流探伤", () => EnumHelper.GetDisplayName(b.EddyCurrent)),
            ["UltrasonicTest"] = ("超声波检验", () => EnumHelper.GetDisplayName(b.UltrasonicTest)),
            ["PortColoring"] = ("渗透", () => EnumHelper.GetDisplayName(b.PortColoring)),
            // 射线探伤仅属焊管范畴，生产批次层无该字段（订单/工单/产品标准层保留）
            // === 技术要求 ===
            ["PrintingContent"] = ("喷印内容", () => b.PrintingContent ?? "-"),
            ["ColorMarkRequirement"] = ("色标要求", () => b.ColorMarkRequirement ?? "-"),
            ["OtherRequirement"] = ("其他要求", () => b.OtherRequirement ?? "-"),
        };
        return BuildFieldList(visibleCols, "TechReq", map);
    }

    private static List<(string Key, string Label, int ColumnIndex, int ColumnWeight)> GetProcessGroupColumns(List<ProcessCardColumnDef> visibleCols)
    {
        return visibleCols
            .Where(c => c.BlockKey == "ProcessGroup")
            .OrderBy(c => c.ColumnIndex)
            .Select(c => (c.Key, c.Label, c.ColumnIndex, c.ColumnWeight))
            .ToList();
    }

    private static string GetProcessGroupFieldValue(ProcessGroup g, string key, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        return key switch
        {
            "ProcessName" => ProcessDisplayText(g.ProcessName, processNameMap),
            "ManufacturingSpec" => g.ManufacturingSpec ?? "",
            "OuterDiameterTolerance" => g.OuterDiameterTolerance ?? "",
            "WallThicknessTolerance" => g.WallThicknessTolerance ?? "",
            "ManufacturingLength" => g.ManufacturingLength ?? "",
            "CuttingTreatment" => g.CuttingTreatment?.ToString("G29") ?? "",
            "InnerDieSpec" => g.InnerDieSpec ?? "",
            "HeatTreatmentTemp" => g.HeatTreatmentTemp ?? "",
            "HeatTreatmentSoak" => g.HeatTreatmentSoak ?? "",
            "Remark" => g.Remark ?? "",
            "ColdRolling" => g.ColdRolling?.ToString() ?? "",
            "OilPipeCut" => g.OilPipeCut?.ToString() ?? "",
            "Degrease" => g.Degrease?.ToString() ?? "",
            "EmulsionWash" => g.EmulsionWash?.ToString() ?? "",
            "UltrasonicWash" => g.UltrasonicWash?.ToString() ?? "",
            "ClothPolish" => g.ClothPolish?.ToString() ?? "",
            "BrightAnnealing" => g.BrightAnnealing?.ToString() ?? "",
            "Solution" => g.Solution?.ToString() ?? "",
            "Straighten" => g.Straighten?.ToString() ?? "",
            "CutToLength" => g.CutToLength?.ToString() ?? "",
            "ThicknessMeasure" => g.ThicknessMeasure?.ToString() ?? "",
            "Pickle" => g.Pickle?.ToString() ?? "",
            "OuterPolish" => g.OuterPolish?.ToString() ?? "",
            "InnerPolish" => g.InnerPolish?.ToString() ?? "",
            "InnerGrinding" => g.InnerGrinding?.ToString() ?? "",
            "OuterSpotGrinding" => g.OuterSpotGrinding?.ToString() ?? "",
            "SandBlasting" => g.SandBlasting?.ToString() ?? "",
            "ShotBlasting" => g.ShotBlasting?.ToString() ?? "",
            "Inspection" => g.Inspection?.ToString() ?? "",
            "WeldingHead" => g.WeldingHead?.ToString() ?? "",
            "Welding" => g.Welding?.ToString() ?? "",
            "Lubrication" => g.Lubrication?.ToString() ?? "",
            "Packing" => g.Packing?.ToString() ?? "",
            "Warehouse" => g.Warehouse?.ToString() ?? "",
            "Extra1" => g.Extra1?.ToString() ?? "",
            "Extra2" => g.Extra2?.ToString() ?? "",
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            "ColdDraw" => g.ColdDraw?.ToString() ?? "",
            "EndCutting" => g.EndCutting?.ToString() ?? "",
            "InspectionSpare1" => g.InspectionSpare1?.ToString() ?? "",
            "InspectionSpare2" => g.InspectionSpare2?.ToString() ?? "",
            "Chamfering" => g.Chamfering?.ToString() ?? "",
            "OtherDeformation" => g.OtherDeformation?.ToString() ?? "",
            // 检验项（「表检」由 Inspection 键承载）
            "PMIInspection" => g.PMIInspection?.ToString() ?? "",
            "Endoscopy" => g.Endoscopy?.ToString() ?? "",
            "HydrostaticPressure" => g.HydrostaticPressure?.ToString() ?? "",
            "UnderwaterPneumatic" => g.UnderwaterPneumatic?.ToString() ?? "",
            "EddyCurrent" => g.EddyCurrent?.ToString() ?? "",
            "Ultrasonic" => g.Ultrasonic?.ToString() ?? "",
            "PortColoring" => g.PortColoring?.ToString() ?? "",
            _ => ""
        };
    }

    // ========== 辅助 ==========

    /// <summary>
    /// 版式配置数字解析：style 中缺项或非法值回退默认（字号非法不阻断打印），
    /// 配置源为 ProcessCardStyleDefinition 配置表（格式设置面板「打印版式」Tab）。
    /// </summary>
    private static float GetStyleFloat(IReadOnlyDictionary<string, string>? style, string key, float defaultValue)
        => style != null && style.TryGetValue(key, out var v) && float.TryParse(v, out var f) ? f : defaultValue;

    /// <summary>版式配置字符串取值：style 中缺项或空白值回退默认（字体族）</summary>
    private static string GetStyleString(IReadOnlyDictionary<string, string>? style, string key, string defaultValue)
        => style != null && style.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : defaultValue;

    /// <summary>
    /// 日期格式化：null 或默认值(0001-01-01)显示为空字符串，防止无效日期视觉污染；
    /// 其余按指定格式输出。
    /// </summary>
    private static string FormatDate(DateTime? value, string format = "yyyy-MM-dd")
        => value == null || value.Value == default(DateTime) ? string.Empty : value.Value.ToString(format);

    /// <summary>同 <see cref="FormatDate(DateTime?, string)"/>，支持 DateTimeOffset（如 CreatedTime）</summary>
    private static string FormatDate(DateTimeOffset? value, string format = "yyyy-MM-dd")
        => value == null || value.Value == default(DateTimeOffset) ? string.Empty : value.Value.ToString(format);

    /// <summary>区块字段布局条目：显示名/取值 + 所属行/列顺序/列权重（打印时按配置动态排版）</summary>
    private readonly record struct FieldEntry(string Label, string Value, int RowIndex, int ColumnIndex, int ColumnWeight);

    /// <summary>
    /// 按可见列定义构建字段列表：显示名取列定义 Label（配置表可改中文），行/列顺序/权重取列定义，
    /// 列顺序按 ColumnIndex 升序（稳定排序保留同序原始顺序）。
    /// </summary>
    private static List<FieldEntry> BuildFieldList(
        List<ProcessCardColumnDef> visibleCols,
        string blockKey,
        Dictionary<string, (string Label, Func<string> Value)> fieldMap)
    {
        var result = new List<FieldEntry>();
        foreach (var col in visibleCols
            .Where(c => c.BlockKey == blockKey)
            .OrderBy(c => c.ColumnIndex))
        {
            if (fieldMap.TryGetValue(col.Key, out var entry))
                result.Add(new FieldEntry(col.Label, entry.Value(), col.RowIndex, col.ColumnIndex, col.ColumnWeight));
        }
        return result;
    }

    /// <summary>
    /// 工段 Key → 中文：配置表 map 优先，兜底 SectionKeys 规范中文（未知值原样返回）。
    /// </summary>
    private static string? SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName);
    }

    /// <summary>
    /// 生产模式 Key → 中文：配置表 map 优先，兜底 ProcessKeys 规范中文（未知值原样返回）。
    /// </summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

}
