using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 成品包装（2026-11-16）：填充组「交货状态 / 交态附录」改用主生产批次的「制造状态 / 制态附录」。
    /// <para>纯列改名（`DeliveryState` → `ManufacturingStatus`、`DeliveryStateAppendix` → `ManufacturingStatusAppendix`，
    /// 长度 50 / 100 不变）。存量 6 行取值与所属批次 `ManufacturingStatus` 完全一致，无数据迁移。</para>
    /// </summary>
    public partial class RenamePackagingDeliveryStateToManufacturingStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "DeliveryStateAppendix",
                table: "FinishedPackagingRecord",
                newName: "ManufacturingStatusAppendix");

            migrationBuilder.RenameColumn(
                name: "DeliveryState",
                table: "FinishedPackagingRecord",
                newName: "ManufacturingStatus");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ManufacturingStatusAppendix",
                table: "FinishedPackagingRecord",
                newName: "DeliveryStateAppendix");

            migrationBuilder.RenameColumn(
                name: "ManufacturingStatus",
                table: "FinishedPackagingRecord",
                newName: "DeliveryState");
        }
    }
}
