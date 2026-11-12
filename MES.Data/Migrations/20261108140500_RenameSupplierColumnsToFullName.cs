using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 供应商档案两列改名（纯改名，零数据搬迁）：
    ///   SupplierName(全称 nvarchar(200) NOT NULL) → SupplierFullName
    ///   ShortName  (简称 nvarchar(50)  NULL    ) → SupplierName
    ///
    /// ⚠️ EF 自动 scaffold 会把本操作误判为「删 ShortName + 改 SupplierName 属性 + 新增 SupplierFullName 空列」
    ///    → 直接执行会丢失全部简称数据并清空全称列，故 Up/Down 均为手工改写。
    /// ⚠️ 执行顺序不可颠倒：先腾出 SupplierName 这个名字，再把 ShortName 改成 SupplierName。
    /// </summary>
    public partial class RenameSupplierColumnsToFullName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 全称列：SupplierName → SupplierFullName（保留原 nvarchar(200) NOT NULL 与全部数据）
            migrationBuilder.RenameColumn(
                name: "SupplierName",
                table: "SupplierProfile",
                newName: "SupplierFullName");

            // 简称列：ShortName → SupplierName（保留原 nvarchar(50) NULL 与全部数据）
            migrationBuilder.RenameColumn(
                name: "ShortName",
                table: "SupplierProfile",
                newName: "SupplierName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 简称列回退：SupplierName → ShortName
            migrationBuilder.RenameColumn(
                name: "SupplierName",
                table: "SupplierProfile",
                newName: "ShortName");

            // 全称列回退：SupplierFullName → SupplierName
            migrationBuilder.RenameColumn(
                name: "SupplierFullName",
                table: "SupplierProfile",
                newName: "SupplierName");
        }
    }
}
