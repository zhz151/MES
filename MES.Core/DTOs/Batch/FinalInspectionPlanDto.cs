using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 成检看板 DTO — 候选为 Status==InFinalInspection（成检）状态的批次，
/// 展示字段参照「原成检追踪」：合并批次信息 + 关联工单，行粒度 = 生产批号 + 成检类型。
/// 2026-11-04：数据源 100% 核心表（批次/生产记录/成检记录/技术要求），由计划排程上下文上收至批次执行上下文；
/// 计划排程「成检计划」页改为消费本 DTO。
/// </summary>
public class FinalInspectionPlanDto
{
    public int ProductionBatchId { get; set; }

    // ========== G1 批次信息 + 关联工单（合并，参照原成检追踪） ==========
    public string? ProductionBatchNo { get; set; }                      // 生产批号
    public InspectionStage? InspectionType { get; set; }      // 成检类型（2026-11-01 起批次不再存该字段，看板行恒为 FormalInspection = 成检）
    public string? InspectionTypeDisplay => InspectionType.HasValue ? EnumHelper.GetDisplayName(InspectionType.Value) : null;

    /// <summary>
    /// 是否正式成检（InspectionType==FormalInspection）
    /// 仅正式成检时「制造状态/是否交付态」才有效，否则统一显示 "-"
    /// ⚠️ 2026-11-01「预检」已删除且批次字段 InspectionStage 已删除，看板行恒为正式成检
    /// </summary>
    public bool IsFormalInspection => InspectionType == InspectionStage.FormalInspection;

    /// <summary>是否交付态（存储值："是"/"否"；非正式成检统一显示 "-"）</summary>
    public string? IsDeliveryStatus { get; set; }
    public string? IsDeliveryStatusDisplay => IsFormalInspection ? IsDeliveryStatus : "-";
    public ProductionType? ProductionType { get; set; }        // 生产类型
    public string? ProductionTypeDisplay => ProductionType.HasValue ? EnumHelper.GetDisplayName(ProductionType.Value) : null;
    public MaterialType? ManufacturingItem { get; set; }      // 制造物品
    public string? ManufacturingItemDisplay => ManufacturingItem.HasValue ? EnumHelper.GetDisplayName(ManufacturingItem.Value) : null;
    public DeliveryState? ManufacturingStatus { get; set; }   // 制造状态
    public string? ManufacturingStatusDisplay => !IsFormalInspection
        ? "-"
        : ManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(ManufacturingStatus.Value) : "-";
    public DeliveryState? DeliveryState { get; set; }         // 交货状态
    public string? DeliveryStateDisplay => DeliveryState.HasValue ? EnumHelper.GetDisplayName(DeliveryState.Value) : null;
    public string? PlantGrade { get; set; }                   // 工厂牌号
    public string? Specification { get; set; }                // 规格
    public LengthStatus? LengthStatus { get; set; }           // 长度状态
    public int ProductionCutQuantity { get; set; }            // 生产支数
    public decimal? ProductionWeight { get; set; }            // 生产重量(kg)
    public string? SourceHeatNo { get; set; }                 // 炉号（来源炉号）
    public string? SourceName { get; set; }                   // 来料单位
    public string? WorkOrderNo { get; set; }                  // 工单号
    public string? SalesOrderNo { get; set; }                 // 订单号
    public string? Salesman { get; set; }                     // 业务员
    public string? CustomerShortName { get; set; }                  // 客户简称

    // ========== G3 排程信息（WorkOrderExecutionSummary） ==========
    public int? ScheduleStage { get; set; }                   // 计划状态
    public string? UrgencyLevel { get; set; }                 // 紧急程度

    // ========== G4 成检状态 ==========
    public DateTime? ReceiveDate { get; set; }                // 到料日期
    public DateTime? MaxInspectionDate { get; set; }          // 最晚检验
    public string KanbanStage { get; set; } = "";              // 待到料/待检验/检验中/完成检验待入库

    // ========== G5: 技术要求检验项（ProductRequirement，表检恒必检；与四档判定同源） ==========
    public int ReqCount { get; set; }                         // 必检项数（= 要求项集合大小，表检恒含）
    public bool ReqPmi { get; set; }                          // PMI检验
    public bool ReqVisual { get; set; }                       // 表检（恒必检）
    public bool ReqEndoscopy { get; set; }                    // 内窥
    public bool ReqHydro { get; set; }                        // 水压
    public bool ReqUnderwater { get; set; }                   // 水下气压
    public bool ReqEddy { get; set; }                         // 涡流
    public bool ReqUltrasonic { get; set; }                   // 超声波
    public bool ReqPortColoring { get; set; }                 // 渗透

    // ========== G6: 各项检验的日期（来自 FinalInspection） ==========
    public DateTime? PmiDate { get; set; }                  // PMI检验
    public DateTime? VisualDate { get; set; }                // 表检
    public DateTime? EndoscopyDate { get; set; }             // 内窥
    public DateTime? HydroDate { get; set; }                 // 水压
    public DateTime? UnderwaterPneumaticDate { get; set; }   // 水下气压
    public DateTime? EddyCurrentDate { get; set; }           // 涡流
    public DateTime? UltrasonicDate { get; set; }            // 超声波
    public DateTime? PortColoringDate { get; set; }          // 渗透
    public int InspectionCount { get; set; }                 // 已检测项数

    // ========== G7: 检验的数量信息（来自 FinalInspection） ==========
    public int TotalQuantity { get; set; }                   // 检验支数（按检验项目分组求和取最大，与原成检追踪一致）
    public int QualifiedQuantity { get; set; }               // 流转支数（检验支数 - 严重次品支，负值归零；显示名 2026-11-02 由「理论合格支」正名）
    public int DefectReworkQuantity { get; set; }            // 返整支数合计（2026-11-02 起恒 0，列保留以兼容前端列配置）
    public int DefectInProcessWarehouseQuantity { get; set; } // 入在制库支数合计（2026-11-02 起恒 0，列保留）
    public int DefectWarehouseQuantity { get; set; }         // 可入备库支数合计（2026-11-02 起恒 0，列保留）
    public int DefectScrapQuantity { get; set; }             // 入次品库支数合计（2026-11-02 起 = 严重次品支）
    public int DefectReturnQuantity { get; set; }            // 退货支数合计（2026-11-02 起恒 0，列保留）
}
