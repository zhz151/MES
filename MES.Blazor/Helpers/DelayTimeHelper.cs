namespace MES.Blazor.Helpers;

/// <summary>
/// 延迟时间格式化：当前时间 − 批次最后记录时间，格式固定「x天y小时z分」（分钟向下取整，负值按 0）。
/// </summary>
public static class DelayTimeHelper
{
    public static string Format(DateTime lastRecordTime, DateTime? now = null)
    {
        var current = now ?? DateTime.Now;
        var delta = current - lastRecordTime;
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        // TimeSpan.Minutes 为整分钟数（向零取整 = 正差值向下取整）
        return $"{delta.Days}天{delta.Hours}小时{delta.Minutes}分";
    }
}
