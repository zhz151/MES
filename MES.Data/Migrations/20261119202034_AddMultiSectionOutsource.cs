using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiSectionOutsource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_SectionOutsource_Section_Vendor",
                table: "SectionOutsource");

            migrationBuilder.AddColumn<int>(
                name: "EndProcessGroupId",
                table: "SectionOutsource",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EndProcessName",
                table: "SectionOutsource",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EndSectionName",
                table: "SectionOutsource",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "EndSequenceNumber",
                table: "SectionOutsource",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // 存量回填：历史记录全部为单工段语义（起止相同）
            migrationBuilder.Sql(@"
UPDATE [SectionOutsource]
SET [EndProcessGroupId] = [ProcessGroupId],
    [EndProcessName]    = [ProcessName],
    [EndSectionName]    = [SectionName],
    [EndSequenceNumber] = [SequenceNumber];");

            // 移除 AddColumn 自动生成的 DEFAULT 约束，避免后续 INSERT 漏列时静默落 0 / 空串
            migrationBuilder.Sql(@"
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE [SectionOutsource] DROP CONSTRAINT [' + dc.name + N'];'
FROM sys.default_constraints dc
JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
WHERE dc.parent_object_id = OBJECT_ID(N'SectionOutsource')
  AND c.name IN (N'EndProcessGroupId', N'EndProcessName', N'EndSectionName', N'EndSequenceNumber');
IF @sql <> N'' EXEC sp_executesql @sql;");

            // 新增多工段回收阈值配置（幂等：DbInitializer 的 !Any() 不会给存量库补键）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'MultiSectionRecoveryRatio')
BEGIN
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'SubcontractThreshold', N'物料-委外阈值', N'物料', N'MultiSectionRecoveryRatio', 0.90, N'多工段委外回收比率阈值（起止工段不同时按此比率判定完成）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
END");

            migrationBuilder.CreateIndex(
                name: "IX_SectionOutsource_Batch_End",
                table: "SectionOutsource",
                columns: new[] { "ProductionBatchId", "EndProcessGroupId", "EndSectionName" });

            migrationBuilder.CreateIndex(
                name: "UK_SectionOutsource_Range_Vendor",
                table: "SectionOutsource",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName", "EndProcessGroupId", "EndSectionName", "OutsourceVendor" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SectionOutsource_Batch_End",
                table: "SectionOutsource");

            migrationBuilder.DropIndex(
                name: "UK_SectionOutsource_Range_Vendor",
                table: "SectionOutsource");

            migrationBuilder.DropColumn(
                name: "EndProcessGroupId",
                table: "SectionOutsource");

            migrationBuilder.DropColumn(
                name: "EndProcessName",
                table: "SectionOutsource");

            migrationBuilder.DropColumn(
                name: "EndSectionName",
                table: "SectionOutsource");

            migrationBuilder.DropColumn(
                name: "EndSequenceNumber",
                table: "SectionOutsource");

            migrationBuilder.CreateIndex(
                name: "UK_SectionOutsource_Section_Vendor",
                table: "SectionOutsource",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName", "OutsourceVendor" },
                unique: true);
        }
    }
}
