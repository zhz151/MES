using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenamePicklingInOutDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-14：报工模板类型 PicklingInOut 中文显示名「入缸完工」→「入缸出缸」。
            // 枚举显示走 EnumDisplayDefinitions 配置表优先、EnumHelper 静态注册兜底，
            // 只改代码兜底名对已有配置行的环境不生效 → 必须同步存量行（幂等）。
            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions
SET DisplayName = N'入缸出缸'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'PicklingInOut'
  AND DisplayName <> N'入缸出缸';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions
SET DisplayName = N'入缸完工'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'PicklingInOut'
  AND DisplayName <> N'入缸完工';");
        }
    }
}
