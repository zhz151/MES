using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPbiOutboundRecordUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 前置校验：若已存在重复的出库记录引用，直接中止并给出中文提示，
            // 避免索引创建失败抛出的英文原样、也避免任何"静默删重复行"的处理。
            migrationBuilder.Sql(@"
IF EXISTS (
    SELECT 1 FROM [ProductionBatchInventory]
    WHERE [OutboundRecordId] IS NOT NULL
    GROUP BY [OutboundRecordId]
    HAVING COUNT(*) > 1
)
    RAISERROR('生产批次投料来源明细中存在重复的出库记录引用（OutboundRecordId 重复），无法创建唯一索引。请先核对并修正重复数据后重试。', 16, 1);");

            migrationBuilder.DropIndex(
                name: "IX_PBI_OutboundRecordId",
                table: "ProductionBatchInventory");

            migrationBuilder.CreateIndex(
                name: "UK_PBI_OutboundRecordId",
                table: "ProductionBatchInventory",
                column: "OutboundRecordId",
                unique: true,
                filter: "[OutboundRecordId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_PBI_OutboundRecordId",
                table: "ProductionBatchInventory");

            migrationBuilder.CreateIndex(
                name: "IX_PBI_OutboundRecordId",
                table: "ProductionBatchInventory",
                column: "OutboundRecordId");
        }
    }
}
