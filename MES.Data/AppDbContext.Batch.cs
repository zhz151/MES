// Auto-generated partial class for Batch entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Infrastructure;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureProductionBatch(ModelBuilder builder)
    {
        builder.Entity<ProductionBatch>(entity =>
        {
            entity.ToTable("ProductionBatch");
            entity.HasKey(e => e.Id);

            // 批次自身字段
            entity.Property(e => e.ProductionBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(BatchStatus.None);
            entity.Property(e => e.TagNo).HasMaxLength(50);
            entity.Property(e => e.ProductionType).HasMaxLength(20);
            entity.Property(e => e.ManufacturingItem).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.IsForceCompleted).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.Remark3).HasMaxLength(500);
            entity.Property(e => e.Remark2).HasMaxLength(500);
            entity.Property(e => e.CurrentExecDate).HasColumnType("datetime2");
            entity.Property(e => e.CurrentGroupName).HasMaxLength(50);
            entity.Property(e => e.CurrentSectionName).HasMaxLength(50);
            entity.Property(e => e.CurrentEquipmentName).HasMaxLength(100);
            entity.Property(e => e.CurrentOutsource).HasMaxLength(200);
            entity.Property(e => e.NextSectionName).HasMaxLength(50);
            entity.Property(e => e.CorrespondingSpec).HasMaxLength(100);
            entity.Property(e => e.NextProcess).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.RowVersion).IsRequired().IsRowVersion();

            // 工单/订单快照（开卡时从工单复制，只读）
            entity.Property(e => e.WorkOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ProcessingOrderNo).HasMaxLength(50);
            entity.Property(e => e.SalesOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SignDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Salesman).IsRequired().HasMaxLength(50);
            entity.Property(e => e.CustomerShortName).HasMaxLength(50);
            entity.Property(e => e.DeliveryDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.DelayPenalty).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.MaterialName).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SettlementMethod).IsRequired().HasMaxLength(20);
            entity.Property(e => e.StandardCode).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DeliveryState).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DeliveryStateAppendix).HasMaxLength(200);
            entity.Property(e => e.ManufacturingStatus).HasMaxLength(50);
            entity.Property(e => e.ManufacturingStatusAppendix).HasMaxLength(200);
            entity.Property(e => e.StandardGrade).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);

            // 定尺几何 / 数量汇总
            entity.Property(e => e.LengthStatus).IsRequired().HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.TotalQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalMeters).IsRequired().HasColumnType("decimal(18,2)").HasDefaultValue(0m);
            entity.Property(e => e.TotalWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.TotalItemCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ItemDetails).HasColumnType("nvarchar(max)");

            // 技术要求快照（开卡时从订单技术要求 ProductRequirement 复制，只读）
            entity.Property(e => e.TechnicalRequirements).IsRequired().HasMaxLength(20);
            // 表检：4 个上下差
            entity.Property(e => e.OuterDiameterNegative).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.OuterDiameterPositive).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.WallThicknessNegative).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.WallThicknessPositive).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            // 表检：6 个文本项
            entity.Property(e => e.SurfaceQuality).HasMaxLength(200);
            entity.Property(e => e.LengthDeviation).HasMaxLength(200);
            entity.Property(e => e.Straightness).HasMaxLength(200);
            entity.Property(e => e.Ovality).HasMaxLength(200);
            entity.Property(e => e.Roughness).HasMaxLength(200);
            entity.Property(e => e.PipeCap).HasMaxLength(200);
            // 成品检验：8 个检验项（枚举字符串存储，是/-）
            // 射线探伤仅属焊管范畴，生产批次层（无缝管）不设该字段，订单/工单/产品标准层保留
            // ⚠️ 必须带 HasSentinel(-1)：HasDefaultValue 会把该列标记为库生成，并取属性 CLR 默认值 0（=None「-」）当哨兵值
            //    → INSERT 时凡值为 None（「-」）的列会被 EF 从语句中省略，落库取 DEFAULT 变成「是」（2026-11-05 批次 1088 实测）
            entity.Property(e => e.PmiInspection).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.SurfaceInspection).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.Endoscopy).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.HydrostaticTest).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.UnderwaterPressure).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.EddyCurrent).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.UltrasonicTest).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            entity.Property(e => e.PortColoring).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(InspectionRequirementStage.FinalOnly).HasSentinel((InspectionRequirementStage)(-1));
            // 技术要求：3 个文本项
            entity.Property(e => e.PrintingContent).HasMaxLength(500);
            entity.Property(e => e.ColorMarkRequirement).HasMaxLength(500);
            entity.Property(e => e.OtherRequirement).HasMaxLength(1000);

            // 投料信息字段
            entity.Property(e => e.SourceInventoryBatchNo).HasMaxLength(50);
            entity.Property(e => e.SourceMaterialType).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.SourceName).HasMaxLength(200);
            entity.Property(e => e.SourceHeatNo).HasMaxLength(50);
            entity.Property(e => e.SourcePlantGrade).HasMaxLength(50);
            entity.Property(e => e.SourceSpecification).HasMaxLength(100);
            entity.Property(e => e.SourceLengthStatus).HasMaxLength(20);
            entity.Property(e => e.SourceUnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.InputWeight).HasColumnType("decimal(18,3)");
            // ⚠️ 必须带 HasSentinel(-1)：HasDefaultValue 会把该列标记为库生成，并取属性 CLR 默认值 0
            //（=Warehouse「仓库出库」）当哨兵值 → 新建批次时仓库投料被判定「未赋值」而省略该列，
            // 落库套用列默认约束 (N'SplitFromNumber')，导致「编辑生产批次」投料类型显示成「编号拆分」。
            entity.Property(e => e.InputType).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(BatchInputType.SplitFromNumber).HasSentinel((BatchInputType)(-1));
            entity.Property(e => e.CurrentValidQty);
            entity.Property(e => e.CurrentValidWeight).HasColumnType("decimal(18,3)");

            // 定尺跟踪字段
            entity.Property(e => e.CutRequirement).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.CutExecution);
            entity.Property(e => e.ProcessInspectionDefectQty);
            entity.Property(e => e.CutQuantity);
            // 余料未切量：多条定尺记录去重拼接，长度放宽到 500（纯展示文本，不参与判定）
            entity.Property(e => e.UncutRemainderRemark).HasMaxLength(500);
            entity.Property(e => e.CutDoubt).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.QuantityBalance).HasConversion<string>().HasMaxLength(20);

            // 索引
            entity.HasIndex(e => e.ProductionBatchNo).IsUnique().HasDatabaseName("UK_ProductionBatch_ProductionBatchNo");
            entity.HasIndex(e => e.WorkOrderNo).HasDatabaseName("IX_ProductionBatch_WorkOrderNo");
            entity.HasIndex(e => e.SalesOrderNo).HasDatabaseName("IX_ProductionBatch_SalesOrderNo");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_ProductionBatch_Status");
            entity.HasIndex(e => e.TagNo).HasDatabaseName("IX_ProductionBatch_TagNo");
        });
    }
    private static void ConfigureProcessGroup(ModelBuilder builder)
    {
        builder.Entity<ProcessGroup>(entity =>
        {
            entity.ToTable("ProcessGroup");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.OuterDiameterTolerance).HasMaxLength(50);
            entity.Property(e => e.WallThicknessTolerance).HasMaxLength(50);
            entity.Property(e => e.ManufacturingLength).HasMaxLength(100);
            // 断切倍率（decimal(18,1)?，最多 1 位小数，空 = 1）
            entity.Property(e => e.CuttingTreatment).HasPrecision(18, 1);
            entity.Property(e => e.InnerDieSpec).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentTemp).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentSoak).HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 26 个预置工段字段（int?，无默认值）
            entity.Property(e => e.ColdRolling);
            entity.Property(e => e.OilPipeCut);
            entity.Property(e => e.Degrease);
            entity.Property(e => e.EmulsionWash);
            entity.Property(e => e.UltrasonicWash);
            entity.Property(e => e.ClothPolish);
            entity.Property(e => e.BrightAnnealing);
            entity.Property(e => e.Solution);
            entity.Property(e => e.Straighten);
            entity.Property(e => e.CutToLength);
            entity.Property(e => e.ThicknessMeasure);
            entity.Property(e => e.Pickle);
            entity.Property(e => e.OuterPolish);
            entity.Property(e => e.InnerPolish);
            entity.Property(e => e.InnerGrinding);
            entity.Property(e => e.OuterSpotGrinding);
            entity.Property(e => e.SandBlasting);
            entity.Property(e => e.ShotBlasting);
            entity.Property(e => e.Inspection);
            entity.Property(e => e.WeldingHead);
            entity.Property(e => e.Welding);
            entity.Property(e => e.Lubrication);
            entity.Property(e => e.Packing);
            entity.Property(e => e.Warehouse);
            entity.Property(e => e.Extra1);
            entity.Property(e => e.Extra2);

            // 6个库内自定义工段字段（int?，无默认值；2026-09-27 提升为一等工段）+ 其它变形（2026-10-14）
            entity.Property(e => e.ColdDraw);
            entity.Property(e => e.EndCutting);
            entity.Property(e => e.InspectionSpare1);
            entity.Property(e => e.InspectionSpare2);
            entity.Property(e => e.Chamfering);
            entity.Property(e => e.OtherDeformation);

            // 7 个检验项字段（int?，无默认值；第 8 项「表检」由 Inspection 承载）
            entity.Property(e => e.PMIInspection);
            entity.Property(e => e.Endoscopy);
            entity.Property(e => e.HydrostaticPressure);
            entity.Property(e => e.UnderwaterPneumatic);
            entity.Property(e => e.EddyCurrent);
            entity.Property(e => e.Ultrasonic);
            entity.Property(e => e.PortColoring);

            // 关系与索引
            entity.HasOne(e => e.ProductionBatch)
                .WithMany(p => p.ProcessGroups)
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_ProcessGroup_BatchId");
            entity.HasIndex(e => new { e.ProductionBatchId, e.SequenceNumber })
                .IsUnique()
                .HasDatabaseName("UK_ProcessGroup_Seq");
            // 2026-10-18：「成检」生产模式行同批次唯一（成检判定依赖行唯一性）。
            // 键含 ProcessName（在筛选条件内为常量）以区别于 IX_ProcessGroup_BatchId，避免顶掉批次普通索引。
            entity.HasIndex(e => new { e.ProductionBatchId, e.ProcessName })
                .IsUnique()
                .HasDatabaseName("UX_ProcessGroup_FinalInspection")
                .HasFilter("[ProcessName] = 'AdditionalFinalInspection'");
        });
    }
    private static void ConfigureProductionBatchInventory(ModelBuilder builder)
    {
        builder.Entity<ProductionBatchInventory>(entity =>
        {
            entity.ToTable("ProductionBatchInventory");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            // 行来源类型：Warehouse（库存批次）/ SplitFromNumber（源生产批次）
            // ⚠️ Warehouse 是 CLR 默认值 0（真实业务值）→ 必须配 HasSentinel(-1)，
            //    否则 EF 会把 Warehouse 当「未赋值」从 INSERT 省略（落库套用默认约束，值虽相同但语义不可靠）
            entity.Property(e => e.SourceType).IsRequired().HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(BatchInputType.Warehouse)
                .HasSentinel((BatchInputType)(-1));
            // 两类来源引用互斥，各自可空
            entity.Property(e => e.InventoryBatchId).IsRequired(false);
            entity.Property(e => e.SourceProductionBatchId).IsRequired(false);
            entity.Property(e => e.OutboundRecordId).IsRequired(false);
            // 对外加工投料：来自对外加工库台账来料区 + 对外料投产出库记录（各自可空）
            entity.Property(e => e.EntrustedInventoryBatchId).IsRequired(false);
            entity.Property(e => e.EntrustedOutboundRecordId).IsRequired(false);
            entity.Property(e => e.InputQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.InputWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // 来源快照（创建/编辑时从关联库存批复制，用于合并投料明细追溯展示）
            entity.Property(e => e.SnapshotInventoryBatchNo).IsRequired(false).HasMaxLength(50);
            entity.Property(e => e.SnapshotHeatNo).IsRequired(false).HasMaxLength(50);
            entity.Property(e => e.SnapshotPlantGrade).IsRequired(false).HasMaxLength(100);
            entity.Property(e => e.SnapshotSpecification).IsRequired(false).HasMaxLength(100);
            entity.Property(e => e.SnapshotMaterialForm).IsRequired(false).HasMaxLength(20);
            entity.Property(e => e.SnapshotQualityStatus).IsRequired(false).HasMaxLength(20);
            entity.Property(e => e.SnapshotSourceName).IsRequired(false).HasMaxLength(200);
            entity.Property(e => e.SnapshotWarehouseName).IsRequired(false).HasMaxLength(100);

            entity.HasOne(e => e.ProductionBatch)
                .WithMany(p => p.ProductionBatchInventories)
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.InventoryBatch)
                .WithMany(p => p.ProductionBatchInventories)
                .HasForeignKey(e => e.InventoryBatchId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.OutboundRecord)
                .WithMany()
                .HasForeignKey(e => e.OutboundRecordId)
                .OnDelete(DeleteBehavior.NoAction);

            // 对外加工投料：来料台账批次 + 对外原料生产出库记录（均 NoAction，避免多重级联路径）
            entity.HasOne(e => e.EntrustedInventoryBatch)
                .WithMany()
                .HasForeignKey(e => e.EntrustedInventoryBatchId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.EntrustedOutboundRecord)
                .WithMany()
                .HasForeignKey(e => e.EntrustedOutboundRecordId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_PBI_ProductionBatchId");
            entity.HasIndex(e => e.InventoryBatchId).HasDatabaseName("IX_PBI_InventoryBatchId");
            entity.HasIndex(e => e.SourceProductionBatchId).HasDatabaseName("IX_PBI_SourceProductionBatchId");
            // 出库记录 → 投料明细一对一：一条出库记录只能归属一张生产批次，
            // 且同一入库号可「分批多次出库」→ 数据工具导入必须按出库记录粒度定位（不允许重复领用）
            entity.HasIndex(e => e.OutboundRecordId)
                .IsUnique()
                .HasFilter("[OutboundRecordId] IS NOT NULL")
                .HasDatabaseName("UK_PBI_OutboundRecordId");
            // 对外加工出库记录 → 投料明细一对一（镜像内部出库口径）
            entity.HasIndex(e => e.EntrustedOutboundRecordId)
                .IsUnique()
                .HasFilter("[EntrustedOutboundRecordId] IS NOT NULL")
                .HasDatabaseName("UK_PBI_EntrustedOutboundRecordId");
            entity.HasIndex(e => e.EntrustedInventoryBatchId).HasDatabaseName("IX_PBI_EntrustedInventoryBatchId");
        });
    }
    private static void ConfigureProductionRecord(ModelBuilder builder)
    {
        builder.Entity<ProductionRecord>(entity =>
        {
            entity.ToTable("ProductionRecord");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.ExecDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.EquipmentName).HasMaxLength(100);
            entity.Property(e => e.Operator).HasMaxLength(100);
            entity.Property(e => e.Shift).HasMaxLength(20);
            entity.Property(e => e.Quantity);
            entity.Property(e => e.Weight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.ProductStatus).HasMaxLength(20);
            // 余料未切量：近似文字说明（纯标识，不参与判定）
            entity.Property(e => e.UncutRemainderRemark).HasMaxLength(200);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.TagNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.DataSource).HasMaxLength(10);

            // 完工信息（仅去油/酸洗入缸-出缸 1:1 使用）
            entity.Property(e => e.CompletedDate).HasColumnType("datetime2");
            entity.Property(e => e.CompletedOperator).HasMaxLength(100);
            entity.Property(e => e.CompletedShift).HasMaxLength(20);
            entity.Property(e => e.CompletedRemark).HasMaxLength(500);
            entity.Property(e => e.CompletedDataSource).HasMaxLength(10);

            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_ProductionRecord_BatchId");
            entity.HasIndex(e => e.ProcessGroupId).HasDatabaseName("IX_ProductionRecord_ProcessGroupId");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_ProductionRecord_ProductionBatchNo");
            // 同一批次+生产模式内工段唯一（定尺的多长度明细下沉 ProductionRecordCutLine）；
            // 变形三工段（冷轧/冷拔/其它变形）允许同一生产模式多条记录，故用筛选索引排除它们，
            // 其合计重量上限由服务层按「有效投料重量 × 1.1」校验。
            // 筛选条件由 SectionKeys 常量拼接：工段 Key 改名时编译期同步，避免索引范围静默失配
            //（字符串插值结果与既有迁移里的 N'ColdRolling'… 完全一致，不产生新迁移）
            entity.HasIndex(e => new { e.ProductionBatchId, e.ProcessGroupId, e.SectionName })
                .IsUnique()
                .HasFilter(
                    $"[SectionName]<>N'{SectionKeys.ColdRolling}'" +
                    $" AND [SectionName]<>N'{SectionKeys.ColdDraw}'" +
                    $" AND [SectionName]<>N'{SectionKeys.OtherDeformation}'")
                .HasDatabaseName("UK_ProductionRecord_Section");
        });
    }
    private static void ConfigureProductionRecordCutLine(ModelBuilder builder)
    {
        builder.Entity<ProductionRecordCutLine>(entity =>
        {
            entity.ToTable("ProductionRecordCutLine");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionRecordId).IsRequired();
            entity.Property(e => e.FinishedCutLength).IsRequired().HasColumnType("decimal(18,2)");
            entity.Property(e => e.PostCutQuantity);
            entity.Property(e => e.IsPreCut);
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 查询冗余字段（快照语义）
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);

            entity.HasOne(e => e.ProductionRecord)
                .WithMany(r => r.CutLines)
                .HasForeignKey(e => e.ProductionRecordId)
                .OnDelete(DeleteBehavior.Cascade);

            // 同一执行记录下，成品切割长度唯一
            entity.HasIndex(e => new { e.ProductionRecordId, e.FinishedCutLength })
                .IsUnique()
                .HasDatabaseName("UK_ProductionRecordCutLine_Record_Length");

            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_ProductionRecordCutLine_BatchNo");
            // 按生产模式查询 / 与检验记录匹配
            entity.HasIndex(e => new { e.ProductionBatchNo, e.ProcessGroupId })
                .HasDatabaseName("IX_ProductionRecordCutLine_Batch_Process");
        });
    }

    private static void ConfigureProductionRecordAttachment(ModelBuilder builder)
    {
        builder.Entity<ProductionRecordAttachment>(entity =>
        {
            entity.ToTable("ProductionRecordAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionRecordId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired().HasDefaultValue(0);

            entity.HasOne(e => e.ProductionRecord)
                .WithMany(r => r.Attachments)
                .HasForeignKey(e => e.ProductionRecordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ProductionRecordId).HasDatabaseName("IX_ProductionRecordAttachment_RecordId");
        });
    }

    private static void ConfigureSectionOutsource(ModelBuilder builder)
    {
        builder.Entity<SectionOutsource>(entity =>
        {
            entity.ToTable("SectionOutsource");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.EndProcessGroupId).IsRequired();
            entity.Property(e => e.EndProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.EndSectionName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.EndSequenceNumber).IsRequired();
            entity.Property(e => e.OutsourceVendor).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SendOutDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.OperatorName).HasMaxLength(50);
            entity.Property(e => e.SendQuantity);
            entity.Property(e => e.SendWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.PricingUnit).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TotalAmount).HasColumnType("decimal(18,2)");
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasConversion<string>().HasDefaultValue(SectionOutsourceStatus.PendingRecovery);
            entity.Property(e => e.TagNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.OutsourceSpec).HasMaxLength(100);
            entity.Property(e => e.ExpectedReturnDate).HasColumnType("datetime2");
            entity.Property(e => e.IsInternal).HasDefaultValue(false);
            entity.Property(e => e.IsUrgent).HasDefaultValue(false);
            entity.Property(e => e.ProductStatus).HasMaxLength(20);
            entity.Property(e => e.Remark).HasMaxLength(500);

            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(e => e.OutsourceRecoveries)
                .WithOne(r => r.SectionOutsource)
                .HasForeignKey(r => r.SectionOutsourceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_SectionOutsource_BatchId");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_SectionOutsource_ProductionBatchNo");
            // 同批次 + 同起止工段区间 + 同委外单位 唯一（同一工段允许分包给多家委外单位；区间重叠由服务层校验）
            entity.HasIndex(e => new { e.ProductionBatchId, e.ProcessGroupId, e.SectionName, e.EndProcessGroupId, e.EndSectionName, e.OutsourceVendor })
                .IsUnique()
                .HasDatabaseName("UK_SectionOutsource_Range_Vendor");
            // 按截止工段查（月度归行、扫码回收、完成判定）
            entity.HasIndex(e => new { e.ProductionBatchId, e.EndProcessGroupId, e.EndSectionName })
                .HasDatabaseName("IX_SectionOutsource_Batch_End");
        });
    }
    private static void ConfigureBatchWeighing(ModelBuilder builder)
    {
        builder.Entity<BatchWeighing>(entity =>
        {
            entity.ToTable("BatchWeighing");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ProductionBatchId).IsRequired();
            entity.Property(e => e.ProcessGroupId).IsRequired();
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.WeighProcessName).HasMaxLength(50);
            entity.Property(e => e.WeighProcessSpec).HasMaxLength(100);
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.Quantity).IsRequired();
            entity.Property(e => e.Weight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.WeighDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.WeighMan).HasMaxLength(50);
            entity.Property(e => e.TagNo).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.DataSource).HasMaxLength(10);

            entity.HasOne(e => e.ProductionBatch)
                .WithMany()
                .HasForeignKey(e => e.ProductionBatchId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ProcessGroup)
                .WithMany()
                .HasForeignKey(e => e.ProcessGroupId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(e => e.ProductionBatchId).HasDatabaseName("IX_BatchWeighing_BatchId");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_BatchWeighing_ProductionBatchNo");
            // 1 批 × 1 生产模式 × 同一天 只允许一条称重记录；跨天允许多次
            // （同一整批料在不同时点重复过磅，如酸洗前后重量不同，下游取值以最近一次为准；非分捆）
            entity.HasIndex(e => new { e.ProductionBatchId, e.ProcessGroupId, e.WeighDate })
                .IsUnique()
                .HasDatabaseName("UK_BatchWeighing_Batch_Group_Date");
        });
    }

    private static void ConfigureBatchWeighingAttachment(ModelBuilder builder)
    {
        builder.Entity<BatchWeighingAttachment>(entity =>
        {
            entity.ToTable("BatchWeighingAttachment");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.BatchWeighingId).IsRequired();
            entity.Property(e => e.FileName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.StoredName).IsRequired().HasMaxLength(255);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(e => e.SizeBytes).IsRequired();
            entity.Property(e => e.SortOrder).IsRequired();

            entity.HasOne(e => e.BatchWeighing)
                .WithMany(w => w.Attachments)
                .HasForeignKey(e => e.BatchWeighingId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.BatchWeighingId).HasDatabaseName("IX_BatchWeighingAttachment_BatchWeighingId");
        });
    }

    private static void ConfigureOutsourceRecovery(ModelBuilder builder)
    {
        builder.Entity<OutsourceRecovery>(entity =>
        {
            entity.ToTable("OutsourceRecovery");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.SectionOutsourceId).IsRequired();
            entity.Property(e => e.RecoveryDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.RecoveryQuantity);
            entity.Property(e => e.RecoveryWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.UnprocessedQuantity);
            entity.Property(e => e.UnprocessedWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.OperatorName).HasMaxLength(50);
            entity.Property(e => e.DataSource).HasMaxLength(10);
            entity.Property(e => e.Remark).HasMaxLength(500);

            entity.HasIndex(e => e.SectionOutsourceId).HasDatabaseName("IX_OutsourceRecovery_OutsourceId");
        });
    }
    private static void ConfigureOutsourceVendorProfile(ModelBuilder builder)
    {
        builder.Entity<OutsourceVendorProfile>(entity =>
        {
            entity.ToTable("OutsourceVendorProfile");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.VendorCode).IsRequired().HasMaxLength(20);
            entity.HasIndex(e => e.VendorCode).IsUnique().HasDatabaseName("UK_OutsourceVendor_Code");
            entity.Property(e => e.VendorName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.VendorFullName).HasMaxLength(150);
            entity.Property(e => e.SectionName).IsRequired().HasMaxLength(50);
            // 行键 = (委外单位名 × 委外工段)，防同单位同工段重复建档
            entity.HasIndex(e => new { e.VendorName, e.SectionName })
                .IsUnique()
                .HasDatabaseName("UK_OutsourceVendor_Name_Section");
            entity.Property(e => e.IsWorkshop).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.ContactPerson).HasMaxLength(50);
            entity.Property(e => e.ContactPhone).HasMaxLength(50);
            entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true);
            entity.Property(e => e.Remark).HasMaxLength(500);
        });
    }
    private static void ConfigureOperationLog(ModelBuilder builder)
    {
        builder.Entity<OperationLog>(entity =>
        {
            entity.ToTable("OperationLog");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Module).IsRequired().HasMaxLength(20);
            entity.Property(e => e.EntityId).IsRequired();
            entity.Property(e => e.EntityNo).HasMaxLength(100);
            entity.Property(e => e.OperationType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.OperatorName).HasMaxLength(120);
            entity.Property(e => e.Detail).HasMaxLength(2000);

            entity.HasIndex(e => new { e.Module, e.EntityId })
                .HasDatabaseName("IX_OperationLog_Module_EntityId");
            entity.HasIndex(e => e.CreatedTime)
                .HasDatabaseName("IX_OperationLog_CreatedTime");
        });
    }
}
