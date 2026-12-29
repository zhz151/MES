using MES.Core.Enums;

namespace MES.Data.Entities.WorkOrder;

/// <summary>
/// 工单执行状况汇总表（物化读模型）
/// 通过 [即时更新] 按钮手动刷新，不提供手工增删改
/// </summary>
public class WorkOrderExecutionSummary : BaseEntity
{
    // ========== 工单标识 ==========
    /// <summary>工单ID（唯一，一个工单一条记录）</summary>
    public int WorkOrderId { get; set; }

    /// <summary>工单号</summary>
    public string WorkOrderNo { get; set; } = null!;

    // ========== Group 1: 工单基础数据 ==========
    public string Salesman { get; set; } = null!;
    /// <summary>客户简称（从 SalesOrder.CustomerShortName 快照）</summary>
    public string CustomerShortName { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public string SettlementMethod { get; set; } = null!;
    public string SalesOrderNo { get; set; } = null!;
    public string MaterialName { get; set; } = null!;
    public string DeliveryState { get; set; } = null!;
    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;
    public string LengthStatus { get; set; } = null!;
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalMeters { get; set; }
    public decimal TotalWeight { get; set; }

    // ========== Group 3: 用料计划及执行实况（G4~G11 的汇整） ==========
    /// <summary>工单用料计划状态(0=未计划 1=部分 2=满足 3=超量)</summary>
    public int MaterialPlanStatus { get; set; }

    /// <summary>计划用料成品比(%)：总可产成品量 ÷ 工单合同成品需求，与 WorkOrderListSummary.MaterialPlanRate 同源（2026-12-30 起）</summary>
    public decimal MaterialPlanRate { get; set; }

    /// <summary>实购成品比(%)：三档（穿孔/荒管/成品）实购单据按工单口径合并连加后的成品比（2026-12-30 起，与用料计划无关）</summary>
    public decimal? ActualMaterialPlanRate { get; set; }

    /// <summary>生产侧成品比(%)：荒管采购 + 圆棒穿孔（经生产折算：定尺按支数×投料倍率、非定尺按重量×成材率）</summary>
    public decimal ProductionPlanRate { get; set; }

    /// <summary>外购侧成品比(%)：成品采购（直采成品、不经生产、不乘率）</summary>
    public decimal PurchasePlanRate { get; set; }

    /// <summary>估算用料状态(0=未计划 1=部分 2=满足 3=超量)：按「估算投料总比」判定，
    /// 与「用料计划状态」共用 PlanRateCalculator.EvaluateStatus 与配置表阈值（成品比已是成品侧口径，100% 即满足，超量上限统一 112%）</summary>
    public int EstimatedInputStatus { get; set; }

    /// <summary>计划执行状态(0=无计划 1=未执行 2=执行中 3=计划落实)：本工单 G4~G10 执行状态</summary>
    public int MaterialPlanExecutionStatus { get; set; }

    /// <summary>工艺周期（天）：用于 G16 剩余工量计算，取值由 RefreshAllAsync 兜底处理</summary>
    public int ProcessCycle { get; set; }

    /// <summary>用料占比文本：如"穿105% 荒160% 成20%"（顺序 穿→荒→成，只列 &gt; 0 的分类）</summary>
    public string? MaterialPlanProportion { get; set; }

    /// <summary>理论截止投料日：交货日-(本工单最大工艺周期+产能工量)，来自用料计划总览</summary>
    public DateTime? TheoreticalCutoffDate { get; set; }

    /// <summary>截止到料日：仓库实际到料（G4~G6 委外/采购进库）与出库（G7/G8 生产领用）动作日期的最大值，仅与仓库到料+出库相关</summary>
    public DateTime? CutoffArrivalDate { get; set; }

    // ========== Group 3: 圆棒穿孔计划执行 ==========
    /// <summary>计划量(kg)</summary>
    public decimal PiercingPlanWeight { get; set; }
    /// <summary>委外量(kg)</summary>
    public decimal PiercingSubOutWeight { get; set; }
    /// <summary>计划状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int PiercingSubStatus { get; set; }
    /// <summary>实购量(kg)：直接取圆棒穿孔委外子项（强制完成取实收），与委外量恒等（2026-12-30 起）</summary>
    public decimal PiercingActualOrderWeight { get; set; }
    /// <summary>实购成品比(%)：圆棒穿孔实购单据按工单口径折算的成品比（2026-12-30 起）</summary>
    public decimal? PiercingActualMaterialPlanRate { get; set; }
    /// <summary>实购支数(支)：圆棒穿孔委外子项（强制完成取实收回支数）合计（2026-12-30 起）</summary>
    public int? PiercingActualOrderQuantity { get; set; }
    /// <summary>已回收量(kg)</summary>
    public decimal PiercingSubInWeight { get; set; }
    /// <summary>待回收量(kg)</summary>
    public decimal PiercingSubPendingWeight { get; set; }
    /// <summary>执行状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int PiercingReturnStatus { get; set; }
    /// <summary>出库量(kg)：委外回收入库批的生产领用出库合计</summary>
    public decimal PiercingOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 InventoryBatch.RemainingWeight）</summary>
    public decimal PiercingPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal PiercingNonPickOutWeight { get; set; }
    /// <summary>出库状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int PiercingOutStatus { get; set; }
    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal PiercingOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal PiercingOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal PiercingOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal PiercingOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本工单该档到料批经「委外制成品发出」出库的重量合计（用于已投料侧非批次投入，按链去重后计入；不参与剩余计划扣减）</summary>
    public decimal PiercingSubMfgRawWeight { get; set; }

    // ========== Group 4: 荒管采购计划执行 ==========
    /// <summary>计划量(kg)</summary>
    public decimal SemiPlanWeight { get; set; }
    /// <summary>采购量(kg)</summary>
    public decimal SemiOrderWeight { get; set; }
    /// <summary>计划状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int SemiOrderStatus { get; set; }
    /// <summary>实购量(kg)：直接取荒管采购订单（强制完成取实收），与采购量恒等（2026-12-30 起）</summary>
    public decimal SemiActualOrderWeight { get; set; }
    /// <summary>实购成品比(%)：荒管采购实购单据按工单口径折算的成品比（2026-12-30 起）</summary>
    public decimal? SemiActualMaterialPlanRate { get; set; }
    /// <summary>实购支数(支)：荒管采购订单（强制完成取实收）合计（2026-12-30 起）</summary>
    public int? SemiActualOrderQuantity { get; set; }
    /// <summary>已到货量(kg)</summary>
    public decimal SemiInWeight { get; set; }
    /// <summary>未到货量(kg)</summary>
    public decimal SemiPendingWeight { get; set; }
    /// <summary>执行状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int SemiInStatus { get; set; }
    /// <summary>出库量(kg)：荒管采购入库批的生产领用出库合计</summary>
    public decimal SemiOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 InventoryBatch.RemainingWeight）</summary>
    public decimal SemiPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal SemiNonPickOutWeight { get; set; }
    /// <summary>出库状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int SemiOutStatus { get; set; }
    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal SemiOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal SemiOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal SemiOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal SemiOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本工单该档到料批经「委外制成品发出」出库的重量合计（用于已投料侧非批次投入，按链去重后计入；不参与剩余计划扣减）</summary>
    public decimal SemiSubMfgRawWeight { get; set; }

    // ========== Group 5: 成品采购计划执行 ==========
    /// <summary>计划量(kg)</summary>
    public decimal FinishPlanWeight { get; set; }
    /// <summary>采购量(kg)</summary>
    public decimal FinishOrderWeight { get; set; }
    /// <summary>计划状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int FinishOrderStatus { get; set; }
    /// <summary>实购量(kg)：直接取成品采购订单（强制完成取实收），与采购量恒等（2026-12-30 起）</summary>
    public decimal FinishActualOrderWeight { get; set; }
    /// <summary>实购成品比(%)：成品采购实购单据按工单口径折算的成品比（2026-12-30 起）</summary>
    public decimal? FinishActualMaterialPlanRate { get; set; }
    /// <summary>实购支数(支)：成品采购订单（强制完成取实收）合计（2026-12-30 起）</summary>
    public int? FinishActualOrderQuantity { get; set; }
    /// <summary>已到货量(kg)</summary>
    public decimal FinishInWeight { get; set; }
    /// <summary>未到货量(kg)</summary>
    public decimal FinishPendingWeight { get; set; }
    /// <summary>执行状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int FinishInStatus { get; set; }
    /// <summary>出库量(kg)：成品采购入库批的生产领用出库合计</summary>
    public decimal FinishOutWeight { get; set; }
    /// <summary>生产领用-到料未出库(kg) = 到料批当前在库剩余重量合计（2026-11-25 改读 InventoryBatch.RemainingWeight）</summary>
    public decimal FinishPendingOutWeight { get; set; }
    /// <summary>非生产领用出库(kg)：到料批上除生产领料外的出库合计（销售/退货/委外/其它），按 InventoryBatchId 关联</summary>
    public decimal FinishNonPickOutWeight { get; set; }
    /// <summary>出库状态：0无计划 1未执行 2部分 3已完成 4异常</summary>
    public int FinishOutStatus { get; set; }
    /// <summary>出库本工单未开卡(kg)：尚未开卡，且出库单工单号 = 入库批工单号</summary>
    public decimal FinishOutSelfUnopenedWeight { get; set; }
    /// <summary>出库挪用其它未开卡(kg)：尚未开卡，且出库单工单号 ≠ 入库批工单号（含空 / 「非工单」）</summary>
    public decimal FinishOutOtherUnopenedWeight { get; set; }
    /// <summary>出库本工单使用(kg)：已开工艺卡，且工艺卡工单号 = 入库批工单号</summary>
    public decimal FinishOutSelfUsedWeight { get; set; }
    /// <summary>出库挪用其它(kg)：已开工艺卡，但工艺卡工单号 ≠ 入库批工单号</summary>
    public decimal FinishOutOtherUsedWeight { get; set; }
    /// <summary>委外制成品已发原料(kg)：本工单该档到料批经「委外制成品发出」出库的重量合计（用于已投料侧非批次投入，按链去重后计入；不参与剩余计划扣减）</summary>
    public decimal FinishSubMfgRawWeight { get; set; }

    // ========== Group 6: 库料使用（入方视角：本工单从仓库领用的料，按采购关联排除来源入库批属于本工单的部分） ==========
    /// <summary>库料使用·未开卡(kg)：出库单记本工单、但尚未被任何工艺卡领用</summary>
    public decimal InventoryOutUnopenedWeight { get; set; }
    /// <summary>库料使用·本工单使用(kg)：已开工艺卡且工艺卡工单号 = 本工单号</summary>
    public decimal InventoryOutSelfUsedWeight { get; set; }

    // ========== Group 7: 批号拆分投料（源批次工单号恒为「非工单」，无未开卡/挪用维度） ==========
    /// <summary>批号拆分投料(kg)：SourceType=SplitFromNumber 的投料重量合计</summary>
    public decimal SplitInputWeight { get; set; }

    // ========== G4 计划外投料率辅助：三类计划外投料的「支数」口径（定尺族按支数×投料倍率核算） ==========
    /// <summary>库料使用·未开卡(支)：与 <see cref="InventoryOutUnopenedWeight"/> 同源，按出库单支数合计</summary>
    public int InventoryOutUnopenedQuantity { get; set; }

    /// <summary>库料使用·本工单使用(支)：与 <see cref="InventoryOutSelfUsedWeight"/> 同源，按投料支数合计</summary>
    public int InventoryOutSelfUsedQuantity { get; set; }

    /// <summary>批号拆分投料(支)：与 <see cref="SplitInputWeight"/> 同源，按投料支数合计</summary>
    public int SplitInputQuantity { get; set; }

    /// <summary>投料倍率：取自本工单用料计划（穿孔/荒管/成品任一），无计划记 1；定尺族核算计划外投料率与估算用料使用</summary>
    public int InputMultiple { get; set; } = 1;

    // ========== G4 估算用料基数（2026-12-30 起，按三档实购基数反算，不依赖计划表） ==========
    /// <summary>未购量(kg)：三档实购基数合并反算（定尺族按支数取整、非定尺按重量）；无实购基数兜底走计划明细口径</summary>
    public decimal UnpurchasedWeight { get; set; }

    /// <summary>未购料成品比(%) = Max(0, (工单需求 − 实购折成品量) ÷ 工单需求 × 100)</summary>
    public decimal UnpurchasedMaterialPlanRate { get; set; }

    /// <summary>已购未投料成品比(%) = Max(0, 实购折成品量 − 采购链已消耗折算) ÷ 工单需求 × 100</summary>
    public decimal PurchasedPendingMaterialPlanRate { get; set; }

    // ========== Group 11: 原始投料（所有关联批次） ==========
    // 前端显示为 G11：原始投料
    /// <summary>投料起始日</summary>
    public DateTime? InputStartDate { get; set; }

    /// <summary>投料截止日</summary>
    public DateTime? InputEndDate { get; set; }

    /// <summary>投料总批次数</summary>
    public int TotalBatchCount { get; set; }

    /// <summary>投料总支数（SUM InputQuantity）</summary>
    public int InputQuantity { get; set; }

    /// <summary>投料总重量（SUM InputWeight）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>投料成品支数 = Σ 关联批次 TheoreticalOutputQty（2026-11-13 起以批次物化列为唯一来源）</summary>
    public decimal TheoreticalOutputQty { get; set; }

    /// <summary>投料预损成支 = Σ 关联批次 PreLossOutputQty（仅定尺族批次有值，非定尺批次计 0）</summary>
    public decimal PreLossOutputQty { get; set; }

    /// <summary>投料成品重量(kg) = Σ 关联批次 TheoreticalOutputWeight（2026-11-13 起以批次物化列为唯一来源）</summary>
    public decimal TheoreticalOutputWeight { get; set; }

    /// <summary>工单投料比(%) =（投料成品支 − 投料预损成支）÷ 工单支数 × 100（2026-11-13 起按支数折算，定尺/非定尺统一）</summary>
    public decimal InputOutputRatio { get; set; }

    /// <summary>工单投料状态(0=未投料 1=部分 2=满足)</summary>
    public int InputStatus { get; set; }

    // ========== Group 13: 原始投料有效流转（排除作废批次） ==========
    // 前端显示为 G13：合格流转
    /// <summary>有效在产批次数（排除 Cancelled）</summary>
    public int ValidBatchCount { get; set; }

    /// <summary>有效投料总支数（SUM CurrentValidQty）</summary>
    public int ValidInputQuantity { get; set; }

    /// <summary>有效投料总重量（SUM CurrentValidWeight）</summary>
    public decimal ValidInputWeight { get; set; }

    /// <summary>实时成品支数 = Σ 关联批次 RealtimeTheoreticalOutputQty（2026-11-13 起以批次物化列为唯一来源，实际流转不扣次品）</summary>
    public decimal ValidOutputQty { get; set; }

    /// <summary>
    /// 实时预损成支 = Σ 关联批次 RealtimePreLossOutputQty（仅定尺族批次有值，非定尺批次计 0）：
    /// 只累计尚无报工数据的冷轧类 / 冷拔 / 附加成检道次；全部完成 → 0
    /// </summary>
    public decimal RealtimePreLossOutputQty { get; set; }

    /// <summary>实时成品重量(kg) = Σ 关联批次 RealtimeTheoreticalOutputWeight（2026-11-13 起以批次物化列为唯一来源，实际流转不扣次品）</summary>
    public decimal ValidOutputWeight { get; set; }

    // ========== Group 15: 次品总量（过程检/成检次品聚合，仅订单成品批次） ==========
    // 前端显示为 G15：次品总量（位于合格流转之后）
    /// <summary>过程检次品总支(支) = Σ 过程检验记录 DefectTotalQuantity</summary>
    public int? ProcessInspectionDefectQty { get; set; }

    /// <summary>成检次品总支(支) = Σ 成品检验记录 DefectTotalQuantity</summary>
    public int? FinalInspectionDefectQty { get; set; }

    /// <summary>实时次成支(支) = Σ 关联批次 RealtimeTheoreticalDefectQty（2026-11-13 起不再按检验比折算，属性名沿用历史命名）</summary>
    public decimal? ConvertedFinishedDefectQty { get; set; }

    /// <summary>实时次成重(kg) = Σ 关联批次 RealtimeTheoreticalDefectWeight（2026-11-13 起不再按检验比折算，属性名沿用历史命名）</summary>
    public decimal? ConvertedFinishedDefectWeight { get; set; }

    // ========== Group 12: 实际生产总流转（G13~G15 的汇整） ==========
    // 前端显示为 G12：有效流转
    /// <summary>流转成品比(%)</summary>
    public decimal FlowOutputRatio { get; set; }

    /// <summary>有效流转状态(0=未投料 1=部分 2=满足)</summary>
    public int FlowStatus { get; set; }

    /// <summary>总批次数（制造物品=订单成品的所有批次计数）</summary>
    public int FlowTotalBatchCount { get; set; }

    /// <summary>未完成批数（上述批次中执行状态≠完成的计数）</summary>
    public int FlowIncompleteBatchCount { get; set; }

    /// <summary>剩余工量（天）：关联批次中最大 RemainingWorkDays</summary>
    public int FlowMaxRemainingWorkDays { get; set; }

    // ========== Group 15: 成品入库（订单成品/临界成品 × 检验入库/免检转入入库） ==========
    // 前端显示为 G15：成品入库
    // 2026-11-26：原「入库起止日/总支数/总重量」4 列改为「有效入库汇总」（内部字段，不单列展示）。
    //   WarehousingEndDate 仍供订单完成日使用（= 有效入库截止日）。
    // 2026-12-06：订单成品/临界成品各按入库来源二分「检验入库」（来源≠免检转入）/「免检转入入库」（来源=ExemptTransferIn）；
    //   有效入库汇总 = 订单成品检验入库 + 订单成品免检转入入库（临界成品不计）。

    /// <summary>有效入库起始日 = min(订单成品检验入库起始日, 订单成品免检转入入库起始日)</summary>
    public DateTime? WarehousingStartDate { get; set; }

    /// <summary>有效入库截止日 = max(订单成品检验入库截止日, 订单成品免检转入入库截止日)；供订单完成日使用</summary>
    public DateTime? WarehousingEndDate { get; set; }

    /// <summary>有效入库总支数 = 订单成品检验入库支数 + 订单成品免检转入入库支数</summary>
    public int WarehousingTotalQty { get; set; }

    /// <summary>有效入库总重量 = 订单成品检验入库重量 + 订单成品免检转入入库重量</summary>
    public decimal WarehousingTotalWeight { get; set; }

    /// <summary>工单入库状态(0=无入库 1=入库部分 2=入库完结 3=入库超额)，按有效入库（订单成品检验入库+免检转入入库，临界不计）判定</summary>
    public int WoWarehousingStatus { get; set; }

    /// <summary>订单入库状态(0=无入库 1=入库部分 2=入库完结 3=入库超额)，按工单入库状态上卷</summary>
    public int OrderWarehousingStatus { get; set; }

    /// <summary>工单成品-有效入库总比(%) = 有效入库 ÷ 工单需求（定尺按支数、非定尺按重量）</summary>
    public decimal? EffectiveInboundRatio { get; set; }

    /// <summary>临界成品-检验入库比(%) = 临界成品检验入库（非免检转入）÷ 工单需求</summary>
    public decimal? CriticalInboundRatio { get; set; }

    /// <summary>临界成品-检验入库起始日（订单成品区 + 成品归属=临界 + 入库来源≠免检转入）</summary>
    public DateTime? CriticalInboundStartDate { get; set; }

    /// <summary>临界成品-检验入库截止日</summary>
    public DateTime? CriticalInboundEndDate { get; set; }

    /// <summary>临界成品-检验入库总支数（Σ 初始支数）</summary>
    public int CriticalInboundQty { get; set; }

    /// <summary>临界成品-检验入库总重量（Σ 初始重量）</summary>
    public decimal CriticalInboundWeight { get; set; }

    /// <summary>临界成品-免检转入入库比(%) = 临界成品免检转入入库 ÷ 工单需求</summary>
    public decimal? CriticalExemptTransferRatio { get; set; }

    /// <summary>临界成品-免检转入入库起始日</summary>
    public DateTime? CriticalExemptTransferStartDate { get; set; }

    /// <summary>临界成品-免检转入入库截止日</summary>
    public DateTime? CriticalExemptTransferEndDate { get; set; }

    /// <summary>临界成品-免检转入入库总支数（Σ 初始支数）</summary>
    public int CriticalExemptTransferQty { get; set; }

    /// <summary>临界成品-免检转入入库总重量（Σ 初始重量）</summary>
    public decimal CriticalExemptTransferWeight { get; set; }

    /// <summary>订单成品-检验入库工单比(%) = 订单成品检验入库（非免检转入）÷ 工单需求</summary>
    public decimal? OrderInboundRatio { get; set; }

    /// <summary>订单成品-检验入库起始日（订单成品区 + 成品归属=订单 + 入库来源≠免检转入）</summary>
    public DateTime? OrderInboundStartDate { get; set; }

    /// <summary>订单成品-检验入库截止日</summary>
    public DateTime? OrderInboundEndDate { get; set; }

    /// <summary>订单成品-检验入库总支数（Σ 初始支数）</summary>
    public int OrderInboundQty { get; set; }

    /// <summary>订单成品-检验入库总重量（Σ 初始重量）</summary>
    public decimal OrderInboundWeight { get; set; }

    /// <summary>订单成品-免检转入入库工单比(%) = 订单成品免检转入入库 ÷ 工单需求</summary>
    public decimal? OrderExemptTransferRatio { get; set; }

    /// <summary>订单成品-免检转入入库起始日</summary>
    public DateTime? OrderExemptTransferStartDate { get; set; }

    /// <summary>订单成品-免检转入入库截止日</summary>
    public DateTime? OrderExemptTransferEndDate { get; set; }

    /// <summary>订单成品-免检转入入库总支数（Σ 初始支数）</summary>
    public int OrderExemptTransferQty { get; set; }

    /// <summary>订单成品-免检转入入库总重量（Σ 初始重量）</summary>
    public decimal OrderExemptTransferWeight { get; set; }

    // ========== Group 16: 实时关注 ==========
    // 前端显示为 G16：实时关注
    /// <summary>工单关注(0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验)</summary>
    public int ScheduleStage { get; set; }

    /// <summary>剩余总工量（天）：根据工单关注取本工单的工艺周期/剩余工量</summary>
    public int? TotalRemainingWorkDays { get; set; }

    /// <summary>产能工量（天）：工单汇总总量(吨) / 日产估算(吨/天)</summary>
    public int? CapacityWorkDays { get; set; }

    /// <summary>计划性（A+急/A急/B顺/C缓/D缓，工单级）</summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>工艺预计完成日：今天 + 剩余总工量</summary>
    public DateTime? EstimatedProcessCompletionDate { get; set; }

    /// <summary>交期相差天数：工艺预计完成日 - 交货日期</summary>
    public int? DaysDiffFromDelivery { get; set; }

    /// <summary>原锁类型：原料锁定原因（质量补料/执行用料/完善用料），仅ScheduleStage=2时有值</summary>
    public string? RawMaterialLockRemark { get; set; }

    // ========== Group 18: 在产节点待量（15 个生产模式，配置表驱动） ==========
    // 存储 = 单列 JSON（PendingSections，EF Core 8 OwnsOne(...).ToJson()），15 个 decimal? 成员按生产模式英文 Key 命名
    // 显示 = 前端按 ProcessDefinitions 配置顺序/名称渲染（G18 列）；服务端排序/筛选按键名取值
    // Pending 值 = 未到达 + 正在做指定工段且未完成的批次 CurrentValidWeight 累加
    // "未到达" = 批次当前生产模式 SequenceNumber < 目标节点 SequenceNumber

    /// <summary>16 个生产模式待量集合（JSON 单列）</summary>
    public PendingSectionValues? PendingSections { get; set; }

    /// <summary>
    /// 现生产模式：剩余工量(RemainingWorkDays)最大的活跃批次当前所在生产模式（英文 Key）；
    /// 该批次未产（CurrentGroupName 为空）时为空，前端显示「-」。
    /// </summary>
    public string? CurrentProcess { get; set; }

    /// <summary>
    /// 后生产模式：上述批次「现生产模式序号 + 1」对应的生产模式（英文 Key）；
    /// 该批次未产时取序号最小的首个生产模式；缺号为空，前端显示「-」。
    /// </summary>
    public string? NextProcess { get; set; }

    /// <summary>生产关注生产模式：16 项中值>0且SequenceNumber最小的生产模式名称</summary>
    public string? ProductionAttentionProcess { get; set; }

    /// <summary>最大剩余工量（天）：此工单号下所有批次中 RemainingWorkDays 的最大值</summary>
    public int? MaxBatchRemainingWorkDays { get; set; }

    // ========== Group 2: 工单需求调整 ==========
    // 前端显示为 G2：工单需求调整
    /// <summary>催单</summary>
    public bool IsUrging { get; set; }

    /// <summary>分批交货</summary>
    public bool IsBatchDelivery { get; set; }

    /// <summary>暂停</summary>
    public bool IsPaused { get; set; }

    /// <summary>强制完成（工单级，与 IsPaused 互斥；置是后 ScheduleStage=工单完成(1)）</summary>
    public bool IsForceCompleted { get; set; }

    /// <summary>调整备注</summary>
    public string? AdjustmentRemark { get; set; }

    // ========== 生产流转性（持久化字段，RefreshAllAsync 时计算填入） ==========
    /// <summary>生产流转性：暂停/正常/待料/疑问/略</summary>
    public string? ProductionFlowProperty { get; set; }

    // ========== Group 19: 委外制成品-生产侧（仅「委外制成类」= 生产侧的委外制成品单） ==========
    // 一个工单同侧存在多张委外单时：支/重求和、日期取最早/最晚、状态取最差档；
    // 制成比与完成态回收量取「代表单」单值（生产侧取首次、检验侧取链源头），不求和，避免多单累加超 100%。
    /// <summary>
    /// 委外制成比(%)：定尺族 = 目标成支 ÷ 工单支数；否则 = 目标成重 ÷ 工单总重。
    /// 未完成时取计划目标量，完成后（已完成/超量回收/强制完成）取实际回收合格量；单值（多单取代表单）。
    /// </summary>
    public decimal? SubProdMadeRatio { get; set; }

    /// <summary>委外起始日 = 该侧委外单下单日期最早值</summary>
    public DateTime? SubProdStartDate { get; set; }

    /// <summary>要求回收日 = 该侧委外单要求回收日期最晚值</summary>
    public DateTime? SubProdRequireRecoveryDate { get; set; }

    /// <summary>原料支 = Σ 该侧委外单实发出库支数</summary>
    public int? SubProdRawQty { get; set; }

    /// <summary>原料重(kg) = Σ 该侧委外单实发出库重量</summary>
    public decimal? SubProdRawWeight { get; set; }

    /// <summary>目标成支 = Σ 该侧委外单回收目标支数</summary>
    public int? SubProdTargetQty { get; set; }

    /// <summary>目标成重(kg) = Σ 该侧委外单回收目标重量</summary>
    public decimal? SubProdTargetWeight { get; set; }

    /// <summary>回收状态（多单取最差档）</summary>
    public SubcontractOrderStatus? SubProdRecoveryStatus { get; set; }

    /// <summary>回收截止日 = 该侧委外单全部回收批最晚入库日期</summary>
    public DateTime? SubProdRecoveryDeadline { get; set; }

    /// <summary>回收成支 = Σ 该侧委外单目标品（外来成品待检区）入库支数</summary>
    public int? SubProdRecoveredQty { get; set; }

    /// <summary>回收成重(kg) = Σ 该侧委外单目标品（外来成品待检区）入库重量</summary>
    public decimal? SubProdRecoveredWeight { get; set; }

    // ========== Group 20: 委外制成品-检验侧（仅「委外制成类」= 检验侧的委外制成品单） ==========
    /// <summary>
    /// 委外制成比(%)：定尺族 = 目标成支 ÷ 工单支数；否则 = 目标成重 ÷ 工单总重。
    /// 未完成时取计划目标量，完成后（已完成/超量回收/强制完成）取实际回收合格量；单值（多单取链源头代表单）。
    /// </summary>
    public decimal? SubInspMadeRatio { get; set; }

    /// <summary>委外起始日 = 该侧委外单下单日期最早值</summary>
    public DateTime? SubInspStartDate { get; set; }

    /// <summary>要求回收日 = 该侧委外单要求回收日期最晚值</summary>
    public DateTime? SubInspRequireRecoveryDate { get; set; }

    /// <summary>原料支 = Σ 该侧委外单实发出库支数</summary>
    public int? SubInspRawQty { get; set; }

    /// <summary>原料重(kg) = Σ 该侧委外单实发出库重量</summary>
    public decimal? SubInspRawWeight { get; set; }

    /// <summary>目标成支 = Σ 该侧委外单回收目标支数</summary>
    public int? SubInspTargetQty { get; set; }

    /// <summary>目标成重(kg) = Σ 该侧委外单回收目标重量</summary>
    public decimal? SubInspTargetWeight { get; set; }

    /// <summary>回收状态（多单取最差档）</summary>
    public SubcontractOrderStatus? SubInspRecoveryStatus { get; set; }

    /// <summary>回收截止日 = 该侧委外单全部回收批最晚入库日期</summary>
    public DateTime? SubInspRecoveryDeadline { get; set; }

    /// <summary>回收成支 = Σ 该侧委外单目标品（外来成品待检区）入库支数</summary>
    public int? SubInspRecoveredQty { get; set; }

    /// <summary>回收成重(kg) = Σ 该侧委外单目标品（外来成品待检区）入库重量</summary>
    public decimal? SubInspRecoveredWeight { get; set; }

    // ========== 刷新追踪 ==========
    /// <summary>最后刷新时间</summary>
    public DateTime? LastRefreshTime { get; set; }
}
