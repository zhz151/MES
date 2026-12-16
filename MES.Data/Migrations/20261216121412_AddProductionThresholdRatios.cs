using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionThresholdRatios : Migration
    {
        /// <summary>
        /// 生产阈值补充配置键（ProductionThreshold）。
        /// 纯数据迁移：幂等插入 3 个配置键，不涉及任何 DDL。
        /// - UnitWeightToleranceRatio：投料单重存疑容差比率（批次新建/编辑页理论单支重校验）。
        /// - SplitWeightMaxRatio / SplitWeightMinRatio：批次拆分重量可疑判定上下限倍率（BatchService.GetSplitAlertsAsync）。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] = 'UnitWeightToleranceRatio')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ProductionThreshold', '批次-生产阈值', '批次', 'UnitWeightToleranceRatio', 0.10, '投料单重存疑容差比率：投料推算成品单支重与工单平均单支重偏差超过此比率时弹出确认提示', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] = 'SplitWeightMaxRatio')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ProductionThreshold', '批次-生产阈值', '批次', 'SplitWeightMaxRatio', 1.1, '批次拆分重量可疑判定上限倍率：子批次投料重量合计>源批次投料重量×此比率判可疑', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] = 'SplitWeightMinRatio')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ProductionThreshold', '批次-生产阈值', '批次', 'SplitWeightMinRatio', 0.8, '批次拆分重量可疑判定下限倍率：子批次投料重量合计<源批次投料重量×此比率判可疑', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除本次新增的三个配置键（不触碰该分类下其它键）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] IN ('UnitWeightToleranceRatio', 'SplitWeightMaxRatio', 'SplitWeightMinRatio');
                """);
        }
    }
}
