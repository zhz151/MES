namespace MES.Core.Constants;

/// <summary>
/// 入库来源英文稳定 Key 常量及双向映射（DictKey=InboundSourceKey）。
/// <para>
/// 固定 6 类：外购 / 委外穿孔 / 委外制成品 / 生产 / 检验 / 其它。
/// 「委外穿孔」= 圆棒送外部穿孔（绑委外-穿孔号 WW*）；
/// 「委外制成品」= 荒管等送外部制造成品（绑委外制成品单 WZ*）。
/// </para>
/// <para>
/// 2026-11-23 曾按「无委外单、按工单号对应」实现并删除；同日改为
/// 「独立委外制成品实体 + WZ 单号」方案后重新加回，关联键 = 来源单号（WZ*）。
/// </para>
/// <para>
/// 2026-11-19 曾固定 5 类（外购/委外/生产/检验/其它），删除「转库入库 / 客户退货 / 对外加工」三类
/// （2026-11-17 才补回，实际无使用场景；出库侧「转库出库 TransferOut」同步删除）。
/// 原「切割余料 CutSurplus」亦已删除——切割本身属于生产，余料已提升为独立物料形态
/// （<see cref="MES.Core.Enums.MaterialForm.Surplus"/>）。
/// </para>
/// </summary>
public static class InboundSourceKeys
{
    /// <summary>外购</summary>
    public const string Purchase = "Purchase";

    /// <summary>委外穿孔（圆棒送外部穿孔，绑委外-穿孔号）</summary>
    public const string Subcontract = "Subcontract";

    /// <summary>委外制成品（荒管等送外部制造成品，绑委外制成品单 WZ*）</summary>
    public const string SubcontractManufacturing = "SubcontractManufacturing";

    /// <summary>生产</summary>
    public const string ProductionInbound = "ProductionInbound";

    /// <summary>检验</summary>
    public const string InspectionInbound = "InspectionInbound";

    /// <summary>其它（手工兜底；不参与来源互斥，在哪张新建页录入就落哪个库）</summary>
    public const string Other = "Other";

    /// <summary>全部 Key（有序，与字典 DisplayOrder 一致）</summary>
    public static readonly string[] All =
    [
        Purchase, Subcontract, SubcontractManufacturing, ProductionInbound, InspectionInbound, Other
    ];

    public static readonly IReadOnlyDictionary<string, string> KeyToChinese =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Purchase] = "外购",
            [Subcontract] = "委外穿孔",
            [SubcontractManufacturing] = "委外制成品",
            [ProductionInbound] = "生产",
            [InspectionInbound] = "检验",
            [Other] = "其它",
        };

    public static readonly IReadOnlyDictionary<string, string> ChineseToKey =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["外购"] = Purchase,
            ["委外"] = Subcontract,
            ["委外穿孔"] = Subcontract,
            ["委外制成品"] = SubcontractManufacturing,
            ["生产"] = ProductionInbound,
            ["生产入库"] = ProductionInbound,
            ["检验"] = InspectionInbound,
            ["检验入库"] = InspectionInbound,
            ["其它"] = Other,
        };

    private static readonly HashSet<string> KeySet = new(All, StringComparer.Ordinal);

    public static bool IsKey(string? value)
        => !string.IsNullOrEmpty(value) && KeySet.Contains(value!);

    public static string? ToKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeySet.Contains(value)) return value;
        return ChineseToKey.TryGetValue(value, out var key) ? key : null;
    }

    public static string? ToChinese(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeyToChinese.TryGetValue(value, out var cn)) return cn;
        return value;
    }

    /// <summary>
    /// 是否为「按来源单绑定工单号」的入库来源（外购 / 委外穿孔，2026-11-18）。
    /// 只有这两类的工单号完全跟随来源单：来源单有工单号 → 入库必须绑定且一致；
    /// 来源单无工单号（备料采购）→ 入库必须不绑定。
    /// 其它来源的工单号只可能由「订单成品区 FG 的生产批次」带出，其余仓库一律不相干。
    /// </summary>
    public static bool IsSourceOrderBound(string? source)
        => source is Purchase or Subcontract;

    /// <summary>
    /// 是否为「按生产批号派生工单号」的入库来源（生产 / 检验，2026-11-19）。
    /// 这两类没有来源单，来源工单由「生产批号 → 生产批次的代表工单」派生。
    /// </summary>
    public static bool IsProductionBatchBound(string? source)
        => source is ProductionInbound or InspectionInbound;
}
