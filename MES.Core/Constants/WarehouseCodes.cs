namespace MES.Core.Constants;

/// <summary>
/// 仓库代码常量（与 DbInitializer 种子数据、WarehouseMaterialDimensions.WarehouseAllowedDimensions 键一致）。
/// <para>
/// 2026-11-19 起按「形态 × 质量 × 入库来源」互斥划分；2026-11-23 由荒管库拆出半成品库，共 8 库。
/// 菜单顺序（二级）：圆棒库 / 荒管库 / 半成品库 / 余料库 / 成品库（三级四区）。
/// 成品库四区显示名：外来成品待检区 / 订单成品区 / 备料成品区 / 成品不合格区。
/// 「其它」来源不参与来源互斥（手工兜底，在哪张新建页录入就落哪个库）。
/// </para>
/// </summary>
public static class WarehouseCodes
{
    /// <summary>圆棒库（外购圆棒 + 生产发现的次品/报废圆棒）</summary>
    public const string RoundBar = "ROUNDBAR";

    /// <summary>荒管库（仅荒管形态，含合格、次品、报废；2026-11-23 半成品已拆往半成品库）</summary>
    public const string Raw = "RAW";

    /// <summary>
    /// 半成品库（仅半成品形态，含合格、次品、报废；2026-11-23 由荒管库按物料层拆出，
    /// 逻辑与荒管库基本一致）。
    /// </summary>
    public const string SemiFinished = "SEMI";

    /// <summary>
    /// 外来成品待检区（原「外来成品待检区」：成品 + 合格 + 来源外购/委外/其它）。
    /// 外购/委外来货先入此库，后续开工艺卡检验，合格后以「检验」来源转入订单成品区/备料成品区。
    /// 性质等同原料库（可被生产批次投料消费）。
    /// </summary>
    public const string ExternalFinished = "EXTERNAL_FG";

    /// <summary>订单成品区（原「订单成品区」：成品 + 合格 + 来源检验/其它；内部周转，绑定工单）</summary>
    public const string FinishedGoods = "FG";

    /// <summary>备料成品区（原「备料成品区」：成品 + 合格 + 来源检验/其它；内部周转，不绑定工单）</summary>
    public const string FinishedStock = "FG_STOCK";

    /// <summary>余料库（余料存放；2026-11-16 由「在制品库」更名，Code 仍为 WIP）</summary>
    public const string WorkInProgress = "WIP";

    /// <summary>成品不合格区（原「成品不合格区」：成品 + 次品/报废；2026-11-19 由「成品不合格区」更名）</summary>
    public const string Defect = "DEFECT";
}
