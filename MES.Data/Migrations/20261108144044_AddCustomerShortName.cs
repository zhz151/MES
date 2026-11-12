using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerShortName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 先加可空列，避免存量行因 NOT NULL 报错
            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "CustomerProfile",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 2) 存量回填：暂以「客户单位」作为简称（后续由业务在档案维护中原位修改）
            migrationBuilder.Sql(@"
UPDATE [CustomerProfile]
SET [CustomerShortName] = LEFT([CustomerUnit], 50)
WHERE [CustomerShortName] IS NULL OR LTRIM(RTRIM([CustomerShortName])) = '';");

            // 3) 收敛为 NOT NULL（不回填后的默认值约束，避免新行静默落空串）
            migrationBuilder.AlterColumn<string>(
                name: "CustomerShortName",
                table: "CustomerProfile",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CustomerShortName",
                table: "CustomerProfile");
        }
    }
}
