using MES.Core.Constants;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MES.Services.Printing;

/// <summary>
/// 检验记录打印（2026-10-18 由过程检验 + 成品检验合并）。
/// 列表式批量打印走 <see cref="TablePrintHelper"/>；单据式打印按记录类型分支渲染
/// （过程检验：工段/生产模式/执行序号/制造规格/产类；成品检验：定尺/专用参数）。
/// </summary>
public static class QualityInspectionRecordPrintHelper
{
    private static readonly Dictionary<string, Func<object?, string>> ValueResolvers = new()
    {
        ["SectionName"] = v => SectionNameText(v?.ToString()),
        // 产类存英文 Key（RoughTube/InProgress/Finished）→ 打印显示中文
        ["ProductStatus"] = v => ProductStatuses.ToChinese(v?.ToString()) ?? "",
        // ProcessName 需按调用方传入的配置表映射解析（见 GenerateBatchPdf），此处不注册静态项
        ["ProductionType"] = v => v is string s && !string.IsNullOrEmpty(s) && Enum.TryParse<ProductionType>(s, true, out var pt) ? EnumHelper.GetDisplayName(pt) : (v?.ToString() ?? ""),
        ["DataSource"] = v => StringEnumDisplayHelper.GetDataSourceText(v?.ToString()),
        ["LengthStatus"] = v => v is string s && !string.IsNullOrEmpty(s) && Enum.TryParse<LengthStatus>(s, true, out var ls) ? EnumHelper.GetDisplayName(ls) : (v?.ToString() ?? ""),
        ["DeliveryState"] = v => v is string s && !string.IsNullOrEmpty(s) && Enum.TryParse<DeliveryState>(s, true, out var ds) ? EnumHelper.GetDisplayName(ds) : (v?.ToString() ?? "")
    };

    /// <summary>
    /// 列表式批量打印。processNameMap = 生产模式 Key→配置表 ProcessName 映射（ProcessDefinitions），
    /// 用于「生产模式」列显示配置表名称（如 ColdRoll50 → LG50），未传则回退规范中文。
    /// </summary>
    public static byte[] GenerateBatchPdf(
        List<QualityInspectionRecordDto> items,
        List<PrintColumnDef> columns,
        IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        var resolvers = new Dictionary<string, Func<object?, string>>(ValueResolvers, StringComparer.Ordinal)
        {
            ["ProcessName"] = v => ProcessDisplayText(v?.ToString(), processNameMap)
        };
        return TablePrintHelper.GeneratePdf("检验记录列表", items, columns, resolvers);
    }

    // ============================================================
    // 单据式打印（A4 竖版，每条记录一页，含检验照片）
    // ============================================================

    /// <summary>照片（磁盘原图字节 + 原始文件名），由调用方读取后传入</summary>
    public sealed class PrintImage
    {
        public string FileName { get; init; } = "";
        public byte[] Data { get; init; } = Array.Empty<byte>();
    }

    /// <summary>
    /// 单张照片占位高度（pt）。2026-09-12 二次拍板「单列 + 每页 2 张」（原每行 2 张 / 200pt）：
    /// 照片单列铺满页宽，高度 290pt 时 A4 竖版正文（≈709pt）恰好容纳「归属行 + 2 张」（≈2×(290+27)+33），
    /// 第 3 张自动续页。⚠️ 照片实际尺寸只由高度决定（FitArea 等比缩放，宽度受高度约束），
    /// 故「放大照片」的唯一手段是加大高度，而高度上限由每页张数决定。
    /// </summary>
    private const float ImageBoxHeight = 290f;

    // 紧凑排版档（2026-09-12 拍板）：成检字段区含探伤参数时多达 24 行，压缩字号/行高确保「字段页」恒为单页，
    // 照片统一另起第 2 页（见 ComposeImages）。
    private const float FieldFontSize = 8f;
    private const float SectionTitleFontSize = 10f;
    private const float SectionTitlePaddingTop = 6f;
    private const float SectionTitlePaddingVertical = 3f;
    private const float CellPaddingVertical = 2f;

