using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomSectionsToProcessGroupTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Chamfering",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColdDraw",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColorMark",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Cut2",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Printing",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Chamfering",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColdDraw",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColorMark",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Cut2",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Printing",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Chamfering",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColdDraw",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColorMark",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Cut2",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Printing",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Chamfering",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColdDraw",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColorMark",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Cut2",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Printing",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Chamfering",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColdDraw",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ColorMark",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Cut2",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Printing",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Chamfering",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColdDraw",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Cut2",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Printing",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Chamfering",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColdDraw",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "Cut2",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "Printing",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "Chamfering",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColdDraw",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Cut2",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Printing",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Chamfering",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColdDraw",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Cut2",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Printing",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Chamfering",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColdDraw",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Cut2",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Printing",
                table: "InProcessReworkPlanProcessGroup");
        }
    }
}
