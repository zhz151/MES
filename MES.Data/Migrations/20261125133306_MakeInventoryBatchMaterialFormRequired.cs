using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class MakeInventoryBatchMaterialFormRequired : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 防御：存量若存在空形态（实测为 0 行）先补粗管形态，避免 ALTER NOT NULL 失败。
            migrationBuilder.Sql("UPDATE [InventoryBatch] SET [MaterialForm] = 'RoughTube' WHERE [MaterialForm] IS NULL;");

            // 不设数据库默认值：写入侧始终显式赋形态，避免新增列后遗忘默认值误导。
            migrationBuilder.AlterColumn<string>(
                name: "MaterialForm",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: null,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "MaterialForm",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);
        }
    }
}
