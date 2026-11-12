using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class Phase2MergeInspectionIntoQualityInspectionRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 先建合并后的新表（搬运数据前旧表仍在）
            migrationBuilder.CreateTable(
                name: "QualityInspectionRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SectionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    InspectionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EquipmentName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Inspector = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Weight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    QualifiedQuantity = table.Column<int>(type: "int", nullable: true),
                    QualifiedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    QualifiedConcessionQuantity = table.Column<int>(type: "int", nullable: true),
                    ConcessionRemark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DefectReworkQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectInProcessWarehouseQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectWarehouseQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectScrapQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectReturnQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectReworkWeight = table.Column<int>(type: "int", nullable: true),
                    DefectInProcessWarehouseWeight = table.Column<int>(type: "int", nullable: true),
                    DefectWarehouseWeight = table.Column<int>(type: "int", nullable: true),
                    DefectScrapWeight = table.Column<int>(type: "int", nullable: true),
                    DefectReturnWeight = table.Column<int>(type: "int", nullable: true),
                    DefectDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SourceUnit = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TagNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    FixedLength = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CutLengthMatchType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    NonFixedLengthRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OuterDiameterRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    WallThicknessRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LengthAllowanceRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Pressure = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    HoldTime = table.Column<int>(type: "int", nullable: true),
                    QualificationLevel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionStandard = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionGrade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InstrumentModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NdtMethod = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StandardSampleSize = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StandardSampleDefect = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProbeType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Couplant = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CalibrationFrequency = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionFrequency = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionSensitivity = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionPhase = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionSpeed = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DataSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityInspectionRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QualityInspectionRecord_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_QualityInspectionRecord_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "QualityInspectionRecordAttachment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QualityInspectionRecordId = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    StoredName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityInspectionRecordAttachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_QualityInspectionRecordAttachment_QualityInspectionRecord_QualityInspectionRecordId",
                        column: x => x.QualityInspectionRecordId,
                        principalTable: "QualityInspectionRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecord_BatchId",
                table: "QualityInspectionRecord",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecord_InspectionDate",
                table: "QualityInspectionRecord",
                column: "InspectionDate");

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecord_ProcessGroupId",
                table: "QualityInspectionRecord",
                column: "ProcessGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecord_ProductionBatchNo",
                table: "QualityInspectionRecord",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecord_SectionName",
                table: "QualityInspectionRecord",
                column: "SectionName");

            migrationBuilder.CreateIndex(
                name: "IX_QualityInspectionRecordAttachment_RecordId",
                table: "QualityInspectionRecordAttachment",
                column: "QualityInspectionRecordId");

            // 2) 搬运数据：过程检验行（SectionName 统一为「中途检」，理论重量 → Defect*Weight）
            //    成品检验行（SectionName = InspectionItem 枚举名，Id 整体平移避免与过程检 Id 冲突）
            //    附件按旧记录 Id 直连 / 平移后直连
            migrationBuilder.Sql(@"
DECLARE @ProcMaxId int = ISNULL((SELECT MAX([Id]) FROM [ProcessInspection]), 0);

SET IDENTITY_INSERT [QualityInspectionRecord] ON;

INSERT INTO [QualityInspectionRecord] (
    [Id],[ProductionBatchId],[ProcessGroupId],[ProcessName],[ManufacturingSpec],[SectionName],
    [SequenceNumber],[InspectionDate],[EquipmentName],[Inspector],[Shift],[Quantity],[Weight],
    [QualifiedQuantity],[QualifiedWeight],[QualifiedConcessionQuantity],[ConcessionRemark],
    [DefectReworkQuantity],[DefectInProcessWarehouseQuantity],[DefectWarehouseQuantity],[DefectScrapQuantity],[DefectReturnQuantity],
    [DefectReworkWeight],[DefectInProcessWarehouseWeight],[DefectWarehouseWeight],[DefectScrapWeight],[DefectReturnWeight],
    [DefectDescription],[SourceUnit],[TagNo],[ProductionBatchNo],[PlantGrade],[ProductStatus],
    [FixedLength],[CutLengthMatchType],[NonFixedLengthRange],[OuterDiameterRange],[WallThicknessRange],[LengthAllowanceRange],
    [Pressure],[HoldTime],[QualificationLevel],[InspectionStandard],[InspectionGrade],[InstrumentModel],[NdtMethod],
    [StandardSampleSize],[StandardSampleDefect],[ProbeType],[Couplant],[CalibrationFrequency],[DetectionFrequency],
    [DetectionSensitivity],[DetectionPhase],[DetectionSpeed],[Remark],[DataSource],
    [CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT
    p.[Id],p.[ProductionBatchId],p.[ProcessGroupId],p.[ProcessName],p.[ManufacturingSpec],N'InterProcessInspection',
    p.[SequenceNumber],p.[InspectionDate],p.[EquipmentName],p.[Inspector],p.[Shift],p.[Quantity],p.[Weight],
    p.[QualifiedQuantity],p.[QualifiedWeight],p.[QualifiedConcessionQuantity],p.[ConcessionRemark],
    p.[DefectReworkQuantity],NULL,p.[DefectWarehouseQuantity],p.[DefectScrapQuantity],p.[DefectReturnQuantity],
    p.[TheoreticalReworkWeight],NULL,p.[TheoreticalWarehouseWeight],p.[TheoreticalScrapWeight],p.[TheoreticalReturnWeight],
    p.[DefectDescription],p.[SourceUnit],p.[TagNo],p.[ProductionBatchNo],p.[PlantGrade],p.[ProductStatus],
    NULL,NULL,NULL,NULL,NULL,NULL,
    NULL,NULL,NULL,NULL,NULL,NULL,NULL,
    NULL,NULL,NULL,NULL,NULL,NULL,
    NULL,NULL,NULL,
    p.[Remark],ISNULL(p.[DataSource],N'MANUAL'),
    p.[CreatedTime],p.[CreatedBy],p.[UpdatedTime],p.[UpdatedBy]
FROM [ProcessInspection] p;

SET IDENTITY_INSERT [QualityInspectionRecord] OFF;

SET IDENTITY_INSERT [QualityInspectionRecord] ON;

INSERT INTO [QualityInspectionRecord] (
    [Id],[ProductionBatchId],[ProcessGroupId],[ProcessName],[ManufacturingSpec],[SectionName],
    [SequenceNumber],[InspectionDate],[EquipmentName],[Inspector],[Shift],[Quantity],[Weight],
    [QualifiedQuantity],[QualifiedWeight],[QualifiedConcessionQuantity],[ConcessionRemark],
    [DefectReworkQuantity],[DefectInProcessWarehouseQuantity],[DefectWarehouseQuantity],[DefectScrapQuantity],[DefectReturnQuantity],
    [DefectReworkWeight],[DefectInProcessWarehouseWeight],[DefectWarehouseWeight],[DefectScrapWeight],[DefectReturnWeight],
    [DefectDescription],[SourceUnit],[TagNo],[ProductionBatchNo],[PlantGrade],[ProductStatus],
    [FixedLength],[CutLengthMatchType],[NonFixedLengthRange],[OuterDiameterRange],[WallThicknessRange],[LengthAllowanceRange],
    [Pressure],[HoldTime],[QualificationLevel],[InspectionStandard],[InspectionGrade],[InstrumentModel],[NdtMethod],
    [StandardSampleSize],[StandardSampleDefect],[ProbeType],[Couplant],[CalibrationFrequency],[DetectionFrequency],
    [DetectionSensitivity],[DetectionPhase],[DetectionSpeed],[Remark],[DataSource],
    [CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT
    f.[Id] + @ProcMaxId,f.[ProductionBatchId],f.[ProcessGroupId],f.[ProcessName],NULL,f.[InspectionItem],
    0,f.[InspectionDate],f.[EquipmentName],f.[Operator],f.[Shift],f.[Quantity],f.[Weight],
    f.[QualifiedQuantity],f.[QualifiedWeight],f.[QualifiedConcessionQuantity],f.[ConcessionRemark],
    f.[DefectReworkQuantity],f.[DefectInProcessWarehouseQuantity],f.[DefectWarehouseQuantity],f.[DefectScrapQuantity],f.[DefectReturnQuantity],
    f.[DefectReworkWeight],f.[DefectInProcessWarehouseWeight],f.[DefectWarehouseWeight],f.[DefectScrapWeight],f.[DefectReturnWeight],
    f.[DefectDescription],NULL,NULL,f.[ProductionBatchNo],NULL,NULL,
    f.[FixedLength],f.[CutLengthMatchType],f.[NonFixedLengthRange],f.[OuterDiameterRange],f.[WallThicknessRange],f.[LengthAllowanceRange],
    f.[Pressure],f.[HoldTime],f.[QualificationLevel],f.[InspectionStandard],f.[InspectionGrade],f.[InstrumentModel],f.[NdtMethod],
    f.[StandardSampleSize],f.[StandardSampleDefect],f.[ProbeType],f.[Couplant],f.[CalibrationFrequency],f.[DetectionFrequency],
    f.[DetectionSensitivity],f.[DetectionPhase],f.[DetectionSpeed],f.[Remark],ISNULL(f.[DataSource],N'MANUAL'),
    f.[CreatedTime],f.[CreatedBy],f.[UpdatedTime],f.[UpdatedBy]
FROM [FinalInspection] f;

SET IDENTITY_INSERT [QualityInspectionRecord] OFF;

INSERT INTO [QualityInspectionRecordAttachment] (
    [QualityInspectionRecordId],[FileName],[StoredName],[ContentType],[SizeBytes],[SortOrder],
    [CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT
    a.[ProcessInspectionId],a.[FileName],a.[StoredName],a.[ContentType],a.[SizeBytes],a.[SortOrder],
    a.[CreatedTime],a.[CreatedBy],a.[UpdatedTime],a.[UpdatedBy]
FROM [ProcessInspectionAttachment] a;

INSERT INTO [QualityInspectionRecordAttachment] (
    [QualityInspectionRecordId],[FileName],[StoredName],[ContentType],[SizeBytes],[SortOrder],
    [CreatedTime],[CreatedBy],[UpdatedTime],[UpdatedBy])
SELECT
    a.[FinalInspectionId] + @ProcMaxId,a.[FileName],a.[StoredName],a.[ContentType],a.[SizeBytes],a.[SortOrder],
    a.[CreatedTime],a.[CreatedBy],a.[UpdatedTime],a.[UpdatedBy]
FROM [FinalInspectionAttachment] a;
");

            // 3) 数据搬运完成后再删旧表
            migrationBuilder.DropTable(
                name: "FinalInspectionAttachment");

            migrationBuilder.DropTable(
                name: "ProcessInspectionAttachment");

            migrationBuilder.DropTable(
                name: "FinalInspection");

            migrationBuilder.DropTable(
                name: "ProcessInspection");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QualityInspectionRecordAttachment");

            migrationBuilder.DropTable(
                name: "QualityInspectionRecord");

            migrationBuilder.CreateTable(
                name: "FinalInspection",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    CalibrationFrequency = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ConcessionRemark = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Couplant = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CutLengthMatchType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DataSource = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DefectDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DefectInProcessWarehouseQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectInProcessWarehouseWeight = table.Column<int>(type: "int", nullable: true),
                    DefectReturnQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectReturnWeight = table.Column<int>(type: "int", nullable: true),
                    DefectReworkQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectReworkWeight = table.Column<int>(type: "int", nullable: true),
                    DefectScrapQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectScrapWeight = table.Column<int>(type: "int", nullable: true),
                    DefectWarehouseQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectWarehouseWeight = table.Column<int>(type: "int", nullable: true),
                    DetectionFrequency = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionPhase = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionSensitivity = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DetectionSpeed = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    EquipmentName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FixedLength = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    HoldTime = table.Column<int>(type: "int", nullable: true),
                    InspectionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    InspectionGrade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionItem = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    InspectionStandard = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InstrumentModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LengthAllowanceRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NdtMethod = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NonFixedLengthRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Operator = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OuterDiameterRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Pressure = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    ProbeType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    QualificationLevel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    QualifiedConcessionQuantity = table.Column<int>(type: "int", nullable: true),
                    QualifiedQuantity = table.Column<int>(type: "int", nullable: true),
                    QualifiedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    StandardSampleDefect = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StandardSampleSize = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WallThicknessRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Weight = table.Column<decimal>(type: "decimal(18,3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalInspection", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinalInspection_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_FinalInspection_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProcessInspection",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ConcessionRemark = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DataSource = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DefectDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DefectReturnQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectReworkQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectScrapQuantity = table.Column<int>(type: "int", nullable: true),
                    DefectWarehouseQuantity = table.Column<int>(type: "int", nullable: true),
                    EquipmentName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Inspector = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ProductStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    QualifiedConcessionQuantity = table.Column<int>(type: "int", nullable: true),
                    QualifiedQuantity = table.Column<int>(type: "int", nullable: true),
                    QualifiedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SectionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceUnit = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TagNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    TheoreticalReturnWeight = table.Column<int>(type: "int", nullable: true),
                    TheoreticalReworkWeight = table.Column<int>(type: "int", nullable: true),
                    TheoreticalScrapWeight = table.Column<int>(type: "int", nullable: true),
                    TheoreticalWarehouseWeight = table.Column<int>(type: "int", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Weight = table.Column<decimal>(type: "decimal(18,3)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessInspection", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcessInspection_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProcessInspection_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FinalInspectionAttachment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FinalInspectionId = table.Column<int>(type: "int", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    StoredName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinalInspectionAttachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinalInspectionAttachment_FinalInspection_FinalInspectionId",
                        column: x => x.FinalInspectionId,
                        principalTable: "FinalInspection",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProcessInspectionAttachment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProcessInspectionId = table.Column<int>(type: "int", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    StoredName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessInspectionAttachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProcessInspectionAttachment_ProcessInspection_ProcessInspectionId",
                        column: x => x.ProcessInspectionId,
                        principalTable: "ProcessInspection",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_InspectionDate",
                table: "FinalInspection",
                column: "InspectionDate");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_InspectionItem",
                table: "FinalInspection",
                column: "InspectionItem");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_ProcessGroupId",
                table: "FinalInspection",
                column: "ProcessGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_ProductionBatchId",
                table: "FinalInspection",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspection_ProductionBatchNo",
                table: "FinalInspection",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspectionAttachment_InspectionId",
                table: "FinalInspectionAttachment",
                column: "FinalInspectionId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessInspection_BatchId",
                table: "ProcessInspection",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessInspection_InspectionDate",
                table: "ProcessInspection",
                column: "InspectionDate");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessInspection_ProcessGroupId",
                table: "ProcessInspection",
                column: "ProcessGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessInspection_ProductionBatchNo",
                table: "ProcessInspection",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_ProcessInspectionAttachment_InspectionId",
                table: "ProcessInspectionAttachment",
                column: "ProcessInspectionId");
        }
    }
}
