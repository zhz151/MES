namespace MES.Core.Enums;

/// <summary>
/// 成品归属：物料与其所属订单交货要求的匹配程度。
/// <para>
/// 由系统按「制造状态 vs 交货状态」「制态附录 vs 交态附录」自动推导，不由用户手选：
/// 制造状态与制态附录均与订单完全一致 → Order；至少一项不一致 → Critical；未绑定订单 → Stock。
/// 成品采购计划无制造状态，改按「采购交货状态/交态附录 vs 工单交货状态/交态附录」推导（仅 Order/Critical 两档）。
/// </para>
/// <para>
/// 本枚举多「Stock 备料」一档，因库存的荒管/半成品/余料/圆棒等物料不绑定订单。
/// </para>
/// </summary>
public enum OrderMatch
{
    /// <summary>备料：未绑定订单</summary>
    Stock,

    /// <summary>订单成品：制造状态与制态附录均与交货状态/交态附录完全一致</summary>
    Order,

    /// <summary>临界成品：制造状态或制态附录至少一项不一致（需回厂复检/改制）</summary>
    Critical
}
