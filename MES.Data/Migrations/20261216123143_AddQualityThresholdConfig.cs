using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddQualityThresholdConfig : Migration
    {
        /// <summary>
        /// 质量阈值配置键（QualityThreshold）。
        /// 纯数据迁移：幂等插入 4 个配置键，不涉及任何 DDL。
        /// - PhotoMaxPerRecord：质量照片张数上限（按记录计数，过程检验/成品检验/自检反馈/成品包装）。
        /// - PhotoMaxPerType：质量照片张数上限（按照片类型计数，巡检单）。
        /// - PackagingSeqDigits：成品包装编号流水号位数。
        /// - PackagingNoPrefixAscii：成品包装编号前缀字符 ASCII 码（80 = 'P'）。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'QualityThreshold' AND [ParamKey] = 'PhotoMaxPerRecord')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('QualityThreshold', '质量-质量阈值', '质量', 'PhotoMaxPerRecord', 4, '质量照片张数上限（按记录计数）：过程检验/成品检验/自检反馈/成品包装 每条记录最多照片张数（默认 4）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'QualityThreshold' AND [ParamKey] = 'PhotoMaxPerType')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('QualityThreshold', '质量-质量阈值', '质量', 'PhotoMaxPerType', 4, '质量照片张数上限（按照片类型计数）：巡检单每类照片最多张数（默认 4）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'QualityThreshold' AND [ParamKey] = 'PackagingSeqDigits')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('QualityThreshold', '质量-质量阈值', '质量', 'PackagingSeqDigits', 3, '成品包装编号流水号位数（默认 3 位，如 P261115-001）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'QualityThreshold' AND [ParamKey] = 'PackagingNoPrefixAscii')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('QualityThreshold', '质量-质量阈值', '质量', 'PackagingNoPrefixAscii', 80, '成品包装编号前缀字符 ASCII 码（默认 80 = 字母 P）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除本次新增的四个配置键（不触碰该分类下其它键）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'QualityThreshold' AND [ParamKey] IN ('PhotoMaxPerRecord', 'PhotoMaxPerType', 'PackagingSeqDigits', 'PackagingNoPrefixAscii');
                """);
        }
    }
}
