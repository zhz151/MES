using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameMainNoBusinessFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "MainNoMaxStandardCycle",
                table: "WorkOrderListSummary",
                newName: "WorkOrderMaxStandardCycle");

            migrationBuilder.RenameColumn(
                name: "MainNoMaterialPlanStatus",
                table: "WorkOrderListSummary",
                newName: "RelatedMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "MainNoMaterialPlanRate",
                table: "WorkOrderListSummary",
                newName: "RelatedMaterialPlanRate");

            migrationBuilder.RenameIndex(
                name: "IX_WOLS_MainNoMaterialPlanStatus",
                table: "WorkOrderListSummary",
                newName: "IX_WOLS_RelatedMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "ReworkMainNoStatus",
                table: "WorkOrderExecutionSummary",
                newName: "ReworkStatus");

            migrationBuilder.RenameColumn(
                name: "MainNoPlanExecutionStatus",
                table: "WorkOrderExecutionSummary",
                newName: "MaterialPlanExecutionStatus");

            migrationBuilder.RenameColumn(
                name: "MainNoMaterialPlanStatus",
                table: "WorkOrderExecutionSummary",
                newName: "RelatedMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "MainNoMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                newName: "RelatedMaterialPlanRate");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "WorkOrderMaxStandardCycle",
                table: "WorkOrderListSummary",
                newName: "MainNoMaxStandardCycle");

            migrationBuilder.RenameColumn(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary",
                newName: "MainNoMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "RelatedMaterialPlanRate",
                table: "WorkOrderListSummary",
                newName: "MainNoMaterialPlanRate");

            migrationBuilder.RenameIndex(
                name: "IX_WOLS_RelatedMaterialPlanStatus",
                table: "WorkOrderListSummary",
                newName: "IX_WOLS_MainNoMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "ReworkStatus",
                table: "WorkOrderExecutionSummary",
                newName: "ReworkMainNoStatus");

            migrationBuilder.RenameColumn(
                name: "RelatedMaterialPlanStatus",
                table: "WorkOrderExecutionSummary",
                newName: "MainNoMaterialPlanStatus");

            migrationBuilder.RenameColumn(
                name: "RelatedMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                newName: "MainNoMaterialPlanRate");

            migrationBuilder.RenameColumn(
                name: "MaterialPlanExecutionStatus",
                table: "WorkOrderExecutionSummary",
                newName: "MainNoPlanExecutionStatus");
        }
    }
}
