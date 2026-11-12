using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveProductionBatchWorkOrderMerge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductionBatchWorkOrder");

            migrationBuilder.DropColumn(
                name: "IsMergedWorkOrder",
                table: "ProductionBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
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
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsRepresentative = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    SnapshotDeliveryDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SnapshotEndCustomer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SnapshotOrderItemIds = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SnapshotPlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotSalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotSalesman = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotSignDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SnapshotSpecification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SnapshotStandardCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SnapshotTotalQuantity = table.Column<int>(type: "int", nullable: true),
                    SnapshotTotalWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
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
        }
    }
}
