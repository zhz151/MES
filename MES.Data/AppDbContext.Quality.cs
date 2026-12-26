// Auto-generated partial class for Quality entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Quality;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureFurnaceRegistration(ModelBuilder builder)
    {
        builder.Entity<FurnaceRegistration>(entity =>
        {
            entity.ToTable("FurnaceRegistration");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.IncomingDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.RawMaterialUnit).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RawMaterialType).IsRequired().HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.RegisteredGrade).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RelatedPlantGrade).HasMaxLength(100);
            entity.Property(e => e.FurnaceNumber).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Specification).HasMaxLength(100);
            entity.Property(e => e.Weight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Carbon).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Silicon).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Manganese).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Phosphorus).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Sulfur).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Nickel).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Chromium).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Molybdenum).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Copper).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Nitrogen).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Niobium).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Titanium).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Iron).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Aluminum).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Tungsten).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Vanadium).HasColumnType("decimal(18,3)");
            entity.Property(e => e.PREN).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Remark).HasMaxLength(500);

            entity.HasIndex(e => e.FurnaceNumber)
                .HasDatabaseName("IX_FurnaceRegistration_FurnaceNumber");
        });
    }
    private static void ConfigureQualityInspectionRecord(ModelBuilder builder)
    {
        builder.Entity<QualityInspectionRecord>(entity =>
        {
            entity.ToTable("QualityInspectionRecord");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProcessGroupId);

            // 生产模式冗余字段
            entity.Property(e => e.ProcessName).HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);

            // 执行信息（SectionName = 工段键 / 成品检验项目键）
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.EquipmentName).HasMaxLength(100);
            entity.Property(e => e.Inspector).HasMaxLength(100);
            entity.Property(e => e.Shift).HasConversion(new NullableEnumStringConverter<ShiftType>()).HasMaxLength(20);

            // 数量/重量
            entity.Property(e => e.Quantity);
            entity.Property(e => e.Weight).HasColumnType("decimal(18,3)");

            // 检验结果
            entity.Property(e => e.QualifiedQuantity);

            // 不合格状况（2026-11-02：三档支数/三档理论重量收敛为单值 + 让步 + 备注）
            entity.Property(e => e.ConcessionQuantity);
            entity.Property(e => e.ConcessionDescription).HasMaxLength(500);
            entity.Property(e => e.DefectTotalQuantity);
            entity.Property(e => e.DefectDescription).HasMaxLength(500);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 批次冗余字段
            entity.Property(e => e.SourceUnit).HasMaxLength(200);
            entity.Property(e => e.TagNo).HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.Specification).HasMaxLength(100);
            entity.Property(e => e.ProductStatus).HasMaxLength(20);

            // 长度信息
            entity.Property(e => e.IsFixedLength).IsRequired();
            entity.Property(e => e.FixedLength).HasMaxLength(50);

            // 尺寸偏差范围（成检「表检」项）
            entity.Property(e => e.OuterDiameterRange).HasMaxLength(100);
            entity.Property(e => e.WallThicknessRange).HasMaxLength(100);

            // 水压/水下气压专用
            entity.Property(e => e.Pressure).HasColumnType("decimal(18,3)");
            entity.Property(e => e.HoldTime);

            // 其他
            entity.Property(e => e.DataSource).HasMaxLength(10);

            // 关系
            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            // 索引
            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_QualityInspectionRecord_BatchId");
            entity.HasIndex(e => e.ProcessGroupId).HasDatabaseName("IX_QualityInspectionRecord_ProcessGroupId");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_QualityInspectionRecord_InspectionDate");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_QualityInspectionRecord_ProductionBatchNo");
            entity.HasIndex(e => e.SectionName).HasDatabaseName("IX_QualityInspectionRecord_SectionName");
        });
    }
    private static void ConfigureChemicalAnalysis(ModelBuilder builder)
    {
        builder.Entity<ChemicalAnalysis>(entity =>
        {
            entity.ToTable("ChemicalAnalysis");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.AnalysisDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Analyst).IsRequired().HasMaxLength(50);
            entity.Property(e => e.FurnaceNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.AnalysisCount);
            entity.Property(e => e.AnalysisStandard).HasMaxLength(100);

            // 化学元素含量
            entity.Property(e => e.C).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Si).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Mn).HasColumnType("decimal(18,6)");
            entity.Property(e => e.P).HasColumnType("decimal(18,6)");
            entity.Property(e => e.S).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Ni).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Cr).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Mo).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Cu).HasColumnType("decimal(18,6)");
            entity.Property(e => e.N).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Nb).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Ti).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Fe).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Al).HasColumnType("decimal(18,6)");
            entity.Property(e => e.W).HasColumnType("decimal(18,6)");
            entity.Property(e => e.V).HasColumnType("decimal(18,6)");

            // 索引
            entity.HasIndex(e => e.FurnaceNo).HasDatabaseName("IX_ChemicalAnalysis_FurnaceNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_ChemicalAnalysis_Grade");
            entity.HasIndex(e => e.AnalysisDate).HasDatabaseName("IX_ChemicalAnalysis_AnalysisDate");
        });
    }
    private static void ConfigureHardnessTest(ModelBuilder builder)
    {
        builder.Entity<HardnessTest>(entity =>
        {
            entity.ToTable("HardnessTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.HardnessMode).HasMaxLength(50);
            entity.Property(e => e.HardnessValue).HasMaxLength(200);
            entity.Property(e => e.Judgment).HasMaxLength(50);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_HardnessTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_HardnessTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_HardnessTest_InspectionDate");
        });
    }
    private static void ConfigureGrainSizeTest(ModelBuilder builder)
    {
        builder.Entity<GrainSizeTest>(entity =>
        {
            entity.ToTable("GrainSizeTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.GrainSizeGrade).HasMaxLength(50);
            entity.Property(e => e.GrainSizeMethod).HasMaxLength(50);
            entity.Property(e => e.Magnification).HasMaxLength(50);
            entity.Property(e => e.Judgment).HasMaxLength(50);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_GrainSizeTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_GrainSizeTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_GrainSizeTest_InspectionDate");
        });
    }
    private static void ConfigurePittingCorrosionTest(ModelBuilder builder)
    {
        builder.Entity<PittingCorrosionTest>(entity =>
        {
            entity.ToTable("PittingCorrosionTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.PolishingGrade).HasMaxLength(100);
            entity.Property(e => e.RawWeight).HasColumnType("decimal(18,6)");
            entity.Property(e => e.CorrosionSolution).HasMaxLength(100);
            entity.Property(e => e.CorrosionTemperature).HasMaxLength(50);
            entity.Property(e => e.CorrosionTime).HasMaxLength(50);
            entity.Property(e => e.FinalWeight).HasColumnType("decimal(18,6)");
            entity.Property(e => e.CorrosionRate).HasColumnType("decimal(18,6)");
            entity.Property(e => e.MaxPitDepth).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_PittingCorrosionTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_PittingCorrosionTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_PittingCorrosionTest_InspectionDate");
        });
    }
    private static void ConfigureIntergranularCorrosionTest(ModelBuilder builder)
    {
        builder.Entity<IntergranularCorrosionTest>(entity =>
        {
            entity.ToTable("IntergranularCorrosionTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.SensitizationTemperature).HasMaxLength(50);
            entity.Property(e => e.SensitizationDuration).HasMaxLength(50);
            entity.Property(e => e.CorrosionSolution).HasMaxLength(100);
            entity.Property(e => e.CorrosionTime).HasMaxLength(50);
            entity.Property(e => e.BendDegree).HasMaxLength(50);
            entity.Property(e => e.Magnification).HasMaxLength(50);
            entity.Property(e => e.ObservationResult).HasMaxLength(200);
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_IntergranularCorrosionTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_IntergranularCorrosionTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_IntergranularCorrosionTest_InspectionDate");
        });
    }
    private static void ConfigureTensileTest(ModelBuilder builder)
    {
        builder.Entity<TensileTest>(entity =>
        {
            entity.ToTable("TensileTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.OriginalGaugeLength).HasColumnType("decimal(18,6)");
            entity.Property(e => e.FinalGaugeLength).HasColumnType("decimal(18,6)");
            entity.Property(e => e.TensileStrength).HasColumnType("decimal(18,6)");
            entity.Property(e => e.YieldStrengthRp02).HasColumnType("decimal(18,6)");
            entity.Property(e => e.YieldStrengthRp1).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Elongation).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_TensileTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_TensileTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_TensileTest_InspectionDate");
        });
    }
    private static void ConfigureMetallographicTest(ModelBuilder builder)
    {
        builder.Entity<MetallographicTest>(entity =>
        {
            entity.ToTable("MetallographicTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.EtchingMethod).HasMaxLength(100);
            entity.Property(e => e.ElectrolyticVoltage).HasMaxLength(50);
            entity.Property(e => e.ElectrolyticTime).HasMaxLength(50);
            entity.Property(e => e.Magnification).HasMaxLength(50);
            entity.Property(e => e.FerriteContent).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_MetallographicTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_MetallographicTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_MetallographicTest_InspectionDate");
        });
    }
    private static void ConfigureFlatteningTest(ModelBuilder builder)
    {
        builder.Entity<FlatteningTest>(entity =>
        {
            entity.ToTable("FlatteningTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.FlatteningGap).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Observation).HasMaxLength(200);
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_FlatteningTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_FlatteningTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_FlatteningTest_InspectionDate");
        });
    }
    private static void ConfigureFlaringTest(ModelBuilder builder)
    {
        builder.Entity<FlaringTest>(entity =>
        {
            entity.ToTable("FlaringTest");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Grade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SampleNo);
            entity.Property(e => e.SampleSize).HasMaxLength(50);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.MandrelTaper).HasMaxLength(50);
            entity.Property(e => e.FlaredDiameter).HasColumnType("decimal(18,6)");
            entity.Property(e => e.FlaringRate).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Observation).HasMaxLength(200);
            entity.Property(e => e.Judgment).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_FlaringTest_ProductionBatchNo");
            entity.HasIndex(e => e.Grade).HasDatabaseName("IX_FlaringTest_Grade");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_FlaringTest_InspectionDate");
        });
    }
    private static void ConfigureNdtInspectionReport(ModelBuilder builder)
    {
        builder.Entity<NdtInspectionReport>(entity =>
        {
            entity.ToTable("NdtInspectionReport");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.InspectionDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.InspectionType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.FurnaceNo).HasMaxLength(50);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.StandardGrade).HasMaxLength(50);
            entity.Property(e => e.ProductStandard).HasMaxLength(100);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.ProductStatus).HasMaxLength(20);
            entity.Property(e => e.IsFixedLength);
            entity.Property(e => e.FixedLength).HasMaxLength(50);
            entity.Property(e => e.Quantity);
            entity.Property(e => e.QualifiedQuantity);
            entity.Property(e => e.DefectTotalQuantity);
            entity.Property(e => e.DefectDescription).HasMaxLength(500);
            entity.Property(e => e.QualificationLevel).HasMaxLength(100);
            entity.Property(e => e.InspectionStandard).HasMaxLength(100);
            entity.Property(e => e.InspectionGrade).HasMaxLength(50);
            entity.Property(e => e.InstrumentModel).HasMaxLength(100);
            entity.Property(e => e.NdtMethod).HasMaxLength(50);
            entity.Property(e => e.StandardSampleSize).HasMaxLength(100);
            entity.Property(e => e.StandardSampleDefect).HasMaxLength(100);
            entity.Property(e => e.ProbeType).HasMaxLength(50);
            entity.Property(e => e.Couplant).HasMaxLength(50);
            entity.Property(e => e.CalibrationFrequency).HasMaxLength(50);
            entity.Property(e => e.DetectionFrequency).HasMaxLength(50);
            entity.Property(e => e.DetectionSensitivity).HasMaxLength(50);
            entity.Property(e => e.DetectionPhase).HasMaxLength(50);
            entity.Property(e => e.DetectionSpeed).HasMaxLength(50);

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_NdtInspectionReport_ProductionBatchNo");
            entity.HasIndex(e => e.InspectionType).HasDatabaseName("IX_NdtInspectionReport_InspectionType");
            entity.HasIndex(e => e.InspectionDate).HasDatabaseName("IX_NdtInspectionReport_InspectionDate");
        });
    }
    /// <summary>无损检验报告参数默认值配置（按检验项目一行，唯一索引 UK_NdtInspectionParamConfig_InspectionType）</summary>
    private static void ConfigureNdtInspectionParamConfig(ModelBuilder builder)
    {
        builder.Entity<NdtInspectionParamConfig>(entity =>
        {
            entity.ToTable("NdtInspectionParamConfig");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InspectionType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.InstrumentModel).HasMaxLength(100);
            entity.Property(e => e.NdtMethod).HasMaxLength(50);
            entity.Property(e => e.StandardSampleDefect).HasMaxLength(100);
            entity.Property(e => e.ProbeType).HasMaxLength(50);
            entity.Property(e => e.Couplant).HasMaxLength(50);
            entity.Property(e => e.CalibrationFrequency).HasMaxLength(50);
            entity.Property(e => e.DetectionFrequency).HasMaxLength(50);
            entity.Property(e => e.DetectionSensitivity).HasMaxLength(50);
            entity.Property(e => e.DetectionPhase).HasMaxLength(50);
            entity.Property(e => e.DetectionSpeed).HasMaxLength(50);

            entity.HasIndex(e => e.InspectionType)
                .IsUnique()
                .HasDatabaseName("UK_NdtInspectionParamConfig_InspectionType");
        });
    }
    private static void ConfigureNcr(ModelBuilder builder)
    {
        builder.Entity<Ncr>(entity =>
        {
            entity.ToTable("Ncr");
            entity.HasKey(e => e.Id);

            // G1: 问题反馈
            entity.Property(e => e.SourceType).HasMaxLength(30);
            entity.Property(e => e.ReportDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.SectionName).HasMaxLength(50);
            entity.Property(e => e.Reporter).HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            // 工单号/厂内牌号/规格：建单时固化快照（存档不随后续批次修改而变）；
            // 历史/导入数据快照为空时由查询层按生产批号实时回退带出。
            entity.Property(e => e.WorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.Specification).HasMaxLength(100);
            entity.Property(e => e.DefectiveQuantity);
            entity.Property(e => e.DefectiveWeight);
            entity.Property(e => e.ProblemDescription).HasMaxLength(500);
            entity.Property(e => e.OnSiteAction).HasMaxLength(500);

            // 被动组定位键（过程检验/成品检验超阈值建单时写入），用于待处理批次去重
            entity.Property(e => e.SourceGroupKey).HasMaxLength(120);

            // 来源自检反馈单（可空）：空 = 人工/检验阈值创建；有值 = 由该反馈单生成，反馈单随之视为「已处理」
            entity.Property(e => e.NonconformingFeedbackId);

            entity.HasOne<NonconformingFeedback>()
                .WithMany()
                .HasForeignKey(e => e.NonconformingFeedbackId)
                .OnDelete(DeleteBehavior.SetNull);

            // 来源巡检单（可空）：巡检「上报」生成，巡检单随之视为「已上报」。
            // ⚠️ 必须 NoAction：ProductionBatch → InspectionPatrol 与 → NonconformingFeedback 均为 CASCADE，
            // 后者 → Ncr 为 SET NULL，若本外键也用 SET NULL 会构成多重级联路径（SQL Server 错误 1785）。
            // 「删除巡检单保留 Ncr」由服务层在删除前把 Ncr.InspectionPatrolId 置空实现。
            entity.Property(e => e.InspectionPatrolId);

            entity.HasOne<InspectionPatrol>()
                .WithMany()
                .HasForeignKey(e => e.InspectionPatrolId)
                .OnDelete(DeleteBehavior.NoAction);

            // G2: 不合格品处置（处置方式走字典 NcrDisposalKey，多选英文 Key 逗号分隔）
            entity.Property(e => e.DisposalMethod).HasMaxLength(200);
            entity.Property(e => e.DisposalRemark).HasMaxLength(500);
            entity.Property(e => e.DisposalCompleteDate).HasColumnType("datetime2");
            entity.Property(e => e.DisposalConfirmer).HasMaxLength(50);

            // G3: 原因分析
            entity.Property(e => e.RootCauseAnalysis).HasMaxLength(1000);
            entity.Property(e => e.Severity).HasConversion<string>().HasMaxLength(10);
            entity.Property(e => e.AnalysisConfirmer).HasMaxLength(50);
            entity.Property(e => e.AnalysisConfirmDate).HasColumnType("datetime2");

            // G4: 责任人及处理
            entity.Property(e => e.ResponsibilityCategory).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.ResponsibleDept).HasMaxLength(100);
            entity.Property(e => e.ResponsiblePerson).HasMaxLength(50);
            entity.Property(e => e.PersonDisposition).HasMaxLength(500);
            entity.Property(e => e.PersonConfirmer).HasMaxLength(50);
            entity.Property(e => e.PersonCompleteDate).HasColumnType("datetime2");

            // G5: 纠正预防措施及结果验证
            entity.Property(e => e.CorrectiveAction).HasMaxLength(1000);
            entity.Property(e => e.ActionPlanner).HasMaxLength(50);
            entity.Property(e => e.ActionPlanDate).HasColumnType("datetime2");
            entity.Property(e => e.ActionVerifier).HasMaxLength(50);
            entity.Property(e => e.ActionVerifyDate).HasColumnType("datetime2");
            entity.Property(e => e.VerifyResult).HasConversion<string>().HasMaxLength(20);

            // 状态
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(15);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_Ncr_ProductionBatchNo");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_Ncr_Status");
            entity.HasIndex(e => e.ReportDate).HasDatabaseName("IX_Ncr_ReportDate");
            entity.HasIndex(e => e.Severity).HasDatabaseName("IX_Ncr_Severity");
            entity.HasIndex(e => e.DisposalMethod).HasDatabaseName("IX_Ncr_DisposalMethod");
            entity.HasIndex(e => e.SourceType).HasDatabaseName("IX_Ncr_SourceType");
            entity.HasIndex(e => e.NonconformingFeedbackId).HasDatabaseName("IX_Ncr_NonconformingFeedbackId");
            entity.HasIndex(e => e.InspectionPatrolId).HasDatabaseName("IX_Ncr_InspectionPatrolId");
        });
    }

    private static void ConfigureNonconformingFeedback(ModelBuilder builder)
    {
        builder.Entity<NonconformingFeedback>(entity =>
        {
            entity.ToTable("NonconformingFeedback");
            entity.HasKey(e => e.Id);

            // G1: 反馈信息
            entity.Property(e => e.ReportDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Reporter).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DataSource).HasMaxLength(10);

            // G2: 位置信息
            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(100);
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            // 工段与执行序号：自检反馈必填工段
            entity.Property(e => e.SectionName).HasMaxLength(50);
            entity.Property(e => e.SequenceNumber);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);

            // G3: 问题信息
            entity.Property(e => e.ProblemDescription).HasMaxLength(500);
            entity.Property(e => e.OnSiteAction).HasMaxLength(500);

            // 导航关系
            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(e => e.Attachments)
                .WithOne(a => a.Feedback)
                .HasForeignKey(a => a.FeedbackId)
                .OnDelete(DeleteBehavior.Cascade);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_NonconformingFeedback_ProductionBatchNo");
            entity.HasIndex(e => e.ReportDate).HasDatabaseName("IX_NonconformingFeedback_ReportDate");
            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_NonconformingFeedback_BatchId");
        });
    }

    private static void ConfigureNonconformingFeedbackAttachment(ModelBuilder builder)
    {
        builder.Entity<NonconformingFeedbackAttachment>(entity =>
        {
            entity.ToTable("NonconformingFeedbackAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FeedbackId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasIndex(e => e.FeedbackId).HasDatabaseName("IX_NCFAttachment_FeedbackId");
        });
    }

    private static void ConfigureColdRollDrawFirstInspection(ModelBuilder builder)
    {
        builder.Entity<ColdRollDrawFirstInspection>(entity =>
        {
            entity.ToTable("ColdRollDrawFirstInspection");
            entity.HasKey(e => e.Id);

            // G1: 首检信息
            entity.Property(e => e.InspectionTime).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Operator).IsRequired().HasMaxLength(50);
            entity.Property(e => e.EquipmentNo).HasMaxLength(50);
            entity.Property(e => e.DataSource).HasMaxLength(10);

            // G2: 位置信息
            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(100);
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.SectionName).HasMaxLength(50);
            entity.Property(e => e.SequenceNumber);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);

            // G3: 首检结果
            entity.Property(e => e.InspectionQuantity).IsRequired();
            entity.Property(e => e.AppearanceResult).HasConversion(new NullableEnumStringConverter<FirstInspectionItemResult>()).HasMaxLength(20);
            entity.Property(e => e.InnerHoleResult).HasConversion(new NullableEnumStringConverter<FirstInspectionItemResult>()).HasMaxLength(20);
            entity.Property(e => e.OuterDiameterRange).HasMaxLength(100);
            entity.Property(e => e.WallThicknessRange).HasMaxLength(100);
            entity.Property(e => e.LengthRange).HasMaxLength(100);
            entity.Property(e => e.AdditionalProblemDescription).HasMaxLength(500);
            entity.Property(e => e.MeetsRequirement).IsRequired();
            entity.Property(e => e.OnSiteAction).HasMaxLength(500);

            // 导航关系
            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(e => e.Attachments)
                .WithOne(a => a.FirstInspection)
                .HasForeignKey(a => a.FirstInspectionId)
                .OnDelete(DeleteBehavior.Cascade);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_ColdRollDrawFirstInspection_ProductionBatchNo");
            entity.HasIndex(e => e.InspectionTime).HasDatabaseName("IX_ColdRollDrawFirstInspection_InspectionTime");
            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_ColdRollDrawFirstInspection_BatchId");
        });
    }

    private static void ConfigureColdRollDrawFirstInspectionAttachment(ModelBuilder builder)
    {
        builder.Entity<ColdRollDrawFirstInspectionAttachment>(entity =>
        {
            entity.ToTable("ColdRollDrawFirstInspectionAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FirstInspectionId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasIndex(e => e.FirstInspectionId).HasDatabaseName("IX_ColdRollDrawFirstInspectionAttachment_FirstInspectionId");
        });
    }

    private static void ConfigureQualityInspectionRecordAttachment(ModelBuilder builder)
    {
        builder.Entity<QualityInspectionRecordAttachment>(entity =>
        {
            entity.ToTable("QualityInspectionRecordAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.QualityInspectionRecordId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasOne(e => e.QualityInspectionRecord)
                .WithMany(p => p.Attachments)
                .HasForeignKey(e => e.QualityInspectionRecordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.QualityInspectionRecordId).HasDatabaseName("IX_QualityInspectionRecordAttachment_RecordId");
        });
    }

    private static void ConfigureQualityTestAttachment(ModelBuilder builder)
    {
        builder.Entity<QualityTestAttachment>(entity =>
        {
            entity.ToTable("QualityTestAttachment");
            entity.HasKey(e => e.Id);

            // TestType + RecordId 为归属键（无外键：记录分散在 10 张表），联合索引供按记录查照片/计数
            entity.Property(e => e.TestType).IsRequired().HasConversion<string>().HasMaxLength(40);
            entity.Property(e => e.RecordId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasIndex(e => new { e.TestType, e.RecordId })
                .HasDatabaseName("IX_QualityTestAttachment_Type_RecordId");
        });
    }

    private static void ConfigureInspectionPatrol(ModelBuilder builder)
    {
        builder.Entity<InspectionPatrol>(entity =>
        {
            entity.ToTable("InspectionPatrol");
            entity.HasKey(e => e.Id);

            // G1: 巡检信息
            entity.Property(e => e.PatrolDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Inspector).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DataSource).HasMaxLength(10);

            // G2: 位置信息
            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(100);
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.ProductionUnit).HasMaxLength(100);

            // G3: 巡检结果
            entity.Property(e => e.InspectionContent).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.ResultJudgment).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.OnSiteAction).HasMaxLength(500);
            entity.Property(e => e.NeedReportToNcr).IsRequired();

            // 导航关系
            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(e => e.Attachments)
                .WithOne(a => a.Patrol)
                .HasForeignKey(a => a.PatrolId)
                .OnDelete(DeleteBehavior.Cascade);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_InspectionPatrol_ProductionBatchNo");
            entity.HasIndex(e => e.PatrolDate).HasDatabaseName("IX_InspectionPatrol_PatrolDate");
            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_InspectionPatrol_BatchId");
        });
    }

    private static void ConfigureInspectionPatrolAttachment(ModelBuilder builder)
    {
        builder.Entity<InspectionPatrolAttachment>(entity =>
        {
            entity.ToTable("InspectionPatrolAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.PatrolId).IsRequired();
            entity.Property(e => e.PhotoType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasIndex(e => e.PatrolId).HasDatabaseName("IX_InspectionPatrolAttachment_PatrolId");
        });
    }

    private static void ConfigureCertificate(ModelBuilder builder)
    {
        builder.Entity<Certificate>(entity =>
        {
            entity.ToTable("Certificate");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CertificateNo).IsRequired().HasMaxLength(100);
            entity.Property(e => e.IssueDate).IsRequired();
            entity.Property(e => e.OrderNo).HasMaxLength(50);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(100);
            entity.Property(e => e.CustomerName).HasMaxLength(200);
            entity.Property(e => e.ProductStandard).HasMaxLength(100);
            entity.Property(e => e.ProductName).HasMaxLength(200);
            entity.Property(e => e.DeliveryStatus).HasMaxLength(50);
            entity.Property(e => e.DeliveryStateAppendix).HasMaxLength(200);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.HasIndex(e => e.CertificateNo).IsUnique().HasDatabaseName("UK_Certificate_No");
            entity.HasMany(e => e.Items)
                  .WithOne()
                  .HasForeignKey(e => e.CertificateId)
                  .OnDelete(DeleteBehavior.Cascade);
        });
    }
    private static void ConfigureCertificateItem(ModelBuilder builder)
    {
        builder.Entity<CertificateItem>(entity =>
        {
            entity.ToTable("CertificateItem");
            entity.HasKey(e => e.Id);

            // 仓库信息
            entity.Property(e => e.InventoryBatchNo).HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.HeatNo).HasMaxLength(50);
            entity.Property(e => e.SteelGrade).HasMaxLength(100);
            entity.Property(e => e.Specification).HasMaxLength(200);
            entity.Property(e => e.LengthDesc).HasMaxLength(100);

            // 化学成分
            entity.Property(e => e.ChemC).HasPrecision(10, 4);
            entity.Property(e => e.ChemSi).HasPrecision(10, 4);
            entity.Property(e => e.ChemMn).HasPrecision(10, 4);
            entity.Property(e => e.ChemP).HasPrecision(10, 4);
            entity.Property(e => e.ChemS).HasPrecision(10, 4);
            entity.Property(e => e.ChemNi).HasPrecision(10, 4);
            entity.Property(e => e.ChemCr).HasPrecision(10, 4);
            entity.Property(e => e.ChemMo).HasPrecision(10, 4);
            entity.Property(e => e.ChemCu).HasPrecision(10, 4);
            entity.Property(e => e.ChemN).HasPrecision(10, 4);
            entity.Property(e => e.ChemNb).HasPrecision(10, 4);
            entity.Property(e => e.ChemTi).HasPrecision(10, 4);
            entity.Property(e => e.ChemFe).HasPrecision(10, 4);
            entity.Property(e => e.ChemAl).HasPrecision(10, 4);
            entity.Property(e => e.ChemW).HasPrecision(10, 4);
            entity.Property(e => e.ChemV).HasPrecision(10, 4);
            entity.Property(e => e.ChemPREN).HasPrecision(10, 4);

            // 数值精度
            entity.Property(e => e.Meters).HasPrecision(18, 3);
            entity.Property(e => e.Weight).HasPrecision(18, 3);

            // 成品检验
            entity.Property(e => e.InspPMI).HasMaxLength(100);
            entity.Property(e => e.InspVisual).HasMaxLength(100);
            entity.Property(e => e.InspDimension).HasMaxLength(100);
            entity.Property(e => e.InspEndoscopy).HasMaxLength(100);
            entity.Property(e => e.InspHydro).HasMaxLength(100);
            entity.Property(e => e.InspUnderwaterPneumatic).HasMaxLength(100);
            entity.Property(e => e.InspEddyCurrent).HasMaxLength(100);
            entity.Property(e => e.InspUltrasonic).HasMaxLength(100);
            entity.Property(e => e.InspPortDye).HasMaxLength(100);

            // 理化检测 — 拉伸
            entity.Property(e => e.TensileStrength_1).HasPrecision(10, 2);
            entity.Property(e => e.TensileStrength_2).HasPrecision(10, 2);
            entity.Property(e => e.YieldRp02_1).HasPrecision(10, 2);
            entity.Property(e => e.YieldRp02_2).HasPrecision(10, 2);
            entity.Property(e => e.YieldRp10_1).HasPrecision(10, 2);
            entity.Property(e => e.YieldRp10_2).HasPrecision(10, 2);
            entity.Property(e => e.Elongation_1).HasPrecision(10, 2);
            entity.Property(e => e.Elongation_2).HasPrecision(10, 2);

            // 理化检测 — 硬度/晶粒度
            entity.Property(e => e.Hardness_1).HasMaxLength(50);
            entity.Property(e => e.Hardness_2).HasMaxLength(50);
            entity.Property(e => e.GrainSize_1).HasMaxLength(50);
            entity.Property(e => e.GrainSize_2).HasMaxLength(50);

            // 理化检测 — 金相
            entity.Property(e => e.FerriteContent_1).HasPrecision(10, 2);
            entity.Property(e => e.FerriteContent_2).HasPrecision(10, 2);

            // 理化检测 — 扩口/压扁/晶间腐蚀/点腐蚀
            entity.Property(e => e.FlaringResult).HasMaxLength(100);
            entity.Property(e => e.FlatteningResult).HasMaxLength(100);
            entity.Property(e => e.IntergranularResult).HasMaxLength(100);
            entity.Property(e => e.PittingResult).HasMaxLength(100);
        });
    }

    private static void ConfigureFinishedPackaging(ModelBuilder builder)
    {
        builder.Entity<FinishedPackagingRecord>(entity =>
        {
            entity.ToTable("FinishedPackagingRecord");
            entity.HasKey(e => e.Id);

            // 基础组
            entity.Property(e => e.PackagingDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.PackagingNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Shift).HasConversion(new NullableEnumStringConverter<ShiftType>()).HasMaxLength(20);
            entity.Property(e => e.Operator).HasMaxLength(200);
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.AdditionalBatchNos).HasMaxLength(500);
            // 入库向：不配 HasDefaultValue（0=FinishedGoods 是真实业务值，避免哨兵陷阱）；
            // 加列的 DDL 默认值由迁移手工指定，服务端 BuildEntity 一律显式赋值。
            entity.Property(e => e.PackagingDestination).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.Quantity);
            entity.Property(e => e.Weight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.PackageRemark).HasMaxLength(500);

            // 落库组（订单号 / 标准牌号 / 产品标准 / 生产工单号不落库；
            // 2026-11-24 起 工厂牌号 / 名义规格 / 实际规格 / 制造状态 / 制态附录 改为落库快照）
            entity.Property(e => e.HeatNo).HasMaxLength(100);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(100);
            entity.Property(e => e.LengthStatus).HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.PlantGrade).HasMaxLength(100);
            entity.Property(e => e.Specification).HasMaxLength(100);
            entity.Property(e => e.ActualSpecification).HasMaxLength(100);
            entity.Property(e => e.ManufacturingStatus).HasMaxLength(50);
            entity.Property(e => e.ManufacturingStatusAppendix).HasMaxLength(100);
            entity.Property(e => e.Meters).HasColumnType("decimal(18,3)");
            entity.Property(e => e.TheoreticalWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.DataSource).HasMaxLength(10);

            entity.HasIndex(e => e.PackagingNo).IsUnique().HasDatabaseName("UK_FinishedPackagingRecord_PackagingNo");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_FinishedPackagingRecord_ProductionBatchNo");
            entity.HasIndex(e => e.PackagingDate).HasDatabaseName("IX_FinishedPackagingRecord_PackagingDate");
        });

        builder.Entity<FinishedPackagingCutLine>(entity =>
        {
            entity.ToTable("FinishedPackagingCutLine");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FinishedPackagingRecordId).IsRequired();
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.Length).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Quantity).IsRequired();
            entity.Property(e => e.Weight).HasColumnType("decimal(18,3)");

            entity.HasOne(e => e.FinishedPackagingRecord)
                .WithMany(p => p.CutLines)
                .HasForeignKey(e => e.FinishedPackagingRecordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.FinishedPackagingRecordId, e.SequenceNumber })
                .IsUnique()
                .HasDatabaseName("UK_FinishedPackagingCutLine_Record_Sequence");
        });

        builder.Entity<FinishedPackagingAttachment>(entity =>
        {
            entity.ToTable("FinishedPackagingAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FinishedPackagingRecordId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasOne(e => e.FinishedPackagingRecord)
                .WithMany(r => r.Attachments)
                .HasForeignKey(e => e.FinishedPackagingRecordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.FinishedPackagingRecordId).HasDatabaseName("IX_FinishedPackagingAttachment_RecordId");
        });
    }
}

/// <summary>
/// 通用可空枚举↔字符串转换器，兼容中文显示名和英文枚举名
/// 中文→枚举通过 EnumHelper 映射；不可识别值返回 null 而非崩溃
/// </summary>
internal class NullableEnumStringConverter<T> : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<T?, string?>
    where T : struct, Enum
{
    public NullableEnumStringConverter()
        : base(
            v => v == null ? null : v.Value.ToString(),
            v => ConvertFromDb(v))
    {
    }

    private static T? ConvertFromDb(string? v)
        => string.IsNullOrEmpty(v) ? null : EnumHelper.TryParse<T>(v);
}
