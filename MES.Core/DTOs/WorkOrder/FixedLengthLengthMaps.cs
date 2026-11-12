namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 定尺工单长度映射（一次查询构建，供批量匹配计算与回填复用）
/// </summary>
public class FixedLengthLengthMaps
{
    /// <summary>按工单号 → 定尺长度集合</summary>
    public Dictionary<string, HashSet<decimal>> ByWorkOrderNo { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
