using MES.Core.DTOs.Shared;
namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 批次计划打印请求
/// </summary>
public class BatchPlanPrintRequest
{
    /// <summary>标题</summary>
    public string Title { get; set; } = "生产执行计划";

    /// <summary>打印数据行（字典格式，枚举字段已解析为中文显示文本）</summary>
    public List<Dictionary<string, object>> Items { get; set; } = new();

    /// <summary>打印列定义</summary>
    public List<PrintColumnDef> Columns { get; set; } = new();
}
