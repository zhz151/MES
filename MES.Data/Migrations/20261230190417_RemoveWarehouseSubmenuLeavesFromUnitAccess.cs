using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-12-31：仓库管理菜单仅保留「仓库首页」「物料进出存报表」两个叶子（各库入口交给首页卡片），
    /// 清理单位授权白名单 AllowedRoutes 中已不再可配置的 8 个仓库子叶子路由（/warehouse/roundbar 等）。
    /// 纯数据、幂等、无 DDL。
    /// </summary>
    public partial class RemoveWarehouseSubmenuLeavesFromUnitAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(t.s, 2, LEN(t.s) - 2), N'')
FROM UnitAccessConfigs u
JOIN (
    SELECT Id,
        s = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
                N',' + AllowedRoutes + N',',
                N',/warehouse/roundbar,', N','),
            N',/warehouse/raw,', N','),
            N',/warehouse/semi,', N','),
            N',/warehouse/wip,', N','),
            N',/warehouse/external_fg,', N','),
            N',/warehouse/fg,', N','),
            N',/warehouse/fg_stock,', N','),
            N',/warehouse/defect,', N',')
    FROM UnitAccessConfigs
    WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
) t ON u.Id = t.Id;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚：为已勾选仓库首页（/warehouse）的单位补回 8 个旧仓库子叶子路由
            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = u.AllowedRoutes + N',/warehouse/roundbar,/warehouse/raw,/warehouse/semi,/warehouse/wip,/warehouse/external_fg,/warehouse/fg,/warehouse/fg_stock,/warehouse/defect'
FROM UnitAccessConfigs u
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0
  AND (N',' + u.AllowedRoutes + N',') LIKE N'%,/warehouse,%'
  AND (N',' + u.AllowedRoutes + N',') NOT LIKE N'%,/warehouse/fg,%';");
        }
    }
}
