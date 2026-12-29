// Auto-generated partial class for WorkOrder entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.WorkOrder;
using MES.Core.Enums;
using MES.Data.Entities.Materials;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureWorkOrder(ModelBuilder builder)
    {
        builder.Entity<WorkOrder>(entity =>
        {
            entity.ToTable("WorkOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SalesOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.OrderItemIds).IsRequired().HasMaxLength(500);
            entity.Property(e => e.CombinedItemNos).IsRequired().HasMaxLength(500);
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(WorkOrderStatus.NotGenerated);
            entity.Property(e => e.RowVersion).IsRequired().IsRowVersion();
            entity.Property(e => e.SignDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Salesman).IsRequired().HasMaxLength(50);
            entity.Property(e => e.CustomerShortName).HasMaxLength(50);
            entity.Property(e => e.DeliveryDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.PipeManufacturingType).HasColumnName("MaterialName").IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.SettlementMethod).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.StandardCode).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DeliveryState).IsRequired().HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.DeliveryStateAppendix).HasMaxLength(200);
            entity.Property(e => e.StandardGrade).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(50);
            entity.Property(e => e.OuterDiameterNegative).HasColumnName("OuterDiameterMinus").IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0);
            entity.Property(e => e.OuterDiameterPositive).HasColumnName("OuterDiameterPlus").IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0);
            entity.Property(e => e.WallThicknessNegative).HasColumnName("WallThicknessMinus").IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0);
            entity.Property(e => e.WallThicknessPositive).HasColumnName("WallThicknessPlus").IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0);
            entity.Property(e => e.WallThicknessType).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(WallThicknessType.Bilateral);
            entity.Property(e => e.LengthStatus).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.TotalQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalMeters).IsRequired().HasColumnType("decimal(18,2)").HasDefaultValue(0);
            entity.Property(e => e.TotalWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0);
            entity.Property(e => e.TotalItemCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ItemDetails).HasColumnType("nvarchar(max)");
            entity.Property(e => e.TechnicalRequirements).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(RequirementType.Normal);

            // 索引
            entity.HasIndex(e => e.WorkOrderNo).IsUnique().HasDatabaseName("UK_WorkOrder_WorkOrderNo");
            entity.HasIndex(e => e.SalesOrderNo).HasDatabaseName("IX_WorkOrder_SalesOrderNo");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_WorkOrder_Status");
            entity.HasIndex(e => e.DeliveryDate).HasDatabaseName("IX_WorkOrder_DeliveryDate");
            entity.HasIndex(e => e.PipeManufacturingType).HasDatabaseName("IX_WorkOrder_MaterialName");
            entity.HasIndex(e => e.Specification).HasDatabaseName("IX_WorkOrder_Specification");
        });
    }
    private static void ConfigurePurchaseSemiPlan(ModelBuilder builder)
    {
        builder.Entity<PurchaseSemiPlan>(entity =>
        {
            entity.ToTable("PurchaseSemiPlan");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.PlanDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.AdjustedWallThickness).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.YieldRate).IsRequired().HasColumnType("decimal(5,2)");
            entity.Property(e => e.InputMultiple).IsRequired().HasDefaultValue(1);
            entity.Property(e => e.QualifiedRate).IsRequired().HasColumnType("decimal(5,2)");
            entity.Property(e => e.Density).HasColumnType("decimal(18,4)");
            entity.Property(e => e.UnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RawUnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredPieces);
            entity.Property(e => e.RequiredWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.RawMaterialType).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RawMaterialSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RequiredUnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.StandardCycle).IsRequired().HasDefaultValue(0);
            entity.HasIndex(e => e.WorkOrderId).HasDatabaseName("IX_PurchaseSemiPlan_WorkOrderId");

            entity.HasOne<WorkOrder>()
                .WithMany()
                .HasForeignKey(e => e.WorkOrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
    private static void ConfigurePurchaseFinishedPlan(ModelBuilder builder)
    {
        builder.Entity<PurchaseFinishedPlan>(entity =>
        {
            entity.ToTable("PurchaseFinishedPlan");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.PlanDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.RequiredPiece);
            entity.Property(e => e.RequiredWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.InputMultiple);
            entity.Property(e => e.RequiredDate).HasColumnType("date");
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 工单冗余字段
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(50);
            entity.Property(e => e.OuterDiameterNegative).HasColumnType("decimal(18,3)");
            entity.Property(e => e.OuterDiameterPositive).HasColumnType("decimal(18,3)");
            entity.Property(e => e.WallThicknessNegative).HasColumnType("decimal(18,3)");
            entity.Property(e => e.WallThicknessPositive).HasColumnType("decimal(18,3)");
            entity.Property(e => e.LengthStatus).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.DeliveryState).IsRequired().HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.DeliveryStateAppendix).HasMaxLength(200);
            entity.Property(e => e.StandardCycle).IsRequired().HasDefaultValue(0);

            entity.HasIndex(e => e.WorkOrderId).HasDatabaseName("IX_PurchaseFinishedPlan_WorkOrderId");

            entity.HasOne<WorkOrder>()
                .WithMany()
                .HasForeignKey(e => e.WorkOrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
    private static void ConfigureRoundBarPiercingPlan(ModelBuilder builder)
    {
        builder.Entity<RoundBarPiercingPlan>(entity =>
        {
            entity.ToTable("RoundBarPiercingPlan");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.PlanDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.AdjustedWallThickness).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.YieldRate).IsRequired().HasColumnType("decimal(5,2)");
            entity.Property(e => e.InputMultiple).IsRequired().HasDefaultValue(1);
            entity.Property(e => e.QualifiedRate).IsRequired().HasColumnType("decimal(5,2)");
            entity.Property(e => e.Density).HasColumnType("decimal(18,4)");
            entity.Property(e => e.UnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RawUnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredPieces);
            entity.Property(e => e.RequiredWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.RawMaterialType).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.RoundBarSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.PiercingSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RequiredUnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.StandardCycle).IsRequired().HasDefaultValue(0);
            entity.HasIndex(e => e.WorkOrderId).HasDatabaseName("IX_RoundBarPiercingPlan_WorkOrderId");

            entity.HasOne<WorkOrder>()
                .WithMany()
                .HasForeignKey(e => e.WorkOrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
    private static void ConfigureNotification(ModelBuilder builder)
    {
        builder.Entity<Notification>(entity =>
        {
            entity.ToTable("Notification");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.NotificationType).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Content).IsRequired().HasMaxLength(500);
            entity.Property(e => e.IsRead).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.Receiver).IsRequired().HasMaxLength(50);
        });
    }
    private static void ConfigureSemiPlanProcessGroup(ModelBuilder builder)
    {
        builder.Entity<SemiPlanProcessGroup>(entity =>
        {
            entity.ToTable("SemiPlanProcessGroup");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.PurchaseSemiPlanId).IsRequired();
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.OuterDiameterTolerance).HasMaxLength(50);
            entity.Property(e => e.WallThicknessTolerance).HasMaxLength(50);
            entity.Property(e => e.ManufacturingLength).HasMaxLength(100);
            // 断切倍率（int?，空 = 1）
            entity.Property(e => e.CuttingTreatment);
            entity.Property(e => e.InnerDieSpec).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentTemp).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentSoak).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);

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
            entity.Property(e => e.ColdDraw);
            entity.Property(e => e.EndCutting);
            entity.Property(e => e.InspectionSpare1);
            entity.Property(e => e.InspectionSpare2);
            entity.Property(e => e.Chamfering);
            entity.Property(e => e.OtherDeformation);
            entity.Property(e => e.PMIInspection);
            entity.Property(e => e.Endoscopy);
            entity.Property(e => e.HydrostaticPressure);
            entity.Property(e => e.UnderwaterPneumatic);
            entity.Property(e => e.EddyCurrent);
            entity.Property(e => e.Ultrasonic);
            entity.Property(e => e.PortColoring);

            entity.HasOne<PurchaseSemiPlan>()
                .WithMany()
                .HasForeignKey(e => e.PurchaseSemiPlanId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.PurchaseSemiPlanId).HasDatabaseName("IX_SemiPlanProcessGroup_PlanId");
            entity.HasIndex(e => new { e.PurchaseSemiPlanId, e.SequenceNumber })
                .IsUnique()
                .HasDatabaseName("UK_SemiPlanProcessGroup_Seq");
        });
    }
    private static void ConfigurePiercingPlanProcessGroup(ModelBuilder builder)
    {
        builder.Entity<PiercingPlanProcessGroup>(entity =>
        {
            entity.ToTable("PiercingPlanProcessGroup");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.RoundBarPiercingPlanId).IsRequired();
            entity.Property(e => e.SequenceNumber).IsRequired();
            entity.Property(e => e.ProcessName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.ManufacturingSpec).HasMaxLength(100);
            entity.Property(e => e.OuterDiameterTolerance).HasMaxLength(50);
            entity.Property(e => e.WallThicknessTolerance).HasMaxLength(50);
            entity.Property(e => e.ManufacturingLength).HasMaxLength(100);
            // 断切倍率（int?，空 = 1）
            entity.Property(e => e.CuttingTreatment);
            entity.Property(e => e.InnerDieSpec).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentTemp).HasMaxLength(50);
            entity.Property(e => e.HeatTreatmentSoak).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);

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
            entity.Property(e => e.ColdDraw);
            entity.Property(e => e.EndCutting);
            entity.Property(e => e.InspectionSpare1);
            entity.Property(e => e.InspectionSpare2);
            entity.Property(e => e.Chamfering);
            entity.Property(e => e.OtherDeformation);
            entity.Property(e => e.PMIInspection);
            entity.Property(e => e.Endoscopy);
            entity.Property(e => e.HydrostaticPressure);
            entity.Property(e => e.UnderwaterPneumatic);
            entity.Property(e => e.EddyCurrent);
            entity.Property(e => e.Ultrasonic);
            entity.Property(e => e.PortColoring);

            entity.HasOne<RoundBarPiercingPlan>()
                .WithMany()
                .HasForeignKey(e => e.RoundBarPiercingPlanId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.RoundBarPiercingPlanId).HasDatabaseName("IX_PiercingPlanProcessGroup_PlanId");
            entity.HasIndex(e => new { e.RoundBarPiercingPlanId, e.SequenceNumber })
                .IsUnique()
                .HasDatabaseName("UK_PiercingPlanProcessGroup_Seq");
        });
    }
    private static void ConfigureWorkOrderExecutionSummary(ModelBuilder builder)
    {
        builder.Entity<WorkOrderExecutionSummary>(entity =>
        {
            entity.ToTable("WorkOrderExecutionSummary");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.WorkOrderNo).IsRequired().HasMaxLength(50);

            // Group 1
            entity.Property(e => e.Salesman).IsRequired().HasMaxLength(50);
            entity.Property(e => e.CustomerShortName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SignDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.DeliveryDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.DelayPenalty).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.SettlementMethod).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SalesOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.MaterialName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DeliveryState).IsRequired().HasMaxLength(50);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.LengthStatus).IsRequired().HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.TotalItemCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalMeters).IsRequired().HasColumnType("decimal(18,2)").HasDefaultValue(0m);
            entity.Property(e => e.TotalWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 2
            entity.Property(e => e.MaterialPlanStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.MaterialPlanRate).HasColumnType("decimal(7,2)").HasDefaultValue(0m);
            entity.Property(e => e.ActualMaterialPlanRate).HasColumnType("decimal(8,2)");
            entity.Property(e => e.ProductionPlanRate).HasColumnType("decimal(7,2)").HasDefaultValue(0m);
            entity.Property(e => e.PurchasePlanRate).HasColumnType("decimal(7,2)").HasDefaultValue(0m);
            entity.Property(e => e.ProcessCycle).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TheoreticalCutoffDate).HasColumnType("date");

            // Group 3（新）: 圆棒穿孔计划执行
            entity.Property(e => e.PiercingPlanWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingSubOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingSubStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.PiercingActualOrderWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingActualMaterialPlanRate).HasColumnType("decimal(8,2)");
            entity.Property(e => e.PiercingSubInWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingSubPendingWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingReturnStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.PiercingOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingPendingOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingNonPickOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingOutStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.PiercingOutSelfUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingOutOtherUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingOutSelfUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingOutOtherUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PiercingSubMfgRawWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 4（新）: 荒管采购计划执行
            entity.Property(e => e.SemiPlanWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOrderWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOrderStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.SemiActualOrderWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiActualMaterialPlanRate).HasColumnType("decimal(8,2)");
            entity.Property(e => e.SemiInWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiPendingWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiInStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.SemiOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiPendingOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiNonPickOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOutStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.SemiOutSelfUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOutOtherUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOutSelfUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiOutOtherUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SemiSubMfgRawWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 5（新）: 成品采购计划执行
            entity.Property(e => e.FinishPlanWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOrderWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOrderStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FinishActualOrderWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishActualMaterialPlanRate).HasColumnType("decimal(8,2)");
            entity.Property(e => e.FinishInWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishPendingWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishInStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FinishOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishPendingOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishNonPickOutWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOutStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FinishOutSelfUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOutOtherUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOutSelfUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishOutOtherUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.FinishSubMfgRawWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 6（新）: 库料使用计划执行（入方视角）
            entity.Property(e => e.InventoryOutUnopenedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.InventoryOutSelfUsedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 7（新）: 批号拆分投料
            entity.Property(e => e.SplitInputWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // G4 估算用料基数（2026-12-30）：三档实购支数走 EF 约定 int? NULL；未购量/两率列落库
            entity.Property(e => e.UnpurchasedWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.UnpurchasedMaterialPlanRate).HasColumnType("decimal(8,2)").HasDefaultValue(0m);
            entity.Property(e => e.PurchasedPendingMaterialPlanRate).HasColumnType("decimal(8,2)").HasDefaultValue(0m);

            // Group 3
            entity.Property(e => e.InputStartDate).HasColumnType("date");
            entity.Property(e => e.InputEndDate).HasColumnType("date");
            entity.Property(e => e.TotalBatchCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.InputQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.InputWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.TheoreticalOutputQty).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.PreLossOutputQty).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.TheoreticalOutputWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.InputOutputRatio).HasColumnType("decimal(8,2)").HasDefaultValue(0m);
            entity.Property(e => e.InputStatus).IsRequired().HasDefaultValue(0);

            // Group 4
            entity.Property(e => e.ValidBatchCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ValidInputQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ValidInputWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.ValidOutputQty).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.RealtimePreLossOutputQty).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.ValidOutputWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // Group 15
            entity.Property(e => e.ConvertedFinishedDefectQty).HasColumnType("decimal(18,3)");
            entity.Property(e => e.ConvertedFinishedDefectWeight).HasColumnType("decimal(18,3)");

            // Group 7
            entity.Property(e => e.FlowOutputRatio).HasColumnType("decimal(8,2)").HasDefaultValue(0m);
            entity.Property(e => e.FlowStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FlowTotalBatchCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FlowIncompleteBatchCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.FlowMaxRemainingWorkDays).IsRequired().HasDefaultValue(0);

            // Group 11: 成品入库（有效入库汇总 + 订单成品/临界成品 × 检验入库/免检转入入库 拆分）
            entity.Property(e => e.WarehousingStartDate).HasColumnType("datetime2");
            entity.Property(e => e.WarehousingEndDate).HasColumnType("datetime2");
            entity.Property(e => e.WarehousingTotalQty).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.WarehousingTotalWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.WoWarehousingStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.OrderWarehousingStatus).IsRequired().HasDefaultValue(0);

            entity.Property(e => e.EffectiveInboundRatio).HasColumnType("decimal(8,2)");
            // 临界成品-检验入库
            entity.Property(e => e.CriticalInboundRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.CriticalInboundStartDate).HasColumnType("datetime2");
            entity.Property(e => e.CriticalInboundEndDate).HasColumnType("datetime2");
            entity.Property(e => e.CriticalInboundQty).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.CriticalInboundWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            // 临界成品-免检转入入库
            entity.Property(e => e.CriticalExemptTransferRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.CriticalExemptTransferStartDate).HasColumnType("datetime2");
            entity.Property(e => e.CriticalExemptTransferEndDate).HasColumnType("datetime2");
            entity.Property(e => e.CriticalExemptTransferQty).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.CriticalExemptTransferWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            // 订单成品-检验入库
            entity.Property(e => e.OrderInboundRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.OrderInboundStartDate).HasColumnType("datetime2");
            entity.Property(e => e.OrderInboundEndDate).HasColumnType("datetime2");
            entity.Property(e => e.OrderInboundQty).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.OrderInboundWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            // 订单成品-免检转入入库
            entity.Property(e => e.OrderExemptTransferRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.OrderExemptTransferStartDate).HasColumnType("datetime2");
            entity.Property(e => e.OrderExemptTransferEndDate).HasColumnType("datetime2");
            entity.Property(e => e.OrderExemptTransferQty).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.OrderExemptTransferWeight).HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // G12: 实时关注
            entity.Property(e => e.ScheduleStage).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalRemainingWorkDays).HasColumnType("int");
            entity.Property(e => e.CapacityWorkDays).HasColumnType("int");
            entity.Property(e => e.UrgencyLevel).HasMaxLength(20);
            entity.Property(e => e.EstimatedProcessCompletionDate).HasColumnType("date");
            entity.Property(e => e.DaysDiffFromDelivery).HasColumnType("int");

            // G12: 原锁类型
            entity.Property(e => e.RawMaterialLockRemark).HasMaxLength(20);

            // Group 18: 在产节点待量 —— 15 个待量存单列 JSON（列名 PendingSections）
            entity.OwnsOne(e => e.PendingSections, b => b.ToJson());
            entity.Property(e => e.ProductionAttentionProcess).HasMaxLength(50);

            // Group 19: 委外制成品-生产侧
            entity.Property(e => e.SubProdMadeRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.SubProdStartDate).HasColumnType("datetime2");
            entity.Property(e => e.SubProdRequireRecoveryDate).HasColumnType("datetime2");
            entity.Property(e => e.SubProdRawWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.SubProdTargetWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.SubProdRecoveryStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.SubProdRecoveryDeadline).HasColumnType("datetime2");
            entity.Property(e => e.SubProdRecoveredWeight).HasColumnType("decimal(18,3)");

            // Group 20: 委外制成品-检验侧
            entity.Property(e => e.SubInspMadeRatio).HasColumnType("decimal(8,2)");
            entity.Property(e => e.SubInspStartDate).HasColumnType("datetime2");
            entity.Property(e => e.SubInspRequireRecoveryDate).HasColumnType("datetime2");
            entity.Property(e => e.SubInspRawWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.SubInspTargetWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.SubInspRecoveryStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.SubInspRecoveryDeadline).HasColumnType("datetime2");
            entity.Property(e => e.SubInspRecoveredWeight).HasColumnType("decimal(18,3)");

            // 刷新追踪
            entity.Property(e => e.LastRefreshTime).HasColumnType("datetime2");

            // 索引
            entity.HasIndex(e => e.WorkOrderId).IsUnique().HasDatabaseName("UK_WES_WorkOrderId");
            entity.HasIndex(e => e.WorkOrderNo).HasDatabaseName("IX_WES_WorkOrderNo");
            entity.HasIndex(e => e.SalesOrderNo).HasDatabaseName("IX_WES_SalesOrderNo");
            entity.HasIndex(e => e.InputStatus).HasDatabaseName("IX_WES_InputStatus");
        });
    }
    private static void ConfigureWorkOrderListSummary(ModelBuilder builder)
    {
        builder.Entity<WorkOrderListSummary>(entity =>
        {
            entity.ToTable("WorkOrderListSummary");
            entity.HasKey(e => e.Id);

            // Group A: WorkOrder 基础字段
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.WorkOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SalesOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.OrderItemIds).HasMaxLength(500);
            entity.Property(e => e.CombinedItemNos).HasMaxLength(500);
            entity.Property(e => e.SignDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Salesman).IsRequired().HasMaxLength(50);
            entity.Property(e => e.CustomerShortName).HasMaxLength(50);
            entity.Property(e => e.DeliveryDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.DelayPenalty).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.SettlementMethod).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.MaterialName).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.StandardCode).HasMaxLength(100);
            entity.Property(e => e.DeliveryState).IsRequired().HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.OuterDiameterNegative).HasColumnType("decimal(18,2)");
            entity.Property(e => e.OuterDiameterPositive).HasColumnType("decimal(18,2)");
            entity.Property(e => e.WallThicknessNegative).HasColumnType("decimal(18,2)");
            entity.Property(e => e.WallThicknessPositive).HasColumnType("decimal(18,2)");
            entity.Property(e => e.LengthStatus).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.TotalQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.TotalMeters).IsRequired().HasColumnType("decimal(18,2)").HasDefaultValue(0m);
            entity.Property(e => e.TotalWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.TotalItemCount).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ItemDetails).HasColumnType("nvarchar(max)");
            entity.Property(e => e.TechnicalRequirements).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(RequirementType.Normal);
            entity.Property(e => e.Status).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.CreatedTime).IsRequired().HasColumnType("datetimeoffset");

            // Group B: 预计算计划聚合
            entity.Property(e => e.LatestPlanDate).HasColumnType("date");
            entity.Property(e => e.MaterialPlanRate).HasColumnType("decimal(7,2)").HasDefaultValue(0m);
            entity.Property(e => e.MaterialPlanStatus).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.SemiPlanTotalWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.SemiPlanTotalPieces).IsRequired(false);
            entity.Property(e => e.FinishedPlanTotalWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.FinishedPlanTotalPieces).IsRequired(false);
            entity.Property(e => e.PiercingPlanTotalWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.PiercingPlanTotalPieces).IsRequired(false);
            entity.Property(e => e.MaxStandardCycle).IsRequired().HasDefaultValue(0);

            // Group C: 预计算工单/订单聚合（2026-10-13 关联用料态/订单用料态已随主号概念取消删除）

            // Group D: 行元数据
            entity.Property(e => e.RowVersion).IsRowVersion().IsRequired(false);
            entity.Property(e => e.LastRefreshTime).HasColumnType("datetime2");

            // 索引
            entity.HasIndex(e => e.WorkOrderId).IsUnique().HasDatabaseName("UK_WOLS_WorkOrderId");
            entity.HasIndex(e => e.WorkOrderNo).HasDatabaseName("IX_WOLS_WorkOrderNo");
            entity.HasIndex(e => e.SalesOrderNo).HasDatabaseName("IX_WOLS_SalesOrderNo");
            entity.HasIndex(e => e.MaterialPlanStatus).HasDatabaseName("IX_WOLS_MaterialPlanStatus");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_WOLS_Status");
            entity.HasIndex(e => e.LatestPlanDate).HasDatabaseName("IX_WOLS_LatestPlanDate");
        });
    }

    private static void ConfigureFixedLengthWorkOrder(ModelBuilder builder)
    {
        builder.Entity<FixedLengthWorkOrder>(entity =>
        {
            entity.ToTable("FixedLengthWorkOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.WorkOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SalesOrderNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Length).IsRequired().HasColumnType("decimal(18,2)");
            entity.Property(e => e.PlannedQuantity).IsRequired();

            entity.HasOne<WorkOrder>()
                .WithMany()
                .HasForeignKey(e => e.WorkOrderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.WorkOrderId).HasDatabaseName("IX_FixedLengthWorkOrder_WorkOrderId");
            entity.HasIndex(e => e.WorkOrderNo).HasDatabaseName("IX_FixedLengthWorkOrder_WorkOrderNo");
            entity.HasIndex(e => new { e.WorkOrderId, e.Length })
                .IsUnique()
                .HasDatabaseName("UK_FixedLengthWorkOrder_WorkOrderLength");
        });
    }
}
