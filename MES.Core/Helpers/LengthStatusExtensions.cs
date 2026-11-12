using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 长度状态判定收口。
///
/// 背景：工单层新增 <see cref="LengthStatus.MultiFixed"/>（多种定尺）后，历史上散落各处的
/// 「== LengthStatus.Fixed」二分判定（定尺 / 非定尺）若逐处手改极易漏改，导致口径漂移。
/// 故统一收口到本类：凡需判断「是否属于定尺族」一律调用 <see cref="IsFixedFamily(LengthStatus)"/>。
///
/// 语义保证：MultiFixed 与 Fixed 在所有业务判定上行为完全一致 —— 这正是改造前
/// 「定尺（多）」（= Fixed 且组内 Min≠Max）在旧代码中的既有行为，因此替换为零行为差异。
///
/// 注意：订单项次（OrderItem）侧不产生 MultiFixed，其 Fixed 判定无需改用本类。
/// </summary>
public static class LengthStatusExtensions
{
    /// <summary>定尺族：定尺(Fixed) 与 多种定尺(MultiFixed)——均为固定长度，仅支间长度是否一致不同。</summary>
    public static bool IsFixedFamily(this LengthStatus status)
        => status == LengthStatus.Fixed || status == LengthStatus.MultiFixed;

    /// <summary>定尺族（可空形态）：null 视为非定尺族。</summary>
    public static bool IsFixedFamily(this LengthStatus? status)
        => status.HasValue && status.Value.IsFixedFamily();

    /// <summary>定尺族（字符串形态）：用于 ProductionBatch.LengthStatus、WorkOrderExecutionSummary.LengthStatus 等字符串快照列。</summary>
    public static bool IsFixedFamily(this string? status)
        => string.Equals(status, nameof(LengthStatus.Fixed), StringComparison.OrdinalIgnoreCase)
           || string.Equals(status, nameof(LengthStatus.MultiFixed), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 工单长度状态与订单项次长度状态是否对应。
    /// 工单侧可能是 MultiFixed（由项次集合推导），而项次侧恒为 Fixed，故同属定尺族即视为对应。
    /// </summary>
    public static bool MatchesItemLengthStatus(this LengthStatus workOrderStatus, LengthStatus itemStatus)
        => workOrderStatus == itemStatus
           || (workOrderStatus.IsFixedFamily() && itemStatus.IsFixedFamily());
}
