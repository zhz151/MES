namespace MES.Core.Models;

/// <summary>
/// 受托加工登记分页查询参数
/// </summary>
public class EntrustedProcessingQueryParams : QueryParams
{
    /// <summary>状态筛选（派生四档：Registered/Processing/CompletionDoubt/Completed）</summary>
    public string? Status { get; set; }

    /// <summary>登记日期起</summary>
    public DateTime? DateFrom { get; set; }

    /// <summary>登记日期止</summary>
    public DateTime? DateTo { get; set; }
}
