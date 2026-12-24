using Blazored.LocalStorage;
using MES.Blazor;
using MES.Blazor.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// 配置 MudBlazor 服务 - Snackbar 显示在顶部居中
builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.TopCenter;
    config.SnackbarConfiguration.PreventDuplicates = false;
    config.SnackbarConfiguration.NewestOnTop = true;
    config.SnackbarConfiguration.ShowCloseIcon = true;
    config.SnackbarConfiguration.VisibleStateDuration = 5000;
    config.SnackbarConfiguration.HideTransitionDuration = 500;
    config.SnackbarConfiguration.ShowTransitionDuration = 500;
});

// MudBlazor 中文本地化
builder.Services.AddSingleton<MudLocalizer, MESMudLocalizer>();

builder.Services.AddBlazoredLocalStorage();
builder.Services.AddAuthorizationCore();
builder.Services.AddScoped<AuthenticationStateProvider, CustomAuthStateProvider>();

var apiBaseUrl = builder.Configuration.GetValue<string>("ApiSettings:BaseUrl");
builder.Services.AddScoped(sp =>
{
    // 同源部署（03 发布会把 BaseUrl 改写为空）时回退到站点基址，
    // 否则 new Uri("") 会抛 net_uri_EmptyUri 导致应用启动即崩。
    var baseAddress = string.IsNullOrWhiteSpace(apiBaseUrl)
        ? sp.GetRequiredService<NavigationManager>().BaseUri
        : apiBaseUrl;
    // 显式超时：默认 100s 会让「照片上传」等请求挂起时按钮长时间保持 Loading（用户感知为点了没反应）
    return new HttpClient { BaseAddress = new Uri(baseAddress), Timeout = TimeSpan.FromSeconds(60) };
});
builder.Services.AddScoped<AuthHttpClient>();

// ========== 订单上下文 ==========
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ProductRequirementService>();
builder.Services.AddScoped<OrderDemandAdjustmentService>();
builder.Services.AddScoped<OrderProgressService>();

// ========== 产品标准上下文 ==========
builder.Services.AddScoped<GradeMappingService>();
builder.Services.AddScoped<GradeChemicalCompositionService>();
builder.Services.AddScoped<GradePhysicalPropertyService>();
builder.Services.AddScoped<SubStandardQuickViewService>();
builder.Services.AddScoped<StandardInspectionRequirementService>();
builder.Services.AddScoped<FactoryInspectionRequirementService>();
builder.Services.AddScoped<ChemicalCompositionService>();
builder.Services.AddScoped<ChemicalValidationRuleService>();
builder.Services.AddScoped<StandardRegisterService>();

// ========== 工单上下文 ==========
builder.Services.AddScoped<WorkOrderService>();
builder.Services.AddScoped<MaterialPlanService>();
builder.Services.AddScoped<MaterialPlanProcessGroupService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<WorkOrderExecutionService>();

// ========== 仓库上下文 ==========
builder.Services.AddScoped<WarehouseService>();
builder.Services.AddScoped<InventoryService>();

// ========== 批次上下文 ==========
builder.Services.AddScoped<BatchService>();
builder.Services.AddScoped<ProductionRecordService>();
builder.Services.AddScoped<SectionOutsourceService>();
builder.Services.AddScoped<OutsourceVendorService>();
// 轧拉坯称重（变形工段前的人工点支数 + 整包称重）
builder.Services.AddScoped<BatchWeighingService>();
builder.Services.AddScoped<PicklingService>();
// 生产量汇总（近日/月度）：数据源仅核心表，批次页与报表总览消费
builder.Services.AddScoped<ProductionSummaryService>();

