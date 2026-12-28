namespace MES.Core.Enums;

/// <summary>
/// 对外加工库台账分区（同一台账表按 Stage 区分来料区/成品区，前端拆两个库视图）。
/// <para>
/// 对外加工专用库存，与公司自有库存完全隔离：来料属客户所有，成品加工后交回客户。
/// </para>
/// </summary>
public enum EntrustedInventoryStage
{
    /// <summary>来料区（客户交来的待加工来料）</summary>
    Raw,

    /// <summary>成品区（本厂加工完成后的产品）</summary>
    Finished
}
