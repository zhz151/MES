using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Core.Helpers;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Services.Printing;

/// <summary>
/// 工单详情 PDF 打印模板（QuestPDF）
/// 卡片式布局，A4 纵向
/// </summary>
public static class WorkOrderPrintHelper
{
    public static byte[] GeneratePdf(WoEntity entity)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(35);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("SimSun"));

                page.Header().Element(h => ComposeHeader(h, entity));
                page.Content().Element(c => ComposeContent(c, entity));
                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <summary>
    /// 按订单号批量打印所有工单（每个订单一个 Page 容器，卡片流式自动分页）
    /// </summary>
    public static byte[] GenerateBatchPdf(string salesOrderNo, List<WoEntity> workOrders)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(35);
                page.DefaultTextStyle(x => x.FontSize(9).FontFamily("SimSun"));

                page.Header().Element(h => ComposeBatchHeader(h, salesOrderNo));
                page.Content().Element(c => ComposeBatchContent(c, workOrders));
                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    /// <summary>
    /// 多订单批量打印（按订单分组，每组一个 Page 容器，卡片流式自动分页）
    /// </summary>
    public static byte[] GenerateMultiBatchPdf(List<WoEntity> workOrders)
    {
        return Document.Create(container =>
        {
            var orderGroups = workOrders
                .GroupBy(wo => wo.SalesOrderNo)
                .OrderBy(g => g.Key);

            foreach (var group in orderGroups)
            {
                var list = group.ToList();
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(35);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("SimSun"));

                    page.Header().Element(h => ComposeBatchHeader(h, group.Key));
                    page.Content().Element(c => ComposeBatchContent(c, list));
                    page.Footer().Element(ComposeFooter);
                });
            }
        }).GeneratePdf();
    }

    // ========== 页眉 ==========

    private static void ComposeHeader(IContainer container, WoEntity entity)
    {
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().AlignLeft().Text(PrintTitleResolver.Resolve("工单详情卡"))
                    .FontSize(16).Bold();
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.Span("工单号：").Bold().FontSize(10);
                    t.Span(entity.WorkOrderNo).FontSize(10);
                });
            });

            col.Item().PaddingVertical(4)
                .LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    // ========== 页脚 ==========

    private static void ComposeFooter(IContainer container)
        => PrintFooterHelper.Compose(container, 8f, Colors.Grey.Lighten1, 3f, 4f);

    // ========== 批量打印页眉 ==========

    private static void ComposeBatchHeader(IContainer container, string salesOrderNo)
    {
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().AlignLeft().Text(PrintTitleResolver.Resolve("工单详情卡"))
                    .FontSize(16).Bold();
                row.RelativeItem().AlignRight().Text(t =>
                {
                    t.Span("源订单号：").Bold().FontSize(10);
                    t.Span(salesOrderNo).FontSize(10);
                });
            });

            col.Item().PaddingVertical(4)
                .LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    // ========== 内容 ==========

    private static void ComposeContent(IContainer container, WoEntity entity)
    {
        ComposeWorkOrderCard(container, entity);
    }

    /// <summary>
    /// 单个工单卡片内容（3组数据，不含页眉页脚）
    /// </summary>
    private static void ComposeWorkOrderCard(IContainer container, WoEntity entity)
    {
        container.Column(col =>
        {
            // 工单头部（工单号）
            col.Item().PaddingBottom(3).Row(row =>
            {
                row.RelativeItem().Text(t =>
                {
                    t.Span("工单号：").Bold().FontSize(10);
                    t.Span(entity.WorkOrderNo).FontSize(10);
                });
            });

            // 第1组：基本信息
            col.Item().Element(c => ComposeGroupTitle(c, "基本信息"));
            col.Item().PaddingBottom(4).Element(c => ComposeFieldGrid(c, GetGroup1Fields(entity)));

            col.Item().PaddingVertical(2)
                .LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);

            // 第2组：工艺参数+汇总
            col.Item().PaddingTop(2).Element(c => ComposeGroupTitle(c, "工艺参数与汇总"));
            col.Item().PaddingBottom(4).Element(c => ComposeFieldGrid(c, GetGroup2Fields(entity)));

            col.Item().PaddingVertical(2)
                .LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);

            // 第3组：项次+明细（明细整行跨列，避免多行明细折行过多）
            col.Item().PaddingTop(2).Element(c => ComposeGroupTitle(c, "项次与明细"));
            col.Item().Element(c => ComposeItemDetailGrid(c, entity));
        });
    }

    /// <summary>
    /// 批量打印内容：遍历工单列表，逐个渲染卡片（卡片整体不拆分页），工单间用分隔线
    /// </summary>
    private static void ComposeBatchContent(IContainer container, List<WoEntity> workOrders)
    {
        container.Column(col =>
        {
            for (int i = 0; i < workOrders.Count; i++)
            {
                var entity = workOrders[i];
                var withSeparator = i > 0;

                // ShowEntire：整张卡片（含分隔线）放不下时整体移到下一页，不跨页撕裂
                col.Item().ShowEntire().Column(card =>
                {
                    if (withSeparator)
                    {
                        card.Item().PaddingVertical(5)
                            .LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
                    }

                    card.Item().Element(c => ComposeWorkOrderCard(c, entity));
                });
            }
        });
    }

    /// <summary>
    /// 项次与明细组：总项次数半宽 + 明细整行跨 2 列
    /// </summary>
    private static void ComposeItemDetailGrid(IContainer container, WoEntity entity)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.RelativeColumn();
            });

            table.Cell().Element(CellStyle).Text(t =>
            {
                t.Span("总项次数：").Bold().FontSize(10);
                t.Span(entity.TotalItemCount.ToString()).FontSize(10);
            });
            table.Cell().Element(EmptyCellStyle);

            table.Cell().ColumnSpan(2).Element(CellStyle).Text(t =>
            {
                t.Span("明细：").Bold().FontSize(10);
                t.Span(entity.ItemDetails ?? "-").FontSize(10);
            });
        });
    }

    private static void ComposeGroupTitle(IContainer container, string title)
    {
        container.Background(Colors.Grey.Lighten4)
            .PaddingVertical(3).PaddingHorizontal(6)
            .Text(title).FontSize(9).Bold().FontColor(Colors.Grey.Darken3);
    }

    /// <summary>
    /// 以网格形式展示标签-值对，每行2列
    /// </summary>
    private static void ComposeFieldGrid(IContainer container, List<(string Label, string Value)> fields)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.RelativeColumn();
            });

            for (int i = 0; i < fields.Count; i++)
            {
                var (label, value) = fields[i];
                table.Cell().Element(CellStyle).Text(t =>
                {
                    t.Span(label + "：").Bold().FontSize(10);
                    t.Span(value).FontSize(10);
                });
            }

            // 如果字段数为奇数，补齐空单元格
            if (fields.Count % 2 != 0)
            {
                table.Cell().Element(EmptyCellStyle);
            }
        });
    }

    // ========== 数据分组 ==========

    private static List<(string Label, string Value)> GetGroup1Fields(WoEntity entity)
    {
        return new List<(string, string)>
        {
            ("工单号", entity.WorkOrderNo),
            ("源订单号", entity.SalesOrderNo),
            ("签订日期", entity.SignDate.ToString("yyyy-MM-dd")),
            ("业务员", entity.Salesman),
            ("最终用户", entity.CustomerShortName ?? "-"),
            ("交货日期", entity.DeliveryDate.ToString("yyyy-MM-dd")),
            ("延期罚款", entity.DelayPenalty ? "是" : "否"),
            ("物料名称", EnumHelper.GetDisplayName(entity.PipeManufacturingType)),
            ("结算方式", EnumHelper.GetDisplayName(entity.SettlementMethod)),
            ("标准编码", entity.StandardCode),
        };
    }

    private static List<(string Label, string Value)> GetGroup2Fields(WoEntity entity)
    {
        return new List<(string, string)>
        {
            ("交货状态", EnumHelper.GetDisplayName(entity.DeliveryState)),
            ("交态附录", string.IsNullOrWhiteSpace(entity.DeliveryStateAppendix) ? "-" : entity.DeliveryStateAppendix),
            ("标准牌号", string.IsNullOrWhiteSpace(entity.StandardGrade) ? "-" : entity.StandardGrade),
            ("工厂牌号", entity.PlantGrade),
            ("规格", FormatSpec(entity.Specification)),
            ("外径公差", $"-{entity.OuterDiameterNegative:G29}/+{entity.OuterDiameterPositive:G29}"),
            ("壁厚公差", $"-{entity.WallThicknessNegative:G29}/+{entity.WallThicknessPositive:G29}"),
            ("长度状态", EnumHelper.GetDisplayName(entity.LengthStatus)),
            ("最小长度", entity.MinLength.HasValue ? $"{entity.MinLength:G29} mm" : "-"),
            ("最大长度", entity.MaxLength.HasValue ? $"{entity.MaxLength:G29} mm" : "-"),
            ("总支数", $"{entity.TotalQuantity} 支"),
            ("总米数", $"{entity.TotalMeters:G29} m"),
            ("总重量", $"{entity.TotalWeight:G29} kg"),
            ("理论单支重", $"{CalculateUnitWeight(entity):G29} kg"),
        };
    }

    // ========== 单元格样式 ==========

    private static IContainer CellStyle(IContainer container)
    {
        return container.Border(0.3f).BorderColor(Colors.Grey.Lighten2)
            .PaddingVertical(4).PaddingHorizontal(6)
            .AlignMiddle();
    }

    private static IContainer EmptyCellStyle(IContainer container)
    {
        return container.Border(0.3f).BorderColor(Colors.Grey.Lighten2);
    }

    // ========== 辅助方法 ==========

    private static string FormatSpec(string specification)
    {
        if (string.IsNullOrEmpty(specification)) return "";
        var parts = specification.Split('*');
        if (parts.Length != 2) return specification;
        var od = decimal.TryParse(parts[0], out var odValue) ? odValue.ToString("G29") : parts[0];
        var wt = decimal.TryParse(parts[1], out var wtValue) ? wtValue.ToString("G29") : parts[1];
        return $"{od}*{wt}";
    }

    private static decimal? CalculateUnitWeight(WoEntity entity) =>
        PipeWeightCalculator.CalculateUnitWeight(
            entity.Specification,
            entity.OuterDiameterNegative,
            entity.OuterDiameterPositive,
            entity.WallThicknessNegative,
            entity.WallThicknessPositive,
            entity.LengthStatus,
            entity.MaxLength);
}
