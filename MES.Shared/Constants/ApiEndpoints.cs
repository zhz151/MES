namespace MES.Shared.Constants;

/// <summary>
/// API 端点路径常量 — 集中管理所有 "api/xxx" 字符串，
/// 避免 30+ 个 Service 文件各自声明 private const string BaseUrl。
/// </summary>
public static class ApiEndpoints
{
    // ===== Auth =====
    public const string AuthLogin = "api/auth/login";
    public const string AuthRefreshToken = "api/auth/refresh-token";

    // ===== Batch 批次 =====
    public const string Batch = "api/batch";
    public const string ProductionRecord = "api/production-record";
    public const string SectionOutsource = "api/section-outsource";
    // 轧拉坯称重（变形工段前的人工点支数 + 整包称重）
    public const string BatchWeighing = "api/batch-weighing";
    public const string OutsourceVendorProfile = "api/outsource-vendor";
    public const string Pickling = "api/pickling";
    // 生产量汇总（近日/月度）：数据源仅核心表，批次页与报表总览消费，不再经由计划排程端点
    public const string ProductionSummary = "api/production-summary";

    // ===== Order 订单 =====
    public const string Order = "api/order";
    public const string Customer = "api/customer";
    public const string OrderProgress = "api/order/progress";
    // 生产投料产出（报表总览「业务总况」卡：按订单完成月聚合的投料/产出）
    public const string OrderThroughputSummary = "api/order/throughput-summary";

    // ===== WorkOrder 工单 =====
    public const string WorkOrder = "api/workorder";
    public const string WorkOrderExecution = "api/workorder-execution";
    // 工单需求调整（实体/服务/Controller 均属 WorkOrder 上下文）
    public const string OrderDemandAdjustment = "api/workorder-demand-adjustment";
    public const string FixedLengthWorkOrder = "api/fixed-length-work-order";
    public const string MaterialPlan = "api/material-plan";
    public const string Notification = "api/notification";

    // ===== Quality 质量 =====
    public const string Certificate = "api/certificate";
    public const string QualityInspectionRecord = "api/quality-inspection-record";
    public const string FurnaceRegistration = "api/furnace-registration";
    public const string Ncr = "api/ncr";
    public const string NonconformingFeedback = "api/nonconforming-feedback";
    public const string ColdRollDrawFirstInspection = "api/cold-roll-draw-first-inspection";
    public const string InspectionPatrol = "api/inspection-patrol";
    // 2026-12-12：理化检验/炉号登记通用照片附件（一张通用表覆盖 10 类记录）
    public const string QualityTestAttachment = "api/quality-test-attachment";
    // 扫码链质量端点（仅登录，不走质量角色档；供扫码报工页上传巡检/自检反馈照片）
    public const string ScanQuality = "api/scan-quality";
    // 2026-12-12：扫码链成品包装端点（仅登录；主数据端点 api/finished-packaging 仍走质量角色档）
    public const string ScanFinishedPackaging = "api/scan-finished-packaging";
    public const string ChemicalAnalysis = "api/chemical-analysis";
    public const string HardnessTest = "api/hardness-test";
    // 2026-11-15：成品包装记录（一条记录 = 一包）
    public const string FinishedPackaging = "api/finished-packaging";
    public const string GrainSizeTest = "api/grain-size-test";
    public const string FlatteningTest = "api/flattening-test";
    public const string FlaringTest = "api/flaring-test";
    // 2026-11-01：无损检验报告（涡流/超声波），与理化检测同范式
    public const string NdtInspectionReport = "api/ndt-inspection-report";
    // 2026-12-17：无损检验报告参数默认值配置（按检验项目一行，新建页参数配置弹窗）
    public const string NdtInspectionParamConfig = "api/ndt-inspection-param-config";
    public const string IntergranularCorrosionTest = "api/intergranular-corrosion-test";
    public const string MetallographicTest = "api/metallographic-test";
    public const string PittingCorrosionTest = "api/pitting-corrosion-test";
    public const string TensileTest = "api/tensile-test";

