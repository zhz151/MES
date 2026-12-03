namespace MES.Core.Enums;

/// <summary>
/// 物料形态：库存批次/生产批次的粗粒度外形分类，同时参与库房归属推导。
/// <para>
/// 与「形状附注」正交：本枚举描述管/棒的大类外形（荒管/半成品/成品管/圆棒/余料），
/// 形状附注（U型管/外抛光/盘管/方管等）归 DeliveryStateAppendixKey 字典。
/// </para>
/// <para>
/// ⚠️ 用于替代原 MaterialType 中混入的形态语义（RoughTube/SemiFinished/Finished 系/RoundBar）。
/// 「余料」为独立形态：切割产生的料头，以及生产到某阶段后矫直直接入库（后续重新开卡继续加工）
/// 的料，均归于此。它与「成品管」互斥——成品口径只认 <see cref="Finished"/>，
/// 可用料口径含 <see cref="Surplus"/>，只有独立形态才能同时满足这两条相反方向的口径。
/// </para>
/// </summary>
public enum MaterialForm
{
    /// <summary>荒管</summary>
    RoughTube,

    /// <summary>半成品（介于荒管与成品管之间的中间形态）</summary>
    SemiFinished,

    /// <summary>成品管</summary>
    Finished,

    /// <summary>圆棒（外购后车削轻加工再销售）</summary>
    RoundBar,

    /// <summary>余料（切割料头 / 中途矫直入库待重新开卡继续加工）</summary>
    Surplus
}
