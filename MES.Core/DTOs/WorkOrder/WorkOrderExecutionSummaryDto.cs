using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 工单执行状况 DTO（列表页展示）
/// </summary>
public class WorkOrderExecutionSummaryDto
{
    public int Id { get; set; }

    // ========== 工单标识 ==========
    public int WorkOrderId { get; set; }
    public string WorkOrderNo { get; set; } = null!;
    public DateTime? LastRefreshTime { get; set; }

    // ========== Group 1: 工单基础数据 ==========
    public string Salesman { get; set; } = null!;

    /// <summary>客户简称</summary>
    public string CustomerShortName { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public SettlementMethod SettlementMethod { get; set; }
    public string SalesOrderNo { get; set; } = null!;
    public string MaterialName { get; set; } = null!;
    public DeliveryState DeliveryState { get; set; }

    /// <summary>交态附录（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? DeliveryStateAppendix { get; set; }

    public string PlantGrade { get; set; } = null!;

    /// <summary>标准牌号（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? StandardGrade { get; set; }

    public string Specification { get; set; } = null!;
    public LengthStatus LengthStatus { get; set; }

    /// <summary>壁厚类型（自源 WorkOrder 回查，由壁厚上下偏差自动推导）</summary>
    public WallThicknessType WallThicknessType { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalMeters { get; set; }
    public decimal TotalWeight { get; set; }

    // ========== Group 3: 用料计划及执行实况（G4~G11 的汇整，来自用料计划总览 WorkOrderListSummary） ==========
    /// <summary>工单计划状态(0=未计划 1=部分 2=满足 3=超量)</summary>
    public MaterialPlanStatus MaterialPlanStatus { get; set; }

    /// <summary>本工单满足率(%)</summary>
    public decimal MaterialPlanRate { get; set; }

    /// <summary>生产侧满足率(%)：荒管采购 + 圆棒穿孔（经生产、含损耗）</summary>
    public decimal ProductionPlanRate { get; set; }

    /// <summary>外购侧满足率(%)：成品采购（直采成品、不经生产）</summary>
    public decimal PurchasePlanRate { get; set; }

    /// <summary>用料占比文本：如"穿105% 荒160% 成20% 库40%"</summary>
    public string? MaterialPlanProportion { get; set; }

    /// <summary>理论截止投料日：交货日-(本工单最大工艺周期+产能工量)</summary>
    public DateTime? TheoreticalCutoffDate { get; set; }

    /// <summary>截止到料日：仓库实际到料（G4~G6 委外/采购进库）与出库（G7/G8 生产领用）动作日期的最大值</summary>
    public DateTime? CutoffArrivalDate { get; set; }

    // ========== Group 11: 原始投料 ==========
    public DateTime? InputStartDate { get; set; }
    public DateTime? InputEndDate { get; set; }
    public int TotalBatchCount { get; set; }
    public int InputQuantity { get; set; }
    public decimal InputWeight { get; set; }
    public decimal TheoreticalOutputQty { get; set; }
    /// <summary>投料预损成支 = Σ 关联批次 PreLossOutputQty（仅定尺族批次有值）</summary>
    public decimal PreLossOutputQty { get; set; }
    public decimal TheoreticalOutputWeight { get; set; }
    /// <summary>工单投料比(%) =（投料成品支 − 投料预损成支）÷ 工单支数 × 100</summary>
    public decimal InputOutputRatio { get; set; }
    public int InputStatus { get; set; }

    // ========== G4~G8: 5 种用料计划执行状况 ==========

    // G4: 圆棒穿孔
    public decimal PiercingPlanWeight { get; set; }
    public decimal PiercingSubOutWeight { get; set; }
    public int PiercingSubStatus { get; set; }
    public decimal PiercingSubInWeight { get; set; }
    /// <summary>穿孔待回收(kg)：仅对「未回收/部分回收」且未强制完成的委外子项逐项计 <c>Max(0, 需求重量 − 已回收重量)</c>；
    /// 已完成/超量回收/强制完成的子项不挂账（2026-11-09，与物料管理「圆钢在穿孔」IsUnfinished 同口径）。
    /// ⚠️ 与 <see cref="PiercingSubOutWeight"/>（委外量，全额）/<see cref="PiercingSubInWeight"/>（回收量，全额）不同，其余量列不受状态过滤。</summary>
    public decimal PiercingSubPendingWeight { get; set; }
    public int PiercingReturnStatus { get; set; }
    public decimal PiercingOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 RemainingWeight）</summary>
    public decimal PiercingPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal PiercingNonPickOutWeight { get; set; }
    public int PiercingOutStatus { get; set; }

    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal PiercingOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal PiercingOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal PiercingOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal PiercingOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本档到料批经「委外制成品发出」出库的重量（用于已投料侧非批次投入与未开卡委外制成比；不参与剩余计划扣减）</summary>
    public decimal PiercingSubMfgRawWeight { get; set; }

    // G5: 荒管采购
    public decimal SemiPlanWeight { get; set; }
    public decimal SemiOrderWeight { get; set; }
    public int SemiOrderStatus { get; set; }
    public decimal SemiInWeight { get; set; }
    /// <summary>荒管待货(kg)：仅对「未到料/部分到货」且未强制完成的采购单逐单计 <c>Max(0, 采购重量 − 已到货重量)</c>；
    /// 已完成/超量到货/强制完成的单不挂账（2026-11-09，与物料管理上下文在购口径同口径）。
    /// ⚠️ 与 <see cref="SemiOrderWeight"/>（采购量，全额）/<see cref="SemiInWeight"/>（到货量，全额）不同，其余量列不受状态过滤。</summary>
    public decimal SemiPendingWeight { get; set; }
    public int SemiInStatus { get; set; }
    public decimal SemiOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 RemainingWeight）</summary>
    public decimal SemiPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal SemiNonPickOutWeight { get; set; }
    public int SemiOutStatus { get; set; }

    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal SemiOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal SemiOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal SemiOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal SemiOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本档到料批经「委外制成品发出」出库的重量（用于已投料侧非批次投入与未开卡委外制成比；不参与剩余计划扣减）</summary>
    public decimal SemiSubMfgRawWeight { get; set; }

    // G6: 成品采购
    public decimal FinishPlanWeight { get; set; }
    public decimal FinishOrderWeight { get; set; }
    public int FinishOrderStatus { get; set; }
    public decimal FinishInWeight { get; set; }
    /// <summary>成品待货(kg)：仅对「未到料/部分到货」且未强制完成的采购单逐单计 <c>Max(0, 采购重量 − 已到货重量)</c>；
    /// 已完成/超量到货/强制完成的单不挂账（2026-11-09，与物料管理上下文在购口径同口径）。
    /// ⚠️ 与 <see cref="FinishOrderWeight"/>（采购量，全额）/<see cref="FinishInWeight"/>（到货量，全额）不同，其余量列不受状态过滤。</summary>
    public decimal FinishPendingWeight { get; set; }
    public int FinishInStatus { get; set; }
    public decimal FinishOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 RemainingWeight）</summary>
    public decimal FinishPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal FinishNonPickOutWeight { get; set; }
    public int FinishOutStatus { get; set; }

    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal FinishOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal FinishOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal FinishOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal FinishOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本档到料批经「委外制成品发出」出库的重量（用于已投料侧非批次投入与未开卡委外制成比；不参与剩余计划扣减）</summary>
    public decimal FinishSubMfgRawWeight { get; set; }

    // G7: 库料使用（入方视角：本工单从仓库领用的料，仅统计来源入库批不属于本工单的部分）
    /// <summary>库料使用·未开卡(kg)：出库单记本工单、但尚未被任何工艺卡领用</summary>
    public decimal InventoryOutUnopenedWeight { get; set; }
    /// <summary>库料使用·本工单使用(kg)：已开工艺卡且工艺卡工单号 = 本工单号</summary>
    public decimal InventoryOutSelfUsedWeight { get; set; }

    // G7/G8 支数口径（定尺族核算计划外投料率）
    /// <summary>库料使用·未开卡(支)：与 InventoryOutUnopenedWeight 同源</summary>
    public int InventoryOutUnopenedQuantity { get; set; }
    /// <summary>库料使用·本工单使用(支)：与 InventoryOutSelfUsedWeight 同源</summary>
    public int InventoryOutSelfUsedQuantity { get; set; }

    // G8: 批号拆分投料
    /// <summary>批号拆分投料(kg)：SourceType=SplitFromNumber 的投料重量合计</summary>
    public decimal SplitInputWeight { get; set; }
    /// <summary>批号拆分投料(支)：与 SplitInputWeight 同源</summary>
    public int SplitInputQuantity { get; set; }

    /// <summary>投料倍率：取自本工单用料计划，无计划记 1</summary>
    public int InputMultiple { get; set; } = 1;

    // ========== Group 13: 原始投料有效流转 ==========
    public int ValidBatchCount { get; set; }
    public int ValidInputQuantity { get; set; }
    public decimal ValidInputWeight { get; set; }
    public decimal ValidOutputQty { get; set; }
    /// <summary>实时预损成支 = Σ 关联批次 RealtimePreLossOutputQty（只累计尚未报工的道次）</summary>
    public decimal RealtimePreLossOutputQty { get; set; }
    public decimal ValidOutputWeight { get; set; }
    // ========== Group 14: 返整执行 ==========
    public int? ReworkTheoreticalProduceQty { get; set; }
    public decimal? ReworkTheoreticalProduceWeight { get; set; }
    public decimal? PendingReworkOutputQty { get; set; }
    public decimal? PendingReworkOutputWeight { get; set; }
    public int ReworkStatus { get; set; }
    public string ReworkStatusText => IntStatusDisplayHelper.GetInputStatusText(ReworkStatus);
    public string? ReworkInputConsistency { get; set; }
    public string? ReworkInputConsistencyText => ReworkInputConsistency;
    public decimal ReworkTheoreticalOutputQty { get; set; }
    public decimal ReworkTheoreticalOutputWeight { get; set; }

    // ========== Group 15: 次品总量 ==========
    public int? ProcessInspectionDefectQty { get; set; }
    public int? FinalInspectionDefectQty { get; set; }

    /// <summary>实时次成支(支) = Σ 关联批次 RealtimeTheoreticalDefectQty（2026-11-13 起以批次物化列为唯一来源，不再按检验比折算）</summary>
    public decimal? ConvertedFinishedDefectQty { get; set; }

    /// <summary>实时次成重(kg) = Σ 关联批次 RealtimeTheoreticalDefectWeight（2026-11-13 起以批次物化列为唯一来源，不再按检验比折算）</summary>
    public decimal? ConvertedFinishedDefectWeight { get; set; }

    // ========== Group 12: 实际生产总流转（G13~G15 的汇整） ==========
    public decimal FlowOutputRatio { get; set; }
    public int FlowStatus { get; set; }
    public int FlowTotalBatchCount { get; set; }
    public int FlowIncompleteBatchCount { get; set; }
    public int FlowMaxRemainingWorkDays { get; set; }

    // ========== Group 16: 成品入库 ==========
    // 有效入库汇总（订单成品检验入库 + 订单成品免检转入入库，临界不计；内部字段，前端不单列展示）
    public DateTime? WarehousingStartDate { get; set; }
    public DateTime? WarehousingEndDate { get; set; }
    public int WarehousingTotalQty { get; set; }
    public decimal WarehousingTotalWeight { get; set; }
    public int WoWarehousingStatus { get; set; }
    public int OrderWarehousingStatus { get; set; }

    /// <summary>工单成品-有效入库总比(%)</summary>
    public decimal? EffectiveInboundRatio { get; set; }
    // 临界成品-检验入库
    public decimal? CriticalInboundRatio { get; set; }
    public DateTime? CriticalInboundStartDate { get; set; }
    public DateTime? CriticalInboundEndDate { get; set; }
    public int CriticalInboundQty { get; set; }
    public decimal CriticalInboundWeight { get; set; }
    // 临界成品-免检转入入库
    public decimal? CriticalExemptTransferRatio { get; set; }
    public DateTime? CriticalExemptTransferStartDate { get; set; }
    public DateTime? CriticalExemptTransferEndDate { get; set; }
    public int CriticalExemptTransferQty { get; set; }
    public decimal CriticalExemptTransferWeight { get; set; }
    // 订单成品-检验入库
    public decimal? OrderInboundRatio { get; set; }
    public DateTime? OrderInboundStartDate { get; set; }
    public DateTime? OrderInboundEndDate { get; set; }
    public int OrderInboundQty { get; set; }
    public decimal OrderInboundWeight { get; set; }
    // 订单成品-免检转入入库
    public decimal? OrderExemptTransferRatio { get; set; }
    public DateTime? OrderExemptTransferStartDate { get; set; }
    public DateTime? OrderExemptTransferEndDate { get; set; }
    public int OrderExemptTransferQty { get; set; }
    public decimal OrderExemptTransferWeight { get; set; }

    // ========== 显示用 ==========
    public string MaterialPlanStatusText => EnumHelper.GetDisplayName(MaterialPlanStatus);

    public string InputStatusText => IntStatusDisplayHelper.GetInputStatusText(InputStatus);

    public string FlowStatusText => IntStatusDisplayHelper.GetInputStatusText(FlowStatus);

    public string DelayPenaltyText => DelayPenalty ? "是" : "否";

    // ========== G4~G8 状态文本（5档） ==========
    public string PiercingSubStatusText => PlanExecutionStatusText(PiercingSubStatus);
    public string PiercingReturnStatusText => PlanExecutionStatusText(PiercingReturnStatus);
    public string SemiOrderStatusText => PlanExecutionStatusText(SemiOrderStatus);
    public string SemiInStatusText => PlanExecutionStatusText(SemiInStatus);
    public string FinishOrderStatusText => PlanExecutionStatusText(FinishOrderStatus);
    public string FinishInStatusText => PlanExecutionStatusText(FinishInStatus);
    public string PiercingOutStatusText => PlanExecutionStatusText(PiercingOutStatus);
    public string SemiOutStatusText => PlanExecutionStatusText(SemiOutStatus);
    public string FinishOutStatusText => PlanExecutionStatusText(FinishOutStatus);

    private static string PlanExecutionStatusText(int status) => IntStatusDisplayHelper.GetPlanExecutionStatusText(status);

    // ========== G3 汇总字段（工单号级，DTO 计算属性） ==========
    /// <summary>主号计划执行状态(0=无计划 1=未执行 2=执行中 3=计划落实)：计划/现可/缺失求和后按比例判定</summary>
    public int MaterialPlanExecutionStatus { get; set; }
    public string MaterialPlanExecutionStatusText => IntStatusDisplayHelper.GetMaterialPlanExecutionStatusText(MaterialPlanExecutionStatus);

    /// <summary>计划投料总重量(kg)：穿孔 + 荒管 + 成品 三档计划量之和</summary>
    public decimal TotalPlanWeight =>
        PiercingPlanWeight + SemiPlanWeight + FinishPlanWeight;

    /// <summary>现可投料总重量(kg)：G4委外到货 + G5采购到货 + G6采购到货（到货量口径：下单≠到货，未收货的量不视为"现可投料"）</summary>
    public decimal TotalAvailableWeight =>
        PiercingSubInWeight + SemiInWeight + FinishInWeight;

    /// <summary>理论缺失总料重量(kg)：计划投料总重量 − 现可投料总重量；
    /// 仅在缺口显著时取值，否则为 0（小缺口降噪）。显著 = 缺口 &gt; 计划投料总重×3%（InputConsistencyTolerance）
    /// **或** 缺口 &gt; 200kg（GapMinWeight）—— 两忽略条件取「且」，详见 <see cref="MaterialPlanToleranceProvider.IsSignificantGap"/></summary>
    public decimal TotalMissingWeight
    {
        get
        {
            var plan = TotalPlanWeight;
            var missing = plan - TotalAvailableWeight;
            return MaterialPlanToleranceProvider.IsSignificantGap(missing, plan) ? missing : 0m;
        }
    }

    /// <summary>未购量(kg)：三档「计划−已委外/已采购」缺口之和——圆棒穿孔(穿孔计划量−穿孔委外量) + 荒管采购(荒管计划量−荒管采购量) + 成品采购(成品计划量−成品采购量)；
    /// 逐档取 <c>Max(0, 缺口)</c>，**不门控、不降噪**（2026-11-09 与「待委外/待购量」三明细列统一口径）：超量下单的档计 0、小缺口如实计入；
    /// 未购口径用「委外量/采购量」（下单口径，非到货），故与现可投料总重的到货口径不同</summary>
    public decimal UnpurchasedWeight =>
        Math.Max(0m, PiercingPlanWeight - PiercingSubOutWeight)
        + Math.Max(0m, SemiPlanWeight - SemiOrderWeight)
        + Math.Max(0m, FinishPlanWeight - FinishOrderWeight);

    /// <summary>待委外(kg) = Max(0, 穿孔计划量 − 穿孔委外量)。
    /// 与物料上下文「圆钢待穿孔」缺少量同口径：不门控、不下负（超量委外时计 0）。
    /// ⚠️ 与汇总列 <see cref="UnpurchasedWeight"/> 同口径（2026-11-09 起统一不门控）。</summary>
    public decimal PiercingPendingOutsourceWeight => Math.Max(0m, PiercingPlanWeight - PiercingSubOutWeight);

    /// <summary>待购量(kg) = Max(0, 荒管计划量 − 荒管采购量)。
    /// 与物料上下文「荒管待购」缺少量同口径：不门控、不下负。
    /// ⚠️ 勿与 <see cref="SemiPendingWeight"/>（荒管待货=已购未到）混淆。</summary>
    public decimal SemiPendingPurchaseWeight => Math.Max(0m, SemiPlanWeight - SemiOrderWeight);

    /// <summary>待购量(kg) = Max(0, 成品计划量 − 成品采购量)。
    /// 与物料上下文「成品待购」缺少量同口径：不门控、不下负。
    /// ⚠️ 勿与 <see cref="FinishPendingWeight"/>（成品待货=已购未到）混淆。</summary>
    public decimal FinishPendingPurchaseWeight => Math.Max(0m, FinishPlanWeight - FinishOrderWeight);

    /// <summary>实际已投料量(kg) = 投料总重量(InputWeight)</summary>
    public decimal ActualInputWeight => InputWeight;

    // ===== G4「用料计划及执行实况」新列（2026-11-09 重构，键名与前端列 Key 一一对应） =====

    /// <summary>计划-投料总重(kg) = 穿孔 + 荒管 + 成品 三档计划量之和</summary>
    public decimal PlanTotalWeight => PiercingPlanWeight + SemiPlanWeight + FinishPlanWeight;

    /// <summary>计划-已购量(kg) = 三档已下单量之和（穿孔委外量 + 荒管采购量 + 成品采购量），不门控、不推导</summary>
    public decimal PlanOrderedWeight => PiercingSubOutWeight + SemiOrderWeight + FinishOrderWeight;

    /// <summary>已购-到料(kg) = 三档到货量之和（穿孔委外已回收 + 荒管已到货 + 成品已到货，到货量口径）</summary>
    public decimal ArrivedTotalWeight => PiercingSubInWeight + SemiInWeight + FinishInWeight;

    /// <summary>已购-未到(kg) = 三档待回收/未到货量之和</summary>
    public decimal OrderedPendingWeight =>
        PiercingSubPendingWeight + SemiPendingWeight + FinishPendingWeight;

    /// <summary>
    /// 生产领用-到料未出库(kg) = 三档「到料批当前在库剩余重量」之和。
    /// ⚠️ 2026-11-25 起不再用「到料量 − 生产领用出库」减法，直读 <c>InventoryBatch.RemainingWeight</c>；
    /// 非生产领用出库单列到 <see cref="NonPickOutTotalWeight"/>。
    /// 不变式：到料量 = 生产领用-到料未出库 + 非生产领用出库 + 四档之和。
    /// </summary>
    public decimal ArrivedPendingOutWeight =>
        PiercingPendingOutWeight + SemiPendingOutWeight + FinishPendingOutWeight;

    /// <summary>非生产领用出库(kg) = 三档到料批上除生产领料外的出库合计（销售/退货/委外/其它，按 InventoryBatchId 关联）</summary>
    public decimal NonPickOutTotalWeight =>
        PiercingNonPickOutWeight + SemiNonPickOutWeight + FinishNonPickOutWeight;

    /// <summary>到料出库-未开卡(kg) = 三档「本工单未开卡」之和</summary>
    public decimal OutSelfUnopenedTotalWeight =>
        PiercingOutSelfUnopenedWeight + SemiOutSelfUnopenedWeight + FinishOutSelfUnopenedWeight;

    /// <summary>到料出库-未开卡被挪用(kg) = 三档「挪用其它未开卡」之和</summary>
    public decimal OutOtherUnopenedTotalWeight =>
        PiercingOutOtherUnopenedWeight + SemiOutOtherUnopenedWeight + FinishOutOtherUnopenedWeight;

    /// <summary>到料出库-已开卡(kg) = 三档「本工单已开卡使用」之和</summary>
    public decimal OutSelfUsedTotalWeight =>
        PiercingOutSelfUsedWeight + SemiOutSelfUsedWeight + FinishOutSelfUsedWeight;

    /// <summary>到料出库-开卡被挪用(kg) = 三档「挪用其它已开卡」之和</summary>
    public decimal OutOtherUsedTotalWeight =>
        PiercingOutOtherUsedWeight + SemiOutOtherUsedWeight + FinishOutOtherUsedWeight;

    /// <summary>计划外投料-库料未开卡(kg) = 库料使用未开卡（与 G7「库料使用」同源）</summary>
    public decimal OtherInventoryUnopenedWeight => InventoryOutUnopenedWeight;

    /// <summary>计划外投料-库料开卡(kg) = 库料使用本工单已开卡（与 G7「库料使用」同源）</summary>
    public decimal OtherInventoryUsedWeight => InventoryOutSelfUsedWeight;

    /// <summary>计划外投料-批次拆分(kg) = 编号拆分投料（与 G9「批号拆分投料」同源）</summary>
    public decimal OtherSplitInputWeight => SplitInputWeight;

    /// <summary>
    /// 总量-待投料(kg) = 未购量(不门控) + 已购未到 + 生产领用-到料未出库 + 到料出库未开卡 + 其它投料库料未开卡。
    /// ⚠️ 不含「非生产领用出库」：那部分料已离库、不可能再投料。
    /// </summary>
    public decimal PendingInputTotalWeight =>
        UnpurchasedWeight + OrderedPendingWeight + ArrivedPendingOutWeight
        + OutSelfUnopenedTotalWeight + OtherInventoryUnopenedWeight;

    /// <summary>总量-批次已投料(kg) = 到料出库已开卡 + 计划外投料库料开卡 + 计划外投料批次拆分（方案 A）</summary>
    public decimal TotalBatchInputWeight =>
        OutSelfUsedTotalWeight + OtherInventoryUsedWeight + OtherSplitInputWeight;

    // ===== G4 估算列（2026-11-10 新增；计划外/被挪用两率与「工单满足率」同基数，估算总比 2026-11-13 改为「已投料+未投料」） =====

    /// <summary>
    /// 计划外投料率(%) = 三类计划外投料折算到成品侧后与工单需求的比值。
    /// 非定尺（重量口径）= (库料开卡 + 批次拆分 + 0.9 × 库料未开卡) × 计划成品率 ÷ 总重量 × 100；
    /// 定尺族（支数口径）= ROUND((库料开卡支数 + 批次拆分支数 + 0.9 × 库料未开卡支数) × 投料倍率 × 计划成品率) ÷ 总支数 × 100。
    /// （2026-11-13：满足率改成品侧口径，本率同乘计划成品率以便与满足率加减）
    /// 公式唯一出口见 <see cref="MaterialPlanEstimateHelper.ComputeUnplannedInputRate"/>。
    /// </summary>
    public decimal UnplannedInputRate =>
        MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            LengthStatus.IsFixedFamily(),
            TotalQuantity, InputMultiple,
            InventoryOutSelfUsedQuantity, SplitInputQuantity, InventoryOutUnopenedQuantity,
            TotalWeight, InventoryOutSelfUsedWeight, SplitInputWeight, InventoryOutUnopenedWeight);

    /// <summary>
    /// 被挪用投料率(%) = 生产侧 + 外购侧（各自计划重量为分母、各自满足率为乘数）。
    /// 被挪用 = 到料出库·未开卡被挪用 + 到料出库·开卡被挪用；计划重量 ≤ 0 时该侧记 0（防除零）。
    /// 公式唯一出口见 <see cref="MaterialPlanEstimateHelper.ComputeDivertedInputRate"/>。
    /// </summary>
    public decimal DivertedInputRate =>
        MaterialPlanEstimateHelper.ComputeDivertedInputRate(
            ProductionPlanRate, PurchasePlanRate,
            PiercingPlanWeight + SemiPlanWeight, FinishPlanWeight,
            PiercingOutOtherUnopenedWeight + PiercingOutOtherUsedWeight
                + SemiOutOtherUnopenedWeight + SemiOutOtherUsedWeight,
            FinishOutOtherUnopenedWeight + FinishOutOtherUsedWeight);

    /// <summary>
    /// 未投料·计划内剩余重量(kg) = Σ 三档 Max(0, 计划 − 本工单已开卡 − 挪用未开卡 − 挪用已开卡 − 非生产领用出库)。
    /// ⚠️ 2026-12-05：只扣非生产领用出库（三档 NonPickOut 全部量）；委外已发原料是其中分支，不再重复扣。
    /// </summary>
    public decimal RemainingPlanWeight =>
        MaterialPlanEstimateHelper.ComputeRemainingPlanWeight(
            PiercingPlanWeight, PiercingOutSelfUsedWeight,
            PiercingOutOtherUnopenedWeight + PiercingOutOtherUsedWeight,
            SemiPlanWeight, SemiOutSelfUsedWeight,
            SemiOutOtherUnopenedWeight + SemiOutOtherUsedWeight,
            FinishPlanWeight, FinishOutSelfUsedWeight,
            FinishOutOtherUnopenedWeight + FinishOutOtherUsedWeight,
            PiercingNonPickOutWeight, SemiNonPickOutWeight, FinishNonPickOutWeight);

    /// <summary>未投料·计划内折算率(%) = 剩余计划重量 ÷ 计划总重量 × 用料计划满足率</summary>
    public decimal RemainingPlanRate =>
        MaterialPlanEstimateHelper.ComputeRemainingPlanRate(
            PiercingPlanWeight + SemiPlanWeight + FinishPlanWeight, RemainingPlanWeight, MaterialPlanRate);

    /// <summary>未投料·计划外折算率(%) = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100</summary>
    public decimal UnopenedPendingRate =>
        MaterialPlanEstimateHelper.ComputeUnopenedPendingRate(TotalWeight, InventoryOutUnopenedWeight);

    /// <summary>
    /// 估算投料总比(%) = 已投料比（工单流转比 + 订单成品免检转入工单比）+ 未投料计划内折算率 + 未投料计划外折算率
    /// + 未开卡委外制成比（钳制到 [0, 999]）。
    /// ⚠️ 2026-11-13 第二轮改为「已投料 + 未投料」口径；计划外投料率 / 被挪用投料率不再参与本式。
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」；委外已发原料是其中分支，
    /// 不再重复扣 SubMfgRaw。D = 未开卡委外制成比单独计入；A 不含「委外制成比」，
    /// 回收后开卡经工单流转比计一次，避免重复计量。
    /// </summary>
    public decimal EstimatedInputRatio =>
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(
            FlowOutputRatio, OrderExemptTransferRatio ?? 0m, RemainingPlanRate, UnopenedPendingRate,
            SubProdUnopenedMadeRatio ?? 0m);

    /// <summary>
    /// 估算用料状态：按「估算投料总比」判定，与「用料计划状态」共用统一口径
    /// （0=未计划 1=部分 2=满足 3=超量；满足率已是成品侧口径，达 100% 即满足，阈值来自配置表）。
    /// 阈值可配置，故由服务端刷新时落库，此处仅做展示映射。
    /// </summary>
    public MaterialPlanStatus EstimatedInputStatus { get; set; }

    public string EstimatedInputStatusText => EnumHelper.GetDisplayName(EstimatedInputStatus);

    /// <summary>
    /// 用投料核查（0 =「-」正常，1 =「疑问」）：
    /// 「总量-待投料」&gt; 0 <b>且</b>（工单流转状态 = 满足(2) / 超量(3)，<b>或</b> 工单关注 = 工单完成(1)）→ 疑问。
    /// 语义：账上还挂着未投完的料，但生产侧已宣称不再需要投料 → 数据矛盾，需人工核查。
    /// 2026-11-14 起替代原「到料实投一致性」七档判定（原 ±3% 超投/少投/阶段门控逻辑已全部清除）。
    /// </summary>
    public int PlanInputConsistency =>
        PendingInputTotalWeight > 0m
        && (FlowStatus == 2 || FlowStatus == 3 || ScheduleStage == 1) ? 1 : 0;

    public string PlanInputConsistencyText => IntStatusDisplayHelper.GetPlanInputConsistencyText(PlanInputConsistency);

    // ========== Group 17: 实时关注 ==========
    /// <summary>订单执行阶段（OrderListSummary.ScheduleStage，该订单全部工单归并；null=订单读模型缺失）</summary>
    public int? OrderScheduleStage { get; set; }

    /// <summary>订单工单分布（该订单全部工单按阶段计数，固定顺序 锁/产/检/停/完，零值省略；无数据 "-"）</summary>
    public string? OrderWorkOrderDistribution { get; set; }

    public int ScheduleStage { get; set; }
    public int? TotalRemainingWorkDays { get; set; }
    public int? CapacityWorkDays { get; set; }
    public string? UrgencyLevel { get; set; }
    public DateTime? EstimatedProcessCompletionDate { get; set; }
    public int? DaysDiffFromDelivery { get; set; }
    public string? RawMaterialLockRemark { get; set; }

    // ========== Group 16 状态文本（入库状态） ==========
    public string WoWarehousingStatusText => IntStatusDisplayHelper.GetWarehousingStatusText(WoWarehousingStatus);

    public string OrderWarehousingStatusText => IntStatusDisplayHelper.GetWarehousingStatusText(OrderWarehousingStatus);

    // ========== Group 17 工单关注文本 ==========
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);

