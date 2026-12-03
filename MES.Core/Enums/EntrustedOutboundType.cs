namespace MES.Core.Enums;

/// <summary>
/// 对外加工出库类型（仅作用于对外加工专用台账 <c>EntrustedOutboundRecord</c>，与内部 <see cref="OutboundType"/> 隔离）。
/// </summary>
public enum EntrustedOutboundType
{
    /// <summary>对外料投产（原料区来料领出投入生产，默认）</summary>
    RawIssue,

    /// <summary>未加工退货（原料区来料未投入生产即退回客户）</summary>
    RawReturn,

    /// <summary>对外品交付（成品区产出交付客户）</summary>
    FinishedDeliver
}
