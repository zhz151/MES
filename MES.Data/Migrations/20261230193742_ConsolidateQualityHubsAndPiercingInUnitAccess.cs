using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-12-31：质量管理两个三级子组改为卡片首页叶子（仿仓库首页）、圆棒穿孔拍平为二级叶子 →
    /// 同步收敛单位授权白名单 AllowedRoutes：
    /// ① 理化检测 9 个旧叶子（/quality/chemical-analysis 等）→ 收为 hub 叶子 /quality/physical-chemical-test；
    /// ② 巡检与自检 3 个旧叶子（/quality/inspection-patrol 等）→ 收为 hub 叶子 /quality/patrol-and-self-inspection；
    /// ③ 子项查询（/subcontract-return-items）并入圆棒穿孔叶子 /subcontract-orders（该路由改为页头图标入口）。
    /// 纯数据、幂等、无 DDL。
    /// </summary>
    public partial class ConsolidateQualityHubsAndPiercingInUnitAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ① 理化检测：含任一旧理化叶子 → 补 hub 叶子（缺失时）
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/quality/physical-chemical-test'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/quality/physical-chemical-test,%'
  AND (
        (N',' + AllowedRoutes + N',') LIKE N'%,/quality/chemical-analysis,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/hardness-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/grain-size-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/pitting-corrosion-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/intergranular-corrosion-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/tensile-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/metallographic-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/flattening-test,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/flaring-test,%'
  );");

            // ① 理化检测：移除 9 个旧叶子
            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(x.s, 2, CASE WHEN LEN(x.s) > 2 THEN LEN(x.s) - 2 ELSE 0 END), N'')
FROM UnitAccessConfigs u
CROSS APPLY (SELECT N',' + u.AllowedRoutes + N',' AS s) a
CROSS APPLY (SELECT REPLACE(a.s, N',/quality/chemical-analysis,', N',') AS s) r1
CROSS APPLY (SELECT REPLACE(r1.s, N',/quality/hardness-test,', N',') AS s) r2
CROSS APPLY (SELECT REPLACE(r2.s, N',/quality/grain-size-test,', N',') AS s) r3
CROSS APPLY (SELECT REPLACE(r3.s, N',/quality/pitting-corrosion-test,', N',') AS s) r4
CROSS APPLY (SELECT REPLACE(r4.s, N',/quality/intergranular-corrosion-test,', N',') AS s) r5
CROSS APPLY (SELECT REPLACE(r5.s, N',/quality/tensile-test,', N',') AS s) r6
CROSS APPLY (SELECT REPLACE(r6.s, N',/quality/metallographic-test,', N',') AS s) r7
CROSS APPLY (SELECT REPLACE(r7.s, N',/quality/flattening-test,', N',') AS s) r8
CROSS APPLY (SELECT REPLACE(r8.s, N',/quality/flaring-test,', N',') AS s) x
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0;");

            // ② 巡检与自检：含任一旧叶子 → 补 hub 叶子（缺失时）
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/quality/patrol-and-self-inspection'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/quality/patrol-and-self-inspection,%'
  AND (
        (N',' + AllowedRoutes + N',') LIKE N'%,/quality/inspection-patrol,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/cold-roll-draw-first-inspection,%'
     OR (N',' + AllowedRoutes + N',') LIKE N'%,/quality/nonconforming-feedback,%'
  );");

            // ② 巡检与自检：移除 3 个旧叶子
            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(x.s, 2, CASE WHEN LEN(x.s) > 2 THEN LEN(x.s) - 2 ELSE 0 END), N'')
FROM UnitAccessConfigs u
CROSS APPLY (SELECT N',' + u.AllowedRoutes + N',' AS s) a
CROSS APPLY (SELECT REPLACE(a.s, N',/quality/inspection-patrol,', N',') AS s) r1
CROSS APPLY (SELECT REPLACE(r1.s, N',/quality/cold-roll-draw-first-inspection,', N',') AS s) r2
CROSS APPLY (SELECT REPLACE(r2.s, N',/quality/nonconforming-feedback,', N',') AS s) x
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0;");

            // ③ 子项查询：含旧路由 → 补圆棒穿孔叶子（缺失时）
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/subcontract-orders'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/subcontract-orders,%'
  AND (N',' + AllowedRoutes + N',') LIKE N'%,/subcontract-return-items,%';");

            // ③ 子项查询：移除旧路由
            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(x.s, 2, CASE WHEN LEN(x.s) > 2 THEN LEN(x.s) - 2 ELSE 0 END), N'')
FROM UnitAccessConfigs u
CROSS APPLY (SELECT N',' + u.AllowedRoutes + N',' AS s) a
CROSS APPLY (SELECT REPLACE(a.s, N',/subcontract-return-items,', N',') AS s) x
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚①：含理化检测 hub 叶子 → 补回 9 个旧叶子
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/quality/chemical-analysis,/quality/hardness-test,/quality/grain-size-test,/quality/pitting-corrosion-test,/quality/intergranular-corrosion-test,/quality/tensile-test,/quality/metallographic-test,/quality/flattening-test,/quality/flaring-test'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') LIKE N'%,/quality/physical-chemical-test,%'
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/quality/chemical-analysis,%';");

            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(x.s, 2, CASE WHEN LEN(x.s) > 2 THEN LEN(x.s) - 2 ELSE 0 END), N'')
FROM UnitAccessConfigs u
CROSS APPLY (SELECT N',' + u.AllowedRoutes + N',' AS s) a
CROSS APPLY (SELECT REPLACE(a.s, N',/quality/physical-chemical-test,', N',') AS s) x
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0;");

            // 回滚②：含巡检与自检 hub 叶子 → 补回 3 个旧叶子
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/quality/inspection-patrol,/quality/cold-roll-draw-first-inspection,/quality/nonconforming-feedback'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') LIKE N'%,/quality/patrol-and-self-inspection,%'
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/quality/inspection-patrol,%';");

            migrationBuilder.Sql(@"
UPDATE u
SET AllowedRoutes = NULLIF(SUBSTRING(x.s, 2, CASE WHEN LEN(x.s) > 2 THEN LEN(x.s) - 2 ELSE 0 END), N'')
FROM UnitAccessConfigs u
CROSS APPLY (SELECT N',' + u.AllowedRoutes + N',' AS s) a
CROSS APPLY (SELECT REPLACE(a.s, N',/quality/patrol-and-self-inspection,', N',') AS s) x
WHERE u.AllowedRoutes IS NOT NULL AND LEN(u.AllowedRoutes) > 0;");

            // 回滚③：含圆棒穿孔叶子 → 补回子项查询旧路由（仅当缺失）
            migrationBuilder.Sql(@"
UPDATE UnitAccessConfigs
SET AllowedRoutes = AllowedRoutes + N',/subcontract-return-items'
WHERE AllowedRoutes IS NOT NULL AND LEN(AllowedRoutes) > 0
  AND (N',' + AllowedRoutes + N',') LIKE N'%,/subcontract-orders,%'
  AND (N',' + AllowedRoutes + N',') NOT LIKE N'%,/subcontract-return-items,%';");
        }
    }
}