    // ===== Equipment 设备 =====
    public const string Equipment = "api/equipment";
    public const string InspectionRecord = "api/inspection-record";
    public const string MaintenanceOrder = "api/maintenance-order";
    public const string RepairOrder = "api/repair-order";

    // ===== Material 物料 =====
    public const string PurchaseOrder = "api/purchase-order";
    public const string Subcontract = "api/subcontract";
    public const string SubcontractFinished = "api/subcontract-finished";
    public const string EntrustedProcessing = "api/entrusted-processing";
    public const string EntrustedInventory = "api/entrusted-inventory";
    public const string Supplier = "api/supplier";

    // ===== Warehouse 仓库 =====
    public const string Warehouse = "api/warehouse";
    public const string Inventory = "api/inventory";

    // ===== Other =====
    public const string DataExchange = "api/data-exchange";
    public const string Scan = "api/scan";

    // ===== Scheduling 排程 =====
    public const string SectionParagraphFlowAnalysis = "api/section-paragraph-flow-analysis";
    public const string WorkOrderSchedule = "api/workorder-schedule";
    public const string BatchPlan = "api/batch-plan";
    public const string ColdRollPlan = "api/cold-roll-plan";
    public const string ColdRollSpecSchedule = "api/cold-roll-spec-schedule";
    public const string ColdRollCapacity = "api/cold-roll-capacity";
    public const string ColdRollMachineConfig = "api/cold-roll-machine-config";
    public const string BatchPlanSchedule = "api/batch-plan-schedule";
    public const string ProductionOverview = "api/production-overview";
    public const string RawMaterialLockPlan = "api/raw-material-lock-plan";

    // ===== User Management =====
    public const string Users = "api/users";
    public const string LoginLog = "api/login-log";
    public const string OperationLog = "api/operation-log";

    // ===== Configuration 配置 =====
    public const string ProcessDefinition = "api/process-definition";
    public const string EnumDisplayDefinition = "api/enum-display-definition";
    public const string DictValueDefinition = "api/dict-value-definition";
    public const string StandardWorkDay = "api/standard-work-day";
    // 生产参数（2026-11-04 自「系统参数」拆出的周期类配置）
    public const string SectionStandardDay = "api/section-standard-day";
    public const string ProcessCycleDefault = "api/process-cycle-default";
    public const string WorkCalendar = "api/work-calendar";
    public const string AttachmentRetentionConfig = "api/attachment-retention-config";
    public const string PrintTitleConfig = "api/print-title-config";
    public const string NumberingRuleConfig = "api/numbering-rule-config";
    public const string ConfigParameter = "api/config-parameter";
    public const string ProcessCardColumnDefinition = "api/process-card-column-definition";
    public const string ProcessCardStyleDefinition = "api/process-card-style-definition";
    public const string CertificatePrintSetting = "api/certificate-print-setting";
    public const string CertificatePrintColumnDefinition = "api/certificate-print-column-definition";
    public const string DailyOutputEstimate = "api/daily-output-estimate";
    public const string SectionParagraphConfigSettings = "api/section-paragraph-config-settings";
    public const string Workstation = "api/workstation";
    public const string WorkshopArea = "api/workshop-area";
    public const string Employee = "api/employee";

    // ===== StandardRegister 标准号 =====
    public const string StandardRegister = "api/standard-register";
    public const string GradeChemicalComposition = "api/grade-chemical-composition";
    public const string GradePhysicalProperty = "api/grade-physical-property";
    public const string SubStandardQuickView = "api/sub-standard-quick-view";
    public const string StandardInspectionRequirement = "api/standard-inspection-requirement";
    public const string FactoryInspectionRequirement = "api/factory-inspection-requirement";
    public const string ChemicalComposition = "api/chemical-composition";
    public const string ChemicalValidationRule = "api/chemical-validation-rule";
    public const string GradeMapping = "api/grade-mapping";

    // ===== 通用默认排序字段 =====
    public const string DefaultSortBy = "CreatedTime";
}
