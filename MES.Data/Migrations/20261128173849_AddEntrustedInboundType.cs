using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEntrustedInboundType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InboundType",
                table: "EntrustedInventoryBatch",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // 存量回填：原料区=客户来料，成品区=本厂产检
            migrationBuilder.Sql(
                "UPDATE EntrustedInventoryBatch SET InboundType = 'Incoming' WHERE Stage = 'Raw' AND InboundType IS NULL;");
            migrationBuilder.Sql(
                "UPDATE EntrustedInventoryBatch SET InboundType = 'Production' WHERE Stage = 'Finished' AND InboundType IS NULL;");

            // 出库类型显示名简化：RawIssue=对外料投产 / FinishedDeliver=对外品交付（排序：1 / 3，为未加工退货留 2）
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'对外料投产', DisplayOrder = 1 " +
                "WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'RawIssue';");
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'对外品交付', DisplayOrder = 3 " +
                "WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'FinishedDeliver';");

            // 新增「未加工退货」出库类型（幂等；存量库 DbInitializer 的 !Any() 不会补）
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'RawReturn') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedOutboundType', 'RawReturn', N'未加工退货', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");

            // 新增「入库类型」枚举三档
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInboundType' AND [Value] = 'Incoming') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedInboundType', 'Incoming', N'客户来料', 1, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInboundType' AND [Value] = 'Production') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedInboundType', 'Production', N'本厂产检', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInboundType' AND [Value] = 'Other') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedInboundType', 'Other', N'其它', 3, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回退枚举显示配置
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'对外原料生产出库', DisplayOrder = 1 " +
                "WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'RawIssue';");
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'对外成品交付出库', DisplayOrder = 2 " +
                "WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'FinishedDeliver';");
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'RawReturn';");
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInboundType' AND [Value] IN ('Incoming', 'Production', 'Other');");

            migrationBuilder.DropColumn(
                name: "InboundType",
                table: "EntrustedInventoryBatch");
        }
    }
}
