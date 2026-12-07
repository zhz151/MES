// 文件路径: MES.Core/DTOs/WorkOrderListDto.cs

using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 工单列表 DTO
/// </summary>
public class WorkOrderListDto
{
    /// <summary>
    /// 工单ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 工单号
    /// </summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>
    /// 源订单号
    /// </summary>
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>
    /// 合项次（项次表达式，如 1~3 / 11,14~15）
    /// </summary>
    public string CombinedItemNos { get; set; } = string.Empty;

    /// <summary>
    /// 签订日期
    /// </summary>
    public DateTime SignDate { get; set; }

    /// <summary>
    /// 业务员
    /// </summary>
    public string Salesman { get; set; } = null!;

    /// <summary>
    /// 最终用户
    /// </summary>
    public string? CustomerShortName { get; set; }

    /// <summary>
    /// 交货日期
    /// </summary>
    public DateTime DeliveryDate { get; set; }

    /// <summary>
    /// 延期罚款
    /// </summary>
    public bool DelayPenalty { get; set; }

    /// <summary>
    /// 结算方式
    /// </summary>
    public SettlementMethod SettlementMethod { get; set; }

    /// <summary>
    /// 标准牌号（源订单项次，合并字段）
    /// </summary>
    public string? StandardGrade { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>
    /// 物料名称
    /// </summary>
    public PipeManufacturingType PipeManufacturingType { get; set; }

    /// <summary>
    /// 规格
    /// </summary>
    public string Specification { get; set; } = null!;

    /// <summary>
    /// 长度状态
    /// </summary>
    public LengthStatus LengthStatus { get; set; }

    /// <summary>
    /// 壁厚类型（由壁厚上下偏差自动推导，不手工录入）
    /// </summary>
    public WallThicknessType WallThicknessType { get; set; }

    /// <summary>
    /// 最小长度
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 总数量
    /// </summary>
    public int TotalQuantity { get; set; }

    /// <summary>
    /// 总重量
    /// </summary>
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// 交货状态
    /// </summary>
    public DeliveryState DeliveryState { get; set; }

    /// <summary>
    /// 交态附录（源订单项次，合并字段）
    /// </summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>
    /// 总项次数（含项次数）
    /// </summary>
    public int TotalItemCount { get; set; }

    /// <summary>
    /// 主号-关注（int 5 档：0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验）
    /// 来自 WorkOrderExecutionSummary（工单级），无执行摘要时为空
    /// </summary>
    public int? ScheduleStage { get; set; }

    /// <summary>
    /// 订单阶段（null=未排, 0=暂停 1=完成 2=原锁 3=在产 4=成检），来自 OrderListSummary
    /// </summary>
    public int? OrderScheduleStage { get; set; }

    /// <summary>订单阶段中文显示（未排/暂停/完成/原锁/在产/成检）</summary>
    public string OrderScheduleStageText => IntStatusDisplayHelper.GetOrderScheduleStageText(OrderScheduleStage);

    /// <summary>订单工单分布（如「2锁3产1检」，零值省略，无工单 → "-"）</summary>
    public string? OrderWorkOrderDistribution { get; set; }

    /// <summary>
    /// 主号-原锁类型（仅 ScheduleStage=2 原料锁定时有值；四类英文 Key，中文显示走 RawMaterialLockRemarkKeys）
    /// </summary>
    public string? RawMaterialLockRemark { get; set; }

    /// <summary>
    /// 主号-计划性（紧急性英文 Key：APlusUrgent/AUrgent/BOrder/CSlow/DSlow/EPaused）
    /// </summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>
    /// 工单到料未投（kg）= Max(0, 现可投料总重 TotalAvailableWeight − 工单投料量 InputWeight)。
    /// 现可投料总重 = 五类到货/出库/投料量之和（G4委外到货+G5采购到货+G6采购到货+G7出库量+G8投料量，与 WorkOrderExecutionSummaryDto.TotalAvailableWeight 同口径）
    /// </summary>
    public decimal? PendingInputWeight { get; set; }

    /// <summary>
    /// 理论缺失总料重（kg）= 计划投料总重 TotalPlanWeight − 现可投料总重 TotalAvailableWeight，
    /// 仅当缺口 &gt; 计划投料总重×3%（InputConsistencyTolerance）**或** &gt; 200kg（GapMinWeight）才取值，否则为 0（小缺口降噪）；
    /// 与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径（原料未至），无执行摘要时为空
    /// </summary>
    public decimal? TotalMissingWeight { get; set; }

    /// <summary>
    /// 未购量（kg）= 三档「计划 − 已委外/已采购」缺口之和：
    /// 圆棒穿孔(穿孔计划量−穿孔委外量) + 荒管采购(荒管计划量−荒管采购量) + 成品采购(成品计划量−成品采购量)；
    /// 每档仅当缺口 &gt; 该档计划量×3%（InputConsistencyTolerance）**或** &gt; 200kg（GapMinWeight）才取值，否则该档计 0。
    /// 与 WorkOrderExecutionSummaryDto.UnpurchasedWeight 同口径（下单口径，非到货）
    /// </summary>
    public decimal? UnpurchasedWeight { get; set; }

    /// <summary>
    /// 在途量（kg）= 原料未至 TotalMissingWeight − 未购量 UnpurchasedWeight（残差，直接相减不设档位门槛——残差兜底可避免 3% 门槛在高基数档位下造成「在途」被整体丢弃，用户口径定案「在途量取残差」，两列之和恒等于原「原料未至」）；
    /// 含 已下单未到货（三档，穿孔/荒管/成品）。Max(0,...) 防负
    /// </summary>
    public decimal? InTransitWeight => TotalMissingWeight.HasValue && UnpurchasedWeight.HasValue
        ? Math.Max(0m, TotalMissingWeight.Value - UnpurchasedWeight.Value)
        : null;

    // ========== 投料执行实况（2026-11-10 从「查询工单执行」G4 整合而来） ==========
    // ⚠️ 以下各列取 WorkOrderExecutionSummaryDto 的**不门控**口径（与源页恒等）；
    //    与本类上方 UnpurchasedWeight（逐档 3%/200kg 显著门控，供用料矩阵）**有意不同，勿互改**。
    // ⚠️ 2026-11-14：工单用料页已不再展示两个总量列（TotalBatchInputWeight / PendingInputTotalWeight），
    //    字段保留供「查询工单执行」与测试口径复用。加法闭合关系仍成立：
    //    TotalBatchInputWeight = PlanMaterialInputWeight + UnplannedUsedWeight；
    //    PendingInputTotalWeight = PlanUnpurchasedWeight + OrderedPendingWeight
    //                           + ArrivedPendingBatchWeight + UnplannedPendingWeight。

    /// <summary>总量-批次已投（kg）= 到料出库已开卡 + 库料开卡 + 批次拆分</summary>
    public decimal? TotalBatchInputWeight { get; set; }

    /// <summary>已投量-有批次计划内（kg）= 到料出库已开卡（三档本工单已开卡使用之和，属「总量-批次已投」的子项）</summary>
    public decimal? PlanMaterialInputWeight { get; set; }

    /// <summary>已投量-有批次非计划（kg）= 库料开卡 + 批次拆分（属「总量-批次已投」的子项）</summary>
    public decimal? UnplannedUsedWeight { get; set; }

    /// <summary>已投量-非批次（kg）= 订单成品免检转入重量 + 委外制成品已发原料重（按链去重后计入）。</summary>
    public decimal? NonBatchInputWeight { get; set; }

    /// <summary>
    /// 已投料总量（kg）= 已投量-非批次 + 已投量-有批次非计划 + 已投量-有批次计划内。
    /// 计算属性保证三子项之和与列表展示逐位一致。
    /// </summary>
    public decimal? TotalInputWeight => (NonBatchInputWeight.HasValue || UnplannedUsedWeight.HasValue || PlanMaterialInputWeight.HasValue)
        ? (NonBatchInputWeight ?? 0m) + (UnplannedUsedWeight ?? 0m) + (PlanMaterialInputWeight ?? 0m)
        : (decimal?)null;

    /// <summary>附加-计划外待投（kg）= 库料未开卡（属「总量-待投计划料」的子项）</summary>
    public decimal? UnplannedPendingWeight { get; set; }

    /// <summary>总量-待投计划料（kg）= 计划未购 + 已购未至 + 已至未投 + 库料未开卡</summary>
    public decimal? PendingInputTotalWeight { get; set; }

    /// <summary>计划料-未购量（kg）= 三档 Max(0, 计划 − 已委外/已采购) 之和（不门控）；无执行摘要时为空</summary>
    public decimal? PlanUnpurchasedWeight { get; set; }

    /// <summary>计划料-已购未至（kg）= 三档待回收/未到货量之和</summary>
    public decimal? OrderedPendingWeight { get; set; }

    /// <summary>计划料-已至未投（kg）= 到料-未出库 + 到料出库-未开卡（三档计划未出库量 + 三档本工单未开卡量）</summary>
    public decimal? ArrivedPendingBatchWeight { get; set; }

    /// <summary>计划料-已至被挪用（kg）= 三档挪用其它未开卡 + 三档挪用其它已开卡量之和（前端按负数显示）</summary>
    public decimal? DivertedPlanWeight { get; set; }

    /// <summary>总用料满足率（%）= 工单满足率 + 计划外投料率 − 被挪用投料率，钳制 [0, 999]</summary>
    public decimal? EstimatedInputRatio { get; set; }

    /// <summary>
    /// 总用料状态（int 4 档：0=未计划 1=部分 2=满足 3=超量），中文显示走 DisplayHelper.GetMaterialPlanStatusText。
    /// ⚠️ 与上方 MaterialPlanStatus（用料计划状态）是不同字段：此为「估算」后状态，来自 WorkOrderExecutionSummary.EstimatedInputStatus
    /// </summary>
    public int? EstimatedInputStatus { get; set; }

    /// <summary>
    /// 工单投料量（kg）：WorkOrderExecutionSummary.InputWeight（原始投料组「总重量」），无执行摘要时为空
    /// </summary>
    public decimal? InputWeight { get; set; }

    /// <summary>
    /// 工单投料比（%）：WorkOrderExecutionSummary.InputOutputRatio（原始投料组「工单投料比」）
    /// </summary>
    public decimal? InputOutputRatio { get; set; }

    /// <summary>
    /// 工单投料状态：WorkOrderExecutionSummary.InputStatus（0 未投料/1 部分/2 满足/3 超量），中文显示走 IntStatusDisplayHelper.GetInputStatusText
    /// </summary>
    public int? InputStatus { get; set; }

    /// <summary>
    /// 批次料状态（工单流转状态）：WorkOrderExecutionSummary.FlowStatus（0 未投料/1 部分/2 满足/3 超量），
    /// 中文显示走 IntStatusDisplayHelper.GetInputStatusText（WorkOrderExecutionSummaryDto.FlowStatusText 同口径）
    /// </summary>
    public int? FlowStatus { get; set; }

    /// <summary>批次料流转比（%）：WorkOrderExecutionSummary.FlowOutputRatio（工单流转比）</summary>
    public decimal? FlowOutputRatio { get; set; }

    /// <summary>已投料流转比（%）= 批次料流转比(工单流转比 F) + 非批次料流转比(E+S)。</summary>
    public decimal? InputFlowRatio => (FlowOutputRatio.HasValue || NonBatchFlowRatio.HasValue)
        ? (FlowOutputRatio ?? 0m) + (NonBatchFlowRatio ?? 0m)
        : (decimal?)null;

    /// <summary>非批次料流转比（%）= 有效委外制成比(E) + 订单成品免检转入工单比(S)（已投料流转比的非批次分量）</summary>
    public decimal? NonBatchFlowRatio
        => (EffectiveSubProdMadeRatio.HasValue || OrderExemptTransferRatio.HasValue)
            ? (EffectiveSubProdMadeRatio ?? 0m) + (OrderExemptTransferRatio ?? 0m)
            : (decimal?)null;

    /// <summary>待投料流转比（%）= 估算投料总比 − 已投料流转比，即 剩余计划折算率(R) + 库料未开卡折算率(U)（恒 ≥ 0）。</summary>
    public decimal? PendingFlowRatio { get; set; }

    /// <summary>委外制成比（WorkOrderExecutionSummary.SubProdMadeRatio，生产侧代表单单值口径；供判定链路复用，不直接展示）</summary>
    public decimal? SubProdMadeRatio { get; set; }

    /// <summary>有效委外制成比（E）：生产侧优先，无生产侧取检验侧（SubProdMadeRatio ?? SubInspMadeRatio），非批次料流转比来源①</summary>
    public decimal? EffectiveSubProdMadeRatio { get; set; }

    /// <summary>订单成品免检转入工单比（S）：WorkOrderExecutionSummary.OrderExemptTransferRatio，非批次料流转比来源②</summary>
    public decimal? OrderExemptTransferRatio { get; set; }

    /// <summary>
    /// 核查-用投料（0 =「-」正常，1 = 疑问）：总量-待投料 &gt; 0 且（工单流转状态 = 满足/超量 或 工单关注 = 工单完成）。
    /// 中文显示走 <see cref="PlanInputConsistencyText"/>。
    /// </summary>
    public int? PlanInputConsistency { get; set; }

    /// <summary>批次料状态文本（无执行摘要时为 null）</summary>
    public string? FlowStatusText => FlowStatus.HasValue ? IntStatusDisplayHelper.GetInputStatusText(FlowStatus.Value) : null;

    /// <summary>核查-用投料文本（无执行摘要时为 null）</summary>
    public string? PlanInputConsistencyText => PlanInputConsistency.HasValue ? IntStatusDisplayHelper.GetPlanInputConsistencyText(PlanInputConsistency.Value) : null;

    /// <summary>
    /// 工单状态
    /// </summary>
    public WorkOrderStatus Status { get; set; }

    /// <summary>
    /// 工单用料计划状态
    /// </summary>
    public MaterialPlanStatus MaterialPlanStatus { get; set; }

    /// <summary>
    /// 工单满足率(%)
    /// </summary>
    public decimal MaterialPlanRate { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTimeOffset CreatedTime { get; set; }

    // ========== 最新计划日期 ==========

    /// <summary>
    /// 4种用料计划中最新的计划日期（取最大值），无计划时为 null
    /// </summary>
    public DateTime? LatestPlanDate { get; set; }

    // ========== 各类用料重量/数量汇总 ==========

    /// <summary>
    /// 原料采购计划总重量(kg)
    /// </summary>
    public decimal? SemiPlanTotalWeight { get; set; }

    /// <summary>
    /// 成品采购计划总重量(kg)
    /// </summary>
    public decimal? FinishedPlanTotalWeight { get; set; }

    // 各类计划总支数（定尺时使用）

    /// <summary>
    /// 原料采购计划总支数
    /// </summary>
    public int? SemiPlanTotalPieces { get; set; }

    /// <summary>
    /// 成品采购计划总支数
    /// </summary>
    public int? FinishedPlanTotalPieces { get; set; }

    /// <summary>
    /// 圆棒穿孔计划总重量(kg)
    /// </summary>
    public decimal? PiercingPlanTotalWeight { get; set; }

    /// <summary>
    /// 圆棒穿孔计划总支数
    /// </summary>
    public int? PiercingPlanTotalPieces { get; set; }

    /// <summary>
    /// 最大工艺周期（天）
    /// </summary>
    public int MaxStandardCycle { get; set; }

    /// <summary>
    /// 本工单最大工艺周期（天）：取本工单 MaxStandardCycle
    /// </summary>
    public int WorkOrderMaxStandardCycle { get; set; }

    /// <summary>
    /// 产能工量（天）：工单完成时为 null（显示「-」），其余无剩余产能时为 0
    /// </summary>
    public int? CapacityWorkDays { get; set; }

    /// <summary>
    /// 理论截止投料日
    /// </summary>
    public DateTime? TheoreticalCutoffDate { get; set; }

    /// <summary>
    /// 用料占比文本（如 "穿105% 荒160% 成20%"）
    /// </summary>
    public string? MaterialPlanProportion { get; set; }

    /// <summary>
    /// 最新要求到货日
    /// </summary>
    public DateTime? LatestRequiredDate { get; set; }

    // ========== 分类到料重量（kg，来源 WorkOrderExecutionSummary，与占比列同 5 类口径） ==========

    /// <summary>穿-圆棒穿孔到料重量(kg)</summary>
    public decimal? PiercingSubInWeight { get; set; }

    /// <summary>荒-原料采购到料重量(kg)</summary>
    public decimal? SemiInWeight { get; set; }

    /// <summary>成-成品采购到料重量(kg)</summary>
    public decimal? FinishInWeight { get; set; }

    /// <summary>
    /// 获取各类占比文本（如 "穿30% 荒20% 成10%"）
    /// 定尺按支数，非定尺/范围尺按重量
    /// </summary>
    public string? PlanProportionText
    {
        get
        {
            var isFixed = LengthStatus.IsFixedFamily();
            var parts = new List<string>();

            if (isFixed)
            {
                var totalQty = TotalQuantity;
                if (totalQty <= 0) return null;
                if (PiercingPlanTotalPieces > 0)
                    parts.Add($"穿{PiercingPlanTotalPieces.Value / (decimal)totalQty * 100:F0}%");
                if (SemiPlanTotalPieces > 0)
                    parts.Add($"荒{SemiPlanTotalPieces.Value / (decimal)totalQty * 100:F0}%");
                if (FinishedPlanTotalPieces > 0)
                    parts.Add($"成{FinishedPlanTotalPieces.Value / (decimal)totalQty * 100:F0}%");
            }
            else
            {
                var totalWt = TotalWeight;
                if (totalWt <= 0) return null;
                if (PiercingPlanTotalWeight > 0)
                    parts.Add($"穿{PiercingPlanTotalWeight.Value / totalWt * 100:F0}%");
                if (SemiPlanTotalWeight > 0)
                    parts.Add($"荒{SemiPlanTotalWeight.Value / totalWt * 100:F0}%");
                if (FinishedPlanTotalWeight > 0)
                    parts.Add($"成{FinishedPlanTotalWeight.Value / totalWt * 100:F0}%");
            }

            return parts.Any() ? string.Join(" ", parts) : null;
        }
    }

    /// <summary>
    /// 分类到料文本（如 "成1200 荒1500"，整数 kg、空格分隔、顺序同占比列：穿/荒/成），
    /// 仅列出到料量 &gt; 0 的分类；全部为 0 时返回 null（显示「-」）。
    /// </summary>
    public string? CategoryArrivalText
    {
        get
        {
            var parts = new List<string>();
            if (PiercingSubInWeight > 0) parts.Add($"穿{((int)PiercingSubInWeight.Value).ToString()}");
            if (SemiInWeight > 0) parts.Add($"荒{((int)SemiInWeight.Value).ToString()}");
            if (FinishInWeight > 0) parts.Add($"成{((int)FinishInWeight.Value).ToString()}");
            return parts.Any() ? string.Join(" ", parts) : null;
        }
    }
}