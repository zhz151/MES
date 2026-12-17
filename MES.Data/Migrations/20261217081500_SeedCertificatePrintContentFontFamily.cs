using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedCertificatePrintContentFontFamily : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 质量证明书打印配置：新增「内容字体」键（基本信息 / 物料信息 / 化学成分 / 检验检测 四区块文字字体族，默认 FangSong 仿宋）。
            // 同步更新基本信息表头/数据及区块标题字号的说明文字（列表样式后语义变化）。幂等 IF NOT EXISTS 按 Key 锚点插入。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintSettings] WHERE [Key] = N'ContentFontFamily')
                    INSERT INTO [CertificatePrintSettings] ([Key], [Value], [DisplayName], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ContentFontFamily', N'FangSong', N'内容字体', N'基本信息/物料信息/化学成分/检验检测四区块字体族（仿宋=FangSong）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                UPDATE [CertificatePrintSettings] SET [Remark] = N'基本信息列表表头行'
                WHERE [Key] = N'BasicInfoLabelFontSize' AND [Remark] = N'标签小字在值上方';

                UPDATE [CertificatePrintSettings] SET [Remark] = N'基本信息列表数据行'
                WHERE [Key] = N'BasicInfoValueFontSize' AND [Remark] = N'客户/标准/名称/交货状态等值';

                UPDATE [CertificatePrintSettings] SET [Remark] = N'三张明细表标题条'
                WHERE [Key] = N'SectionTitleFontSize' AND [Remark] = N'基本信息+三张明细表标题条';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [CertificatePrintSettings]
                WHERE [CreatedBy] = N'System' AND [Key] = N'ContentFontFamily';

                UPDATE [CertificatePrintSettings] SET [Remark] = N'标签小字在值上方'
                WHERE [Key] = N'BasicInfoLabelFontSize' AND [Remark] = N'基本信息列表表头行';

                UPDATE [CertificatePrintSettings] SET [Remark] = N'客户/标准/名称/交货状态等值'
                WHERE [Key] = N'BasicInfoValueFontSize' AND [Remark] = N'基本信息列表数据行';

                UPDATE [CertificatePrintSettings] SET [Remark] = N'基本信息+三张明细表标题条'
                WHERE [Key] = N'SectionTitleFontSize' AND [Remark] = N'三张明细表标题条';
                """);
        }
    }
}
