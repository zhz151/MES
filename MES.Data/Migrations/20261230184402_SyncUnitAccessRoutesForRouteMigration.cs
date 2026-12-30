using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-12-31 路由迁移同步单位授权白名单（纯数据 · 幂等）：
    /// ① 对外加工列表叶子路由改名 /orders/entrusted-processing → /entrusted-processing；
    /// ② 仓库首页 /warehouse 由「额外路由（锚定任一仓库叶子）」升为菜单叶子，
    ///    已授权任一仓库页面（含 /warehouse/ 前缀路由）的单位配置补勾该叶子，避免升级后无法打开仓库首页。
    /// </summary>
    public partial class SyncUnitAccessRoutesForRouteMigration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = REPLACE(AllowedRoutes, N'/orders/entrusted-processing', N'/entrusted-processing')
WHERE AllowedRoutes LIKE N'%/orders/entrusted-processing%';");

            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/warehouse'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') LIKE N'%,/warehouse/%'
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/warehouse,%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = SUBSTRING(
    REPLACE(N',' + AllowedRoutes + N',', N',/warehouse,', N','),
    2, LEN(REPLACE(N',' + AllowedRoutes + N',', N',/warehouse,', N',')) - 2)
WHERE (N',' + AllowedRoutes + N',') LIKE N'%,/warehouse,%';");

            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = SUBSTRING(
    REPLACE(N',' + AllowedRoutes + N',', N',/entrusted-processing,', N',/orders/entrusted-processing,'),
    2, LEN(REPLACE(N',' + AllowedRoutes + N',', N',/entrusted-processing,', N',/orders/entrusted-processing,')) - 2)
WHERE (N',' + AllowedRoutes + N',') LIKE N'%,/entrusted-processing,%';");
        }
    }
}
