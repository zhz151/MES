namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 冷轧机台数配置 DTO
/// </summary>
public class ColdRollMachineConfigDto
{
    public int Id { get; set; }
    public string ProcessType { get; set; } = "";
    /// <summary>本厂数量（仅档案参考，不参与排程计算）</summary>
    public int OwnedCount { get; set; }
    public int MinMachines { get; set; }
    public int MaxMachines { get; set; }
    public decimal? EstimatedDailyOutput { get; set; }
    public string? Remark { get; set; }
    public DateTime UpdatedTime { get; set; }
}
