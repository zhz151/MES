using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameWarehouseBatchNoToInventoryBatchNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BatchNo",
                table: "InventoryPlan");

            migrationBuilder.RenameColumn(
                name: "SnapshotBatchNo",
                table: "ProductionBatchInventory",
                newName: "SnapshotInventoryBatchNo");

            migrationBuilder.RenameColumn(
                name: "SourceBatchNo",
                table: "ProductionBatch",
                newName: "SourceInventoryBatchNo");

            migrationBuilder.RenameColumn(
                name: "ReturnSourceBatchNo",
                table: "OutboundRecord",
                newName: "ReturnSourceInventoryBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "OutboundRecord",
                newName: "InventoryBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "InventoryBatch",
                newName: "InventoryBatchNo");

            migrationBuilder.RenameIndex(
                name: "UK_InventoryBatch_BatchNo",
                table: "InventoryBatch",
                newName: "UK_InventoryBatch_InventoryBatchNo");

            // 工艺卡打印列布局配置以「属性名」为锚点（BlockKey|FieldKey），属性改名后须同步，
            // 否则该列在配置表失配：Label/显隐退回前端默认值，配置界面还会残留一条永不命中的旧行。
            // 纯数据·幂等；Label 同步改为仓库侧新中文名「入库号」。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [FieldKey] = N'SourceInventoryBatchNo', [Label] = N'入库号'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'SourceBatchNo';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [FieldKey] = N'SourceBatchNo', [Label] = N'仓库批'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'SourceInventoryBatchNo';
                """);

            migrationBuilder.RenameColumn(
                name: "SnapshotInventoryBatchNo",
                table: "ProductionBatchInventory",
                newName: "SnapshotBatchNo");

            migrationBuilder.RenameColumn(
                name: "SourceInventoryBatchNo",
                table: "ProductionBatch",
                newName: "SourceBatchNo");

            migrationBuilder.RenameColumn(
                name: "ReturnSourceInventoryBatchNo",
                table: "OutboundRecord",
                newName: "ReturnSourceBatchNo");

            migrationBuilder.RenameColumn(
                name: "InventoryBatchNo",
                table: "OutboundRecord",
                newName: "BatchNo");

            migrationBuilder.RenameColumn(
                name: "InventoryBatchNo",
                table: "InventoryBatch",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "UK_InventoryBatch_InventoryBatchNo",
                table: "InventoryBatch",
                newName: "UK_InventoryBatch_BatchNo");

            migrationBuilder.AddColumn<string>(
                name: "BatchNo",
                table: "InventoryPlan",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");
        }
    }
}
