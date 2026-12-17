using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedCertificatePrintBasicMaterialColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 质量证明书打印列布局配置：
            // 基本信息（BasicInfo）区块新增「订单号」「工单号」置前（存量列索引顺延 +2）；
            // 物料信息（Material）区块新增「入库号」置前（存量列索引顺延 +1）。
            // 与 CertificatePrintHelper.GetDefaultColumnDefs 默认列一致。幂等，新库/存量库统一生效。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'BasicInfo' AND [FieldKey] = N'OrderNo')
                BEGIN
                    UPDATE [CertificatePrintColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] + 2 WHERE [BlockKey] = N'BasicInfo';
                    INSERT INTO [CertificatePrintColumnDefinitions] ([BlockKey], [FieldKey], [Label], [LabelEn], [Visible], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'BasicInfo', N'OrderNo', N'订单号', N'Order No.', 1, 1, 3, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                    INSERT INTO [CertificatePrintColumnDefinitions] ([BlockKey], [FieldKey], [Label], [LabelEn], [Visible], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'BasicInfo', N'WorkOrderNo', N'工单号', N'Work Order No.', 1, 2, 3, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                END;

                IF NOT EXISTS (SELECT 1 FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'Material' AND [FieldKey] = N'InventoryBatchNo')
                BEGIN
                    UPDATE [CertificatePrintColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] + 1 WHERE [BlockKey] = N'Material';
                    INSERT INTO [CertificatePrintColumnDefinitions] ([BlockKey], [FieldKey], [Label], [LabelEn], [Visible], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'Material', N'InventoryBatchNo', N'入库号', N'Inventory Batch No.', 1, 1, 4, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'BasicInfo' AND [FieldKey] IN (N'OrderNo', N'WorkOrderNo') AND [CreatedBy] = N'System')
                BEGIN
                    DELETE FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'BasicInfo' AND [FieldKey] IN (N'OrderNo', N'WorkOrderNo') AND [CreatedBy] = N'System';
                    UPDATE [CertificatePrintColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] - 2 WHERE [BlockKey] = N'BasicInfo' AND [ColumnIndex] > 2;
                END;

                IF EXISTS (SELECT 1 FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'Material' AND [FieldKey] = N'InventoryBatchNo' AND [CreatedBy] = N'System')
                BEGIN
                    DELETE FROM [CertificatePrintColumnDefinitions] WHERE [BlockKey] = N'Material' AND [FieldKey] = N'InventoryBatchNo' AND [CreatedBy] = N'System';
                    UPDATE [CertificatePrintColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] - 1 WHERE [BlockKey] = N'Material' AND [ColumnIndex] > 1;
                END;
                """);
        }
    }
}
