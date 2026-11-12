using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-11-02 检验记录不合格口径收敛：原「返整 / 可入备库 / 入次品库」三档支数合并为单值
    /// <c>DefectTotalQuantity</c>（严重次品支），并删除三档理论重量与合格重量、定尺匹配列；
    /// 新增「让步支数 / 让步说明 / 备注」。
    /// <para>
    /// ⚠️ EF 自动 scaffold 把「同类型属性改名」配对错误（把 DefectWarehouseWeight→DefectTotalQuantity、
    ///    DefectWarehouseQuantity→ConcessionQuantity，且直接 Drop 了真正的源列 DefectScrapQuantity）——
    ///    本文件已手工改写为正确操作，快照（Designer）为正确终态，无需重新生成。
    /// </para>
    /// </summary>
    public partial class UnifyQualityInspectionDefectColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 新增列：让步支数 / 让步说明 / 备注
            migrationBuilder.AddColumn<int>(
                name: "ConcessionQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConcessionDescription",
                table: "QualityInspectionRecord",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remark",
                table: "QualityInspectionRecord",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // 2) 数据合并（必须早于删列）：严重次品支 = 返整 + 可入备库 + 入次品库
            //    三档全为 NULL（从未填写不合格信息）的行保持 NULL，不强制写 0
            migrationBuilder.Sql(@"
UPDATE [QualityInspectionRecord]
SET [DefectScrapQuantity] = ISNULL([DefectReworkQuantity], 0)
                           + ISNULL([DefectWarehouseQuantity], 0)
                           + ISNULL([DefectScrapQuantity], 0)
WHERE [DefectReworkQuantity] IS NOT NULL
   OR [DefectWarehouseQuantity] IS NOT NULL
   OR [DefectScrapQuantity] IS NOT NULL;");

            // 3) 入次品库支数 → 严重次品支（保留数据）
            migrationBuilder.RenameColumn(
                name: "DefectScrapQuantity",
                table: "QualityInspectionRecord",
                newName: "DefectTotalQuantity");

            // 4) 删除不再使用的列
            migrationBuilder.DropColumn(
                name: "CutLengthMatchType",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "QualifiedWeight",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectReworkQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectReworkWeight",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectWarehouseQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectWarehouseWeight",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectScrapWeight",
                table: "QualityInspectionRecord");
        }

        /// <inheritdoc />
        /// <remarks>
        /// ⚠️ 数据合并不可逆：回滚后 DefectScrapQuantity 只保留合并后的合计，
        ///    返整 / 可入备库两档不再拆分（还原为 NULL）。
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1) 严重次品支 → 入次品库支数（保留合计值）
            migrationBuilder.RenameColumn(
                name: "DefectTotalQuantity",
                table: "QualityInspectionRecord",
                newName: "DefectScrapQuantity");

            // 2) 恢复被删除的列（数据无法还原，均为 NULL）
            migrationBuilder.AddColumn<string>(
                name: "CutLengthMatchType",
                table: "QualityInspectionRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "QualifiedWeight",
                table: "QualityInspectionRecord",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectReworkQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectReworkWeight",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectWarehouseQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectWarehouseWeight",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectScrapWeight",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            // 3) 删除本迁移新增的列
            migrationBuilder.DropColumn(
                name: "ConcessionQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "ConcessionDescription",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "Remark",
                table: "QualityInspectionRecord");
        }
    }
}
