using MES.Core.Enums;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 「待投原料」矩阵单元格下钻行（2026-09-17 用户指定）——一行 = 一个工单，
/// 字段集与「工单用料」页（用料计划总览）同名字段对齐。
/// 取数口径与矩阵格完全同源（<c>GetPendingOrderDetailsAsync</c>）：
/// 待投料格 = 排除「单一成品采购」；成购格 = 成品采购计划量 &gt; 0（含单一成品采购）。
/// ⚠️ 成购 4 阶段（未购 / 已购未至 / 已至在库 / 已出库未开卡）见 <c>RawMaterialLockMatrixRows</c>；完善用料 / 执行 5 阶段 / 质量补料不按用料计划态限定。
/// </summary>
public class PendingMaterialOrderDto
{
    public int WorkOrderId { get; set; }

    /// <summary>工单号</summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>源订单号（工单进度树下钻用，取自 <c>WorkOrderExecutionSummary.SalesOrderNo</c>）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>业务员</summary>
    public string Salesman { get; set; } = null!;

    /// <summary>客户简称（工单冗余，可为空；2026-09-17 用户指定展示在「交货日期」列之前）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>交货日期</summary>
    public DateTime DeliveryDate { get; set; }

    /// <summary>交货状态</summary>
    public DeliveryState DeliveryState { get; set; }

    /// <summary>工厂牌号</summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>规格</summary>
    public string Specification { get; set; } = null!;

    /// <summary>长度状态（显示走 DisplayHelper.GetWorkOrderLengthStatusText）</summary>
    public LengthStatus LengthStatus { get; set; }

    public decimal? MinLength { get; set; }

    public decimal? MaxLength { get; set; }

    /// <summary>总支数</summary>
    public int TotalQuantity { get; set; }

    /// <summary>总重量(kg)</summary>
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// **原料侧**未购量(kg) = 两档「计划 − 已委外」缺口之和（圆棒穿孔 / 荒管采购），
    /// 逐档仅在缺口显著时取值（缺口 &gt; 该档计划量×3% <b>或</b> &gt; `GapMinWeight`，默认 200kg）。
    /// 口径 = 矩阵「执行用料·未购」格（待投料侧）= 下钻弹窗「未购量」列。
    /// ⚠️ 2026-09-17 口径修正：原为**三档**（含成品采购档）。因成品档与 <see cref="FinishUnpurchasedWeight"/> 同源同值，
    /// 两矩阵同时取全额会造成同一份成品缺口重复计量（两表合计 = 原料未至 + 成品未购量）→ 原料表未购侧改为**剔除成品档**
    /// （= 三档未购量 − <see cref="FinishUnpurchasedWeight"/>），成品档由成购矩阵单独表达。
    /// ⚠️ 与工单用料**列表**列 <c>WorkOrderListDto.UnpurchasedWeight</c>（三档含成品档，口径有意不同）勿混改。
    /// </summary>
    public decimal UnpurchasedWeight { get; set; }

    /// <summary>
    /// 在途量(kg) = Max(0, 原料未至 − 三档未购量 − <see cref="FinishInTransitWeight"/>) —— **已排除外购**
    /// （成品的「已下单未到货」由 <see cref="FinishInTransitWeight"/> 单独表达，成购矩阵呈现）。
    /// 口径 = 矩阵「执行用料·在途」格。⚠️ 修正记录：2026-09-17 起此处减的是**成品已下单未到货**，
    /// 原减「成品采购缺口（计划 − 到货）」会多扣一次「成品未下单」（该值已含在三档未购量的成品档内）。
    /// </summary>
    public decimal InTransitWeight { get; set; }

    /// <summary>
    /// 成品未购量(kg) = 成品计划量 − 成品已采购量（显著门控同三档口径）。
    /// 口径 = 成购矩阵「未购」行（阶段①）。
    /// ⚠️ 与三档未购量的成品档**同源同值** → 故「<see cref="UnpurchasedWeight"/> = 三档未购量 − 本值」为精确相减。
    /// 四量满足守恒式：<see cref="UnpurchasedWeight"/> + <see cref="InTransitWeight"/>
    /// + 本值 + <see cref="FinishInTransitWeight"/> ≡ 原料未至。
    /// </summary>
    public decimal FinishUnpurchasedWeight { get; set; }

    /// <summary>
    /// 成品在途量(kg) = Max(0, 成品已采购量 − 成品已到货量)（已下达采购单但未到货）。
    /// 守恒式用值（<see cref="InTransitWeight"/> 扣减项）；成购 4 阶段另以 <see cref="FinishOrderedPendingWeight"/> 表达本量。
    /// </summary>
    public decimal FinishInTransitWeight { get; set; }

