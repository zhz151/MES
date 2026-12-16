using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 无损检验报告打印模板：
/// <list type="bullet">
/// <item><see cref="GenerateBatchPdf"/> = 列表式表格打印（保留原「打印选中」）；</item>
/// <item><see cref="GenerateReportPdf"/> = 单据式富布局打印（仿不合格报告「打印选中报告」）。</item>
/// </list>
/// </summary>
public static class NdtInspectionReportPrintHelper
{
    public static byte[] GenerateBatchPdf(List<NdtInspectionReportDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("无损检验报告", items, columns, null);
    }

    /// <summary>
    /// 生成无损检验报告（单据式）PDF：A4 竖版，每条记录独立成页。
    /// 标题随记录检验项目变化：涡流 →「无损检验报告-涡流探伤」、超声波 →「无损检验报告-超声波探伤」。
    /// 打印字段不含「工厂牌号」「产类」；「参数信息」按记录逐条跳过空值字段（整组全空则整区省略）。
    /// 页脚：打印日期 + 第 X 页 / 共 Y 页（同不合格报告）。
    /// </summary>
    public static byte[] GenerateReportPdf(List<NdtInspectionReportDto> items)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Portrait());
                page.Margin(40);
                page.DefaultTextStyle(x => x.FontSize(10).FontFamily("SimSun"));

                page.Content().Element(c => ComposeContent(c, items));
                page.Footer().Element(ComposeDocFooter);
            });
        }).GeneratePdf();
    }

    private static void ComposeDocFooter(IContainer container)
    {
        container.Column(col =>
        {
            col.Item().PaddingVertical(4)
                .LineHorizontal(1).LineColor(Colors.Black);
            col.Item().PaddingTop(5).Row(row =>
            {
                row.RelativeItem().Text($"打印日期：{DateTime.Now:yyyy-MM-dd}").FontSize(8);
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

    private static void ComposeContent(IContainer container, List<NdtInspectionReportDto> items)
    {
        container.Column(col =>
        {
            for (int i = 0; i < items.Count; i++)
            {
                ComposeReport(col, items[i]);
                if (i < items.Count - 1)
                    col.Item().PageBreak();
            }
        });
    }

    private static void ComposeReport(ColumnDescriptor col, NdtInspectionReportDto r)
    {
        // 标题随检验项目变化（每页各自标题，故不放全局 page.Header）
        col.Item().PaddingBottom(8).AlignCenter().Text(GetReportTitle(r.InspectionType))
            .FontSize(22).Bold().FontColor(Colors.Red.Darken3);

        // 基础信息
        ComposeSection(col, "基础信息", "1976d2", "e3f2fd", table =>
        {
            AppendFieldRow(table, "检验日期", FormatDate(r.InspectionDate), "检验项目", GetInspectionTypeText(r.InspectionType));
            AppendFieldRow(table, "检验员", OperatorNameHelper.ToNamesOnly(r.Inspector), "资格等级", r.QualificationLevel ?? "");
            AppendFieldRow(table, "产品标准", r.ProductStandard ?? "", "检验标准", r.InspectionStandard ?? "");
            AppendFieldSpan(table, "检验等级", r.InspectionGrade ?? "");
        });

        // 批次及检验结果（不打印 工厂牌号、产类）
        ComposeSection(col, "批次及检验结果", "f57c00", "fff8e1", table =>
        {
            AppendFieldRow(table, "生产批号", r.ProductionBatchNo ?? "", "关联工单号", r.WorkOrderNo ?? "");
            AppendFieldRow(table, "炉号", r.FurnaceNo ?? "", "标准牌号", r.StandardGrade ?? "");
            AppendFieldRow(table, "制造规格", r.ManufacturingSpec ?? "", "定尺", r.IsFixedLength ? "是" : "否");
            AppendFieldRow(table, "定尺长度", r.FixedLength ?? "", "检验支数", FormatInt(r.Quantity));
            AppendFieldRow(table, "合格支数", FormatInt(r.QualifiedQuantity), "次品支数", FormatInt(r.DefectTotalQuantity));
            AppendFieldSpan(table, "次品情况描述", r.DefectDescription ?? "");
        });

        // 参数信息：逐条记录跳过空值字段；全空时整区省略
        var paramFields = new List<(string Label, string? Value)>
        {
            ("检验仪器型号", r.InstrumentModel),
            ("检验方式", r.NdtMethod),
            ("标样尺寸", r.StandardSampleSize),
            ("标样人工缺陷", r.StandardSampleDefect),
            ("探头类型", r.ProbeType),
            ("耦合剂", r.Couplant),
            ("检测设备校准频率", r.CalibrationFrequency),
            ("检测频率", r.DetectionFrequency),
            ("检测灵敏度", r.DetectionSensitivity),
            ("检测相位", r.DetectionPhase),
            ("检测速度", r.DetectionSpeed),
        }.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();

        if (paramFields.Count > 0)
        {
            ComposeSection(col, "参数信息", "388e3c", "e8f5e9", table =>
            {
                for (int i = 0; i < paramFields.Count; i += 2)
                {
                    if (i + 1 < paramFields.Count)
                        AppendFieldRow(table, paramFields[i].Label, paramFields[i].Value!,
                            paramFields[i + 1].Label, paramFields[i + 1].Value!);
                    else
                        AppendFieldSpan(table, paramFields[i].Label, paramFields[i].Value!);
                }
            });
        }
    }

    private static void ComposeSection(ColumnDescriptor col, string title, string borderColor, string bgColor, Action<TableDescriptor> buildFields)
    {
        col.Item().PaddingTop(10);

        // 区块标题
        col.Item().BorderLeft(4f).BorderColor(Color.FromHex(borderColor))
            .Background(Color.FromHex(bgColor))
            .PaddingVertical(4).PaddingHorizontal(8)
            .Text(title).FontSize(11).Bold();

        // 字段表格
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

    private static void AppendFieldRow(TableDescriptor table, string label1, string value1, string label2, string value2)
    {
        table.Cell().Element(CellLabelStyle).Text(label1).FontSize(9);
        table.Cell().Element(CellValueStyle).Text(value1).FontSize(9);
        table.Cell().Element(CellLabelStyle).Text(label2).FontSize(9);
        table.Cell().Element(CellValueStyle).Text(value2).FontSize(9);
    }

    /// <summary>宽字段独立整行：标签占 1 列 + 值跨 3 列</summary>
    private static void AppendFieldSpan(TableDescriptor table, string label, string value)
    {
        table.Cell().Element(CellLabelStyle).Text(label).FontSize(9);
        table.Cell().ColumnSpan(3).Element(CellValueSpanStyle).Text(value).FontSize(9);
    }

    // ========== 样式 ==========

    private static IContainer CellLabelStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .Background(Colors.Grey.Lighten4)
            .PaddingVertical(3).PaddingHorizontal(6)
            .AlignMiddle();
    }

    private static IContainer CellValueStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .PaddingVertical(3).PaddingHorizontal(6)
            .AlignMiddle();
    }

    private static IContainer CellValueSpanStyle(IContainer container)
    {
        return container.Border(0.5f).BorderColor(Colors.Grey.Medium)
            .PaddingVertical(3).PaddingHorizontal(6)
            .AlignMiddle();
    }

    // ========== 格式化辅助 ==========

    /// <summary>标题：涡流 →「无损检验报告-涡流探伤」、超声波 →「无损检验报告-超声波探伤」</summary>
    private static string GetReportTitle(string? inspectionType)
    {
        if (string.Equals(inspectionType, nameof(SectionKeys.EddyCurrent), StringComparison.OrdinalIgnoreCase))
            return "无损检验报告-涡流探伤";
        if (string.Equals(inspectionType, nameof(SectionKeys.Ultrasonic), StringComparison.OrdinalIgnoreCase))
            return "无损检验报告-超声波探伤";
        return "无损检验报告";
    }

    private static string GetInspectionTypeText(string? inspectionType)
    {
        if (string.IsNullOrWhiteSpace(inspectionType)) return "";
        return SectionKeys.ToChinese(InspectionItemDefs.ToSectionKey(inspectionType)) ?? inspectionType;
    }

    private static string FormatDate(DateTime dt) => dt.ToString("yyyy-MM-dd");

    private static string FormatInt(int? value) => value?.ToString() ?? "";
}
