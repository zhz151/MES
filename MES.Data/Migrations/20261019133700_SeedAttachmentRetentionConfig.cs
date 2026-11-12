using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedAttachmentRetentionConfig : Migration
    {
        /// <summary>
        /// 附件保留期清理配置（系统参数 → AttachmentRetention）。
        /// 纯数据迁移：幂等插入 6 个配置键，不涉及任何 DDL。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 用户拍板：生产记录 / 检验记录 / 巡检照片保留 1 年；不合格反馈照片保留 5 年。
            // 年限 ≤ 0 时服务端视为「不清理该表」，防止误配 0 导致全表删除。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'Enabled')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'Enabled', 1, '是否启用过期附件自动清理（1=启用，0=停用）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'ProductionRecordYears')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'ProductionRecordYears', 1, '生产记录照片保留年数（≤0=不清理）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'QualityInspectionYears')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'QualityInspectionYears', 1, '检验记录照片保留年数（≤0=不清理）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'InspectionPatrolYears')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'InspectionPatrolYears', 1, '巡检/整改验证照片保留年数（≤0=不清理）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'NonconformingFeedbackYears')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'NonconformingFeedbackYears', 5, '不合格反馈照片保留年数（≤0=不清理）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention' AND [ParamKey] = 'BatchSize')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('AttachmentRetention', '附件-保留期清理', '系统', 'BatchSize', 200, '每批删除行数（避免长事务）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除该分类下的全部配置键。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'AttachmentRetention';
                """);
        }
    }
}
