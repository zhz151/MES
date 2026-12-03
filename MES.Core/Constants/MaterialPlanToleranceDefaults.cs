namespace MES.Core.Constants;

/// <summary>
/// 用料计划容差默认值常量（缺口降噪）。
/// 对应 ConfigParameter 配置类目 MaterialPlanTolerance 的 InputConsistencyTolerance / GapMinWeight 键。
/// 经 MaterialPlanToleranceProvider 静态快照读取——API 启动 + ConfigParameterService 写操作后刷新快照
/// （改配置表保存即生效），本常量仅作未接线/未配置时的兜底默认值。
/// </summary>
public static class MaterialPlanToleranceDefaults
{
    /// <summary>
    /// 缺口降噪比例容差（±3%）：缺口占基准的比例不超过本值（且不超过 GapMinWeight）时视为噪音忽略。
    /// 供「未购量 / 原料未至 / 理论缺失」全链路共用（<see cref="Helpers.MaterialPlanToleranceProvider.IsSignificantGap"/> 唯一出口）。
    /// </summary>
    public const decimal InputConsistencyTolerance = 0.03m;

    /// <summary>
    /// 缺口绝对下限(kg，200)：缺口必须**同时**满足「≤ 基准 × 比例容差」与「≤ 本值」才被视为可忽略的小缺口。
    /// 即 忽略条件 = (缺口 ≤ 基准 × InputConsistencyTolerance) <b>且</b> (缺口 ≤ GapMinWeight)；
    /// 计入条件 = 缺口 &gt; 基准 × InputConsistencyTolerance <b>或</b> 缺口 &gt; GapMinWeight。
    /// 作用：防大基数工单下比例阈值吞掉真实缺口（如计划 104,025kg × 3% = 3,120.75kg，缺口 2,825kg 本属真实未购）。
    /// 对应 ConfigParameter 配置类目 MaterialPlanTolerance 的 GapMinWeight 键。
    /// </summary>
    public const decimal GapMinWeight = 200m;
}