// ========== 质量上下文 ==========
builder.Services.AddScoped<FurnaceRegistrationService>();
builder.Services.AddScoped<QualityInspectionRecordService>();
builder.Services.AddScoped<QualityTestAttachmentService>();
builder.Services.AddScoped<ChemicalAnalysisService>();
builder.Services.AddScoped<HardnessTestService>();
builder.Services.AddScoped<FinishedPackagingService>();
builder.Services.AddScoped<GrainSizeTestService>();
builder.Services.AddScoped<PittingCorrosionTestService>();
builder.Services.AddScoped<IntergranularCorrosionTestService>();
builder.Services.AddScoped<TensileTestService>();
builder.Services.AddScoped<MetallographicTestService>();
builder.Services.AddScoped<FlatteningTestService>();
builder.Services.AddScoped<FlaringTestService>();
builder.Services.AddScoped<NdtInspectionReportService>();
builder.Services.AddScoped<NdtInspectionParamConfigService>();
builder.Services.AddScoped<NcrService>();
builder.Services.AddScoped<NonconformingFeedbackService>();
builder.Services.AddScoped<ColdRollDrawFirstInspectionService>();
builder.Services.AddScoped<InspectionPatrolService>();
builder.Services.AddScoped<CertificateService>();

// ========== 物料上下文 ==========
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<PurchaseOrderService>();
builder.Services.AddScoped<SubcontractOrderService>();
builder.Services.AddScoped<SubcontractFinishedOrderService>();
builder.Services.AddScoped<EntrustedProcessingService>();
builder.Services.AddScoped<EntrustedInventoryService>();

// ========== 设备上下文 ==========
builder.Services.AddScoped<EquipmentService>();
builder.Services.AddScoped<RepairOrderService>();
builder.Services.AddScoped<MaintenanceOrderService>();
builder.Services.AddScoped<InspectionRecordService>();

// ========== 数据交换 ==========
builder.Services.AddScoped<DataExchangeService>();

// ========== 基础设施 ==========
builder.Services.AddScoped<ColumnPrefsService>();
builder.Services.AddScoped<PageStateService>();
builder.Services.AddScoped<OutboundStateService>();
builder.Services.AddScoped<EntrustedOutboundStateService>();

// ========== 扫码执行 ==========
builder.Services.AddScoped<ScanService>();

// ========== Scheduling 上下文 ==========
builder.Services.AddScoped<RawMaterialLockPlanAndExecutionService>();
builder.Services.AddScoped<ProductionOverviewService>();
builder.Services.AddScoped<SectionParagraphFlowAnalysisService>();
builder.Services.AddScoped<SectionParagraphConfigService>();
builder.Services.AddScoped<WorkOrderScheduleService>();
builder.Services.AddScoped<BatchPlanService>();
builder.Services.AddScoped<ColdRollPlanService>();
builder.Services.AddScoped<ColdRollSpecScheduleService>();
builder.Services.AddScoped<BatchPlanScheduleService>();

// ========== 用户管理 ==========
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<LoginLogService>();
builder.Services.AddScoped<OperationLogService>();

// ========== Configuration 上下文 ==========
// 冷轧产能/机台/机台组配置（基础资料上下文：2026-11-04 由计划排程迁入）
builder.Services.AddScoped<ColdRollCapacityService>();
builder.Services.AddScoped<ColdRollMachineConfigService>();
builder.Services.AddScoped<StandardWorkDayService>();
// 生产参数（2026-11-04 自「系统参数」拆出的周期类配置）
builder.Services.AddScoped<SectionStandardDayService>();
builder.Services.AddScoped<ProcessCycleDefaultService>();
builder.Services.AddScoped<AttachmentRetentionConfigService>();
builder.Services.AddScoped<PrintTitleConfigService>();
builder.Services.AddScoped<NumberingRuleConfigService>();
builder.Services.AddScoped<ConfigParameterService>();
builder.Services.AddScoped<DailyOutputEstimateService>();
builder.Services.AddScoped<WorkCalendarService>();
builder.Services.AddScoped<WorkstationService>();
builder.Services.AddScoped<WorkshopAreaService>();
builder.Services.AddScoped<EmployeeService>();
builder.Services.AddScoped<ProcessDefinitionService>();
builder.Services.AddScoped<EnumDisplayDefinitionService>();
builder.Services.AddScoped<DictValueDefinitionService>();
builder.Services.AddScoped<ProcessCardColumnDefinitionService>();
builder.Services.AddScoped<ProcessCardStyleDefinitionService>();
builder.Services.AddScoped<CertificatePrintSettingService>();
builder.Services.AddScoped<CertificatePrintColumnDefinitionService>();

await builder.Build().RunAsync();