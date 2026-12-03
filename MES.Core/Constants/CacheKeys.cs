namespace MES.Core.Constants;

/// <summary>
/// 内存缓存 Key 集中定义（各 Service IMemoryCache.GetOrCreateAsync 统一引用，防拼错/集中管理）
/// </summary>
public static class CacheKeys
{
    // ===== 列表/汇总缓存 =====
    /// <summary>定尺工单列表</summary>
    public const string FixedLengthWorkOrderList = "FixedLengthWorkOrderService:List";

    /// <summary>待发货项 DTO 第1层缓存（InventoryService 出/入库时主动失效）</summary>
    public const string PendingDeliveryLoadDtos = "PendingDeliveryQueryService:LoadDtos";

    /// <summary>工段名映射（Key→显示中文，配置表 StandardWorkDays.SectionName 驱动，可随改名变化）</summary>
    public const string SectionNameDisplayMap = "SectionNameDisplay:Map";

    /// <summary>生产模式名映射（Key→显示中文，配置表 ProcessDefinitions.ProcessName 驱动，可随改名变化）</summary>
    public const string ProcessNameDisplayMap = "ProcessNameDisplay:Map";

    // ===== 计划排程：冷轧估算缓存（系统参数改动时由配置服务主动失效）=====
    /// <summary>冷轧排机估算</summary>
    public const string ColdRollPlanMachineEstimate = "ColdRollPlanService:MachineEstimate";

    /// <summary>冷轧排程建议</summary>
    public const string ColdRollPlanScheduleSuggestion = "ColdRollPlanService:ScheduleSuggestion";

    /// <summary>冷轧机台组（引擎归组运行时从配置表加载）</summary>
    public const string ColdRollPlanMachineGroups = "ColdRollPlanService:MachineGroups";

    // ===== 筛选上下文（FilterContexts）缓存 =====
    public const string WorkOrderFilterContexts = "WorkOrderService:FilterContexts";
    public const string WorkOrderExecutionFilterContexts = "WorkOrderExecutionService:FilterContexts";
    public const string OrderDemandAdjustmentFilterContexts = "OrderDemandAdjustmentService:FilterContexts";
    public const string OrderFilterContexts = "OrderService:FilterContexts";
    public const string CustomerFilterContexts = "CustomerService:FilterContexts";
    public const string SupplierFilterContexts = "SupplierService:FilterContexts";
    public const string SubcontractOrderFilterContexts = "SubcontractOrderService:FilterContexts";
    public const string SubcontractOrderReturnItemFilterContexts = "SubcontractOrderService:ReturnItemFilterContexts";
    public const string PurchaseOrderFilterContexts = "PurchaseOrderService:FilterContexts";
    public const string InventoryOutboundFilterContexts = "InventoryService:OutboundFilterContexts";
    public const string InventoryFilterContexts = "InventoryService:InventoryFilterContexts";

    // ===== 质检筛选上下文 =====
    public const string TensileTestFilterContexts = "TensileTestService:FilterContexts";
    public const string QualityInspectionFilterContexts = "QualityInspectionRecordService:FilterContexts";
    public const string PittingCorrosionTestFilterContexts = "PittingCorrosionTestService:FilterContexts";
    public const string NcrFilterContexts = "NcrService:FilterContexts";
    public const string NonconformingFeedbackFilterContexts = "NonconformingFeedbackService:FilterContexts";
    public const string InspectionPatrolFilterContexts = "InspectionPatrolService:FilterContexts";
    public const string MetallographicTestFilterContexts = "MetallographicTestService:FilterContexts";
    public const string FlaringTestFilterContexts = "FlaringTestService:FilterContexts";
    public const string IntergranularCorrosionTestFilterContexts = "IntergranularCorrosionTestService:FilterContexts";
    public const string HardnessTestFilterContexts = "HardnessTestService:FilterContexts";
    public const string ChemicalAnalysisFilterContexts = "ChemicalAnalysisService:FilterContexts";
    public const string GrainSizeTestFilterContexts = "GrainSizeTestService:FilterContexts";
    public const string FurnaceRegistrationFilterContexts = "FurnaceRegistrationService:FilterContexts";
    public const string FlatteningTestFilterContexts = "FlatteningTestService:FilterContexts";
    public const string NdtInspectionReportFilterContexts = "NdtInspectionReportService:FilterContexts";
    public const string FinishedPackagingFilterContexts = "FinishedPackagingService:FilterContexts";

    // ===== 批次/委外/酸洗筛选上下文 =====
    public const string SectionOutsourceRecoveryFilterContexts = "SectionOutsourceService:RecoveryFilterContexts";
    public const string SectionOutsourceFilterContexts = "SectionOutsourceService:FilterContexts";
    public const string ProductionRecordFilterContexts = "ProductionRecordService:FilterContexts";
    public const string ProductionRecordCutLineFilterContexts = "ProductionRecordService:CutLineFilterContexts";
    public const string PicklingFilterContexts = "PicklingService:FilterContexts";
    public const string PicklingOutRecordFilterContexts = "PicklingService:OutRecordFilterContexts";
    public const string BatchFilterContexts = "BatchService:FilterContexts";
    public const string OutsourceVendorProfileFilterContexts = "OutsourceVendorProfileService:FilterContexts";
}
