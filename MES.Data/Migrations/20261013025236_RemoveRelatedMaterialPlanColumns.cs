using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveRelatedMaterialPlanColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WOLS_OrderMaterialPlanStatus",
                table: "WorkOrderListSummary");

            migrationBuilder.DropIndex(
                name: "IX_WOLS_RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "OrderMaterialPlanStatus",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "RelatedMaterialPlanRate",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.RenameColumn(
                name: "RelatedMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                newName: "MaterialPlanRate");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "MaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                newName: "RelatedMaterialPlanRate");

            migrationBuilder.AddColumn<int>(
                name: "OrderMaterialPlanStatus",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "RelatedMaterialPlanRate",
                table: "WorkOrderListSummary",
                type: "decimal(7,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_WOLS_OrderMaterialPlanStatus",
                table: "WorkOrderListSummary",
                column: "OrderMaterialPlanStatus");

            migrationBuilder.CreateIndex(
                name: "IX_WOLS_RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary",
                column: "RelatedMaterialPlanStatus");
        }
    }
}
