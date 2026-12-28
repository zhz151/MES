namespace MES.Core.Enums;

/// <summary>
/// 对外加工库出库类型（仅作用于对外加工库台账 <c>EntrustedOutboundRecord</c>，与内部 <see cref="OutboundType"/> 隔离）。
/// </summary>
public enum EntrustedOutboundType
{
    /// <summary>对外料投产（来料区来料领出投入生产，默认）</summary>
    RawIssue,

    /// <summary>未加工退货（来料区来料未投入生产即退回客户）</summary>
    RawReturn,

    /// <summary>交付加工品（成品区产出交付客户）</summary>
    FinishedDeliver,

    /// <summary>未加工转库（来料区来料未加工直接转至成品区）</summary>
    UnprocessedTransferOut,

    /// <summary>余次料出库（成品区余料/次料出库）</summary>
    RemainderMaterialOut
}
