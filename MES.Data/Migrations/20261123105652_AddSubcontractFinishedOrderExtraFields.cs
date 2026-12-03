using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractFinishedOrderExtraFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsForceCompleted",
                table: "SubcontractFinishedOrder",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OutManufacturingStatus",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutManufacturingStatusAppendix",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetManufacturingStatus",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetManufacturingStatusAppendix",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetSpecification",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsForceCompleted",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "OutManufacturingStatus",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "OutManufacturingStatusAppendix",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "TargetManufacturingStatus",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "TargetManufacturingStatusAppendix",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "TargetSpecification",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "SubcontractFinishedOrder");
        }
    }
}
