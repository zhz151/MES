using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ColdRollFourthDimToProductStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_CRSS_Dimensions",
                table: "ColdRollSpecSchedule");

            migrationBuilder.DropIndex(
                name: "UK_CRC_Dimensions",
                table: "ColdRollCapacity");

            // 先加可空列，回填旧 IsFinished 语义（true=成品 / false=在制），再删除旧列，避免数据丢失
            migrationBuilder.AddColumn<string>(
                name: "ProductStatus",
                table: "ColdRollSpecSchedule",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductStatus",
                table: "ColdRollCapacity",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE ColdRollSpecSchedule SET ProductStatus = CASE WHEN IsFinished = 1 THEN 'Finished' ELSE 'InProgress' END;");
            migrationBuilder.Sql(
                "UPDATE ColdRollCapacity SET ProductStatus = CASE WHEN IsFinished = 1 THEN 'Finished' ELSE 'InProgress' END;");

            migrationBuilder.DropColumn(
                name: "IsFinished",
                table: "ColdRollSpecSchedule");

            migrationBuilder.DropColumn(
                name: "IsFinished",
                table: "ColdRollCapacity");

            migrationBuilder.AlterColumn<string>(
                name: "ProductStatus",
                table: "ColdRollSpecSchedule",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "InProgress",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ProductStatus",
                table: "ColdRollCapacity",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "InProgress",
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_CRSS_Dimensions",
                table: "ColdRollSpecSchedule",
                columns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "ProductStatus" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_CRC_Dimensions",
                table: "ColdRollCapacity",
                columns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "ProductStatus" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_CRSS_Dimensions",
                table: "ColdRollSpecSchedule");

            migrationBuilder.DropIndex(
                name: "UK_CRC_Dimensions",
                table: "ColdRollCapacity");

            migrationBuilder.AddColumn<bool>(
                name: "IsFinished",
                table: "ColdRollSpecSchedule",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFinished",
                table: "ColdRollCapacity",
                type: "bit",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE ColdRollSpecSchedule SET IsFinished = CASE WHEN ProductStatus = 'Finished' THEN 1 ELSE 0 END;");
            migrationBuilder.Sql(
                "UPDATE ColdRollCapacity SET IsFinished = CASE WHEN ProductStatus = 'Finished' THEN 1 ELSE 0 END;");

            migrationBuilder.DropColumn(
                name: "ProductStatus",
                table: "ColdRollSpecSchedule");

            migrationBuilder.DropColumn(
                name: "ProductStatus",
                table: "ColdRollCapacity");

            migrationBuilder.AlterColumn<bool>(
                name: "IsFinished",
                table: "ColdRollSpecSchedule",
                type: "bit",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "bit",
                oldNullable: true);

            migrationBuilder.AlterColumn<bool>(
                name: "IsFinished",
                table: "ColdRollCapacity",
                type: "bit",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "bit",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_CRSS_Dimensions",
                table: "ColdRollSpecSchedule",
                columns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "IsFinished" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_CRC_Dimensions",
                table: "ColdRollCapacity",
                columns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "IsFinished" },
                unique: true);
        }
    }
}
