using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInnerDieSpecAndHeatTreatmentToProcessGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentSoak",
                table: "SemiPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentTemp",
                table: "SemiPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InnerDieSpec",
                table: "SemiPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentSoak",
                table: "ProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentTemp",
                table: "ProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InnerDieSpec",
                table: "ProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentSoak",
                table: "PiercingPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentTemp",
                table: "PiercingPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InnerDieSpec",
                table: "PiercingPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentSoak",
                table: "InventoryPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentTemp",
                table: "InventoryPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InnerDieSpec",
                table: "InventoryPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentSoak",
                table: "InProcessReworkPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeatTreatmentTemp",
                table: "InProcessReworkPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InnerDieSpec",
                table: "InProcessReworkPlanProcessGroup",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HeatTreatmentSoak",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentTemp",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "InnerDieSpec",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentSoak",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentTemp",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "InnerDieSpec",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentSoak",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentTemp",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "InnerDieSpec",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentSoak",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentTemp",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "InnerDieSpec",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentSoak",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HeatTreatmentTemp",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "InnerDieSpec",
                table: "InProcessReworkPlanProcessGroup");
        }
    }
}
