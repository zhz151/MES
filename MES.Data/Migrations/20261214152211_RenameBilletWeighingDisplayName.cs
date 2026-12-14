using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameBilletWeighingDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-14：「坯料称重」中文显示名更名为「轧拉坯称重」（定义为变形工段前的称重）。
            // 仅改显示名，实体/表/路由/API 不动；存量数据同步（幂等）。
            migrationBuilder.Sql(@"
UPDATE Workstations
SET Name = N'轧拉坯称重'
WHERE ReportType = 'BilletWeighing'
  AND Name = N'坯料称重';

UPDATE EnumDisplayDefinitions
SET DisplayName = N'轧拉坯称重'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'BilletWeighing'
  AND DisplayName <> N'轧拉坯称重';

UPDATE ConfigParameters
SET Remark = REPLACE(Remark, N'坯料称重', N'轧拉坯称重')
WHERE Remark LIKE N'%坯料称重%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE Workstations
SET Name = N'坯料称重'
WHERE ReportType = 'BilletWeighing'
  AND Name = N'轧拉坯称重';

UPDATE EnumDisplayDefinitions
SET DisplayName = N'坯料称重'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'BilletWeighing'
  AND DisplayName <> N'坯料称重';

UPDATE ConfigParameters
SET Remark = REPLACE(Remark, N'轧拉坯称重', N'坯料称重')
WHERE Remark LIKE N'%轧拉坯称重%';");
        }
    }
}
