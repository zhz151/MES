using MES.Core.Models;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据工具「清空数据」分档策略（唯一出口）：92 个注册实体 → 4 档 / 不可清空档。
/// 档位：档1 员工、区域车间；档2 设备台账及维修/保养/点检；档3 客户/供应商/委外单位档案；
/// 档4 业务档（订单/工单/物料/仓库/生产执行/质量/对外加工库/计划排程）；
/// 其它（工位、系统参数、生产参数、产品标准、用户管理日志、无损检验参数配置）统一不可清空。
/// 不可清空档按性质拆两个命名常量（并集 = 原 NoneKeys 32 个，GetGroup 行为不变）：
/// IndustryBaseKeys（行业基础，换单位原样保留）+ UnitConfigKeys（单位配置，新单位须逐个核对/覆盖）→
/// 供基线库打包与 docs/14_新单位开通核对清单.md 遍历，不再单靠口头约定。
/// </summary>
public static class DataClearPolicy
{
    /// <summary>档1：员工、区域车间</summary>
    public static readonly string[] StaffKeys =
    {
        "Employee", "WorkshopArea",
    };

    /// <summary>档2：设备台账 + 设备维修/保养/点检</summary>
    public static readonly string[] EquipmentKeys =
    {
        "Equipment", "RepairOrder", "MaintenanceOrder", "InspectionRecord",
    };

    /// <summary>档3：客户档案、供应商档案、委外单位档案</summary>
    public static readonly string[] PartnerKeys =
    {
        "CustomerProfile", "SupplierProfile", "OutsourceVendorProfile",
    };

    /// <summary>档4：业务档（51 个实体）</summary>
    public static readonly string[] BusinessKeys =
    {
        // 订单（4）
        "SalesOrder", "OrderItem", "ProductRequirement", "EntrustedProcessingOrder",
        // 工单（7）
        "WorkOrder", "OrderDemandAdjustment", "PurchaseSemiPlan", "PurchaseFinishedPlan",
        "RoundBarPiercingPlan", "SemiPlanProcessGroup", "PiercingPlanProcessGroup",
        // 物料（4）
        "PurchaseOrder", "SubcontractOrder", "SubcontractFinishedOrder", "SubcontractReturnItem",
        // 仓库（2）
        "InventoryBatch", "OutboundRecord",
        // 生产执行（8）
        "ProductionBatch", "ProcessGroup", "ProductionRecord", "SectionOutsource",
        "OutsourceRecovery", "BatchWeighing", "ProductionRecordCutLine", "ProductionBatchInventory",
        // 质量（20）
        "QualityInspectionRecord", "FinishedPackagingRecord", "FinishedPackagingCutLine",
        "NdtInspectionReport", "HardnessTest", "GrainSizeTest", "PittingCorrosionTest",
        "IntergranularCorrosionTest", "TensileTest", "MetallographicTest", "FlatteningTest",
        "FlaringTest", "ChemicalAnalysis", "FurnaceRegistration", "Ncr", "NonconformingFeedback",
        "InspectionPatrol", "ColdRollDrawFirstInspection", "Certificate", "CertificateItem",
        // 对外加工库（2）
        "EntrustedInventoryBatch", "EntrustedOutboundRecord",
        // 计划排程（4）
        "WorkOrderPlan", "BatchPlanSchedule", "BatchColdRollPlan", "ColdRollSpecSchedule",
    };

    /// <summary>
    /// 不可清空档 · 行业基础（13 个，换单位原样保留）：8 仓库、操作/登录日志、无损检验参数配置、
    /// 系统参数表（全局参数/工段骨架/附件保留期/生产模式/枚举/字典/工序卡与打印列定义）。
    /// </summary>
    public static readonly string[] IndustryBaseKeys =
    {
        // 其它（4）
        "Warehouse", "OperationLog", "LoginLog", "NdtInspectionParamConfig",
        // 系统参数（9）
        "ConfigParameter", "StandardWorkDay", "AttachmentRetentionConfig", "ProcessDefinition",
        "EnumDisplayDefinition", "DictValueDefinition",
        "ProcessCardColumnDefinition", "ProcessCardStyleDefinition",
        "CertificatePrintColumnDefinition",
    };

    /// <summary>
    /// 不可清空档 · 单位配置（19 个，新单位须逐个核对/覆盖）：工位、打印/证书配置（含公司名/页脚）、
    /// 生产参数（工段天数/默认天数/工作日历/日产预估/产能均衡/冷轧产能档案/冷轧机台数）、产品标准 8 表。
    /// </summary>
    public static readonly string[] UnitConfigKeys =
    {
        // 其它（1）
        "Workstation",
        // 打印/证书配置（3）
        "CertificatePrintSetting", "PrintTitleGlobalConfig", "PrintTitleConfig",
        // 生产参数（7）
        "SectionStandardDay", "ProcessCycleDefault", "WorkCalendarDay", "DailyOutputEstimate",
        "SectionParagraphConfig", "ColdRollCapacity", "ColdRollMachineConfig",
        // 产品标准（8）
        "StandardGradeMapping", "StandardRegister", "StandardRegisterItem",
        "GradeChemicalComposition", "GradePhysicalProperty", "SubStandardQuickView",
        "StandardInspectionRequirement", "FactoryInspectionRequirement",
    };

