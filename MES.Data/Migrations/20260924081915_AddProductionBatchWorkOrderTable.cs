using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchWorkOrderTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsMergedWorkOrder",
                table: "ProductionBatch",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ProductionBatchWorkOrder",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsRepresentative = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    SnapshotSalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotProductionMainNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotProductionSubNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotOrderItemIds = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SnapshotSalesman = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotEndCustomer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SnapshotSignDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SnapshotDeliveryDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SnapshotPlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotSpecification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SnapshotStandardCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotTotalQuantity = table.Column<int>(type: "int", nullable: true),
                    SnapshotTotalWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionBatchWorkOrder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductionBatchWorkOrder_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PBWO_ProductionBatchId",
                table: "ProductionBatchWorkOrder",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_PBWO_WorkOrderNo",
                table: "ProductionBatchWorkOrder",
                column: "WorkOrderNo");

            migrationBuilder.CreateIndex(
                name: "UK_PBWO_ProductionBatch_WorkOrder",
                table: "ProductionBatchWorkOrder",
                columns: new[] { "ProductionBatchId", "WorkOrderNo" },
                unique: true);

            // 存量回填：为每条已关联正式工单的生产批次补 1 条关联工单（代表工单、顺序 1）
            // 快照直接取主表工单冗余列（无需 JOIN WorkOrder——主表冗余列本就是从工单复制的，
            // 且能覆盖工单已被删除的历史批次）。跳过 NULL / 空串 / 「非工单」哨兵。
            // 幂等：NOT EXISTS 守卫，重复执行不产生重复行。IsMergedWorkOrder 保持默认 0。
            migrationBuilder.Sql(@"
INSERT INTO ProductionBatchWorkOrder
    (ProductionBatchId, WorkOrderNo, IsRepresentative, SortOrder,
     SnapshotSalesOrderNo, SnapshotProductionMainNo, SnapshotProductionSubNo,
     SnapshotOrderItemIds, SnapshotSalesman, SnapshotEndCustomer,
     SnapshotSignDate, SnapshotDeliveryDate, SnapshotPlantGrade,
     SnapshotSpecification, SnapshotStandardCode,
     SnapshotTotalQuantity, SnapshotTotalWeight,
     CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT b.Id, b.WorkOrderNo, 1, 1,
       b.SalesOrderNo, b.ProductionMainNo, b.ProductionSubNo,
       b.OrderItemIds, b.Salesman, b.EndCustomer,
       b.SignDate, b.DeliveryDate, b.PlantGrade,
       b.Specification, b.StandardCode,
       b.TotalQuantity, b.TotalWeight,
       SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system'
FROM ProductionBatch b
WHERE b.WorkOrderNo IS NOT NULL
  AND b.WorkOrderNo <> N''
  AND b.WorkOrderNo <> N'非工单'
  AND NOT EXISTS (SELECT 1 FROM ProductionBatchWorkOrder w WHERE w.ProductionBatchId = b.Id);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductionBatchWorkOrder");

            migrationBuilder.DropColumn(
                name: "IsMergedWorkOrder",
                table: "ProductionBatch");
        }
    }
}
