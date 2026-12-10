using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class EquipmentMultiValueAndRealtimeStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 存量脏数据清洗：关联工段原存中文设备名「高速轧机 / 30轧机」，统一归一为英文学段 Key「冷轧」
            migrationBuilder.Sql(@"
UPDATE Equipment SET RelatedSection = N'ColdRolling'
WHERE RelatedSection IN (N'高速轧机', N'30轧机');");

            migrationBuilder.DropColumn(
                name: "CurrentInspectionStartDate",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "CurrentMaintStartDate",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "InspectionStatus",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "MaintStatus",
                table: "Equipment");

            migrationBuilder.AlterColumn<string>(
                name: "RelatedSection",
                table: "Equipment",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RelatedProcessKey",
                table: "Equipment",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "RelatedSection",
                table: "Equipment",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(400)",
                oldMaxLength: 400,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RelatedProcessKey",
                table: "Equipment",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CurrentInspectionStartDate",
                table: "Equipment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CurrentMaintStartDate",
                table: "Equipment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionStatus",
                table: "Equipment",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "NotApplicable");

            migrationBuilder.AddColumn<string>(
                name: "MaintStatus",
                table: "Equipment",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "NotApplicable");
        }
    }
}
