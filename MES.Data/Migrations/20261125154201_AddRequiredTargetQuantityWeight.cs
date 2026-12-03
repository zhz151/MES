using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRequiredTargetQuantityWeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 存量回填（唯一历史行：目标支数 520 / 目标重量 3620kg），须先于 SET NOT NULL 执行
            migrationBuilder.Sql(
                "UPDATE [SubcontractFinishedOrder] SET [TargetQuantity] = 520, [TargetWeight] = 3620 " +
                "WHERE [TargetQuantity] IS NULL OR [TargetWeight] IS NULL;");

            migrationBuilder.AlterColumn<decimal>(
                name: "TargetWeight",
                table: "SubcontractFinishedOrder",
                type: "decimal(18,3)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TargetQuantity",
                table: "SubcontractFinishedOrder",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "TargetWeight",
                table: "SubcontractFinishedOrder",
                type: "decimal(18,3)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,3)");

            migrationBuilder.AlterColumn<int>(
                name: "TargetQuantity",
                table: "SubcontractFinishedOrder",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");
        }
    }
}
