using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 定尺工单定尺数据（联通视图，列表模式）
/// 每行 = 一个定尺工单的一个长度（工单号 + 长度 + 需求支数）
/// 切割/成检支数为「工单级」按长度聚合值；总现况分析为工单级汇总
/// </summary>
public class FixedLengthWorkOrderListDto
{
    // ===== G1 基础数据 =====
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>定尺长度(mm)</summary>
    public decimal Length { get; set; }

    /// <summary>需求支数（该工单该长度计划支数）</summary>
    public int PlannedQuantity { get; set; }

    public string Salesman { get; set; } = null!;
    public string CustomerShortName { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public DateTime DeliveryDate { get; set; }
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>交货状态（读模型存字符串，投影时转为枚举）</summary>
    public DeliveryState DeliveryState { get; set; }
    public string DeliveryStateDisplay => EnumHelper.GetDisplayName(DeliveryState);

    /// <summary>交态附录（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>标准牌号（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? StandardGrade { get; set; }

    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;

    /// <summary>壁厚类型（自源 WorkOrder 回查，由壁厚上下偏差自动推导）</summary>
    public WallThicknessType WallThicknessType { get; set; }

    // ===== G2 计划状态 =====
    /// <summary>计划状态（0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验）</summary>
    public int ScheduleStage { get; set; }

    /// <summary>工单关注文本</summary>
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);

    /// <summary>工单计划性（A+急/A急/B顺/C缓/D缓）</summary>
    public string? UrgencyLevel { get; set; }

    // ===== G3 成品切割执行 =====
    /// <summary>切割截止日（该长度定尺记录最大执行日）</summary>
    public DateTime? CutDeadline { get; set; }

    /// <summary>切后支数（工单级该长度定尺成品 切后支数之和）</summary>
    public int CutQuantity { get; set; }

    // ===== G4 成检数据 =====
    /// <summary>成检截止日（该长度成检记录最大检验日）</summary>
    public DateTime? InspectionDeadline { get; set; }

    /// <summary>到料支数（工单级该长度 尺寸+正式成检 检验支数之和）</summary>
    public int ArrivedQuantity { get; set; }

    /// <summary>成切到料支数（反查批次成切需求=是 的批次 检验支数之和）</summary>
    public int CutArrivedQuantity { get; set; }

    /// <summary>非成切到料支数（反查批次成切需求=否 的批次 检验支数之和）</summary>
    public int NonCutArrivedQuantity { get; set; }

    /// <summary>次品支数（三种次品支之和）</summary>
    public int DefectQuantity { get; set; }

    /// <summary>合格支数（到料支数−次品支数）</summary>
    public int QualifiedQuantity => ArrivedQuantity - DefectQuantity;

    /// <summary>盈缺支数（合格支数−需求支数）</summary>
    public int QualifiedSurplus => QualifiedQuantity - PlannedQuantity;

    // ===== G5 成品入库 =====
    /// <summary>入库截止日（该工单该长度 匹配物料类型 入库记录最大入库日）</summary>
    public DateTime? InboundDeadline { get; set; }

    /// <summary>入库支数（该工单该长度 匹配物料类型 入库记录入库支数之和）</summary>
    public int InboundQuantity { get; set; }

    /// <summary>入库盈缺支数（入库支数−需求支数）</summary>
    public int InboundSurplus => InboundQuantity - PlannedQuantity;

    /// <summary>
    /// 入库存疑（工单完成 且 入库支数 &lt; 需求支数；或 入库支数−需求支数 &gt; 10支 且 入库/需求 &gt; 105% → 疑问；否则正常）
    /// </summary>
    public string InboundDoubt
    {
        get
        {
            if (ScheduleStage == 0 && InboundQuantity < PlannedQuantity) return "疑问";
            if (PlannedQuantity > 0 && InboundQuantity - PlannedQuantity > 10
                && (decimal)InboundQuantity / PlannedQuantity > 1.05m) return "疑问";
            return "正常";
        }
    }

    // ===== G6 定尺切割分析（工单级） =====
    /// <summary>总需求支</summary>
    public int TotalRequirement { get; set; }

    /// <summary>总投料支</summary>
    public int TotalInput { get; set; }

    /// <summary>无需切割支（CutRequirement=否 批次的 理论成品支）</summary>
    public int NoCutQty { get; set; }

    /// <summary>需切未切支（CutRequirement=是 且 无定尺记录 批次的 理论成品支）</summary>
    public int NeedCutUncutQty { get; set; }

    /// <summary>切割批理论总支（CutRequirement=是 且 有定尺记录 批次的 理论成品支）</summary>
    public int CutTheoretical { get; set; }

    /// <summary>切割批实际总支（定尺记录 切后支数）</summary>
    public int CutActual { get; set; }

    /// <summary>切割偏差判定阈值（由配置 FixedLengthCutRatio/CutDeviationRatio 驱动，默认 3.5%；Service 组装时从参数表注入）</summary>
    public decimal CutDeviationRatio { get; set; } = FixedLengthCutConfigKeys.CutDeviationRatioDefault;

    /// <summary>实切合理性（|实际切割−理论切割|/理论切割 ≤ CutDeviationRatio 正常；否则异常；无切割理论基数=略）。阈值由配置 FixedLengthCutRatio/CutDeviationRatio 驱动，默认 3.5%（2026-09-08 起由硬编码 5% 改为配置驱动，工单为汇总数据取更严的 3.5%）</summary>
    public string CutRationality
    {
        get
        {
            if (CutTheoretical <= 0) return "略";
            var diff = Math.Abs((decimal)CutActual - CutTheoretical) / CutTheoretical;
            return diff <= CutDeviationRatio ? "正常" : "异常";
        }
    }

    /// <summary>成检总次品支（三种次品支之和）</summary>
    public int Defect { get; set; }

    /// <summary>预计损耗支（理论待切支×1%，四舍五入取整）</summary>
    public int EstimatedLossQty => (int)Math.Round(NeedCutUncutQty * 0.01m, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 现有效产支（无需切割支 + 需切未切支 + 实际切割支 − 预计损耗支 − 成检次品总；
    /// = 总投料支 − 切割缺口 − 预计损耗 − 次品支数；2026-09-08 起扣减次品）
    /// </summary>
    public int CurrentInput => NoCutQty + NeedCutUncutQty + CutActual - EstimatedLossQty - Defect;

    /// <summary>
    /// 总盈亏支数 = 现有效产支 − 总需求支
    /// （现有效产支已扣减预计损耗支与成检次品总，故不再重复减次品；
    /// 三档恒等式：无需切割支 + 需切未切支 + 切割批理论总支 = 总投料支）
    /// </summary>
    public int TotalSurplus => CurrentInput - TotalRequirement;

    /// <summary>总盈亏状态（工单完成/原料锁定=略；总盈亏&lt;0=缺少；否则=合理）</summary>
    public string TotalSurplusStatus => ScheduleStage == 0 || ScheduleStage == 1
        ? "略"
        : TotalSurplus < 0 ? "缺少" : "合理";
}
