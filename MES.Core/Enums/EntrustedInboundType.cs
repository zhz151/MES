namespace MES.Core.Enums;

/// <summary>
/// 受托加工库入库类型（作用于受托加工库台账 <c>EntrustedInventoryBatch</c>，与内部库存体系隔离）。
/// 来料区固定为 <see cref="Incoming"/>（客户来料，仅展示不可选）；
/// 成品区默认 <see cref="Production"/>（本厂产检），备用 <see cref="Other"/>（其它，如加工损耗未达标赔补料，单独记一条入库）。
/// </summary>
public enum EntrustedInboundType
{
    /// <summary>客户来料（来料区来料进库）</summary>
    Incoming,

    /// <summary>本厂产检（成品区加工产出，默认）</summary>
    Production,

    /// <summary>未加工转入（成品区：来料未加工直接转入成品区，本质为待退货料）</summary>
    UnprocessedTransfer,

    /// <summary>其它（已下线，仅保留历史记录展示）</summary>
    Other
}
