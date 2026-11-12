using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 去油/酸洗入缸-出缸 1:1 合并进 ProductionRecord（2026-10-18）：
    ///  1) ProductionRecord 增加 5 个完工（出缸）列；
    ///  2) PicklingInRecord 826 行整体搬入（保留原 Id、ExecDate ← InDate），
    ///     并按 PicklingOutRecord 中最大 CompleteDate 的一条回填完工信息（双出缸只保留最晚一条）；
    ///  3) 删除 PicklingOutRecord / PicklingInRecord 两表。
    /// 核验基线（真库 zhou/MESSN 执行前）：In 826 行 / Out 812 行 / 无出缸 19 行 /
    ///   双出缸 5 组 / 与 ProductionRecord 键零重叠 / 原 Id 与 ProductionRecord 无冲突。
    /// </summary>
    public partial class Phase1MergePicklingIntoProductionRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CompletedDataSource",
                table: "ProductionRecord",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CompletedDate",
                table: "ProductionRecord",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletedOperator",
                table: "ProductionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletedRemark",
                table: "ProductionRecord",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletedShift",
                table: "ProductionRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // 入缸行整体搬入生产记录：ExecDate ← InDate，保留原 Id
            migrationBuilder.Sql(@"
SET IDENTITY_INSERT [ProductionRecord] ON;

INSERT INTO [ProductionRecord]
    ([Id], [ProductionBatchId], [ProcessGroupId], [ProcessName], [ManufacturingSpec],
     [SectionName], [SequenceNumber], [ExecDate], [EquipmentName], [Operator], [Shift],
     [Quantity], [Weight], [SolutionTemperature], [SoakTime], [ProductStatus], [IsPreCut],
     [LengthStatus], [CuttingMultiple], [FinishedCutLength], [CutLengthMatchType],
     [PostCutQuantity], [FaceCutCount], [TagNo], [PlantGrade], [Remark], [DataSource],
     [CompletedDate], [CompletedOperator], [CompletedShift], [CompletedRemark], [CompletedDataSource],
     [CreatedBy], [CreatedTime], [UpdatedBy], [UpdatedTime])
SELECT
    i.[Id], i.[ProductionBatchId], i.[ProcessGroupId], i.[ProcessName], i.[ManufacturingSpec],
    i.[SectionName], i.[SequenceNumber], i.[InDate], i.[EquipmentName], i.[Operator], i.[Shift],
    i.[Quantity], i.[Weight], NULL, NULL, i.[ProductStatus], NULL,
    NULL, NULL, NULL, NULL,
    NULL, NULL, i.[TagNo], i.[PlantGrade], i.[Remark], i.[DataSource],
    o.[CompleteDate], o.[Operator], o.[Shift], o.[Remark], o.[DataSource],
    i.[CreatedBy], i.[CreatedTime], i.[UpdatedBy], i.[UpdatedTime]
FROM [PicklingInRecord] i
OUTER APPLY (
    SELECT TOP (1) po.[CompleteDate], po.[Operator], po.[Shift], po.[Remark], po.[DataSource]
    FROM [PicklingOutRecord] po
    WHERE po.[PicklingInRecordId] = i.[Id]
    ORDER BY po.[CompleteDate] DESC, po.[Id] DESC
) o;

SET IDENTITY_INSERT [ProductionRecord] OFF;
");

            migrationBuilder.DropTable(
                name: "PicklingOutRecord");

            migrationBuilder.DropTable(
                name: "PicklingInRecord");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PicklingInRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DataSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true, defaultValue: "MANUAL"),
                    EquipmentName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Operator = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ProductStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SectionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false, defaultValue: "Soaking"),
                    TagNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Weight = table.Column<decimal>(type: "decimal(18,3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PicklingInRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PicklingInRecord_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PicklingInRecord_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PicklingOutRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PicklingInRecordId = table.Column<int>(type: "int", nullable: false),
                    CompleteDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DataSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true, defaultValue: "MANUAL"),
                    EquipmentName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Operator = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SectionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    TagNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Weight = table.Column<decimal>(type: "decimal(18,2)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PicklingOutRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PicklingOutRecord_PicklingInRecord_PicklingInRecordId",
                        column: x => x.PicklingInRecordId,
                        principalTable: "PicklingInRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // 回搬入缸行（保留原 Id）
            migrationBuilder.Sql(@"
SET IDENTITY_INSERT [PicklingInRecord] ON;

INSERT INTO [PicklingInRecord]
    ([Id], [ProductionBatchId], [ProcessGroupId], [ProcessName], [ManufacturingSpec],
     [SectionName], [SequenceNumber], [InDate], [EquipmentName], [Operator], [Shift],
     [Quantity], [Weight], [ProductStatus], [TagNo], [PlantGrade], [Remark], [DataSource], [Status],
     [CreatedBy], [CreatedTime], [UpdatedBy], [UpdatedTime])
SELECT
    r.[Id], r.[ProductionBatchId], r.[ProcessGroupId], r.[ProcessName], r.[ManufacturingSpec],
    r.[SectionName], r.[SequenceNumber], r.[ExecDate], r.[EquipmentName], r.[Operator], r.[Shift],
    r.[Quantity], r.[Weight], r.[ProductStatus], r.[TagNo], r.[PlantGrade], r.[Remark], r.[DataSource],
    CASE WHEN r.[CompletedDate] IS NULL THEN 'Soaking' ELSE 'Completed' END,
    r.[CreatedBy], r.[CreatedTime], r.[UpdatedBy], r.[UpdatedTime]
FROM [ProductionRecord] r
WHERE r.[SectionName] IN ('Degrease', 'Pickle');

SET IDENTITY_INSERT [PicklingInRecord] OFF;

INSERT INTO [PicklingOutRecord]
    ([PicklingInRecordId], [CompleteDate], [CreatedBy], [CreatedTime], [DataSource],
     [EquipmentName], [ManufacturingSpec], [Operator], [PlantGrade], [ProcessName],
     [ProductStatus], [ProductionBatchId], [ProductionBatchNo], [Quantity], [Remark],
     [SectionName], [Shift], [TagNo], [UpdatedBy], [UpdatedTime], [Weight])
SELECT
    r.[Id], r.[CompletedDate], r.[UpdatedBy], GETDATE(), ISNULL(r.[CompletedDataSource], 'MANUAL'),
    r.[EquipmentName], r.[ManufacturingSpec], r.[CompletedOperator], r.[PlantGrade], r.[ProcessName],
    r.[ProductStatus], r.[ProductionBatchId], b.[ProductionBatchNo], r.[Quantity], r.[CompletedRemark],
    r.[SectionName], r.[CompletedShift], r.[TagNo], r.[UpdatedBy], GETDATE(), r.[Weight]
FROM [ProductionRecord] r
LEFT JOIN [ProductionBatch] b ON b.[Id] = r.[ProductionBatchId]
WHERE r.[SectionName] IN ('Degrease', 'Pickle') AND r.[CompletedDate] IS NOT NULL;

DELETE FROM [ProductionRecord] WHERE [SectionName] IN ('Degrease', 'Pickle');
");

            migrationBuilder.CreateIndex(
                name: "IX_PicklingInRecord_BatchId",
                table: "PicklingInRecord",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_PicklingInRecord_ProcessGroupId",
                table: "PicklingInRecord",
                column: "ProcessGroupId");

            migrationBuilder.CreateIndex(
                name: "UK_PicklingInRecord_Section",
                table: "PicklingInRecord",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PicklingOutRecord_InRecordId",
                table: "PicklingOutRecord",
                column: "PicklingInRecordId");

            migrationBuilder.DropColumn(
                name: "CompletedDataSource",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CompletedDate",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CompletedOperator",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CompletedRemark",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "CompletedShift",
                table: "ProductionRecord");
        }
    }
}
