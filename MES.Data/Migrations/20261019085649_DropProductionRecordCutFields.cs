using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropProductionRecordCutFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 第一步：幂等补回填（与 20261019082201 同一口径）。
            // 若第一步迁移之后又有新的定尺记录写入主表，这里确保它们的长度明细
            // 已经落到 ProductionRecordCutLine，避免随后删列造成数据丢失。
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

            // 第二步：删除「定尺多长度合并」遗留的重复父行。
            // 旧模型下同批次+生产模式+定尺工段的多长度各占一行（唯一索引按执行日期+长度放行）；
            // 新模型每组合法只允许一个父行，多长度全部下沉子表。
            // 判据从严：仅删除零支数、零重量、且自身无子行、
            // 而组内存在「已承载子行」的兄弟父行的空壳行。
            // 任何带数据的重复父行不会被删除，会由下面的唯一索引创建报错显式暴露，需人工处理。
            migrationBuilder.Sql(@"
DELETE r
FROM ProductionRecord r
WHERE r.FinishedCutLength IS NOT NULL
  AND ISNULL(r.Quantity, 0) = 0
  AND ISNULL(r.Weight, 0) = 0
  AND NOT EXISTS (
      SELECT 1
      FROM ProductionRecordCutLine c
      WHERE c.ProductionRecordId = r.Id
  )
  AND EXISTS (
      SELECT 1
      FROM ProductionRecord s
      WHERE s.Id <> r.Id
        AND s.ProductionBatchId = r.ProductionBatchId
        AND s.ProcessGroupId = r.ProcessGroupId
        AND s.SectionName = r.SectionName
        AND EXISTS (
            SELECT 1
            FROM ProductionRecordCutLine c2
            WHERE c2.ProductionRecordId = s.Id
        )
  );
");

            migrationBuilder.DropIndex(
                name: "UK_ProductionRecord_Section",
                table: "ProductionRecord");

            migrationBuilder.DropIndex(
                name: "UK_ProductionRecord_Section_Cut",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CompletedDataSource",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CutLengthMatchType",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CuttingMultiple",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "DataSource",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "FaceCutCount",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "FinishedCutLength",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "IsPreCut",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "LengthStatus",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "PostCutQuantity",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "SoakTime",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "SolutionTemperature",
                table: "ProductionRecord");

            migrationBuilder.CreateIndex(
                name: "UK_ProductionRecord_Section",
                table: "ProductionRecord",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_ProductionRecord_Section",
                table: "ProductionRecord");

            migrationBuilder.AddColumn<string>(
                name: "CompletedDataSource",
                table: "ProductionRecord",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CutLengthMatchType",
                table: "ProductionRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CuttingMultiple",
                table: "ProductionRecord",
                type: "decimal(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataSource",
                table: "ProductionRecord",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true,
                defaultValue: "MANUAL");

            migrationBuilder.AddColumn<int>(
                name: "FaceCutCount",
                table: "ProductionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinishedCutLength",
                table: "ProductionRecord",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPreCut",
                table: "ProductionRecord",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LengthStatus",
                table: "ProductionRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PostCutQuantity",
                table: "ProductionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SoakTime",
                table: "ProductionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SolutionTemperature",
                table: "ProductionRecord",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_ProductionRecord_Section",
                table: "ProductionRecord",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName" },
                unique: true,
                filter: "[FinishedCutLength] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UK_ProductionRecord_Section_Cut",
                table: "ProductionRecord",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName", "ExecDate", "FinishedCutLength" },
                unique: true,
                filter: "[FinishedCutLength] IS NOT NULL");
        }
    }
}
