using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateMaterialPlanStatusYieldParams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-13：用料计划满足率改「成品侧 ÷ 工单需求」口径（纯数据迁移，无 DDL）
            // ① 新增计划成品率 2 键：原料支数/重量折算成成品的比值（定尺 98% / 非定尺 94%）
            // ② 删除 5 键：FixedPartial(102)/NonFixedPartial(105) 等价于 100÷计划成品率（损耗折算已前移），
            //    FinishedPurchasePartial(100) 成品直采无损耗已固化，SmallBatchMaxQty/SmallBatchSatisfiedRate
            //    随「分子整支取整」后满足率恒为 100% 而失效
            // ③ NonFixedSatisfied 120% → 112%（满足率改按成品重量对比工单重量后，超量上限同比收窄）
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters]
WHERE [Category] = N'MaterialPlanStatus'
  AND [ParamKey] IN (N'FixedPartial', N'NonFixedPartial', N'FinishedPurchasePartial',
                     N'SmallBatchMaxQty', N'SmallBatchSatisfiedRate');
");
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedYieldRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'FixedYieldRate', 98, N'定尺族计划成品率(%)：原料支数×投料倍率折算成品支数的比值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
ELSE
    UPDATE [ConfigParameters] SET [ParamValue] = 98, [Remark] = N'定尺族计划成品率(%)：原料支数×投料倍率折算成品支数的比值', [UpdatedTime] = SYSDATETIMEOFFSET()
    WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedYieldRate';
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedYieldRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'NonFixedYieldRate', 94, N'非定尺族计划成品率(%)：原料重量折算成品重量的比值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
ELSE
    UPDATE [ConfigParameters] SET [ParamValue] = 94, [Remark] = N'非定尺族计划成品率(%)：原料重量折算成品重量的比值', [UpdatedTime] = SYSDATETIMEOFFSET()
    WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedYieldRate';
UPDATE [ConfigParameters] SET [ParamValue] = 112, [UpdatedTime] = SYSDATETIMEOFFSET()
WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedSatisfied';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 原样回退（值取自 2026-11-13 变更前的真库现值）
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters]
WHERE [Category] = N'MaterialPlanStatus'
  AND [ParamKey] IN (N'FixedYieldRate', N'NonFixedYieldRate');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FixedPartial')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'FixedPartial', 102, N'定尺满足下限(%)含损耗折算', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedPartial')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'NonFixedPartial', 105, N'非定尺满足下限(%)含损耗折算', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'FinishedPurchasePartial')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'FinishedPurchasePartial', 100, N'外购成品满足下限(%)无损耗', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'SmallBatchMaxQty')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'SmallBatchMaxQty', 20, N'小批量最大支数', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'SmallBatchSatisfiedRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'SmallBatchSatisfiedRate', 100, N'小批量满足率(%)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
UPDATE [ConfigParameters] SET [ParamValue] = 120, [UpdatedTime] = SYSDATETIMEOFFSET()
WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'NonFixedSatisfied';
");
        }
    }
}
