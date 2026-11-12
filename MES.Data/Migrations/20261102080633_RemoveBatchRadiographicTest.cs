using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveBatchRadiographicTest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RadiographicTest",
                table: "ProductionBatch");

            // 工艺卡打印列配置：批次层已无「射线探伤」字段（仅焊管范畴，订单/工单/产品标准层保留），
            // 删除对应 TechReq 列配置行，避免配置表留存无数据源的死列（渲染层虽会跳过，仍以配置表为准）。
            migrationBuilder.Sql(@"
DELETE FROM ProcessCardColumnDefinitions
WHERE BlockKey = N'TechReq' AND FieldKey = N'RadiographicTest';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RadiographicTest",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM ProcessCardColumnDefinitions WHERE BlockKey = N'TechReq' AND FieldKey = N'RadiographicTest')
BEGIN
    INSERT INTO ProcessCardColumnDefinitions (BlockKey, FieldKey, Label, Visible, RowIndex, ColumnIndex, ColumnWeight, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'TechReq', N'RadiographicTest', N'射线探伤', 0, 2, 19, 3, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');
END
");
        }
    }
}
