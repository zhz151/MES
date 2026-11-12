namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 重点生产模式日产能力
/// </summary>
public class DailyProductionCapacityDto
{
    public int Id { get; set; }
    public string ProcessName { get; set; } = null!;
    public decimal DailyCapacity { get; set; }
    public string? Remark { get; set; }
}
