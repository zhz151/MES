namespace MES.Core.Models;

/// <summary>
/// 数据修复报告
/// </summary>
public class DataFixReport
{
    /// <summary>组内序号修复条数</summary>
    public int SequenceNumbersFixed { get; set; }

    /// <summary>生产模式工段步骤号连续化重排条数（步骤号变更的工段数）</summary>
    public int ProcessGroupSectionNumbersFixed { get; set; }

    /// <summary>工段委外状态修复条数</summary>
    public int OutsourceStatusFixed { get; set; }

    /// <summary>批次跟踪字段修复条数</summary>
    public int BatchTrackingFixed { get; set; }

    /// <summary>设备字段修复条数（最后点检/保养/维修日期 + 运行状态）</summary>
    public int EquipmentFixed { get; set; }

    /// <summary>订单客户快照字段修复条数</summary>
    public int SalesOrderSnapshotFixed { get; set; }

    /// <summary>订单项次系统派生字段修复条数（规格/壁厚类型/工厂牌号/密度/理算重量）</summary>
    public int OrderItemDerivedFixed { get; set; }

    /// <summary>工单系统派生字段修复条数（壁厚类型/总项次数/明细）</summary>
    public int WorkOrderDerivedFixed { get; set; }

    /// <summary>委外制成品单状态修复条数</summary>
    public int SubcontractFinishedStatusFixed { get; set; }

    /// <summary>库存批次定尺切割匹配标识修复条数</summary>
    public int InventoryCutLengthMatchFixed { get; set; }

    /// <summary>用料计划系统派生字段修复条数（荒管采购计划 + 圆棒穿孔计划：密度/成品单重/原料单重）</summary>
    public int MaterialPlanDerivedFixed { get; set; }

    /// <summary>对外加工库台账结余/出库单号修复条数（剩余量按入库量减出库记录重算 + 出库单号快照对齐台账）</summary>
    public int EntrustedInventoryFixed { get; set; }

    /// <summary>总修复条数</summary>
    public int Total => SequenceNumbersFixed + ProcessGroupSectionNumbersFixed + OutsourceStatusFixed + BatchTrackingFixed
                        + EquipmentFixed + SalesOrderSnapshotFixed + OrderItemDerivedFixed + WorkOrderDerivedFixed
                        + SubcontractFinishedStatusFixed + InventoryCutLengthMatchFixed + MaterialPlanDerivedFixed
                        + EntrustedInventoryFixed;
}