    /// <summary>订单执行阶段简写文本（未排/原锁/在产/成检/暂停/完成）</summary>
    public string OrderScheduleStageText => IntStatusDisplayHelper.GetOrderScheduleStageText(OrderScheduleStage);

    // ========== Group 18: 在产节点待量（16 个生产模式，属性名 = 生产模式英文 Key） ==========
    public decimal? RoughTubeProcessing { get; set; }
    public decimal? InProcessRepair { get; set; }
    public decimal? ColdRoll110 { get; set; }
    public decimal? ColdRoll90 { get; set; }
    public decimal? ColdRoll60 { get; set; }
    public decimal? ColdRoll50 { get; set; }
    public decimal? ColdRoll30 { get; set; }
    public decimal? ColdRoll20 { get; set; }
    public decimal? LD50 { get; set; }
    public decimal? ThreeRollColdRoll { get; set; }
    public decimal? LD15 { get; set; }
    public decimal? ColdDraw { get; set; }
    public decimal? PipeBending { get; set; }
    public decimal? PipeCorrugating { get; set; }
    public decimal? PipeFinning { get; set; }
    public decimal? AdditionalFinalInspection { get; set; }
    /// <summary>现生产模式：剩余工量最大的活跃批次当前所在生产模式（未产为空）</summary>
    public string? CurrentProcess { get; set; }
    /// <summary>后生产模式：现生产模式序号 + 1 对应的生产模式（缺号为空）</summary>
    public string? NextProcess { get; set; }
    public string? ProductionAttentionProcess { get; set; }
    public int? MaxBatchRemainingWorkDays { get; set; }

