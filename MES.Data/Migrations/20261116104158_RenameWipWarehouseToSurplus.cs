using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameWipWarehouseToSurplus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 纯数据迁移：仓库档案 WIP 行中文名「在制品库」→「余料库」（Code 保持 WIP 不变）
            migrationBuilder.Sql(
                "UPDATE [Warehouse] SET [Name] = N'余料库', [Remark] = N'切割余料存放' WHERE [Code] = N'WIP';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE [Warehouse] SET [Name] = N'在制品库', [Remark] = N'在制品/半成品存放' WHERE [Code] = N'WIP';");
        }
    }
}
