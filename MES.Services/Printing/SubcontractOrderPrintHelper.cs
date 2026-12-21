using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 委外穿孔单 PDF 打印模板（QuestPDF）
/// 对外单据（给供应商看）：仅保留发出物料、加工要求、加工单价金额及源工单号等字段，
/// 不含内部状态/回收/退货等内部信息。
/// 字号版式仿销售订单打印（正文 10、标题 18、页眉 10、页脚 9）。
/// 页面方向：A4 横向（Landscape）
/// </summary>
public static class SubcontractOrderPrintHelper
{
    public static byte[] GeneratePdf(SubcontractOrderDto order, bool includeAmounts = true)
    {
        return GenerateBatchPdf(new List<SubcontractOrderDto> { order }, includeAmounts);
    }

    public static byte[] GenerateBatchPdf(List<SubcontractOrderDto> orders, bool includeAmounts = true)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(10).FontFamily("SimSun"));

                page.Header().Element(h => ComposeHeader(h, PrintTitleResolver.Resolve("委外穿孔单")));

                page.Content().Element(c => ComposeContent(c, orders, includeAmounts));

                page.Footer().Element(ComposeFooter);
            });
        }).GeneratePdf();
    }

    private static void ComposeHeader(IContainer container, string title)
    {
        container.Column(col =>
        {
            col.Item().PaddingBottom(4).AlignCenter().Text(title).FontSize(18).Bold();
            col.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Colors.Black);
        });
    }

    private static void ComposeFooter(IContainer container)
        => PrintFooterHelper.Compose(container, 9f);

    private static void ComposeContent(IContainer container, List<SubcontractOrderDto> orders, bool includeAmounts)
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

                // 单据头信息
                ComposeOrderHeader(col.Item(), order);

                col.Item().PaddingVertical(3);

                // 加工要求明细表
                ComposeReturnItemsTable(col.Item(), order.ReturnItems, includeAmounts);

                // 汇总行
                ComposeOrderSummary(col.Item(), order.ReturnItems, includeAmounts);
            }
        });
    }

    private static void ComposeOrderHeader(IContainer container, SubcontractOrderDto order)
    {
        const float fontSize = 10f;
        // 实发支数/重量取仓库实际出库汇总，尚未出库时回退计划发出值
        var actualQty = order.ActualOutboundQuantity ?? order.OutQuantity;
        var actualWeight = order.ActualOutboundWeight ?? order.OutWeight;

        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("委外单号：").Bold().FontSize(fontSize);
                    t.Span(order.OrderNo).FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("供应商：").Bold().FontSize(fontSize);
                    t.Span(order.SupplierName).FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("下单日期：").Bold().FontSize(fontSize);
                    t.Span(order.OrderDate.ToString("yyyy-MM-dd")).FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("收回期限：").Bold().FontSize(fontSize);
                    t.Span(order.ReturnDeadline?.ToString("yyyy-MM-dd") ?? "-").FontSize(fontSize);
                });
            });

            col.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("标准牌号：").Bold().FontSize(fontSize);
                    t.Span(order.StandardGrade ?? order.OutPlantGrade ?? "-").FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("圆棒规格：").Bold().FontSize(fontSize);
                    t.Span(FormatRoundBarSpec(order.OutSpecification)).FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("实发支数：").Bold().FontSize(fontSize);
                    t.Span(actualQty.ToString("G29")).FontSize(fontSize);
                });
                row.RelativeItem(3).Text(t =>
                {
                    t.Span("实发重量：").Bold().FontSize(fontSize);
                    t.Span($"{actualWeight:G29} kg").FontSize(fontSize);
                });
            });

            col.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem(12).Text(t =>
                {
                    t.Span("备注：").Bold().FontSize(fontSize);
                    t.Span(string.IsNullOrWhiteSpace(order.Remark) ? "-" : order.Remark).FontSize(fontSize);
                });
            });
        });
    }

    /// <summary>圆棒规格显示：数值前加 "Φ"（已带则不重复加）</summary>
    private static string FormatRoundBarSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return "-";
        var s = spec.Trim();
        return s.StartsWith("Φ") || s.StartsWith("φ") ? s : $"Φ{s}";
    }

    private static void ComposeReturnItemsTable(IContainer container, List<SubcontractReturnItemDto> items, bool includeAmounts)
    {
        const float fontSize = 10f;

        container.Table(table =>
        {
            // 列宽定义（相对权重，含金额模式追加 加工单价/加工金额 两列）
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(1.2f);  // 序号
                columns.RelativeColumn(2.2f);  // 物料分类
                columns.RelativeColumn(2.6f);  // 标准牌号
                columns.RelativeColumn(4.2f);  // 加工规格
                columns.RelativeColumn(2f);    // 单重
                columns.RelativeColumn(2f);    // 需求支数
                columns.RelativeColumn(2.2f);  // 需求重量
                columns.RelativeColumn(3.0f);  // 源工单号
                if (includeAmounts)
                {
                    columns.RelativeColumn(2.2f);  // 加工单价
                    columns.RelativeColumn(2.4f);  // 加工金额
                }
                columns.RelativeColumn(3.6f);  // 备注
            });

            // 表头
            var headers = new List<string> { "序号", "物料分类", "标准牌号", "加工规格", "单重", "需求支数", "需求重量", "源工单号" };
            if (includeAmounts)
            {
                headers.Add("加工单价");
                headers.Add("加工金额");
            }
            headers.Add("备注");
            foreach (var h in headers)
                table.Cell().Element(CellHeaderStyle).Text(h).FontSize(fontSize).AlignCenter();

            // 数据行
            foreach (var item in items.OrderBy(i => i.Sequence))
            {
                table.Cell().Element(CellStyle).Text(item.Sequence.ToString()).FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(EnumHelper.GetDisplayName(item.MaterialCategory)).FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(item.StandardGrade ?? item.PlantGrade ?? "-").FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(item.ProcessSpecification).FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(FormatNullableDecimal(item.UnitWeight)).FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(item.RequiredQuantity?.ToString("G29") ?? "-").FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(FormatNullableDecimal(item.RequiredWeight)).FontSize(fontSize).AlignCenter();
                table.Cell().Element(CellStyle).Text(item.SourceWorkOrderNo ?? "-").FontSize(fontSize).AlignCenter();
                if (includeAmounts)
                {
                    table.Cell().Element(CellStyle).Text(FormatNullableDecimal(item.ProcessUnitPrice)).FontSize(fontSize).AlignRight();
                    table.Cell().Element(CellStyle).Text(FormatNullableDecimal(item.ProcessTotalAmount)).FontSize(fontSize).AlignRight();
                }
                table.Cell().Element(CellStyle).Text(item.Remark ?? "-").FontSize(fontSize).AlignCenter();
            }

            // 无数据时显示
            if (items.Count == 0)
            {
                table.Cell().ColumnSpan((uint)(includeAmounts ? 11 : 9)).Element(CellStyle).Text("暂无加工明细数据").FontSize(fontSize).FontColor(Colors.Grey.Medium).AlignCenter();
            }
        });
    }

    private static void ComposeOrderSummary(IContainer container, List<SubcontractReturnItemDto> items, bool includeAmounts)
    {
        const float fontSize = 9f;
        var totalQty = items.Sum(i => i.RequiredQuantity ?? 0);
        var totalWeight = items.Sum(i => i.RequiredWeight ?? 0);
        var totalAmount = items.Sum(i => i.ProcessTotalAmount ?? 0);

        container.AlignRight().PaddingTop(3).Text(t =>
        {
            t.Span($"合计：{totalQty} 支  /  需求重量 {totalWeight:G29} kg")
                .FontSize(fontSize).Bold();
            if (includeAmounts && totalAmount > 0)
                t.Span($"  /  加工金额 {totalAmount:G29} 元").FontSize(fontSize).Bold();
        });
    }

    private static string FormatNullableDecimal(decimal? value)
        => value.HasValue && value.Value != 0 ? value.Value.ToString("G29") : "-";

    private static IContainer CellHeaderStyle(IContainer container)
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
}
