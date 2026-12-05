using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExemptTransferColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TargetInboundBatchId",
                table: "OutboundRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TargetWarehouseId",
                table: "OutboundRecord",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboundRecord_TargetPending",
                table: "OutboundRecord",
                column: "TargetWarehouseId",
                filter: "[OutboundType] = 'ExemptTransferOut' AND [TargetInboundBatchId] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutboundRecord_TargetPending",
                table: "OutboundRecord");

            migrationBuilder.DropColumn(
                name: "TargetInboundBatchId",
                table: "OutboundRecord");

            migrationBuilder.DropColumn(
                name: "TargetWarehouseId",
                table: "OutboundRecord");
        }
    }
}
