// Auto-generated partial class for Scheduling entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Configuration;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureWorkOrderPlan(ModelBuilder builder)
    {
        builder.Entity<WorkOrderPlan>(entity =>
        {
            entity.ToTable("WorkOrderPlan");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.WorkOrderId).IsRequired();
            entity.Property(e => e.UrgencyLevel).HasMaxLength(50);
            entity.Property(e => e.ProductionAttentionProcess).HasMaxLength(100);
            entity.Property(e => e.ProductionFlowProperty).HasMaxLength(50);

            // 唯一索引
            entity.HasIndex(e => e.WorkOrderId).IsUnique().HasDatabaseName("UK_WOP_WorkOrderId");
        });
    }
    private static void ConfigureColdRollSpecSchedule(ModelBuilder builder)
    {
        builder.Entity<ColdRollSpecSchedule>(entity =>
        {
            entity.ToTable("ColdRollSpecSchedule");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ProcessType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.BilletSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RollingSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ProductStatus).IsRequired().HasMaxLength(20);
            entity.Property(e => e.MachineNo).HasMaxLength(200);
            entity.Property(e => e.DailyOutput).HasPrecision(18, 3);
            entity.Property(e => e.CompletionType).IsRequired().HasMaxLength(20).HasDefaultValue("None");
            entity.Property(e => e.RollType).IsRequired().HasMaxLength(20).HasDefaultValue("None");
            entity.Property(e => e.MergeDisplay).HasMaxLength(300);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 唯一索引：四维度组合不重复（ProcessType + BilletSpec + RollingSpec + ProductStatus）
            entity.HasIndex(e => new { e.ProcessType, e.BilletSpec, e.RollingSpec, e.ProductStatus })
                .IsUnique()
                .HasDatabaseName("UK_CRSS_Dimensions");
        });
    }
    private static void ConfigureColdRollCapacity(ModelBuilder builder)
    {
        builder.Entity<ColdRollCapacity>(entity =>
        {
            entity.ToTable("ColdRollCapacity");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ProcessType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.BilletSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.RollingSpec).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ProductStatus).IsRequired().HasMaxLength(20);
            entity.Property(e => e.MachineNo).HasMaxLength(200);
            entity.Property(e => e.DailyOutput).HasPrecision(18, 3);
            entity.Property(e => e.SampleCount).IsRequired().HasDefaultValue(0);

            // 唯一索引：四维度组合不重复（与冷轧排程小表 ColdRollSpecSchedule 维度一致）
            entity.HasIndex(e => new { e.ProcessType, e.BilletSpec, e.RollingSpec, e.ProductStatus })
                .IsUnique()
                .HasDatabaseName("UK_CRC_Dimensions");
        });
    }
    private static void ConfigureColdRollMachineConfig(ModelBuilder builder)
    {
        builder.Entity<ColdRollMachineConfig>(entity =>
        {
            entity.ToTable("ColdRollMachineConfig");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ProcessType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.EstimatedDailyOutput).HasPrecision(18, 3);
            entity.Property(e => e.Remark).HasMaxLength(200);

            // 唯一索引：机型唯一
            entity.HasIndex(e => e.ProcessType)
                .IsUnique()
                .HasDatabaseName("UK_CRMC_ProcessType");
        });
    }
    private static void ConfigureBatchPlanSchedule(ModelBuilder builder)
    {
        builder.Entity<BatchPlanSchedule>(entity =>
        {
            entity.ToTable("BatchPlanSchedules");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.BatchId).IsRequired();
            entity.Property(e => e.IsFlow).IsRequired();
            entity.Property(e => e.FlowLevel).IsRequired();
            entity.Property(e => e.FlowSection).HasMaxLength(100);
            entity.Property(e => e.FlowCRType).HasMaxLength(100);
            entity.Property(e => e.FlowExecSpec).HasMaxLength(100);
            entity.Property(e => e.TargetSequence).HasPrecision(18, 1);
            entity.Property(e => e.ExecutionSequence).HasPrecision(18, 1);
            entity.Property(e => e.IsGrabOrder).IsRequired();
            entity.Property(e => e.PlanRemark).HasMaxLength(500);
            entity.Property(e => e.IsManualAdjusted).IsRequired();

            // 唯一索引
            entity.HasIndex(e => e.BatchId).IsUnique().HasDatabaseName("UK_BPS_BatchId");
        });
    }
    private static void ConfigureBatchColdRollPlan(ModelBuilder builder)
    {
        builder.Entity<BatchColdRollPlan>(entity =>
        {
            entity.ToTable("BatchColdRollPlans");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.BatchId).IsRequired();
            entity.Property(e => e.IsFlow).IsRequired();
            entity.Property(e => e.ScheduleTier).IsRequired();
            entity.Property(e => e.TargetProcessType).HasMaxLength(100);
            entity.Property(e => e.TargetSection).HasMaxLength(100);
            entity.Property(e => e.TargetExecSpec).HasMaxLength(100);
            entity.Property(e => e.TargetSequence).HasPrecision(18, 1);
            entity.Property(e => e.OuterDiameterSpan).HasMaxLength(100);

            // 唯一索引
            entity.HasIndex(e => e.BatchId).IsUnique().HasDatabaseName("UK_BCRP_BatchId");
        });
    }
}
