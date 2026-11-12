using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanProcessGroupInspectionItemSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Dimension",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EddyCurrent",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Endoscopy",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HydrostaticPressure",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PMIInspection",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PortColoring",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ultrasonic",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnderwaterPneumatic",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Dimension",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EddyCurrent",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Endoscopy",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HydrostaticPressure",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PMIInspection",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PortColoring",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ultrasonic",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnderwaterPneumatic",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Dimension",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EddyCurrent",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Endoscopy",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HydrostaticPressure",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PMIInspection",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PortColoring",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ultrasonic",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnderwaterPneumatic",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Dimension",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EddyCurrent",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Endoscopy",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HydrostaticPressure",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PMIInspection",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PortColoring",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ultrasonic",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnderwaterPneumatic",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HydrostaticPressure",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PMIInspection",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Ultrasonic",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "UnderwaterPneumatic",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HydrostaticPressure",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PMIInspection",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Ultrasonic",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "UnderwaterPneumatic",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HydrostaticPressure",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PMIInspection",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Ultrasonic",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "UnderwaterPneumatic",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "HydrostaticPressure",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PMIInspection",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "Ultrasonic",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "UnderwaterPneumatic",
                table: "InProcessReworkPlanProcessGroup");
        }
    }
}