    /// <summary>实体键 → 档位键（None=不可清空）</summary>
    public static readonly Dictionary<string, string> GroupByKey = BuildGroupMap();

    private static Dictionary<string, string> BuildGroupMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in StaffKeys) map[k] = DataClearGroups.Staff;
        foreach (var k in EquipmentKeys) map[k] = DataClearGroups.Equipment;
        foreach (var k in PartnerKeys) map[k] = DataClearGroups.Partner;
        foreach (var k in BusinessKeys) map[k] = DataClearGroups.Business;
        foreach (var k in IndustryBaseKeys) map[k] = DataClearGroups.None;
        foreach (var k in UnitConfigKeys) map[k] = DataClearGroups.None;
        return map;
    }

    /// <summary>取实体所属档位（未注册键返回 None）</summary>
    public static string GetGroup(string entityKey) =>
        GroupByKey.TryGetValue(entityKey, out var g) ? g : DataClearGroups.None;

    /// <summary>取某档位下的全部注册实体键（按 EntityOrder 顺序）</summary>
    public static List<string> GetEntityKeysInGroup(string group) => group switch
    {
        DataClearGroups.Staff => DataExchangeRegistry.EntityOrder.Where(k => GetGroup(k) == group).ToList(),
        DataClearGroups.Equipment => DataExchangeRegistry.EntityOrder.Where(k => GetGroup(k) == group).ToList(),
        DataClearGroups.Partner => DataExchangeRegistry.EntityOrder.Where(k => GetGroup(k) == group).ToList(),
        DataClearGroups.Business => DataExchangeRegistry.EntityOrder.Where(k => GetGroup(k) == group).ToList(),
        _ => new List<string>(),
    };

    /// <summary>
    /// 非注册表「级联附带子表」（DB 外键 CASCADE，随父表行一并清理）：
    /// 父表实体键 → (CLR 类型, 展示名)
    /// </summary>
    public static readonly Dictionary<string, (Type ClrType, string DisplayName)> CascadeChildTables = new()
    {
        ["WorkOrder"] = (typeof(MES.Data.Entities.WorkOrder.FixedLengthWorkOrder), "工单-定尺工单"),
        ["RepairOrder"] = (typeof(MES.Data.Entities.Equipment.RepairOrderAttachment), "设备-维修记录附件"),
        ["ProductionRecord"] = (typeof(MES.Data.Entities.Batch.ProductionRecordAttachment), "生产执行-生产记录附件"),
        ["BatchWeighing"] = (typeof(MES.Data.Entities.Batch.BatchWeighingAttachment), "生产执行-轧拉坯称重附件"),
        ["QualityInspectionRecord"] = (typeof(MES.Data.Entities.Quality.QualityInspectionRecordAttachment), "质量-检验记录附件"),
        ["FinishedPackagingRecord"] = (typeof(MES.Data.Entities.Quality.FinishedPackagingAttachment), "质量-成品包装附件"),
        ["NonconformingFeedback"] = (typeof(MES.Data.Entities.Quality.NonconformingFeedbackAttachment), "质量-自检反馈附件"),
        ["InspectionPatrol"] = (typeof(MES.Data.Entities.Quality.InspectionPatrolAttachment), "质量-巡检附件"),
        ["ColdRollDrawFirstInspection"] = (typeof(MES.Data.Entities.Quality.ColdRollDrawFirstInspectionAttachment), "质量-轧拉首检附件"),
    };

    /// <summary>
    /// 软引用表「理化检验附件」（无 DB 外键，按 TestType + RecordId 归属）：
    /// 10 张理化检验记录实体键 → QualityTestType
    /// </summary>
    public static readonly Dictionary<string, QualityTestType> QualityTestAttachmentTypes = new()
    {
        ["ChemicalAnalysis"] = QualityTestType.ChemicalAnalysis,
        ["HardnessTest"] = QualityTestType.HardnessTest,
        ["GrainSizeTest"] = QualityTestType.GrainSizeTest,
        ["PittingCorrosionTest"] = QualityTestType.PittingCorrosionTest,
        ["IntergranularCorrosionTest"] = QualityTestType.IntergranularCorrosionTest,
        ["TensileTest"] = QualityTestType.TensileTest,
        ["MetallographicTest"] = QualityTestType.MetallographicTest,
        ["FlatteningTest"] = QualityTestType.FlatteningTest,
        ["FlaringTest"] = QualityTestType.FlaringTest,
        ["FurnaceRegistration"] = QualityTestType.FurnaceRegistration,
    };

    public const string QualityTestAttachmentDisplayName = "质量-理化检验附件";

    /// <summary>软引用表「通知消息」（无 DB 外键；仅档4 / 一键删除时整表清空）</summary>
    public const string NotificationDisplayName = "工单-通知消息";
}
