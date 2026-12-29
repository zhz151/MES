using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeleteMaterialPlanStatusYieldRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-30：计划用料成品比改「原料按物理折率折算的总成品量 ÷ 工单需求（不乘正品率）」，
            // 删除全局硬编码计划成品率 2 键（原 2026-11-13 引入：FixedYieldRate 98 / NonFixedYieldRate 94）。
            // 纯数据迁移，无 DDL。（超量线统一 112% 另见 20261229180307_UnifyMaterialPlanOverLimitTo112）
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters]
WHERE [Category] = N'MaterialPlanStatus'
  AND [ParamKey] IN (N'FixedYieldRate', N'NonFixedYieldRate');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 按原值插回（原值/Remark 取自 20261113123040_UpdateMaterialPlanStatusYieldParams）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedYieldRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'FixedYieldRate', 98, N'定尺族计划成品率(%)：原料支数×投料倍率折算成品支数的比值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedYieldRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'NonFixedYieldRate', 94, N'非定尺族计划成品率(%)：原料重量折算成品重量的比值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }
    }
}
