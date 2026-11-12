using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveProductionMainSubNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WOLS_ProductionMainNo",
                table: "WorkOrderListSummary");

            migrationBuilder.DropIndex(
                name: "IX_WES_ProductionMainNo",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropIndex(
                name: "UK_WorkOrder_MainSub",
                table: "WorkOrder");

            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_ProductionMainNo",
                table: "InventoryBatch");

            migrationBuilder.DropIndex(
                name: "IX_FixedLengthWorkOrder_SalesOrderMainNoLength",
                table: "FixedLengthWorkOrder");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "ProductionSubNo",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProductionSubNo",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "ProductionSubNo",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "SnapshotProductionMainNo",
                table: "ProductionBatchWorkOrder");

            migrationBuilder.DropColumn(
                name: "SnapshotProductionSubNo",
                table: "ProductionBatchWorkOrder");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProductionSubNo",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "ProductionMainNo",
                table: "FixedLengthWorkOrder");

            // 工艺卡打印列布局：删除已废除的主号/次号种子行（列定义锚点 BlockKey|FieldKey）。
            // 打印侧 BuildFieldList 对 fieldMap 中不存在的 FieldKey 会跳过，故删除后仅剩配置页不再展示这两行。
            migrationBuilder.Sql("""
                DELETE FROM [ProcessCardColumnDefinitions]
                WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] IN (N'ProductionMainNo', N'ProductionSubNo');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "WorkOrderListSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProductionSubNo",
                table: "WorkOrderListSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProductionSubNo",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "WorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProductionSubNo",
                table: "WorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "QualityProcessTracking",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotProductionMainNo",
                table: "ProductionBatchWorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotProductionSubNo",
                table: "ProductionBatchWorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "ProductionBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ProductionSubNo",
                table: "ProductionBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionMainNo",
                table: "FixedLengthWorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_WOLS_ProductionMainNo",
                table: "WorkOrderListSummary",
                column: "ProductionMainNo");

            migrationBuilder.CreateIndex(
                name: "IX_WES_ProductionMainNo",
                table: "WorkOrderExecutionSummary",
                column: "ProductionMainNo");

            migrationBuilder.CreateIndex(
                name: "UK_WorkOrder_MainSub",
                table: "WorkOrder",
                columns: new[] { "SalesOrderNo", "ProductionMainNo", "ProductionSubNo" },
                unique: true,
                filter: "[ProductionSubNo] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_ProductionMainNo",
                table: "InventoryBatch",
                column: "ProductionMainNo");

            migrationBuilder.CreateIndex(
                name: "IX_FixedLengthWorkOrder_SalesOrderMainNoLength",
                table: "FixedLengthWorkOrder",
                columns: new[] { "SalesOrderNo", "ProductionMainNo", "Length" });

            // 撤销：恢复工艺卡打印列布局的主号/次号种子行（幂等）
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] = N'ProductionMainNo')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WorkOrder', N'ProductionMainNo', N'主号', 1, 1, 3, 2, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] = N'ProductionSubNo')
                    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WorkOrder', N'ProductionSubNo', N'次号', 1, 1, 4, 2, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }
    }
}