    /// <summary>
    /// 生成「检验记录」单据式 PDF：A4 竖版，每条记录独立成页（有照片时该记录额外占照片页）。
    /// 过程检验记录渲染工段/生产模式/执行序号/制造规格/产类；
    /// 成品检验记录渲染定尺信息与专用参数区（表检-尺寸偏差 / 水压·水下气压 / 涡流·超声波）。
    /// </summary>
    public static byte[] GeneratePagePdf(
        IReadOnlyList<QualityInspectionRecord> records,
        IReadOnlyDictionary<int, IReadOnlyList<PrintImage>>? imagesByRecord = null,
        IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Portrait());
                page.Margin(40);
                page.DefaultTextStyle(x => x.FontSize(10).FontFamily("SimSun"));

                page.Header().Element(ComposeDocHeader);
                page.Content().Element(c => ComposeDocContent(c, records, imagesByRecord, processNameMap));
                page.Footer().Element(ComposeDocFooter);
            });
        }).GeneratePdf();
    }

    private static void ComposeDocHeader(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(5).AlignCenter().Text("检 验 记 录")
                .FontSize(20).Bold().FontColor(Colors.Blue.Darken3);
        });
    }

    private static void ComposeDocFooter(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().PaddingVertical(4)
                .LineHorizontal(1).LineColor(Colors.Black);
            col.Item().PaddingTop(5).Row(row =>
            {
                row.RelativeItem().Text($"打印日期：{DateTime.Now:yyyy-MM-dd HH:mm}").FontSize(8);
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.Span("第 ").FontSize(8);
                    t.CurrentPageNumber().FontSize(8);
                    t.Span(" 页 / 共 ").FontSize(8);
                    t.TotalPages().FontSize(8);
                    t.Span(" 页").FontSize(8);
                });
            });
        });
    }

    private static void ComposeDocContent(
        IContainer container,
        IReadOnlyList<QualityInspectionRecord> records,
        IReadOnlyDictionary<int, IReadOnlyList<PrintImage>>? imagesByRecord,
        IReadOnlyDictionary<string, string>? processNameMap)
    {
        container.Column(col =>
        {
            for (var i = 0; i < records.Count; i++)
            {
                ComposeRecord(col, records[i], imagesByRecord, processNameMap);
                if (i < records.Count - 1) col.Item().PageBreak();
            }
        });
    }

    /// <summary>
    /// 过程检验 / 成品检验由所属生产模式行判定（与全仓唯一口径 <see cref="InspectionRecordFilters"/> 一致）。
    /// ⚠️ 不能只看「是不是表检」：内窥 / 水压等检验项同样可能挂在过程生产模式行上。
    /// </summary>
    private static bool IsProcessRecord(QualityInspectionRecord n)
        => InspectionRecordFilters.IsProcess(n.ProcessName);

    private static void ComposeRecord(
        ColumnDescriptor col,
        QualityInspectionRecord n,
        IReadOnlyDictionary<int, IReadOnlyList<PrintImage>>? imagesByRecord,
        IReadOnlyDictionary<string, string>? processNameMap)
    {
        var isProcess = IsProcessRecord(n);
        var recordNo = $"编号: {(isProcess ? "GCJY" : "CPJY")}-{n.Id:D4}";

        // 记录编号 + 类型
        col.Item().PaddingTop(4).Row(row =>
        {
            row.RelativeItem().AlignLeft().Text(recordNo).FontSize(11).Bold();
            row.RelativeItem().AlignRight()
                .Text(isProcess
                    ? SectionNameText(n.SectionName)
                    : InspectionTypeText(n.ProcessName))
                .FontSize(11).Bold().FontColor(Colors.Blue.Darken2);
        });

        // G1 检验信息
        ComposeSection(col, "G1 检验信息", "1565c0", "e3f2fd", table =>
        {
            AppendFieldRow(table, "生产批号", n.ProductionBatchNo ?? "",
                isProcess ? "工段" : "检验项目", SectionNameText(n.SectionName));
            AppendFieldRow(table, "检验日期", n.InspectionDate.ToString("yyyy-MM-dd"),
                "班次", n.Shift.HasValue ? EnumHelper.GetDisplayName(n.Shift.Value) : "");
            if (isProcess)
            {
                AppendFieldRow(table, "生产模式", ProcessDisplayText(n.ProcessName, processNameMap),
                    "执行序号", n.SequenceNumber.ToString());
            }
            // 2026-11-03：制造规格 / 产类 过程检验与成品检验一律输出（成品检验自本日起由服务端填充，
            // 见 QualityInspectionRecordService.CreateAsync / BatchCreateAsync / UpdateAsync）
            AppendFieldRow(table, "制造规格", n.ManufacturingSpec ?? "",
                "产类", ProductStatuses.ToChinese(n.ProductStatus) ?? "");
            AppendFieldRow(table, "检验员", OperatorNameHelper.ToNamesOnly(n.Inspector), "", "");
            AppendFieldRow(table, "数据来源", StringEnumDisplayHelper.GetDataSourceText(n.DataSource), "", "");
        });

        // G2 长度信息：定尺标记全生产模式通用；过程检验仅在有定尺长度时输出（2026-11-13）
        if (!isProcess || n.IsFixedLength || !string.IsNullOrWhiteSpace(n.FixedLength))
        {
            ComposeSection(col, "G2 长度信息", "00695c", "e0f2f1", table =>
            {
                AppendFieldRow(table, "定尺", n.IsFixedLength ? "是" : "否",
                    "定尺长度", n.FixedLength ?? "");
            });
        }

        // G3 检验数量
        ComposeSection(col, "G3 检验数量", "4527a0", "ede7f6", table =>
        {
            AppendFieldRow(table, "检验支数", n.Quantity?.ToString("G29") ?? "",
                "检验重量(kg)", n.Weight?.ToString("G29") ?? "");
            AppendFieldRow(table, "流转支数", n.QualifiedQuantity?.ToString("G29") ?? "", "", "");
        });

        // G4 不合格状况
        ComposeSection(col, "G4 不合格状况", "c62828", "ffebee", table =>
        {
            AppendFieldRow(table, "让步支数", n.ConcessionQuantity?.ToString("G29") ?? "",
                "严重次品支", n.DefectTotalQuantity?.ToString("G29") ?? "");
            AppendFieldSpan(table, "让步说明", n.ConcessionDescription ?? "");
            AppendFieldSpan(table, "次品情况描述", n.DefectDescription ?? "");
        });

        // G5 备注
        ComposeSection(col, "G5 备注", "455a64", "eceff1", table =>
        {
            AppendFieldSpan(table, "备注", n.Remark ?? "");
        });

        // G6 专用参数（成品检验按检验项目条件渲染）
        if (!isProcess) ComposeItemSpecificSection(col, n);

        // 审计（留在字段页末尾）
        col.Item().PaddingTop(6).PaddingBottom(4)
            .AlignCenter().Text(t =>
            {
                t.Span($"创建时间: {n.CreatedTime.LocalDateTime:yyyy-MM-dd HH:mm} | 更新时间: {n.UpdatedTime.LocalDateTime:yyyy-MM-dd HH:mm}")
                    .FontSize(8).FontColor(Colors.Grey.Darken2);
            });

        // 检验照片（统一另起第 2 页，不挤压字段页版式）
        if (imagesByRecord != null && imagesByRecord.TryGetValue(n.Id, out var images))
            ComposeImages(col, recordNo, "检验照片", images);
    }

    /// <summary>
    /// 专用参数区（仅成品检验）：按检验项目实际使用的字段渲染，其余项目整区省略。
    /// 与扫码报工表单的字段可见性条件保持一致。
    /// </summary>
    private static void ComposeItemSpecificSection(ColumnDescriptor col, QualityInspectionRecord n)
    {
        var itemKey = InspectionItemDefs.ToSectionKey(n.SectionName);
        if (itemKey == null) return;

        switch (itemKey)
        {
            // 2026-10-18：「尺寸」已并入「表检」，尺寸偏差范围随表检记录打印
            case SectionKeys.Inspection:
                ComposeSection(col, "G6 尺寸偏差范围", "f57c00", "fff8e1", table =>
                {
                    AppendFieldRow(table, "外径范围", n.OuterDiameterRange ?? "",
                        "壁厚范围", n.WallThicknessRange ?? "");
                });
                break;

            case SectionKeys.HydrostaticPressure:
            case SectionKeys.UnderwaterPneumatic:
                ComposeSection(col, "G6 压力参数", "f57c00", "fff8e1", table =>
                {
                    AppendFieldRow(table, "压力(Mpa)", n.Pressure?.ToString("G29") ?? "",
                        "保压时间(s)", n.HoldTime?.ToString("G29") ?? "");
                });
                break;

            // 2026-11-01：涡流/超声波的 14 项技术参数已迁至「无损检验报告」，检验记录页不再渲染
        }
    }

    /// <summary>
    /// 照片页：强制另起一页，页首归属行（编号 + 区名 + 张数），照片单列铺排（每页 2 张，超出自动续页）；
    /// 无照片时整页省略（不产生空白页）。
    /// </summary>
    private static void ComposeImages(ColumnDescriptor col, string ownerLabel, string title, IReadOnlyList<PrintImage> images)
    {
        if (images.Count == 0) return;

        col.Item().PageBreak();

        col.Item().PaddingTop(SectionTitlePaddingTop).BorderLeft(4f).BorderColor(Color.FromHex("5c6bc0"))
            .Background(Color.FromHex("e8eaf6"))
            .PaddingVertical(SectionTitlePaddingVertical).PaddingHorizontal(8)
            .Row(row =>
            {
                row.RelativeItem().Text(ownerLabel).FontSize(SectionTitleFontSize).Bold();
                row.RelativeItem().AlignRight().Text($"{title}（{images.Count} 张）")
                    .FontSize(FieldFontSize).FontColor(Colors.Grey.Darken2);
            });

        col.Item().PaddingTop(4).Table(table =>
        {
            table.ColumnsDefinition(c => c.RelativeColumn());

            foreach (var img in images)
            {
                table.Cell().Element(CellStyle).Padding(4).Column(cell =>
                {
                    cell.Item().Height(ImageBoxHeight).AlignMiddle().AlignCenter()
                        .Image(img.Data).FitArea();
                    cell.Item().PaddingTop(2).AlignCenter()
                        .Text(img.FileName).FontSize(7).FontColor(Colors.Grey.Darken2);
                });
            }
        });
    }

    private static void ComposeSection(ColumnDescriptor col, string title, string borderColor, string bgColor, Action<TableDescriptor> buildFields)
    {
        ComposeSectionTitle(col, title, borderColor, bgColor);

        col.Item().Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(90);
                c.RelativeColumn();
                c.ConstantColumn(90);
                c.RelativeColumn();
            });

            buildFields(table);
        });
    }

    private static void ComposeSectionTitle(ColumnDescriptor col, string title, string borderColor, string bgColor)
    {
        col.Item().PaddingTop(SectionTitlePaddingTop).BorderLeft(4f).BorderColor(Color.FromHex(borderColor))
            .Background(Color.FromHex(bgColor))
            .PaddingVertical(SectionTitlePaddingVertical).PaddingHorizontal(8)
            .Text(title).FontSize(SectionTitleFontSize).Bold();
    }

    private static void AppendFieldRow(TableDescriptor table, string label1, string value1, string label2, string value2)
    {
        table.Cell().Element(CellStyle).Background(Colors.Grey.Lighten4).Text(label1).FontSize(FieldFontSize);
        table.Cell().Element(CellStyle).Text(value1).FontSize(FieldFontSize);
        table.Cell().Element(CellStyle).Background(Colors.Grey.Lighten4).Text(label2).FontSize(FieldFontSize);
        table.Cell().Element(CellStyle).Text(value2).FontSize(FieldFontSize);
    }

    private static void AppendFieldSpan(TableDescriptor table, string label, string value)
    {
        table.Cell().Element(CellStyle).Background(Colors.Grey.Lighten4).Text(label).FontSize(FieldFontSize);
        table.Cell().ColumnSpan(3).Element(CellStyle).Text(value).FontSize(FieldFontSize);
    }

    private static IContainer CellStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .PaddingVertical(CellPaddingVertical).PaddingHorizontal(6)
            .AlignMiddle();
    }

    /// <summary>工段名中文显示（过程检验=表检；成品检验=检验工段显示名）</summary>
    private static string SectionNameText(string? sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName)) return "";
        return SectionKeys.ToChinese(InspectionItemDefs.ToSectionKey(sectionName)) ?? sectionName;
    }

    /// <summary>成检类型（由生产模式名称推导）→ 中文显示名
    /// ⚠️ 2026-11-01：「预检」已删除 → 非「成检」生产模式返回空串</summary>
    private static string InspectionTypeText(string? processName)
        => InspectionModeHelper.IsFinalInspectionMode(processName)
            ? EnumHelper.GetDisplayName(InspectionStage.FormalInspection)
            : "";

    /// <summary>生产模式 Key → 显示名：配置表 map 优先，兜底 ProcessKeys 规范中文（未知值原样返回）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }
}
