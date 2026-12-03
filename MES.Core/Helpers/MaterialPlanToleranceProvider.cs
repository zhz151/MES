using MES.Core.Constants;

namespace MES.Core.Helpers;

/// <summary>
/// 用料计划容差静态快照（ConfigParameter.MaterialPlanTolerance 类目）。
/// 比例容差 InputConsistencyTolerance（±3%）是缺口降噪阈值，被「未购量 / 原料未至 / 理论缺失」全链路共用
/// （<see cref="IsSignificantGap"/> 唯一出口）；GapMinWeight 为其绝对下限，两者同时满足才忽略小缺口。
/// 由 API 启动 + ConfigParameterService 写操作（MaterialPlanTolerance 类目保存/删除）后注入，改配置表保存即生效。
/// 未接线/未配置时回退 MaterialPlanToleranceDefaults 常量默认值。
/// </summary>
public static class MaterialPlanToleranceProvider
{
    /// <summary>缺口降噪比例容差（±3%）：缺口 &gt; 基准 × 本值 或 &gt; GapMinWeight 才计入</summary>
    public static decimal InputConsistencyTolerance { get; set; } = MaterialPlanToleranceDefaults.InputConsistencyTolerance;

    /// <summary>
    /// 缺口绝对下限(kg，默认 200，ConfigParameter.MaterialPlanTolerance.GapMinWeight 键)。
    /// 与比例容差是「同时满足才忽略」的两个忽略条件，详见 <see cref="MaterialPlanToleranceDefaults.GapMinWeight"/>。
    /// </summary>
    public static decimal GapMinWeight { get; set; } = MaterialPlanToleranceDefaults.GapMinWeight;

    /// <summary>应用配置值（无值保持默认），由 API 启动 + ConfigParameter 写操作后调用</summary>
    public static void Apply(decimal? tolerance, decimal? gapMinWeight = null)
    {
        if (tolerance.HasValue)
            InputConsistencyTolerance = tolerance.Value;
        if (gapMinWeight.HasValue)
            GapMinWeight = gapMinWeight.Value;
    }

    /// <summary>
    /// 缺口是否显著（需计入）：<c>缺口 &gt; 基准 × 比例容差</c> <b>或</b> <c>缺口 &gt; 绝对下限</c>。
    /// 两个忽略条件之间取「且」（都满足才归零），故计入条件之间取「或」。
    /// ⚠️ 仅内存侧（DTO 计算属性 / 服务内存计算）可用；EF 表达式不可翻译方法调用，须内联写三元。
    /// </summary>
    public static bool IsSignificantGap(decimal gap, decimal basis)
        => gap > basis * InputConsistencyTolerance || gap > GapMinWeight;
}
