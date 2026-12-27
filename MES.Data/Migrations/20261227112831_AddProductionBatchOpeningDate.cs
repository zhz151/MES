using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchOpeningDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OpeningDate",
                table: "ProductionBatch",
                type: "datetime2",
                nullable: true);

            // 存量批次回填：开卡日期 = 登记日期（CreatedTime 北京时间所在日，幂等）
            migrationBuilder.Sql(@"
UPDATE ProductionBatch
SET OpeningDate = CAST(SWITCHOFFSET(CreatedTime, '+08:00') AS date)
WHERE OpeningDate IS NULL;
");

            // 工艺卡打印列配置：批次基本信息区块新增「开卡日期」（行1末尾，幂等）
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'BatchInfo' AND [FieldKey] = N'OpeningDate')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'BatchInfo', N'OpeningDate', N'开卡日期', 1, 1, 23, 4, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'BatchInfo' AND [FieldKey] = N'OpeningDate';
                """);

            migrationBuilder.DropColumn(
                name: "OpeningDate",
                table: "ProductionBatch");
        }
    }
}
