using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWeightLimitRatios : Migration
    {
        /// <summary>
        /// 重量上限比率配置（ProductionThreshold）。
        /// 纯数据迁移：幂等插入 2 个配置键，不涉及任何 DDL。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // InputWeightMaxRatio：委外发出重量 + 坯料称重重量共用的「相对批次领料重量」上限（105%，留磅差余量）。
            // DeformationWeightMaxRatio：变形三工段（冷轧/冷拔/其它变形）合计生产重量上限（有效投料重量 × 1.1）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] = 'InputWeightMaxRatio')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ProductionThreshold', '批次-生产阈值', '批次', 'InputWeightMaxRatio', 1.05, '领料重量上限比率：委外发出重量与坯料称重重量均不得超过批次领料重量×此比率（留磅差余量）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] = 'DeformationWeightMaxRatio')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('ProductionThreshold', '批次-生产阈值', '批次', 'DeformationWeightMaxRatio', 1.1, '变形三工段合计生产重量上限倍率（相对批次有效投料重量）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除本次新增的两个配置键（不触碰该分类下其它键）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'ProductionThreshold' AND [ParamKey] IN ('InputWeightMaxRatio', 'DeformationWeightMaxRatio');
                """);
        }
    }
}
