using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 成品包装 PDF 打印模板（复用 TablePrintHelper，打印范围与生产记录一致）。
/// <para>定尺明细列展开为「长度×支数」文本，多条用 " / " 分隔，如 <c>6000×2 / 3000×1</c>。</para>
/// </summary>
public static class FinishedPackagingPrintHelper
{
    public static byte[] GenerateBatchPdf(List<FinishedPackagingDto> records, List<PrintColumnDef> columns)
    {
        if (columns == null || columns.Count == 0)
            columns = DefaultColumns();

        var items = records.Select(r =>
        {
            var dict = new Dictionary<string, object>
            {
                ["PackagingDate"] = r.PackagingDate.ToString("yyyy-MM-dd"),
                ["PackagingNo"] = r.PackagingNo ?? "",
                ["Shift"] = r.Shift is { } shift ? EnumHelper.GetDisplayName(shift) : "",
                ["Operator"] = r.Operator ?? "",
                ["ProductionBatchNo"] = r.ProductionBatchNo ?? "",
                ["AdditionalBatchNos"] = r.AdditionalBatchNos ?? "",
                ["PackagingDestination"] = EnumHelper.GetDisplayName(r.PackagingDestination),
                ["Quantity"] = r.Quantity?.ToString() ?? "",
                ["Weight"] = r.Weight.ToString("G29"),
                ["Meters"] = r.Meters?.ToString("G29") ?? "",
                ["TheoreticalWeight"] = r.TheoreticalWeight?.ToString("G29") ?? "",
                ["PackageRemark"] = r.PackageRemark ?? "",
                ["AttachmentCount"] = r.AttachmentCount.ToString(),
                ["HeatNo"] = r.HeatNo ?? "",
                ["WorkOrderNo"] = r.WorkOrderNo ?? "",
                ["PlantGrade"] = r.PlantGrade ?? "",
                ["Specification"] = r.Specification ?? "",
                ["ActualSpecification"] = r.ActualSpecification ?? "",
                ["ManufacturingStatus"] = EnumHelper.GetDisplayName<DeliveryState>(r.ManufacturingStatus),
                ["ManufacturingStatusAppendix"] = r.ManufacturingStatusAppendix ?? "",
                ["LengthStatus"] = EnumHelper.GetDisplayName<LengthStatus>(r.LengthStatus),
                ["CutLines"] = FormatCutLines(r),
                ["CutLineCount"] = r.CutLines.Count.ToString(),
                ["DataSource"] = string.IsNullOrWhiteSpace(r.DataSource) ? "手动" : StringEnumDisplayHelper.GetDataSourceText(r.DataSource),
                ["CreatedTime"] = r.CreatedTime.ToString("yyyy-MM-dd HH:mm"),
                ["UpdatedTime"] = r.UpdatedTime.ToString("yyyy-MM-dd HH:mm")
            };
            return dict;
        }).ToList();

        return TablePrintHelper.GeneratePdf("成品包装记录", items, columns);
    }

    private static string FormatCutLines(FinishedPackagingDto record)
    {
        if (record.CutLines == null || record.CutLines.Count == 0) return "";

        return string.Join(" / ", record.CutLines
            .OrderBy(c => c.SequenceNumber)
            .Select(c => $"{c.Length.ToString("G29")}×{c.Quantity}"));
    }

    private static List<PrintColumnDef> DefaultColumns() => new()
    {
        new() { Key = "PackagingDate", Label = "包装日期" },
        new() { Key = "PackagingNo", Label = "包装编号" },
        new() { Key = "Shift", Label = "班次" },
        new() { Key = "Operator", Label = "操作人" },
        new() { Key = "ProductionBatchNo", Label = "生产批号" },
        new() { Key = "AdditionalBatchNos", Label = "附加批次" },
        new() { Key = "PackagingDestination", Label = "入库向" },
        new() { Key = "Quantity", Label = "支数" },
        new() { Key = "Weight", Label = "重量(kg)" },
        new() { Key = "Meters", Label = "米数" },
        new() { Key = "TheoreticalWeight", Label = "理算重量(kg)" },
        new() { Key = "PackageRemark", Label = "包装备注" },
        new() { Key = "HeatNo", Label = "炉号" },
        new() { Key = "WorkOrderNo", Label = "工单号" },
        new() { Key = "PlantGrade", Label = "工厂牌号" },
        new() { Key = "Specification", Label = "名义规格" },
        new() { Key = "ActualSpecification", Label = "实际规格" },
        new() { Key = "ManufacturingStatus", Label = "制造状态" },
        new() { Key = "ManufacturingStatusAppendix", Label = "制态附录" },
        new() { Key = "LengthStatus", Label = "长度状态" },
        new() { Key = "CutLines", Label = "定尺明细" }
    };
}
