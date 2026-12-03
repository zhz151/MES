using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierOutsourceTypeFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOutsourceFinished",
                table: "SupplierProfile",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsOutsourcePiercing",
                table: "SupplierProfile",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_SupplierProfile_CategoryXor",
                table: "SupplierProfile",
                sql: "(CASE WHEN MaterialCategory IS NOT NULL THEN 1 ELSE 0 END) + CASE WHEN IsOutsourcePiercing = 1 THEN 1 ELSE 0 END + CASE WHEN IsOutsourceFinished = 1 THEN 1 ELSE 0 END = 1");

            // 数据：原「湖州明利」（SU0028，外购物料）之外另建一条同名「圆棒穿孔」委外单位档案。
            // 幂等：已存在同名穿孔档案则跳过。编码取当时最大流水 SU0087 的下一号。
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierName = N'湖州明利' AND IsOutsourcePiercing = 1)
BEGIN
    INSERT INTO SupplierProfile
        (SupplierCode, SupplierFullName, SupplierName, MaterialCategory, IsOutsourcePiercing, IsOutsourceFinished,
         ContactPerson, ContactPhone, Address, IsActive, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES
        (N'SU0088', N'湖州明利不锈钢管有限公司', N'湖州明利', NULL, 1, 0,
         NULL, NULL, NULL, 1, NULL, SYSDATETIMEOFFSET(), N'migration', SYSDATETIMEOFFSET(), N'migration');
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 先删本迁移插入的数据行（相关列随后会被 DropColumn）
            migrationBuilder.Sql(@"
DELETE FROM SupplierProfile WHERE SupplierCode = N'SU0088' AND SupplierName = N'湖州明利' AND IsOutsourcePiercing = 1;");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SupplierProfile_CategoryXor",
                table: "SupplierProfile");

            migrationBuilder.DropColumn(
                name: "IsOutsourceFinished",
                table: "SupplierProfile");

            migrationBuilder.DropColumn(
                name: "IsOutsourcePiercing",
                table: "SupplierProfile");
        }
    }
}
