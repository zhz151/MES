using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeleteUnusedConfigParameters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-13：删除失效配置参数（纯数据迁移，无 DDL）
            // ① MaterialPlanRatio「工单-用料测算·计划系数」4 键：全仓零消费（连默认值兜底读取都没有），
            //    文档标注的使用方 WorkOrderListSummaryRefreshService 只读 ProcessingDiscount/GroupDiscountRate，属误标。
            // ② MaterialPlanStatus/QualifiedRate「定尺投料类型理论成品合格率」：唯一消费点在
            //    WorkOrderExecutionService 的 foreach (var batch in reworkBatches) 内，而该集合自
            //    2026-11-10 生产类型「返整」移除后恒为空 → 读取后无实际影响，已随死代码一并清理。
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters]
WHERE [Category] = N'MaterialPlanRatio'
  AND [ParamKey] IN (N'FixedFinishRatio', N'FixedInventoryRatio', N'NonFixedFinishRatio', N'NonFixedInventoryRatio');
");
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters]
WHERE [Category] = N'MaterialPlanStatus'
  AND [ParamKey] = N'QualifiedRate';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 原样插回（值取自 2026-11-13 真库现值），保证可回退
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanRatio' AND [ParamKey] = N'FixedFinishRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanRatio', N'工单-用料测算·计划系数', N'工单', N'FixedFinishRatio', 1.02, N'定尺成品采购系数(纯系统计算使用)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanRatio' AND [ParamKey] = N'FixedInventoryRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanRatio', N'工单-用料测算·计划系数', N'工单', N'FixedInventoryRatio', 1.02, N'定尺库存使用系数(纯系统计算使用)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanRatio' AND [ParamKey] = N'NonFixedFinishRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanRatio', N'工单-用料测算·计划系数', N'工单', N'NonFixedFinishRatio', 1.05, N'非定尺成品采购系数(纯系统计算使用)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanRatio' AND [ParamKey] = N'NonFixedInventoryRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanRatio', N'工单-用料测算·计划系数', N'工单', N'NonFixedInventoryRatio', 1.05, N'非定尺库存使用系数(纯系统计算使用)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'MaterialPlanStatus' AND [ParamKey] = N'QualifiedRate')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'MaterialPlanStatus', N'工单-用料测算·状态阈值', N'工单', N'QualifiedRate', 98.5, N'定尺投料类型理论成品合格率(%)', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }
    }
}
