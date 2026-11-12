using MES.Core.Constants;

namespace MES.Core.Helpers;

/// <summary>
/// 到料实投一致性容差静态快照（±3%，ConfigParameter.MaterialPlanTolerance.InputConsistencyTolerance 键）。
/// 三处消费（排序表达式 G3PlanInputConsistencyExpr / 筛选 ApplyComputedFilters / DTO 计算属性 PlanInputConsistency）
/// 读本快照统一值，保证筛选、排序与列表显示档位口径一致。
/// 由 API 启动 + ConfigParameterService 写操作（MaterialPlanTolerance 类目保存/删除）后注入，改配置表保存即生效。
/// 未接线/未配置时回退 MaterialPlanToleranceDefaults 常量默认值。
/// </summary>
public static class MaterialPlanToleranceProvider
{
    /// <summary>到料实投一致性容差（±3%，档5缺口率阈值同用）</summary>
    public static decimal InputConsistencyTolerance { get; set; } = MaterialPlanToleranceDefaults.InputConsistencyTolerance;

    /// <summary>疑问-到料超投判定系数（已投 &gt; 现可 × 上界）</summary>
    public static decimal InputConsistencyUpper => 1m + InputConsistencyTolerance;

    /// <summary>投料滞后判定系数（已投 &lt; 现可 × 下界）</summary>
    public static decimal InputConsistencyLower => 1m - InputConsistencyTolerance;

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
