using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveBatchInputTypeOther : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 枚举显示配置：删除「其它」一行（枚举成员已移除；生产批次投料只允许 仓库出库 / 编号拆分）
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'BatchInputType' AND [Value] = 'Other';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'BatchInputType' AND [Value] = 'Other') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('BatchInputType', 'Other', N'其它', 3, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }
    }
}
