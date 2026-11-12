using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionRecordCutLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProductionRecordCutLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductionRecordId = table.Column<int>(type: "int", nullable: false),
                    FinishedCutLength = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    PostCutQuantity = table.Column<int>(type: "int", nullable: true),
                    IsPreCut = table.Column<bool>(type: "bit", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionRecordCutLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductionRecordCutLine_ProductionRecord_ProductionRecordId",
                        column: x => x.ProductionRecordId,
                        principalTable: "ProductionRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_BatchNo",
                table: "ProductionRecordCutLine",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_SalesOrderNo",
                table: "ProductionRecordCutLine",
                column: "SalesOrderNo");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecordCutLine_WorkOrderNo",
                table: "ProductionRecordCutLine",
                column: "WorkOrderNo");

            migrationBuilder.CreateIndex(
                name: "UK_ProductionRecordCutLine_Record_Length",
                table: "ProductionRecordCutLine",
                columns: new[] { "ProductionRecordId", "FinishedCutLength" },
                unique: true);

            // 存量回填：将现有定尺记录（FinishedCutLength 非空）按
            // (批次, 生产模式, 工段, 执行日期) 分组，组内最早一行作为父记录，
            // 每行的长度/切后支数/预成切复制为一条子表行。
            // 注意：本步只复制，不删除也不修改主表任何数据。
            migrationBuilder.Sql(@"
INSERT INTO ProductionRecordCutLine
    (ProductionRecordId, FinishedCutLength, PostCutQuantity, IsPreCut, SortOrder,
     ProductionBatchNo, WorkOrderNo, SalesOrderNo,
     CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT
    g.HeadId,
    r.FinishedCutLength,
    r.PostCutQuantity,
    r.IsPreCut,
    ROW_NUMBER() OVER (
        PARTITION BY r.ProductionBatchId, r.ProcessGroupId, r.SectionName, r.ExecDate
        ORDER BY r.Id) AS SortOrder,
    b.ProductionBatchNo,
    b.WorkOrderNo,
    b.SalesOrderNo,
    SYSDATETIMEOFFSET(), N'system',
    SYSDATETIMEOFFSET(), N'system'
FROM ProductionRecord r
INNER JOIN ProductionBatch b ON b.Id = r.ProductionBatchId
INNER JOIN (
    SELECT ProductionBatchId, ProcessGroupId, SectionName, ExecDate, MIN(Id) AS HeadId
    FROM ProductionRecord
    WHERE FinishedCutLength IS NOT NULL
    GROUP BY ProductionBatchId, ProcessGroupId, SectionName, ExecDate
) g ON g.ProductionBatchId = r.ProductionBatchId
   AND g.ProcessGroupId = r.ProcessGroupId
   AND g.SectionName = r.SectionName
   AND g.ExecDate = r.ExecDate
WHERE r.FinishedCutLength IS NOT NULL
  AND NOT EXISTS (
      SELECT 1
      FROM ProductionRecordCutLine c
      WHERE c.ProductionRecordId = g.HeadId
        AND c.FinishedCutLength = r.FinishedCutLength
  );
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductionRecordCutLine");
        }
    }
}