    // ========== Group 2: 工单需求调整 ==========
    public bool IsUrging { get; set; }
    public bool IsBatchDelivery { get; set; }
    public bool IsPaused { get; set; }
    public bool IsForceCompleted { get; set; }
    public string? AdjustmentRemark { get; set; }

    // ========== Group 19: 委外制成品-生产侧 ==========
    public decimal? SubProdMadeRatio { get; set; }

    /// <summary>
    /// 开卡委外制成比(%) = 生产侧委外回厂的目标品（入库来源 = 委外制成品 <c>SubcontractManufacturing</c> 的回收仓库批）
    /// 被本厂生产批次领用（<c>ProductionBatchInventory</c> 领用行）的支/重量 ÷ 工单需求。
    /// <para>开卡判定：只要生产批次领用了该回收仓库批即算开卡，被挪用给其它工单投产同样算本工单已开卡；
    /// 不限制领用批次类型；检验侧委外回厂批不参与（不属于「投料开卡」）。</para>
    /// 用作 <see cref="SubProdUnopenedMadeRatio"/> 的被减数——只减委外回厂已开卡部分，不含纯自产产出
    /// （避免混合工单中自产产出被误减导致低估）。由服务端跨工单按领用行汇总后落库。
    /// </summary>
    public decimal? SubProdOpenedMadeRatio { get; set; }

