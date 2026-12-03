using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInventoryPlanAndDeliveryStateColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryPlan");

            migrationBuilder.DropColumn(
                name: "DeliveryState",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "DeliveryStateAppendix",
                table: "InventoryBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryState",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryStateAppendix",
                table: "InventoryBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InventoryPlan",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    InputMultiple = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    InventoryBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LocationArea = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LocationRack = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MaterialType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PlanDate = table.Column<DateTime>(type: "date", nullable: false),
                    PlanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Planned"),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RequiredDate = table.Column<DateTime>(type: "date", nullable: true),
                    ReworkType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    StandardCycle = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UsedQuantity = table.Column<int>(type: "int", nullable: true),
                    UsedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    WorkOrderId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryPlan", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryPlan_InventoryBatchNo",
                table: "InventoryPlan",
                column: "InventoryBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryPlan_PlanStatus",
                table: "InventoryPlan",
                column: "PlanStatus");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryPlan_WorkOrderId",
                table: "InventoryPlan",
                column: "WorkOrderId");
        }
    }
}
