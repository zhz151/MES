// Auto-generated partial class for Material entity configurations
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Core.Enums;

namespace MES.Data;

public partial class AppDbContext
{
    private static void ConfigureSupplierProfile(ModelBuilder builder)
    {
        builder.Entity<SupplierProfile>(entity =>
        {
            entity.ToTable("SupplierProfile", t => t.HasCheckConstraint(
                "CK_SupplierProfile_CategoryXor",
                "(CASE WHEN MaterialCategory IS NOT NULL THEN 1 ELSE 0 END)"
                + " + CASE WHEN IsOutsourcePiercing = 1 THEN 1 ELSE 0 END"
                + " + CASE WHEN IsOutsourceFinished = 1 THEN 1 ELSE 0 END = 1"));
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SupplierCode).IsRequired().HasMaxLength(6);
            entity.Property(e => e.SupplierFullName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.SupplierName).HasMaxLength(50);
            entity.HasIndex(e => e.SupplierCode).IsUnique().HasDatabaseName("UK_Supplier_Code");
            entity.Property(e => e.ContactPerson).HasMaxLength(50);
            entity.Property(e => e.ContactPhone).HasMaxLength(50);
            entity.Property(e => e.Address).HasMaxLength(500);
            entity.Property(e => e.MaterialCategory).HasConversion<string>().HasMaxLength(100);
            entity.Property(e => e.IsOutsourcePiercing).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.IsOutsourceFinished).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.IsActive).IsRequired().HasDefaultValue(true);
            entity.Property(e => e.Remark).HasMaxLength(500);
        });
    }
    private static void ConfigurePurchaseOrder(ModelBuilder builder)
    {
        builder.Entity<PurchaseOrder>(entity =>
        {
            entity.ToTable("PurchaseOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SupplierId).IsRequired();
            entity.Property(e => e.SupplierName).HasMaxLength(200);
            entity.Property(e => e.OrderDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(PurchaseOrderStatus.Open);
            entity.Property(e => e.IsForceCompleted).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.MaterialCategory).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.PlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.UnitWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Quantity);
            entity.Property(e => e.Weight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.PricingUnit).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TotalAmount).HasColumnType("decimal(18,2)");
            entity.Property(e => e.LastArrivalDate).HasColumnType("date");
            entity.Property(e => e.ReceivedQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ReceivedWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.SourceWorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.InputMultiple);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.HasIndex(e => e.OrderNo).IsUnique().HasDatabaseName("UK_PurchaseOrder_OrderNo");
            entity.HasIndex(e => e.SupplierId).HasDatabaseName("IX_PurchaseOrder_SupplierId");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_PurchaseOrder_Status");
            entity.HasIndex(e => e.SourceWorkOrderNo).HasDatabaseName("IX_PurchaseOrder_SourceWO");
            entity.HasIndex(e => e.RequiredDate).HasDatabaseName("IX_PurchaseOrder_RequiredDate");

            entity.HasOne<SupplierProfile>()
                .WithMany()
                .HasForeignKey(e => e.SupplierId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
    private static void ConfigureSubcontractOrder(ModelBuilder builder)
    {
        builder.Entity<SubcontractOrder>(entity =>
        {
            entity.ToTable("SubcontractOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SupplierId).IsRequired();
            entity.Property(e => e.SupplierName).HasMaxLength(200);
            entity.Property(e => e.OrderDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20).HasDefaultValue(SubcontractOrderStatus.Sent);
            entity.Property(e => e.IsForceCompleted).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.FurnaceNumber).HasMaxLength(50);
            entity.Property(e => e.ProcessType).IsRequired().HasMaxLength(30);
            entity.Property(e => e.OutMaterialCategory).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.OutPlantGrade).IsRequired().HasMaxLength(50);
            entity.Property(e => e.OutSpecification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.OutQuantity).IsRequired();
            entity.Property(e => e.OutWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.ReturnDeadline).HasColumnType("date");
            entity.Property(e => e.RequiredRecoveryRate).IsRequired().HasColumnType("decimal(5,1)").HasDefaultValue(96.5m);
            entity.Property(e => e.InQuantity);
            entity.Property(e => e.InWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.HasIndex(e => e.OrderNo).IsUnique().HasDatabaseName("UK_SubcontractOrder_OrderNo");
            entity.HasIndex(e => e.SupplierId).HasDatabaseName("IX_SubcontractOrder_SupplierId");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_SubcontractOrder_Status");

            entity.HasOne<SupplierProfile>()
                .WithMany()
                .HasForeignKey(e => e.SupplierId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasMany(e => e.ReturnItems)
                .WithOne(r => r.SubcontractOrder)
                .HasForeignKey(r => r.SubcontractOrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
    /// <summary>
    /// 委外制成品单（扁平单行）。出库/回收入库按 <c>SourceOrderNo</c> = <c>OrderNo</c> 关联，
    /// 实发量由出库记录现算，不落库。
    /// </summary>
    private static void ConfigureSubcontractFinishedOrder(ModelBuilder builder)
    {
        builder.Entity<SubcontractFinishedOrder>(entity =>
        {
            entity.ToTable("SubcontractFinishedOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SupplierId).IsRequired();
            entity.Property(e => e.SupplierName).HasMaxLength(200);
            entity.Property(e => e.OrderDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.WorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.OutMaterialForm).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.OutPlantGrade).HasMaxLength(50);
            entity.Property(e => e.OutSpecification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.OutQuantity).IsRequired();
            entity.Property(e => e.OutWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.OutManufacturingStatus).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.OutManufacturingStatusAppendix).HasMaxLength(200);
            entity.Property(e => e.ProcessContent).HasMaxLength(500);
            entity.Property(e => e.TargetSpecification).HasMaxLength(100);
            entity.Property(e => e.TargetManufacturingStatus).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.TargetManufacturingStatusAppendix).HasMaxLength(200);
            entity.Property(e => e.TargetQuantity).IsRequired();
            entity.Property(e => e.TargetWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredRecoveryRate).IsRequired().HasColumnType("decimal(5,1)");
            entity.Property(e => e.RequireRecoveryDate).HasColumnType("date");
            entity.Property(e => e.Status).IsRequired().HasConversion<string>().HasMaxLength(20)
                .HasDefaultValue(SubcontractOrderStatus.Sent).HasSentinel((SubcontractOrderStatus)(-1));
            entity.Property(e => e.PricingUnit).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.IsForceCompleted).HasDefaultValue(false);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.HasIndex(e => e.OrderNo).IsUnique().HasDatabaseName("UK_SubcontractFinishedOrder_OrderNo");
            entity.HasIndex(e => e.SupplierId).HasDatabaseName("IX_SubcontractFinishedOrder_SupplierId");
            entity.HasIndex(e => e.Status).HasDatabaseName("IX_SubcontractFinishedOrder_Status");

            entity.HasOne<SupplierProfile>()
                .WithMany()
                .HasForeignKey(e => e.SupplierId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }

    private static void ConfigureSubcontractReturnItem(ModelBuilder builder)
    {
        builder.Entity<SubcontractReturnItem>(entity =>
        {
            entity.ToTable("SubcontractReturnItem");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SubcontractOrderId).IsRequired();
            entity.Property(e => e.OrderNo).HasMaxLength(50);
            entity.Property(e => e.Sequence).IsRequired();
            entity.Property(e => e.MaterialCategory).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.ProcessSpecification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.UnitWeight).HasColumnType("decimal(18,4)");
            entity.Property(e => e.RequiredWeight).HasColumnType("decimal(18,4)");
            entity.Property(e => e.InputMultiple);
            entity.Property(e => e.ProcessStatusRemark).HasMaxLength(500);
            entity.Property(e => e.Remark).HasMaxLength(500);
            entity.Property(e => e.PricingUnit).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.ProcessUnitPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.ProcessTotalAmount).HasColumnType("decimal(18,2)");
            entity.Property(e => e.SourceWorkOrderNo).HasMaxLength(50);
            entity.Property(e => e.ReturnedQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.ReturnedWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.ProcessStatus).IsRequired().HasMaxLength(20).HasDefaultValue(SubcontractOrderStatus.Sent.ToString());
            entity.Property(e => e.IsForceCompleted).IsRequired().HasDefaultValue(false);
            entity.HasIndex(e => new { e.SubcontractOrderId, e.Sequence })
                .IsUnique()
                .HasDatabaseName("UK_ReturnItem_Seq");
            entity.HasIndex(e => e.SubcontractOrderId).HasDatabaseName("IX_ReturnItem_OrderId");
        });
    }

    /// <summary>
    /// 受托加工登记单（扁平单表，单号 + 项次）。不走工单；仓库联动/完成判定本期暂缓。
    /// </summary>
    private static void ConfigureEntrustedProcessingOrder(ModelBuilder builder)
    {
        builder.Entity<EntrustedProcessingOrder>(entity =>
        {
            entity.ToTable("EntrustedProcessingOrder");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Sequence).IsRequired();
            entity.Property(e => e.CustomerId).IsRequired();
            entity.Property(e => e.CustomerName).HasMaxLength(200);
            entity.Property(e => e.RegisterDate).IsRequired().HasColumnType("date");
            entity.Property(e => e.RequireDeliveryDate).HasColumnType("date");

            entity.Property(e => e.IncomingMaterialForm).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.IncomingStandardGrade).HasMaxLength(50);
            entity.Property(e => e.IncomingPlantGrade).HasMaxLength(50);
            entity.Property(e => e.IncomingSpecification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.IncomingQuantity).IsRequired();
            entity.Property(e => e.IncomingWeight).IsRequired().HasColumnType("decimal(18,3)");
            entity.Property(e => e.IncomingManufacturingStatus).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.IncomingManufacturingStatusAppendix).HasMaxLength(200);
            entity.Property(e => e.ProcessContent).HasMaxLength(500);

            entity.Property(e => e.DeliveryMaterialForm).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.DeliverySpecification).HasMaxLength(100);
            entity.Property(e => e.DeliveryManufacturingStatus).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.DeliveryManufacturingStatusAppendix).HasMaxLength(200);
            entity.Property(e => e.DeliveryQuantity);
            entity.Property(e => e.DeliveryWeight).HasColumnType("decimal(18,3)");
            entity.Property(e => e.RequiredDeliveryRate).IsRequired().HasColumnType("decimal(5,1)");

            entity.Property(e => e.PricingUnit).HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18,4)");

            entity.Property(e => e.IsForceCompleted).IsRequired().HasDefaultValue(false);
            entity.Property(e => e.Remark).HasMaxLength(500);

            entity.HasIndex(e => new { e.OrderNo, e.Sequence })
                .IsUnique()
                .HasDatabaseName("UK_EntrustedProcessing_OrderNo_Seq");
            entity.HasIndex(e => e.CustomerId).HasDatabaseName("IX_EntrustedProcessing_CustomerId");
            entity.HasIndex(e => e.RegisterDate).HasDatabaseName("IX_EntrustedProcessing_RegisterDate");

            entity.HasOne<CustomerProfile>()
                .WithMany()
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }

    private static void ConfigureEntrustedInventoryBatch(ModelBuilder builder)
    {
        builder.Entity<EntrustedInventoryBatch>(entity =>
        {
            entity.ToTable("EntrustedInventoryBatch");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.EntrustedBatchNo).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Stage).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.InboundType).HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.CustomerId).IsRequired();
            entity.Property(e => e.CustomerName).HasMaxLength(200);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Sequence).IsRequired();
            entity.Property(e => e.ProcessingBatchNo).HasMaxLength(50);
            entity.Property(e => e.PackagingNo).HasMaxLength(20);

            entity.Property(e => e.MaterialForm).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(e => e.StandardGrade).HasMaxLength(50);
            entity.Property(e => e.PlantGrade).HasMaxLength(50);
            entity.Property(e => e.Specification).IsRequired().HasMaxLength(100);
            entity.Property(e => e.ManufacturingStatus).HasConversion<string>().HasMaxLength(50);
            entity.Property(e => e.ManufacturingStatusAppendix).HasMaxLength(200);

            entity.Property(e => e.InitialQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.InitialWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.RemainingQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.RemainingWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);

            entity.Property(e => e.InboundDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 索引
            entity.HasIndex(e => e.EntrustedBatchNo).IsUnique().HasDatabaseName("UK_EntrustedInventoryBatch_No");
            entity.HasIndex(e => new { e.OrderNo, e.Sequence }).HasDatabaseName("IX_EntrustedInventoryBatch_OrderNo_Seq");
            entity.HasIndex(e => new { e.Stage, e.CustomerId }).HasDatabaseName("IX_EntrustedInventoryBatch_Stage_Customer");
            entity.HasIndex(e => e.ProcessingBatchNo).HasDatabaseName("IX_EntrustedInventoryBatch_ProcessingBatchNo");

            entity.HasOne<CustomerProfile>()
                .WithMany()
                .HasForeignKey(e => e.CustomerId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }

    private static void ConfigureEntrustedOutboundRecord(ModelBuilder builder)
    {
        builder.Entity<EntrustedOutboundRecord>(entity =>
        {
            entity.ToTable("EntrustedOutboundRecord");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.EntrustedInventoryBatchId).IsRequired();
            entity.Property(e => e.OutboundType).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(e => e.OrderNo).IsRequired().HasMaxLength(20);
            entity.Property(e => e.OutboundQuantity).IsRequired().HasDefaultValue(0);
            entity.Property(e => e.OutboundWeight).IsRequired().HasColumnType("decimal(18,3)").HasDefaultValue(0m);
            entity.Property(e => e.OutboundDate).IsRequired().HasColumnType("datetime2");
            entity.Property(e => e.OperatorName).HasMaxLength(100);
            entity.Property(e => e.Remark).HasMaxLength(500);

            // 索引
            entity.HasIndex(e => e.EntrustedInventoryBatchId).HasDatabaseName("IX_EntrustedOutboundRecord_BatchId");
            entity.HasIndex(e => e.OutboundDate).HasDatabaseName("IX_EntrustedOutboundRecord_OutboundDate");

            entity.HasOne(e => e.EntrustedInventoryBatch)
                .WithMany(b => b.OutboundRecords)
                .HasForeignKey(e => e.EntrustedInventoryBatchId)
                .OnDelete(DeleteBehavior.NoAction);
        });
    }
}
