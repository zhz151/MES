using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchNoToWeighingAndOutsource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductionRecordCutLine_SalesOrderNo",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropIndex(
                name: "IX_ProductionRecordCutLine_WorkOrderNo",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "ProductionRecordCutLine");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "ProductionRecordCutLine");

            migrationBuilder.AddColumn<string>(
                name: "ProductionBatchNo",
                table: "SectionOutsource",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionBatchNo",
                table: "BatchWeighing",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 存量回填：生产批号从批次表冗余过来（按外键 Id 取值，幂等）
            migrationBuilder.Sql(@"
UPDATE w SET w.ProductionBatchNo = b.ProductionBatchNo
FROM BatchWeighing w
INNER JOIN ProductionBatch b ON b.Id = w.ProductionBatchId
WHERE w.ProductionBatchNo IS NULL;");

            migrationBuilder.Sql(@"
UPDATE s SET s.ProductionBatchNo = b.ProductionBatchNo
FROM SectionOutsource s
INNER JOIN ProductionBatch b ON b.Id = s.ProductionBatchId
WHERE s.ProductionBatchNo IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_SectionOutsource_ProductionBatchNo",
                table: "SectionOutsource",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_BatchWeighing_ProductionBatchNo",
                table: "BatchWeighing",
                column: "ProductionBatchNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SectionOutsource_ProductionBatchNo",
                table: "SectionOutsource");

            migrationBuilder.DropIndex(
                name: "IX_BatchWeighing_ProductionBatchNo",
                table: "BatchWeighing");

            migrationBuilder.DropColumn(
                name: "ProductionBatchNo",
                table: "SectionOutsource");

            migrationBuilder.DropColumn(
                name: "ProductionBatchNo",
                table: "BatchWeighing");

            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "ProductionRecordCutLine",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "ProductionRecordCutLine",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 回滚时从批次表恢复工单号/订单号（幂等）
            migrationBuilder.Sql(@"
UPDATE c SET c.WorkOrderNo = b.WorkOrderNo, c.SalesOrderNo = b.SalesOrderNo
FROM ProductionRecordCutLine c
INNER JOIN ProductionRecord r ON r.Id = c.ProductionRecordId
INNER JOIN ProductionBatch b ON b.Id = r.ProductionBatchId
WHERE c.WorkOrderNo IS NULL AND c.SalesOrderNo IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_SalesOrderNo",
                table: "ProductionRecordCutLine",
                column: "SalesOrderNo");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_WorkOrderNo",
                table: "ProductionRecordCutLine",
                column: "WorkOrderNo");
        }
    }
}
