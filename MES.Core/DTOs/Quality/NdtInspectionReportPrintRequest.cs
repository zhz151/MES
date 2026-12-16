using MES.Core.DTOs.Shared;

namespace MES.Core.DTOs.Quality;

public class NdtInspectionReportPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}

/// <summary>
/// 打印选中无损检验报告（单据式 PDF）请求：仅送记录 Id，字段版式由打印模板固定。
/// </summary>
public class NdtInspectionReportPrintSelectedRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
}
