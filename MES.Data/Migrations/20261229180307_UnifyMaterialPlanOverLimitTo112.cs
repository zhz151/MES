using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UnifyMaterialPlanOverLimitTo112 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-30 用户拍板：用料计划超量线上限定尺/非定尺统一 112%（原定尺 110）。
            // 纯数据迁移，无 DDL。
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters]
SET [ParamValue] = 112, [Remark] = N'定尺族超量阈值(%)：成品比超过此值判「超量」（≥SupplySatisfiedRate 且 ≤此值判「满足」；2026-12-30 起与非定尺统一 112%）', [UpdatedTime] = SYSDATETIMEOFFSET()
WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedSatisfied';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE [ConfigParameters]
SET [ParamValue] = 110, [UpdatedTime] = SYSDATETIMEOFFSET()
WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedSatisfied';
");
        }
    }
}