    /// <summary>
    /// 未开卡委外制成比(%) = 「有效委外制成比」− 开卡委外制成比 <see cref="SubProdOpenedMadeRatio"/>，钳制 ≥ 0。
    /// 含义 = 委外制成品中「尚未开卡」的部分（未回收 + 回收未开卡）占工单需求的比值。
    /// <para>有效委外制成比按回收状态二分：</para>
    /// <list type="bullet">
    /// <item>回收未结束（非已完成/超量回收）：用计划 <see cref="SubProdMadeRatio"/>（目标成量 ÷ 工单需求）。</item>
    /// <item>回收已结束（已完成 <see cref="SubcontractOrderStatus.Completed"/> 或超量回收 <see cref="SubcontractOrderStatus.OverReceived"/>）：
    ///   用实际回收量 ÷ 工单需求替换（定尺族按回收成支 ÷ 工单支数；非定尺按回收成重 ÷ 工单总重）。</item>
    /// </list>
    /// <para>⚠️ 被减数取「开卡委外制成比」（生产侧回厂批被本厂生产批次领用的部分），不是整个工单流转比——后者含纯自产产出，
    /// 用它减会把自产部分一并减掉、混合工单低估。不免检转入比 <see cref="OrderExemptTransferRatio"/>（成品侧入库，与「开卡」无关）。</para>
    /// <para>计算属性，不落库、不参与读模型落库与排序筛选。</para>
    /// </summary>
    public decimal? SubProdUnopenedMadeRatio
    {
        get
        {
            if (!SubProdMadeRatio.HasValue)
                return null;

            // 回收已结束（已完成/超量回收）→ 以实际回收量替代计划目标量
            var recoveryFinished = SubProdRecoveryStatus is SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived;
            return MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
                LengthStatus.IsFixedFamily(), SubProdMadeRatio, recoveryFinished,
                SubProdRecoveredQty, TotalQuantity, SubProdRecoveredWeight, TotalWeight,
                SubProdOpenedMadeRatio ?? 0m);
        }
    }
    public DateTime? SubProdStartDate { get; set; }
    public DateTime? SubProdRequireRecoveryDate { get; set; }
    public int? SubProdRawQty { get; set; }
    public decimal? SubProdRawWeight { get; set; }
    public int? SubProdTargetQty { get; set; }
    public decimal? SubProdTargetWeight { get; set; }
    public SubcontractOrderStatus? SubProdRecoveryStatus { get; set; }
    public DateTime? SubProdRecoveryDeadline { get; set; }
    public int? SubProdRecoveredQty { get; set; }
    public decimal? SubProdRecoveredWeight { get; set; }

    public string? SubProdRecoveryStatusText =>
        SubProdRecoveryStatus.HasValue ? EnumHelper.GetDisplayName(SubProdRecoveryStatus.Value) : null;

    // ========== Group 20: 委外制成品-检验侧 ==========
    public decimal? SubInspMadeRatio { get; set; }
    public DateTime? SubInspStartDate { get; set; }
    public DateTime? SubInspRequireRecoveryDate { get; set; }
    public int? SubInspRawQty { get; set; }
    public decimal? SubInspRawWeight { get; set; }
    public int? SubInspTargetQty { get; set; }
    public decimal? SubInspTargetWeight { get; set; }
    public SubcontractOrderStatus? SubInspRecoveryStatus { get; set; }
    public DateTime? SubInspRecoveryDeadline { get; set; }
    public int? SubInspRecoveredQty { get; set; }
    public decimal? SubInspRecoveredWeight { get; set; }

    public string? SubInspRecoveryStatusText =>
        SubInspRecoveryStatus.HasValue ? EnumHelper.GetDisplayName(SubInspRecoveryStatus.Value) : null;

    // ========== 生产流转性（实体字段，RefreshAllAsync 时计算填入） ==========
    public string? ProductionFlowProperty { get; set; }
}
