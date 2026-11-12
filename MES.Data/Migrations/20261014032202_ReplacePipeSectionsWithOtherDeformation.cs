using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReplacePipeSectionsWithOtherDeformation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeBending",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.RenameColumn(
                name: "PipeFinning",
                table: "SemiPlanProcessGroup",
                newName: "OtherDeformation");

            migrationBuilder.RenameColumn(
                name: "PipeFinning",
                table: "ProcessGroup",
                newName: "OtherDeformation");

            migrationBuilder.RenameColumn(
                name: "PipeFinning",
                table: "PiercingPlanProcessGroup",
                newName: "OtherDeformation");

            migrationBuilder.RenameColumn(
                name: "PipeFinning",
                table: "InventoryPlanProcessGroup",
                newName: "OtherDeformation");

            migrationBuilder.RenameColumn(
                name: "PipeFinning",
                table: "InProcessReworkPlanProcessGroup",
                newName: "OtherDeformation");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "OtherDeformation",
                table: "SemiPlanProcessGroup",
                newName: "PipeFinning");

            migrationBuilder.RenameColumn(
                name: "OtherDeformation",
                table: "ProcessGroup",
                newName: "PipeFinning");

            migrationBuilder.RenameColumn(
                name: "OtherDeformation",
                table: "PiercingPlanProcessGroup",
                newName: "PipeFinning");

            migrationBuilder.RenameColumn(
                name: "OtherDeformation",
                table: "InventoryPlanProcessGroup",
                newName: "PipeFinning");

            migrationBuilder.RenameColumn(
                name: "OtherDeformation",
                table: "InProcessReworkPlanProcessGroup",
                newName: "PipeFinning");

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeBending",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);
        }
    }
}
