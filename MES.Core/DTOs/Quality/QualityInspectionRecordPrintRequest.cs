using MES.Core.Models;

using MES.Core.DTOs.Shared;
namespace MES.Core.DTOs.Quality;

/// <summary>检验记录批量打印请求（过程检验 + 成品检验通用）</summary>
public class QualityInspectionRecordPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}
