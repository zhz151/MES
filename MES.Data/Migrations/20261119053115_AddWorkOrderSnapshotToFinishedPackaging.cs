using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderSnapshotToFinishedPackaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 主表新增两列快照
            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 2) 存量回填：按生产批号 join 生产批次带出工单号/订单号；
            //    备料库去向（FinishedStock）按业务不变量恒为空，故跳过。
            migrationBuilder.Sql(@"
UPDATE r
   SET r.WorkOrderNo   = b.WorkOrderNo,
       r.SalesOrderNo  = b.SalesOrderNo
  FROM [FinishedPackagingRecord] r
  JOIN [ProductionBatch] b ON b.ProductionBatchNo = r.ProductionBatchNo
 WHERE r.PackagingDestination <> 'FinishedStock';");

            // 3) 子表删除冗余两列
            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "FinishedPackagingCutLine");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "FinishedPackagingCutLine");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1) 子表补回两列
            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "FinishedPackagingCutLine",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "FinishedPackagingCutLine",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 2) 用主表快照回填子表（尽力还原，避免回滚后明细丢工单号/订单号）
            migrationBuilder.Sql(@"
UPDATE c
   SET c.WorkOrderNo   = r.WorkOrderNo,
       c.SalesOrderNo  = r.SalesOrderNo
  FROM [FinishedPackagingCutLine] c
  JOIN [FinishedPackagingRecord] r ON r.Id = c.FinishedPackagingRecordId;");

            // 3) 主表删除两列
            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "FinishedPackagingRecord");
        }
    }
}
