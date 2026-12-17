using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedCertificatePrintDeliveryStateAppendix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 质量证明书打印列布局配置：基本信息（BasicInfo）区块新增「交态附录」列，
            // 与 CertificatePrintHelper.GetDefaultColumnDefs 默认列一致。幂等，新库/存量库统一生效。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'BasicInfo' AND [FieldKey] = N'DeliveryStateAppendix')
                    INSERT INTO [CertificatePrintColumnDefinitions] ([BlockKey], [FieldKey], [Label], [LabelEn], [Visible], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'BasicInfo', N'DeliveryStateAppendix', N'交态附录', N'Delivery State Appendix', 1, 5, 2, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'BasicInfo' AND [FieldKey] = N'DeliveryStateAppendix' AND [CreatedBy] = N'System';
                """);
        }
    }
}
