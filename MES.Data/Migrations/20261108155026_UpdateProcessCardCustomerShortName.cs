using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateProcessCardCustomerShortName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 工艺卡列配置以 BlockKey|FieldKey 为锚点：属性 EndCustomer → CustomerShortName 必须同步，
            // 否则 MergeProcessCardColumnsAsync 匹配不上，该列静默消失。
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
SET FieldKey = N'CustomerShortName',
    Label    = N'客户简称'
WHERE BlockKey = N'WorkOrder' AND FieldKey = N'EndCustomer';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
SET FieldKey = N'EndCustomer',
    Label    = N'最终用户'
WHERE BlockKey = N'WorkOrder' AND FieldKey = N'CustomerShortName';
");
        }
    }
}
