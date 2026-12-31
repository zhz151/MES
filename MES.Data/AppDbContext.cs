using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MES.Core.Helpers;
using MES.Core.Interfaces.Infrastructure;
using MES.Data.Entities;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Infrastructure;

namespace MES.Data;

public partial class AppDbContext : IdentityDbContext<AppUser>
{
    private readonly ICurrentUser? _currentUser;

    // 无参构造函数（用于工具项目）
    public AppDbContext() : base()
    {
        _currentUser = null;
    }

    // 仅 DbContextOptions 构造函数（用于工具项目）
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
        _currentUser = null;
    }

    // 完整构造函数（用于 Web API 项目）
    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser currentUser) : base(options)
    {
        _currentUser = currentUser;
    }

    // ========== 订单上下文 ==========
    public DbSet<SalesOrder> SalesOrders { get; set; } = null!;
    public DbSet<OrderItem> OrderItems { get; set; } = null!;
    public DbSet<CustomerProfile> CustomerProfiles { get; set; } = null!;
    public DbSet<ProductRequirement> ProductRequirements { get; set; } = null!;
    public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;
    public DbSet<LoginLog> LoginLogs { get; set; } = null!;
    public DbSet<OrderDemandAdjustment> OrderDemandAdjustments { get; set; } = null!;
    public DbSet<OrderListSummary> OrderListSummaries { get; set; } = null!;

    // ========== 工单上下文 ==========
    public DbSet<WorkOrder> WorkOrders { get; set; } = null!;
    public DbSet<WorkOrderListSummary> WorkOrderListSummaries { get; set; } = null!;
    public DbSet<WorkOrderExecutionSummary> WorkOrderExecutionSummaries { get; set; } = null!;
    public DbSet<Notification> Notifications { get; set; } = null!;
    public DbSet<PurchaseSemiPlan> PurchaseSemiPlans { get; set; } = null!;
    public DbSet<PurchaseFinishedPlan> PurchaseFinishedPlans { get; set; } = null!;
    public DbSet<RoundBarPiercingPlan> RoundBarPiercingPlans { get; set; } = null!;
    public DbSet<SemiPlanProcessGroup> SemiPlanProcessGroups { get; set; } = null!;
    public DbSet<PiercingPlanProcessGroup> PiercingPlanProcessGroups { get; set; } = null!;
    public DbSet<FixedLengthWorkOrder> FixedLengthWorkOrders { get; set; } = null!;

    // ========== 仓库上下文 ==========

    public DbSet<Warehouse> Warehouses { get; set; } = null!;
    public DbSet<InventoryBatch> InventoryBatches { get; set; } = null!;
    public DbSet<OutboundRecord> OutboundRecords { get; set; } = null!;

    // ========== 物料上下文 ==========

    public DbSet<SupplierProfile> SupplierProfiles { get; set; } = null!;
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; } = null!;
    public DbSet<SubcontractOrder> SubcontractOrders { get; set; } = null!;
    public DbSet<SubcontractReturnItem> SubcontractReturnItems { get; set; } = null!;
    public DbSet<SubcontractFinishedOrder> SubcontractFinishedOrders { get; set; } = null!;
    public DbSet<EntrustedProcessingOrder> EntrustedProcessingOrders { get; set; } = null!;

    // 对外加工库台账（独立于内部仓库，按 Stage 分来料区/成品区）
    public DbSet<EntrustedInventoryBatch> EntrustedInventoryBatches { get; set; } = null!;
    public DbSet<EntrustedOutboundRecord> EntrustedOutboundRecords { get; set; } = null!;

    // ========== 批次上下文 ==========

    public DbSet<ProductionBatch> ProductionBatches { get; set; } = null!;
    public DbSet<ProcessGroup> ProcessGroups { get; set; } = null!;
    public DbSet<ProductionBatchInventory> ProductionBatchInventories { get; set; } = null!;
    public DbSet<ProductionRecord> ProductionRecords { get; set; } = null!;
    public DbSet<ProductionRecordCutLine> ProductionRecordCutLines { get; set; } = null!;
    public DbSet<ProductionRecordAttachment> ProductionRecordAttachments { get; set; } = null!;
    public DbSet<SectionOutsource> SectionOutsources { get; set; } = null!;
    /// <summary>轧拉坯称重（变形工段前的人工称重记录）</summary>
    public DbSet<BatchWeighing> BatchWeighings { get; set; } = null!;
    /// <summary>轧拉坯称重照片附件</summary>
    public DbSet<BatchWeighingAttachment> BatchWeighingAttachments { get; set; } = null!;
    public DbSet<OutsourceRecovery> OutsourceRecoveries { get; set; } = null!;
    public DbSet<OutsourceVendorProfile> OutsourceVendorProfiles { get; set; } = null!;
    public DbSet<OperationLog> OperationLogs { get; set; } = null!;

    // ========== 质量上下文 ==========

    /// <summary>检验记录（2026-10-18 由过程检验 + 成品检验合并）</summary>
    public DbSet<QualityInspectionRecord> QualityInspectionRecords { get; set; } = null!;
    public DbSet<FurnaceRegistration> FurnaceRegistrations { get; set; } = null!;
    public DbSet<ChemicalAnalysis> ChemicalAnalyses { get; set; } = null!;
    public DbSet<HardnessTest> HardnessTests { get; set; } = null!;
    public DbSet<GrainSizeTest> GrainSizeTests { get; set; } = null!;
    public DbSet<PittingCorrosionTest> PittingCorrosionTests { get; set; } = null!;
    public DbSet<IntergranularCorrosionTest> IntergranularCorrosionTests { get; set; } = null!;
    public DbSet<TensileTest> TensileTests { get; set; } = null!;
    public DbSet<MetallographicTest> MetallographicTests { get; set; } = null!;
    public DbSet<FlatteningTest> FlatteningTests { get; set; } = null!;
    public DbSet<FlaringTest> FlaringTests { get; set; } = null!;
    /// <summary>无损检验报告（涡流 / 超声波，2026-11-01）</summary>
    public DbSet<NdtInspectionReport> NdtInspectionReports { get; set; } = null!;
    /// <summary>无损检验报告参数默认值配置（按检验项目一行，2026-12-17）</summary>
    public DbSet<NdtInspectionParamConfig> NdtInspectionParamConfigs { get; set; } = null!;
    public DbSet<Ncr> Ncrs { get; set; } = null!;
    public DbSet<NonconformingFeedback> NonconformingFeedbacks { get; set; } = null!;
    public DbSet<ColdRollDrawFirstInspection> ColdRollDrawFirstInspections { get; set; } = null!;
    public DbSet<ColdRollDrawFirstInspectionAttachment> ColdRollDrawFirstInspectionAttachments { get; set; } = null!;

    /// <summary>成品包装记录（2026-11-15，一条记录 = 一包）</summary>
    public DbSet<FinishedPackagingRecord> FinishedPackagingRecords { get; set; } = null!;

    /// <summary>成品包装定尺明细</summary>
    public DbSet<FinishedPackagingCutLine> FinishedPackagingCutLines { get; set; } = null!;

    /// <summary>成品包装照片附件（2026-11-15，每条记录上限 4 张）</summary>
    public DbSet<FinishedPackagingAttachment> FinishedPackagingAttachments { get; set; } = null!;

    public DbSet<NonconformingFeedbackAttachment> NonconformingFeedbackAttachments { get; set; } = null!;
    public DbSet<QualityInspectionRecordAttachment> QualityInspectionRecordAttachments { get; set; } = null!;
    public DbSet<InspectionPatrol> InspectionPatrols { get; set; } = null!;
    public DbSet<InspectionPatrolAttachment> InspectionPatrolAttachments { get; set; } = null!;

    /// <summary>理化检验 / 炉号登记通用照片附件（2026-12-12，一张通用表覆盖 10 类记录）</summary>
    public DbSet<QualityTestAttachment> QualityTestAttachments { get; set; } = null!;
    public DbSet<Certificate> Certificates { get; set; } = null!;
    public DbSet<CertificateItem> CertificateItems { get; set; } = null!;

    // ========== 设备上下文 ==========

    public DbSet<Equipment> Equipment { get; set; } = null!;
    public DbSet<RepairOrder> RepairOrders { get; set; } = null!;

    /// <summary>维修记录照片附件（2026-12-12，每条维修单最多 4 张）</summary>
    public DbSet<RepairOrderAttachment> RepairOrderAttachments { get; set; } = null!;
    public DbSet<MaintenanceOrder> MaintenanceOrders { get; set; } = null!;
    public DbSet<InspectionRecord> InspectionRecords { get; set; } = null!;

    // ========== Scheduling 上下文 ==========
    public DbSet<WorkOrderPlan> WorkOrderPlans { get; set; } = null!;
    public DbSet<ColdRollSpecSchedule> ColdRollSpecSchedules { get; set; } = null!;
    public DbSet<ColdRollCapacity> ColdRollCapacities { get; set; } = null!;
    public DbSet<ColdRollMachineConfig> ColdRollMachineConfigs { get; set; } = null!;
    public DbSet<BatchPlanSchedule> BatchPlanSchedules { get; set; } = null!;
    public DbSet<BatchColdRollPlan> BatchColdRollPlans { get; set; } = null!;

    // ========== Configuration 上下文 ==========
    public DbSet<StandardWorkDay> StandardWorkDays { get; set; } = null!;
    public DbSet<SectionStandardDay> SectionStandardDays { get; set; } = null!;
    /// <summary>单据编号规则配置（2026-12-21，每类单据一行）</summary>
    public DbSet<NumberingRuleConfig> NumberingRuleConfigs { get; set; } = null!;
    public DbSet<ProcessCycleDefault> ProcessCycleDefaults { get; set; } = null!;
    /// <summary>工作日历（2026-12-09）：逐日是否工作日，供工期按工作日折算</summary>
    public DbSet<WorkCalendarDay> WorkCalendarDays { get; set; } = null!;
    public DbSet<AttachmentRetentionConfig> AttachmentRetentionConfigs { get; set; } = null!;
    /// <summary>单位授权配置（2026-12-28，单行：单位管理员账号 + 页面白名单 + 数据工具实体清单）</summary>
    public DbSet<UnitAccessConfig> UnitAccessConfigs { get; set; } = null!;
    /// <summary>单位信息（2027-01-01，单行：单位名称 + 系统标题，顶栏标题数据源）</summary>
    public DbSet<SystemProfile> SystemProfiles { get; set; } = null!;
    /// <summary>打印标题全局配置（「系统-打印配置」单行：统一前缀）</summary>
    public DbSet<PrintTitleGlobalConfig> PrintTitleGlobalConfigs { get; set; } = null!;
    /// <summary>打印标题细类覆盖（「系统-打印配置」明细）</summary>
    public DbSet<PrintTitleConfig> PrintTitleConfigs { get; set; } = null!;
    public DbSet<ProcessDefinition> ProcessDefinitions { get; set; } = null!;
    public DbSet<EnumDisplayDefinition> EnumDisplayDefinitions { get; set; } = null!;
    public DbSet<DictValueDefinition> DictValueDefinitions { get; set; } = null!;
    public DbSet<ConfigParameter> ConfigParameters { get; set; } = null!;
    public DbSet<ProcessCardColumnDefinition> ProcessCardColumnDefinitions { get; set; } = null!;
    public DbSet<ProcessCardStyleDefinition> ProcessCardStyleDefinitions { get; set; } = null!;
    public DbSet<CertificatePrintSetting> CertificatePrintSettings { get; set; } = null!;
    public DbSet<CertificatePrintColumnDefinition> CertificatePrintColumnDefinitions { get; set; } = null!;
    public DbSet<DailyOutputEstimate> DailyOutputEstimates { get; set; } = null!;
    public DbSet<Workstation> Workstations { get; set; } = null!;
    public DbSet<Employee> Employees { get; set; } = null!;
    /// <summary>区域车间（2026-12-25 自通用字典 DictKey=WorkshopArea 迁出为实体表）</summary>
    public DbSet<WorkshopArea> WorkshopAreas { get; set; } = null!;
    public DbSet<SectionParagraphConfig> SectionParagraphConfigs { get; set; } = null!;

    // ========== StandardRegister 上下文 ==========
    public DbSet<StandardGradeMapping> StandardGradeMappings { get; set; } = null!;
    public DbSet<StandardRegister> StandardRegisters { get; set; } = null!;
    public DbSet<StandardRegisterItem> StandardRegisterItems { get; set; } = null!;
    public DbSet<GradeChemicalComposition> GradeChemicalCompositions { get; set; } = null!;
    public DbSet<GradePhysicalProperty> GradePhysicalProperties { get; set; } = null!;
    public DbSet<SubStandardQuickView> SubStandardQuickViews { get; set; } = null!;
    public DbSet<StandardInspectionRequirement> StandardInspectionRequirements { get; set; } = null!;
    public DbSet<FactoryInspectionRequirement> FactoryInspectionRequirements { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(entity =>
        {
            entity.Property(e => e.FullName).HasMaxLength(100);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.LastLoginAt);
            entity.Property(e => e.Remark).HasMaxLength(200);
        });

        // ========== 订单上下文 ==========
        ConfigureSalesOrder(builder);
        ConfigureOrderItem(builder);
        ConfigureCustomerProfile(builder);
        ConfigureProductRequirement(builder);
        ConfigureRefreshToken(builder);
        ConfigureLoginLog(builder);
        ConfigureOrderDemandAdjustment(builder);
        ConfigureOrderListSummary(builder);

        // ========== 工单上下文 ==========
        ConfigureWorkOrder(builder);
        ConfigureWorkOrderListSummary(builder);
        ConfigureWorkOrderExecutionSummary(builder);
        ConfigureNotification(builder);
        ConfigurePurchaseSemiPlan(builder);
        ConfigurePurchaseFinishedPlan(builder);
        ConfigureRoundBarPiercingPlan(builder);
        ConfigureSemiPlanProcessGroup(builder);
        ConfigurePiercingPlanProcessGroup(builder);
        ConfigureFixedLengthWorkOrder(builder);

        // ========== 物料上下文 ==========
        ConfigureSupplierProfile(builder);
        ConfigurePurchaseOrder(builder);
        ConfigureSubcontractOrder(builder);
        ConfigureSubcontractReturnItem(builder);
        ConfigureSubcontractFinishedOrder(builder);
        ConfigureEntrustedProcessingOrder(builder);
        ConfigureEntrustedInventoryBatch(builder);
        ConfigureEntrustedOutboundRecord(builder);

        // ========== 仓库上下文 ==========
        ConfigureWarehouse(builder);
        ConfigureInventoryBatch(builder);
        ConfigureOutboundRecord(builder);
        // ========== 批次上下文 ==========
        ConfigureProductionBatch(builder);
        ConfigureProcessGroup(builder);
        ConfigureProductionBatchInventory(builder);
        ConfigureProductionRecord(builder);
        ConfigureProductionRecordCutLine(builder);
        ConfigureProductionRecordAttachment(builder);
        ConfigureSectionOutsource(builder);
        ConfigureBatchWeighing(builder);
        ConfigureBatchWeighingAttachment(builder);
        ConfigureOutsourceRecovery(builder);
        ConfigureOutsourceVendorProfile(builder);
        ConfigureOperationLog(builder);

        // ========== 质量上下文 ==========
        ConfigureQualityInspectionRecord(builder);
        ConfigureFurnaceRegistration(builder);
        ConfigureChemicalAnalysis(builder);
        ConfigureHardnessTest(builder);
        ConfigureGrainSizeTest(builder);
        ConfigurePittingCorrosionTest(builder);
        ConfigureIntergranularCorrosionTest(builder);
        ConfigureTensileTest(builder);
        ConfigureMetallographicTest(builder);
        ConfigureFlatteningTest(builder);
        ConfigureFlaringTest(builder);
        ConfigureNdtInspectionReport(builder);
        ConfigureNdtInspectionParamConfig(builder);
        ConfigureNcr(builder);
        ConfigureFinishedPackaging(builder);
        ConfigureNonconformingFeedback(builder);
        ConfigureNonconformingFeedbackAttachment(builder);
        ConfigureColdRollDrawFirstInspection(builder);
        ConfigureColdRollDrawFirstInspectionAttachment(builder);
        ConfigureQualityInspectionRecordAttachment(builder);
        ConfigureInspectionPatrol(builder);
        ConfigureInspectionPatrolAttachment(builder);
        ConfigureQualityTestAttachment(builder);
        ConfigureCertificate(builder);
        ConfigureCertificateItem(builder);

        // ========== 设备上下文 ==========
        ConfigureEquipment(builder);
        ConfigureRepairOrder(builder);
        ConfigureRepairOrderAttachment(builder);
        ConfigureMaintenanceOrder(builder);
        ConfigureInspectionRecord(builder);

        // ========== Scheduling 上下文 ==========
        ConfigureWorkOrderPlan(builder);
        ConfigureColdRollSpecSchedule(builder);
        ConfigureColdRollCapacity(builder);
        ConfigureColdRollMachineConfig(builder);
        ConfigureBatchPlanSchedule(builder);
        ConfigureBatchColdRollPlan(builder);

        // ========== Configuration 上下文 ==========
        ConfigureSectionParagraphConfig(builder);
        ConfigureStandardWorkDay(builder);
        ConfigureSectionStandardDay(builder);
        ConfigureNumberingRuleConfig(builder);
        ConfigureProcessCycleDefault(builder);
        ConfigureWorkCalendarDay(builder);
        ConfigureAttachmentRetentionConfig(builder);
        ConfigureUnitAccessConfig(builder);
        ConfigureSystemProfile(builder);
        ConfigurePrintTitleGlobalConfig(builder);
        ConfigurePrintTitleConfig(builder);
        ConfigureProcessDefinition(builder);
        ConfigureEnumDisplayDefinition(builder);
        ConfigureDictValueDefinition(builder);
        ConfigureConfigParameter(builder);
        ConfigureProcessCardColumnDefinition(builder);
        ConfigureProcessCardStyleDefinition(builder);
        ConfigureCertificatePrintSetting(builder);
        ConfigureCertificatePrintColumnDefinition(builder);
        ConfigureDailyOutputEstimate(builder);
        ConfigureEmployee(builder);
        ConfigureWorkstation(builder);
        ConfigureWorkshopArea(builder);

        // ========== StandardRegister 上下文 ==========
        ConfigureStandardGradeMapping(builder);
        ConfigureStandardRegister(builder);
        ConfigureStandardRegisterItem(builder);
        ConfigureGradeChemicalComposition(builder);
        ConfigureGradePhysicalProperty(builder);
        ConfigureSubStandardQuickView(builder);
        ConfigureStandardInspectionRequirement(builder);
        ConfigureFactoryInspectionRequirement(builder);

        // 为所有继承 BaseEntity 的实体统一配置审计字段长度
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                builder.Entity(entityType.ClrType).Property("CreatedBy").HasMaxLength(50);
                builder.Entity(entityType.ClrType).Property("UpdatedBy").HasMaxLength(50);
            }
        }
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var entries = ChangeTracker.Entries<IAuditableEntity>();
        var now = DateTimeOffset.Now;
        var currentUser = GetCurrentUser();

        foreach (var entry in entries)
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // 数据工具导入日志类实体时会显式带入原业务时间（「时间」列 = CreatedTime），
                    // 仅在未显式赋值（default）时兜底当前时间，避免把 Excel 中的日志时间覆写为导入时间；
                    // 其余新建路径 CreatedTime 均为 default，行为不变
                    if (entry.Entity.CreatedTime == default)
                        entry.Entity.CreatedTime = now;
                    entry.Entity.UpdatedTime = now;
                    entry.Entity.CreatedBy = currentUser;
                    entry.Entity.UpdatedBy = currentUser;
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedTime = now;
                    entry.Entity.UpdatedBy = currentUser;
                    break;

                case EntityState.Deleted:
                    // 所有实体统一使用物理删除，保持 Deleted 状态让 EF Core 执行物理删除
                    break;
            }
        }

        ApplyWeightRounding();

        return await base.SaveChangesAsync(cancellationToken);
    }

    /// <summary>重量属性清单按实体类型缓存，避免每次保存逐行反射扫描。</summary>
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> WeightPropertiesCache = new();

    /// <summary>
    /// 写入侧重量收口：所有 Added/Modified 实体的重量属性统一四舍五入到 1 位小数。
    /// 单一实现点，覆盖 Service、数据工具导入、读模型重算等全部写入路径，杜绝逐路径漂移。
    /// </summary>
    private void ApplyWeightRounding()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Added && entry.State != EntityState.Modified)
                continue;

            var weightProperties = WeightPropertiesCache.GetOrAdd(entry.Entity.GetType(), static type =>
                type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.CanRead && p.CanWrite && WeightRoundingHelper.IsWeightProperty(p.Name))
                    .Where(p => p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?))
                    .ToArray());

            foreach (var property in weightProperties)
            {
                if (entry.Metadata.FindProperty(property.Name) == null)
                    continue;

                var efProperty = entry.Property(property.Name);
                if (efProperty.CurrentValue is not decimal current)
                    continue;

                var rounded = WeightRoundingHelper.Round(current);
                if (rounded != current)
                    efProperty.CurrentValue = rounded;
            }
        }
    }

    private string GetCurrentUser()
    {
        if (_currentUser == null)
            return "system";

        var userName = _currentUser.GetUserName();
        return string.IsNullOrEmpty(userName) ? "system" : userName;
    }
}
