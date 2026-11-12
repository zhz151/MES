using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOutsourceVendorFullName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VendorFullName",
                table: "OutsourceVendorProfile",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            // 存量回填（幂等：仅填空值）：厂内 = 「本厂-简称」；外协 = 「无锡+简称+有限公司」（简称已以「无锡」开头则不加前缀）
            migrationBuilder.Sql("""
                UPDATE OutsourceVendorProfile
                SET VendorFullName =
                    CASE
                        WHEN IsWorkshop = 1 THEN '本厂-' + VendorName
                        WHEN VendorName LIKE '无锡%' THEN VendorName + N'有限公司'
                        ELSE N'无锡' + VendorName + N'有限公司'
                    END
                WHERE VendorFullName IS NULL OR LTRIM(RTRIM(VendorFullName)) = '';
                """);

            // 用户指定的特例（模拟数据，不追求规则一致性）：湖州银特 → 湖州银特有限公司（不加「无锡」前缀）
            migrationBuilder.Sql("""
                UPDATE OutsourceVendorProfile
                SET VendorFullName = N'湖州银特有限公司'
                WHERE IsWorkshop = 0 AND VendorName = N'湖州银特';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VendorFullName",
                table: "OutsourceVendorProfile");
        }
    }
}
