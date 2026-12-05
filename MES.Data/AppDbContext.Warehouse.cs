// Auto-generated partial class for Warehouse entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Warehouse;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureWarehouse(ModelBuilder builder)
    {
        builder.Entity<Warehouse>(entity =>
        {
            entity.ToTable("Warehouse");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Code).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SortOrder).HasDefaultValue(0);
            entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.HasIndex(e => e.Code).IsUnique().HasDatabaseName("UK_Warehouse_Code");
        });
    }
    private static void ConfigureInventoryBatch(ModelBuilder builder)
    {
        builder.Entity<InventoryBatch>(entity =>
        {
            entity.ToTable("InventoryBatch");
            entity.HasKey(e => e.Id);

            // 基础标识
            entity.Property(e => e.InventoryBatchNo).IsRequired().HasMaxLength(50);

            // 仓库与物料
            entity.Property(e => e.WarehouseId).IsRequired();
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);

            // 来源信息
            entity.Property(e => e.InboundSource).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SourceName).IsRequired().HasMaxLength(200);
            // 来源备注 / 生产类型（2026-11-19 新增）
            entity.Property(e => e.SourceRemark).HasMaxLength(200);
            entity.Property(e => e.ProductionType).HasMaxLength(30);
            entity.Property(e => e.InboundDate).IsRequired().HasColumnType("datetime2");

            // 钢种与规格
            entity.Property(e => e.HeatNo).HasMaxLength(50);
            entity.Property(e => e.ProductionBatchNo).HasMaxLength(50);
            entity.Property(e => e.AdditionalBatchEntries).HasMaxLength(500);
            entity.Property(e => e.PackagingNo).HasMaxLength(20);
            entity.Property(e => e.LengthStatus).HasMaxLength(20);
            entity.Property(e => e.MinLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.MaxLength).HasColumnType("decimal(18,2)");
            entity.Property(e => e.CutLengthMatchType).HasMaxLength(20);

            // 数量与重量
            entity.Property(e => e.InitialQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.InitialWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.UnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Meters).HasColumnType("decimal(18,2)");
            entity.Property(e => e.RemainingMeters).HasColumnType("decimal(18,2)");
            entity.Property(e => e.RemainingQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.RemainingWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            // 实际规格
            entity.Property(e => e.ActualSpecification).HasMaxLength(100);

            // 位置与状态
            entity.Property(e => e.ManufacturingStatus).HasMaxLength(50);
            entity.Property(e => e.ManufacturingStatusAppendix).HasMaxLength(200);

            // 物料维度（2026-11-16 新模型；OrderMatch 改为 DTO 实时推导，不落库）
            entity.Property(e => e.MaterialForm).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.QualityStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.LocationArea).HasMaxLength(50);
            entity.Property(e => e.LocationRack).HasMaxLength(50);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 工单关联（订单号/项次由工单号实时派生，不落库）
            entity.Property(e => e.WorkOrderNo).HasMaxLength(50);

            // 乐观并发控制
            entity.Property(e => e.RowVersion).IsRowVersion();

            // 索引
            entity.HasIndex(e => e.InventoryBatchNo).IsUnique().HasDatabaseName("UK_InventoryBatch_InventoryBatchNo");
            entity.HasIndex(e => e.WarehouseId).HasDatabaseName("IX_InventoryBatch_WarehouseId");
            entity.HasIndex(e => e.MaterialForm).HasDatabaseName("IX_InventoryBatch_MaterialForm");
            entity.HasIndex(e => e.QualityStatus).HasDatabaseName("IX_InventoryBatch_QualityStatus");
            entity.HasIndex(e => e.PlantGrade).HasDatabaseName("IX_InventoryBatch_PlantGrade");
            entity.HasIndex(e => e.WorkOrderNo).HasDatabaseName("IX_InventoryBatch_WorkOrderNo");
            entity.HasIndex(e => e.ProductionBatchNo).HasDatabaseName("IX_InventoryBatch_ProductionBatchNo");
            entity.HasIndex(e => e.PackagingNo).HasDatabaseName("IX_InventoryBatch_PackagingNo");
            entity.HasIndex(e => e.RemainingWeight).HasDatabaseName("IX_InventoryBatch_RemainingWeight")
                .HasFilter("[RemainingWeight] > 0");

            entity.HasOne(e => e.Warehouse)
                .WithMany()
                .HasForeignKey(e => e.WarehouseId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
    private static void ConfigureOutboundRecord(ModelBuilder builder)
    {
        builder.Entity<OutboundRecord>(entity =>
        {
            entity.ToTable("OutboundRecord");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.InventoryBatchId).IsRequired();
            entity.Property(e => e.OutboundType).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.WorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.UsageDestination).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.ReturnSourceInventoryBatchNo).HasMaxLength(100);
            entity.Property(e => e.SourceOrderNo).HasMaxLength(50);
            entity.Property(e => e.TargetCompany).HasMaxLength(200);
            entity.Property(e => e.OutboundQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.OutboundWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.OutboundMeters).HasColumnType("decimal(18,2)");
            entity.Property(e => e.OutboundDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 审计字段
            entity.Property(e => e.CreatedBy).IsRequired().HasMaxLength(50);
            entity.Property(e => e.UpdatedBy).IsRequired().HasMaxLength(50);

            // 索引
            entity.HasIndex(e => e.InventoryBatchId).HasDatabaseName("IX_OutboundRecord_InventoryBatchId");
            entity.HasIndex(e => e.OutboundDate).HasDatabaseName("IX_OutboundRecord_OutboundDate");
            // 待确认免检转入（未关联目标入库批）查询
            entity.HasIndex(e => e.TargetWarehouseId)
                .HasDatabaseName("IX_OutboundRecord_TargetPending")
                .HasFilter("[OutboundType] = 'ExemptTransferOut' AND [TargetInboundBatchId] IS NULL");

            entity.HasOne<InventoryBatch>()
                .WithMany()
                .HasForeignKey(e => e.InventoryBatchId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
    // ConfigureInventoryBatchDeleteLog was removed — replaced by unified OperationLog
}
