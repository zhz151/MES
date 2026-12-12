using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropNonconformingFeedbackSourceAndProductStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProductStatus",
                table: "NonconformingFeedback");

            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "NonconformingFeedback");

            // 枚举 NonconformingFeedbackSourceType 已整体删除，同步清理显示配置（自检反馈恒为生产工段自报）
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'NonconformingFeedbackSourceType';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProductStatus",
                table: "NonconformingFeedback",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "NonconformingFeedback",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'NonconformingFeedbackSourceType' AND [Value] = 'ProductionSection') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('NonconformingFeedbackSourceType', 'ProductionSection', N'生产工段', 1, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'NonconformingFeedbackSourceType' AND [Value] = 'ProcessInspection') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('NonconformingFeedbackSourceType', 'ProcessInspection', N'过程检验', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'NonconformingFeedbackSourceType' AND [Value] = 'FinalInspection') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('NonconformingFeedbackSourceType', 'FinalInspection', N'成品检验', 3, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }
    }
}
