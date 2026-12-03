namespace MES.Core.Enums;

/// <summary>
/// 受托加工登记状态。
/// <para>
/// 列表展示状态由「实时入库率(%)」与「要求交付率(%)」实时派生（见 EntrustedProcessingService），
/// 四档：已登记 / 加工中 / 完成存疑 / 已完成。
/// </para>
/// </summary>
public enum EntrustedProcessingStatus
{
    /// <summary>
    /// 已登记（无实收来料，无法计算实时入库率）
    /// </summary>
    Registered,

    /// <summary>
    /// 加工中（实时入库率 &lt; 要求交付率）
    /// </summary>
    Processing,

    /// <summary>
    /// 完成存疑（实时入库率 &gt; 配置阈值，默认 105%，入库过多；或成品有入库但无实收来料等异常，均需人工核对）
    /// </summary>
    CompletionDoubt,

    /// <summary>
    /// 已完成（要求交付率 ≤ 实时入库率 ≤ 阈值，默认 105%）
    /// </summary>
    Completed
}
