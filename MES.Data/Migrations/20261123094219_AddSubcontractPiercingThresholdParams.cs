using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractPiercingThresholdParams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 穿孔委外（委外订单子表）专属超量参数：与工段委外 SubcontractOverRatio/Deviation 分开配置
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractPiercingOverRatio')
    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
    VALUES (N'SubcontractThreshold', N'物料-委外阈值', N'物料', N'SubcontractPiercingOverRatio', 1.05,
            N'穿孔委外超额回收比率阈值(子表净回收重量>需求重量×此比率，与工段委外分开配置)',
            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractPiercingOverDeviation')
    INSERT INTO [ConfigParameters] ([Category],[CategoryDisplay],[Context],[ParamKey],[ParamValue],[Remark],[CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
    VALUES (N'SubcontractThreshold', N'物料-委外阈值', N'物料', N'SubcontractPiercingOverDeviation', 100,
            N'穿孔委外超额回收绝对偏差(kg)：子表净回收>需求×比率且超出量>此阈值才判超量到货',
            SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

-- 旧两键口径收敛为「工段委外」（值不变，仅改说明，防与穿孔子表混淆）
UPDATE [ConfigParameters]
SET [Remark] = N'工段委外超额回收比率阈值(工段委外回收重量>需求重量×此比率判定超量回收；穿孔子表见 SubcontractPiercingOverRatio)',
    [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractOverRatio';

UPDATE [ConfigParameters]
SET [Remark] = N'工段委外超额回收绝对偏差(kg)：回收重量>需求×超额比率且超出量>此阈值判定超量到货',
    [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractOverDeviation';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractPiercingOverRatio';
DELETE FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractPiercingOverDeviation';

UPDATE [ConfigParameters]
SET [Remark] = N'委外超额回收比率阈值(回收重量>需求重量×此比率判定超量回收)',
    [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractOverRatio';

UPDATE [ConfigParameters]
SET [Remark] = N'委外超额回收绝对偏差(kg)：回收重量>需求×超额比率且超出量>此阈值判定超量到货',
    [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractOverDeviation';
");
        }
    }
}