    // ===== 成购（外购成品）4 阶段（对齐原料侧未购 → 已购未至 → 已至在库 → 已出库未开卡；2026-12 用户决策）=====
    // 各字段仅在对应行键下钻时有值，其余形态恒 0；与矩阵「成购·<阶段>」格逐格同源。

    /// <summary>成购阶段②已购未至(kg) = 采购单已下未到货（`FinishPendingWeight`）</summary>
    public decimal FinishOrderedPendingWeight { get; set; }

    /// <summary>成购阶段③已至在库(kg) = 到料批在库剩余（`FinishPendingOutWeight`）</summary>
    public decimal FinishArrivedPendingOutWeight { get; set; }

    /// <summary>
    /// 成购阶段④已出库未开卡(kg) = 本工单生产领用未开卡（`FinishOutSelfUnopenedWeight`）。
    /// ⚠️ 只计生产领用出库（`OutboundType.ProductionPick`），销售/退货/委外/其它出库不计 → 「直接销售出库」天然排除。
    /// </summary>
    public decimal FinishOutSelfUnopenedWeight { get; set; }

    // ===== 执行用料 5 阶段（原料侧 = 穿孔 + 荒管；剔除成品采购档，与成购块互补不重复，2026-12 用户决策）=====
    // 各字段仅在对应行键下钻时有值，其余形态恒 0；与矩阵「执行用料·<阶段>」格逐格同源。

    /// <summary>阶段①计划料未购(kg) = Max(0, 穿孔计划 − 已委外) + Max(0, 荒管计划 − 已采购)</summary>
    public decimal PlanUnpurchasedWeight { get; set; }

    /// <summary>阶段②计划料已购未至(kg) = 穿孔委外待回收 + 荒管采购未到货</summary>
    public decimal PlanOrderedPendingWeight { get; set; }

    /// <summary>阶段③计划料已至在库(kg) = 穿孔到料未出库 + 荒管到料未出库</summary>
    public decimal PlanArrivedPendingOutWeight { get; set; }

    /// <summary>阶段④计划料已出库未开卡(kg) = 穿孔出库未开卡 + 荒管出库未开卡（本工单）</summary>
    public decimal PlanOutSelfUnopenedWeight { get; set; }

    /// <summary>阶段⑤非计划料(kg) = 库料未开卡 + 库料本工单使用（`InventoryOutUnopenedWeight + InventoryOutSelfUsedWeight`）</summary>
    public decimal UnplannedWeight { get; set; }

    /// <summary>执行关注（工单关注档位；此处恒为 2=原料锁定）</summary>
    public int ScheduleStage { get; set; }

    /// <summary>紧急性（英文 Key；中文由页面侧走字典 DictValueDefaults.UrgencyLevelKey 解析）</summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>现用料计划（工单用料计划状态；矩阵行键不据此限定，仅作展示）</summary>
    public MaterialPlanStatus MaterialPlanStatus { get; set; }

    /// <summary>分类用料占比文本：如 "穿105% 荒160% 成20%"（顺序 穿→荒→成，只列 &gt; 0 的分类）</summary>
    public string? MaterialPlanProportion { get; set; }

    /// <summary>理论投料截止（理论截止投料日）</summary>
    public DateTime? TheoreticalCutoffDate { get; set; }

    /// <summary>计划用料成品比(%)：总可产成品量 ÷ 工单合同成品需求（2026-12-30 起）</summary>
    public decimal MaterialPlanRate { get; set; }

    /// <summary>
    /// 理论补料量(kg) —— 与**矩阵格同源同口径**的本行待投料量（`ProductionSummaryHelper.CalcPending`），
    /// 即「该工单在本行单元格里贡献的那个数」：
    /// · 质量补料行 = Max(0, (总重量 − 成品采购缺口) × 投料倍率 × (1 − 流转比/100))（**不减已投料**，缺口即流转差）；
    /// · 其余行 = Max(0, 同一基准 − 已投料量)。
    /// 不变式：同一行同一列，弹窗本列合计 ≡ 矩阵该格重量（故下钻数字与格子对得上）。
    /// ⚠️ 本列在「完善用料」与「质量补料」形态渲染（完善档原「理论缺少量」列已于 2026-12-19 删除）；其余形态按各自关键量列表达，不重复展示。
    /// </summary>
    public decimal TheoryReplenishWeight { get; set; }
}
