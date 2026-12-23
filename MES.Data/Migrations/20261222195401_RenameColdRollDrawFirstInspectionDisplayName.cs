using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameColdRollDrawFirstInspectionDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-23：中文显示名「冷轧拔首检」更名为「轧拉首检」（即冷轧/冷拔首检）。
            // 仅改显示名，实体/表/路由/API/枚举值不动；存量数据同步（幂等）。
            migrationBuilder.Sql(@"
UPDATE Workstations
SET Name = N'轧拉首检'
WHERE ReportType = 'ColdRollDrawFirstInspection'
  AND Name = N'冷轧拔首检';

UPDATE EnumDisplayDefinitions
SET DisplayName = N'轧拉首检',
    Remark = N'报工模板类型：轧拉首检'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'ColdRollDrawFirstInspection'
  AND (DisplayName <> N'轧拉首检' OR Remark <> N'报工模板类型：轧拉首检');

UPDATE EnumDisplayDefinitions
SET Remark = REPLACE(Remark, N'冷轧拔首检', N'轧拉首检')
WHERE EnumKey = 'FirstInspectionItemResult'
  AND Remark LIKE N'%冷轧拔首检%';

UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'冷轧拔首检', N'轧拉首检')
WHERE Title LIKE N'%冷轧拔首检%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE Workstations
SET Name = N'冷轧拔首检'
WHERE ReportType = 'ColdRollDrawFirstInspection'
  AND Name = N'轧拉首检';

UPDATE EnumDisplayDefinitions
SET DisplayName = N'冷轧拔首检',
    Remark = N'报工模板类型：冷轧拔首检'
WHERE EnumKey = 'ReportTemplateType'
  AND Value = 'ColdRollDrawFirstInspection'
  AND (DisplayName <> N'冷轧拔首检' OR Remark <> N'报工模板类型：冷轧拔首检');

UPDATE EnumDisplayDefinitions
SET Remark = REPLACE(Remark, N'轧拉首检', N'冷轧拔首检')
WHERE EnumKey = 'FirstInspectionItemResult'
  AND Remark LIKE N'%轧拉首检%';

UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'轧拉首检', N'冷轧拔首检')
WHERE Title LIKE N'%轧拉首检%';");
        }
    }
}
