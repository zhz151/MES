using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropOrphanFinishedPlanProcessGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 孤儿表：无对应实体、无任何代码引用、0 行数据（2026-11-05 核查），
            // 且断切倍率改造时未被纳入 3 表迁移（仍为 nvarchar），直接删除。
            migrationBuilder.Sql("IF OBJECT_ID('dbo.FinishedPlanProcessGroup', 'U') IS NOT NULL DROP TABLE dbo.FinishedPlanProcessGroup;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 不可逆：该表已无实体定义与数据，无法还原；如需恢复请从备份（.bak）还原。
        }
    }
}
