// Auto-generated partial class for Configuration entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data.Entities.Configuration;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureSectionParagraphConfig(ModelBuilder builder)
    {
        builder.Entity<SectionParagraphConfig>(entity =>
        {
            entity.ToTable("SectionParagraphConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ParagraphName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ParagraphKey).HasMaxLength(50);
            entity.Property(e => e.CategoryType).HasMaxLength(20);
            entity.Property(e => e.DailyFlowTarget).HasColumnType("decimal(18,2)");
            entity.Property(e => e.LowerLimitDays).HasColumnType("decimal(18,2)");
            entity.Property(e => e.UpperLimitDays).HasColumnType("decimal(18,2)");
            entity.Property(e => e.SubstituteByMode).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(200);
            // 段落身份由 (CategoryType, ParagraphKey) 唯一标识（段落名是配置派生的显示名，不再唯一约束）
            entity.HasIndex(e => new { e.CategoryType, e.ParagraphKey })
                .IsUnique()
                .HasDatabaseName("UK_SPC_CategoryType_ParagraphKey");
        });
    }
    private static void ConfigureStandardWorkDay(ModelBuilder builder)
    {
        builder.Entity<StandardWorkDay>(entity =>
        {
            entity.ToTable("StandardWorkDays");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SectionKey).HasMaxLength(50);
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.Property(e => e.IsEnabled).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
            // 一个工段恰一行 —— 原 (SectionName, PlantGradePrefix)
            // 唯一索引按「可改名的显示名」约束，改名后同 Key 两行会静默只留 1 行，故改正为按稳定 Key
            entity.HasIndex(e => e.SectionKey)
                .IsUnique()
                .HasDatabaseName("UK_SWD_SectionKey");
        });
    }
    /// <summary>工段标准天数（2026-11-04 自 StandardWorkDays 拆出，按 SectionKey 一对一）</summary>
    private static void ConfigureSectionStandardDay(ModelBuilder builder)
    {
        builder.Entity<SectionStandardDay>(entity =>
        {
            entity.ToTable("SectionStandardDays");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SectionKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.StandardDays).IsRequired().HasColumnType("float");
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.SectionKey)
                .IsUnique()
                .HasDatabaseName("UK_SSD_SectionKey");
        });
    }
    /// <summary>单据编号规则配置（2026-12-21，每类单据一行，RuleKey 唯一）</summary>
    private static void ConfigureNumberingRuleConfig(ModelBuilder builder)
    {
        builder.Entity<NumberingRuleConfig>(entity =>
        {
            entity.ToTable("NumberingRuleConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RuleKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Prefix).IsRequired().HasMaxLength(20);
            entity.Property(e => e.DateFormat).IsRequired().HasMaxLength(20);
            entity.Property(e => e.PrefixDateSeparator).IsRequired().HasMaxLength(10);
            entity.Property(e => e.SeqSeparator).IsRequired().HasMaxLength(10);
            entity.Property(e => e.SeqDigits).IsRequired();
            entity.Property(e => e.EditMode).IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(NumberingEditMode.ReadOnly)
                .HasSentinel((NumberingEditMode)(-1));
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.RuleKey)
                .IsUnique()
                .HasDatabaseName("UK_NRC_RuleKey");
        });
    }
    /// <summary>默认工艺周期（2026-11-04 自全局参数 DefaultValue 类目拆出，单行配置）</summary>
    private static void ConfigureProcessCycleDefault(ModelBuilder builder)
    {
        builder.Entity<ProcessCycleDefault>(entity =>
        {
            entity.ToTable("ProcessCycleDefaults");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.StandardCycle).IsRequired();
            entity.Property(e => e.DefaultProcessCycle).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
        });
    }

    /// <summary>工作日历（2026-12-09，逐日一行，Date 唯一）</summary>
    private static void ConfigureWorkCalendarDay(ModelBuilder builder)
    {
        builder.Entity<WorkCalendarDay>(entity =>
        {
            entity.ToTable("WorkCalendarDays");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Date).IsRequired().HasColumnType("date");
            entity.Property(e => e.IsWorkday).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.Date)
                .IsUnique()
                .HasDatabaseName("UK_WCD_Date");
        });
    }

    /// <summary>附件保留期（2026-11-04 自全局参数 AttachmentRetention 类目拆出，单行配置）</summary>
    private static void ConfigureAttachmentRetentionConfig(ModelBuilder builder)
    {
        builder.Entity<AttachmentRetentionConfig>(entity =>
        {
            entity.ToTable("AttachmentRetentionConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Enabled).IsRequired();
            entity.Property(e => e.BatchSize).IsRequired();
            entity.Property(e => e.ProductionRecordYears).IsRequired();
            entity.Property(e => e.QualityInspectionYears).IsRequired();
            entity.Property(e => e.InspectionPatrolYears).IsRequired();
            entity.Property(e => e.NonconformingFeedbackYears).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
        });
    }

    /// <summary>单位授权配置（2026-12-28，「系统-单位授权」单行：单位管理员账号 + 页面白名单 + 数据工具实体清单）</summary>
    private static void ConfigureUnitAccessConfig(ModelBuilder builder)
    {
        builder.Entity<UnitAccessConfig>(entity =>
        {
            entity.ToTable("UnitAccessConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UnitAdminUserName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.AllowedRoutes).IsRequired().HasMaxLength(4000);
            entity.Property(e => e.AllowedDataEntities).IsRequired().HasMaxLength(4000);
            entity.Property(e => e.Remark).HasMaxLength(200);
        });
    }

    /// <summary>单位信息（2027-01-01，「系统-单位信息」单行：单位名称 + 系统标题，顶栏标题数据源）</summary>
    private static void ConfigureSystemProfile(ModelBuilder builder)
    {
        builder.Entity<SystemProfile>(entity =>
        {
            entity.ToTable("SystemProfiles");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SystemTitle).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(200);
        });
    }

    /// <summary>打印配置全局配置（2026-12-20，「系统-打印配置」单行：统一页脚/列表打印约定；2026-12-23 删统一标题前缀/备注）</summary>
    private static void ConfigurePrintTitleGlobalConfig(ModelBuilder builder)
    {
        builder.Entity<PrintTitleGlobalConfig>(entity =>
        {
            entity.ToTable("PrintTitleGlobalConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ListPageOrientation).HasMaxLength(20);
            entity.Property(e => e.ListHeaderAlign).HasMaxLength(20);
            entity.Property(e => e.ListDataAlign).HasMaxLength(20);
            entity.Property(e => e.ListFontFamily).HasMaxLength(50);
            entity.Property(e => e.ListNullDisplayText).HasMaxLength(20);
        });
    }

    /// <summary>打印标题细类覆盖（2026-12-20，「系统-打印配置」明细：只存被覆盖的细类行）</summary>
    private static void ConfigurePrintTitleConfig(ModelBuilder builder)
    {
        builder.Entity<PrintTitleConfig>(entity =>
        {
            entity.ToTable("PrintTitleConfigs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.PrintKey).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Title).HasMaxLength(200);
            entity.HasIndex(e => e.PrintKey)
                .IsUnique()
                .HasDatabaseName("UK_PTC_PrintKey");
        });
    }

    private static void ConfigureProcessDefinition(ModelBuilder builder)
    {
        builder.Entity<ProcessDefinition>(entity =>
        {
            entity.ToTable("ProcessDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ProcessKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.Property(e => e.IsEnabled).IsRequired();
            entity.Property(e => e.IsColdRoll).IsRequired();
            entity.Property(e => e.IsColdDraw).IsRequired();
            entity.Property(e => e.DefaultSections).HasMaxLength(500);
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.ProcessKey)
                .IsUnique()
                .HasDatabaseName("UK_PD_ProcessKey");
        });
    }
    private static void ConfigureEnumDisplayDefinition(ModelBuilder builder)
    {
        builder.Entity<EnumDisplayDefinition>(entity =>
        {
            entity.ToTable("EnumDisplayDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EnumKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Value).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => new { e.EnumKey, e.Value })
                .IsUnique()
                .HasDatabaseName("UK_EDD_EnumKey_Value");
        });
    }
    private static void ConfigureDictValueDefinition(ModelBuilder builder)
    {
        builder.Entity<DictValueDefinition>(entity =>
        {
            entity.ToTable("DictValueDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DictKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Value).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.Property(e => e.IsEnabled).IsRequired();
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => new { e.DictKey, e.Value })
                .IsUnique()
                .HasDatabaseName("UK_DVD_DictKey_Value");
        });
    }
    private static void ConfigureProcessCardColumnDefinition(ModelBuilder builder)
    {
        builder.Entity<ProcessCardColumnDefinition>(entity =>
        {
            entity.ToTable("ProcessCardColumnDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.BlockKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.FieldKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Label).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Visible).IsRequired();
            entity.Property(e => e.RowIndex).IsRequired();
            entity.Property(e => e.ColumnIndex).IsRequired();
            entity.Property(e => e.ColumnWeight).IsRequired();
            entity.HasIndex(e => new { e.BlockKey, e.FieldKey })
                .IsUnique()
                .HasDatabaseName("UK_PCCD_BlockKey_FieldKey");
        });
    }
    private static void ConfigureProcessCardStyleDefinition(ModelBuilder builder)
    {
        builder.Entity<ProcessCardStyleDefinition>(entity =>
        {
            entity.ToTable("ProcessCardStyleDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Key).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Value).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.Key)
                .IsUnique()
                .HasDatabaseName("UK_PCSD_Key");
        });
    }
    private static void ConfigureCertificatePrintSetting(ModelBuilder builder)
    {
        builder.Entity<CertificatePrintSetting>(entity =>
        {
            entity.ToTable("CertificatePrintSettings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Key).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Value).IsRequired().HasMaxLength(500);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => e.Key)
                .IsUnique()
                .HasDatabaseName("UK_CPST_Key");
        });
    }
    private static void ConfigureConfigParameter(ModelBuilder builder)
    {
        builder.Entity<ConfigParameter>(entity =>
        {
            entity.ToTable("ConfigParameters");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Category).IsRequired().HasMaxLength(50);
            entity.Property(e => e.CategoryDisplay).HasMaxLength(100);
            entity.Property(e => e.Context).HasMaxLength(50);
            entity.Property(e => e.ParamKey).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ParamValue).IsRequired().HasColumnType("decimal(18,4)");
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.HasIndex(e => new { e.Category, e.ParamKey })
                .IsUnique()
                .HasDatabaseName("UK_CP_Category_ParamKey");
        });
    }
    private static void ConfigureDailyOutputEstimate(ModelBuilder builder)
    {
        builder.Entity<DailyOutputEstimate>(entity =>
        {
            entity.ToTable("DailyOutputEstimates");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.MinOuterDiameter).IsRequired().HasColumnType("decimal(18,2)");
            entity.Property(e => e.DailyOutputTons).IsRequired().HasColumnType("decimal(18,2)");
            entity.Property(e => e.Remark).HasMaxLength(200);
        });
    }
    private static void ConfigureEmployee(ModelBuilder builder)
    {
        builder.Entity<Employee>(entity =>
        {
            entity.ToTable("Employees");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Department).HasMaxLength(100);
            entity.Property(e => e.Position).HasMaxLength(100);
            entity.Property(e => e.PositionRemark).HasMaxLength(200);
            entity.Property(e => e.SectionName).HasMaxLength(200);
            entity.Property(e => e.GroupName).HasMaxLength(200);
            entity.Property(e => e.ReportDuties).HasMaxLength(200);
            entity.HasIndex(e => e.Code)
                .IsUnique()
                .HasDatabaseName("UK_Emp_Code");
        });
    }
    private static void ConfigureCertificatePrintColumnDefinition(ModelBuilder builder)
    {
        builder.Entity<CertificatePrintColumnDefinition>(entity =>
        {
            entity.ToTable("CertificatePrintColumnDefinitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.BlockKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.FieldKey).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Label).IsRequired().HasMaxLength(50);
            entity.Property(e => e.LabelEn).HasMaxLength(50);
            entity.Property(e => e.ShowLabelZh).IsRequired();
            entity.Property(e => e.ShowLabelEn).IsRequired();
            entity.Property(e => e.ColumnIndex).IsRequired();
            entity.Property(e => e.ColumnWeight).IsRequired();
            entity.HasIndex(e => new { e.BlockKey, e.FieldKey })
                .IsUnique()
                .HasDatabaseName("UK_CPCD_BlockKey_FieldKey");
        });
    }
    private static void ConfigureWorkstation(ModelBuilder builder)
    {
        builder.Entity<Workstation>(entity =>
        {
            entity.ToTable("Workstations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Name).HasMaxLength(100);
            // 工段列同时承载检验项 Key（2026-12-11 起），统一 50 长度；必填由 Service 按报工类型校验
            entity.Property(e => e.SectionName).HasMaxLength(50);
            entity.Property(e => e.ReportType).IsRequired().HasMaxLength(50);
            entity.HasIndex(e => e.Code)
                .IsUnique()
                .HasDatabaseName("UK_WS_Code");
        });
    }

    /// <summary>区域车间（2026-12-25 自通用字典 DictKey=WorkshopArea 迁出为实体表）</summary>
    private static void ConfigureWorkshopArea(ModelBuilder builder)
    {
        builder.Entity<WorkshopArea>(entity =>
        {
            entity.ToTable("WorkshopAreas");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(200);
            entity.Property(e => e.IsEnabled).IsRequired();
            entity.Property(e => e.DisplayOrder).IsRequired();
            entity.HasIndex(e => e.Name)
                .IsUnique()
                .HasDatabaseName("UK_WA_Name");
        });
    }
}
