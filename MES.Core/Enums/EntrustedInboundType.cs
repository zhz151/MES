namespace MES.Core.Enums;

/// <summary>
/// 对外加工入库类型（作用于对外加工台账 <c>EntrustedInventoryBatch</c>，与内部库存体系隔离）。
/// 原料区固定为 <see cref="Incoming"/>（客户来料，仅展示不可选）；
/// 成品区默认 <see cref="Production"/>（本厂产检），备用 <see cref="Other"/>（其它，如加工损耗未达标赔补料，单独记一条入库）。
/// </summary>
public enum EntrustedInboundType
{
    /// <summary>客户来料（原料区来料进库）</summary>
    Incoming,

    /// <summary>本厂产检（成品区加工产出，默认）</summary>
    Production,

    /// <summary>其它（成品区备用，如加工损耗未达标赔补料，单独记一条入库）</summary>
    Other
}
