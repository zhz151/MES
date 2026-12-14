namespace MES.Core.DTOs.Infrastructure;

/// <summary>
/// 扫码解析结果
/// </summary>
public class ScanResolveResultDto
{
    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>工厂牌号（钢种）</summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>生产模式ID</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>可用工段列表（ProcessGroup 非 null 字段，含表检等检验项、包装、入库，不按工段分类过滤）</summary>
    public List<SectionOption> AvailableSections { get; set; } = new();

    /// <summary>单支重量(kg)，用于扫码报工自动计算总重量 = 支数 × UnitWeight</summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>轧拉坯称重 — 支数（该批次该生产模式最近一次称重；无称重记录为 null）</summary>
    public int? WeighingQuantity { get; set; }

    /// <summary>轧拉坯称重 — 重量（kg，该批次该生产模式最近一次称重）</summary>
    public decimal? WeighingWeight { get; set; }

    /// <summary>
    /// 本生产模式理论投入支数：批次现有效支数 × 本生产模式之前各生产模式的断切倍率累乘（断切倍率空 = 1）。
    /// 与「生产记录新建页」自动填充同一口径。
    /// </summary>
    public int? TheoreticalSectionQuantity { get; set; }

    /// <summary>
    /// 本生产模式理论重量（kg，按加工损耗率递减；无有效原料重量为 null）。
    /// 与「生产记录新建页」自动填充同一口径。
    /// </summary>
    public int? TheoreticalSectionWeight { get; set; }

    /// <summary>
    /// 各工段的自动回填支数（Key = 工段英文 Key）。
    /// <para>
    /// 口径同「生产记录新建页」：本模式有轧拉坯称重取称重支数（上游实测），否则按理论推算；
    /// 处于本模式「断切/定尺」（支数变化工段）及其后的工段，再乘本模式断切倍率
    /// （断切 × 定尺 × 1），如断切前 39 支 → 断切后各工段 78 支。
    /// </para>
    /// <para>⚠️ 断切/定尺的切后重量按「整数倍切分」随支数变化（切后单支重下降），不再质量守恒。</para>
    /// </summary>
    public Dictionary<string, int> SectionAutoQuantities { get; set; } = new();

    /// <summary>
    /// 各工段的自动回填重量（Key = 工段英文 Key）。
    /// <para>
    /// 口径同「生产记录新建页」锚点模型：普通工段取锚点重量（质量守恒），
    /// 断切/定尺按「整数倍切分」由切前锚点与建议切后支数推算。
    /// </para>
    /// </summary>
    public Dictionary<string, decimal> SectionAutoWeights { get; set; } = new();

    /// <summary>各工段的锚点单支重（锚点重量 ÷ 锚点支数），供手改支数时缩放重量。</summary>
    public Dictionary<string, decimal> SectionAutoUnitWeights { get; set; } = new();

    /// <summary>
    /// 各工段的切前锚点支数（Key = 工段英文 Key，断切/定尺本行专用）。
    /// 扫码页手改切后支数时据此反算切分段数 N = round(切后支数 ÷ 切前支数)。
    /// </summary>
    public Dictionary<string, int> SectionAnchorQuantities { get; set; } = new();

    /// <summary>各工段的切前锚点重量（Key = 工段英文 Key，断切/定尺本行专用，kg）。</summary>
    public Dictionary<string, decimal> SectionAnchorWeights { get; set; } = new();

    /// <summary>定尺/成品口径单支重（W_unit）：产品单支重 → 理论单支重 → 锚点单支重。</summary>
    public decimal? SuggestedUnitWeight { get; set; }

    /// <summary>批次投料支数（领料/投料明细合计）。</summary>
    public int? InputQuantity { get; set; }

    /// <summary>批次投料重量(kg)。</summary>
    public decimal? InputWeight { get; set; }

    /// <summary>批次制成倍率（&gt;1 时才提示「切后支数 ≤ 投料支数」异常）。</summary>
    public int ProductionRatio { get; set; }

    /// <summary>产类预判（英文 Key：Finished=成品 / RoughTube=荒管 / InProgress=在制），扫码切割参数按此分流显示</summary>
    public string? ProductStatus { get; set; }

    /// <summary>
    /// 该批次该生产模式已登记的生产记录条数（2026-12-13）。
    /// 变形三工段允许多条记录，扫码进入表单时据此提示，避免分批报工重复录入全量。
    /// </summary>
    public int ReportedRecordCount { get; set; }
}

/// <summary>
/// 工段选项
/// </summary>
public class SectionOption
{
    /// <summary>工段名称</summary>
    public string SectionName { get; set; } = null!;

    /// <summary>执行序号</summary>
    public int SequenceNumber { get; set; }
}
