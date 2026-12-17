using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedCertificatePrintFooterStatement2AndTableFontDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // === 页脚说明文字拆分为两条：新增 FooterStatement2（幂等） ===
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintSettings] WHERE [Key] = N'FooterStatement2')
                    INSERT INTO [CertificatePrintSettings] ([Key], [Value], [DisplayName], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'FooterStatement2', N'2. 本“产品质量证明书”须盖有“产品质量专用章”有效，除非有本公司的书面批准，否则证书不允许复制。This "Product Quality Certificate" shall be issued with a "Product Quality Seal" valid, the certificate is not allowed to be reproduced unless approved in writing by the Company.', N'页脚说明文字 2', N'页脚说明第2条（左对齐）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);

            // === 原合并文本（含 "1. 特此证明..." 与 "2. 本..."）拆分：FooterStatement 仅保留第 1 条 ===
            migrationBuilder.Sql("""
                UPDATE [CertificatePrintSettings]
                SET [Value] = RTRIM(LEFT([Value], CHARINDEX(N'2. 本', [Value]) - 1)),
                    [DisplayName] = N'页脚说明文字 1',
                    [Remark] = N'页脚说明第1条（左对齐）',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [Key] = N'FooterStatement'
                  AND CHARINDEX(N'1. 特此证明', [Value]) > 0
                  AND CHARINDEX(N'2. 本', [Value]) > 0;
                """);

            // === 页脚右侧「检验员 + 工程师」合并为「签发人」：新增英文键 SignerTextEn、改 SignerText 默认值并删系统行 InspectorText ===
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintSettings] WHERE [Key] = N'SignerTextEn')
                    INSERT INTO [CertificatePrintSettings] ([Key], [Value], [DisplayName], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'SignerTextEn', N'Signatory: ________________', N'签发人（英文）', N'签发人中下方英文（第二行）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'签发人：________________', [DisplayName] = N'签发人', [Remark] = N'页脚第2行右', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'SignerText' AND [Value] IN (N'工程师：', N'工程师：________________') AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                DELETE FROM [CertificatePrintSettings]
                WHERE [Key] = N'InspectorText' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';
                """);

            // === 明细表默认字号修正为模板设计值（仅当仍为被覆盖的 9 且为系统默认行时） ===
            migrationBuilder.Sql("""
                UPDATE [CertificatePrintSettings]
                SET [Value] = N'7', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'BasicInfoLabelFontSize' AND [Value] = N'9' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'8.5', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'MaterialTableFontSize' AND [Value] = N'9' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'6.5', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'ChemistryTableFontSize' AND [Value] = N'9' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'5.5', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'InspectionTableFontSize' AND [Value] = N'9' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [CertificatePrintSettings]
                WHERE [Key] = N'FooterStatement2' AND [CreatedBy] = N'System';

                DELETE FROM [CertificatePrintSettings]
                WHERE [Key] = N'SignerTextEn' AND [CreatedBy] = N'System';

                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintSettings] WHERE [Key] = N'InspectorText')
                    INSERT INTO [CertificatePrintSettings] ([Key], [Value], [DisplayName], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'InspectorText', N'检验员：________________', N'检验员签字', N'页脚第2行右第1行', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'工程师：', [DisplayName] = N'签发工程师', [Remark] = N'页脚第2行右第2行', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'SignerText' AND [Value] = N'签发人：________________' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'1. 特此证明，我所生产的材料已按照规范要求和产品标准等级要求进行了检验和试验，结果合格。We hereby certify that the materials produced have been inspected and tested in accordance with the association''s regulations and standard grade requirements, and the results are satisfactory.  2. 本"产品质量证明书"须盖有"产品质量专用章"有效，除非有本公司的书面批准，否则证书不允许复制。This "Product Quality Certificate" shall be issued with a "Product Quality Seal" valid, the certificate is not allowed to be reproduced unless approved in writing by the Company.',
                    [DisplayName] = N'页脚说明文字',
                    [Remark] = N'页脚第1行',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [Key] = N'FooterStatement'
                  AND [Value] = N'1. 特此证明，我所生产的材料已按照规范要求和产品标准等级要求进行了检验和试验，结果合格。We hereby certify that the materials produced have been inspected and tested in accordance with the association''s regulations and standard grade requirements, and the results are satisfactory.';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'9', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'BasicInfoLabelFontSize' AND [Value] = N'7' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'9', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'MaterialTableFontSize' AND [Value] = N'8.5' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'9', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'ChemistryTableFontSize' AND [Value] = N'6.5' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';

                UPDATE [CertificatePrintSettings]
                SET [Value] = N'9', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                WHERE [Key] = N'InspectionTableFontSize' AND [Value] = N'5.5' AND [CreatedBy] = N'System' AND [UpdatedBy] = N'System';
                """);
        }
    }
}
