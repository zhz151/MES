using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddColdRollDrawFirstInspection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ColdRollDrawFirstInspection",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InspectionTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Operator = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    EquipmentNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DataSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: false),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SectionName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SequenceNumber = table.Column<int>(type: "int", nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    InspectionQuantity = table.Column<int>(type: "int", nullable: false),
                    AppearanceResult = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    InnerHoleResult = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    OuterDiameterRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    WallThicknessRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LengthRange = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AdditionalProblemDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    MeetsRequirement = table.Column<bool>(type: "bit", nullable: false),
                    OnSiteAction = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ColdRollDrawFirstInspection", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ColdRollDrawFirstInspection_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ColdRollDrawFirstInspection_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ColdRollDrawFirstInspectionAttachment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FirstInspectionId = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_ColdRollDrawFirstInspectionAttachment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ColdRollDrawFirstInspectionAttachment_ColdRollDrawFirstInspection_FirstInspectionId",
                        column: x => x.FirstInspectionId,
                        principalTable: "ColdRollDrawFirstInspection",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ColdRollDrawFirstInspection_BatchId",
                table: "ColdRollDrawFirstInspection",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_ColdRollDrawFirstInspection_InspectionTime",
                table: "ColdRollDrawFirstInspection",
                column: "InspectionTime");

            migrationBuilder.CreateIndex(
                name: "IX_ColdRollDrawFirstInspection_ProcessGroupId",
                table: "ColdRollDrawFirstInspection",
                column: "ProcessGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ColdRollDrawFirstInspection_ProductionBatchNo",
                table: "ColdRollDrawFirstInspection",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_ColdRollDrawFirstInspectionAttachment_FirstInspectionId",
                table: "ColdRollDrawFirstInspectionAttachment",
                column: "FirstInspectionId");

            // 枚举显示配置：ReportTemplateType 新增「冷轧拔首检」；新增 FirstInspectionItemResult（光洁/点印/轧毛）
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'ReportTemplateType' AND [Value] = N'ColdRollDrawFirstInspection')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'ReportTemplateType', N'ColdRollDrawFirstInspection', N'冷轧拔首检', 8, N'报工模板类型：冷轧拔首检', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'FirstInspectionItemResult' AND [Value] = N'Smooth')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'FirstInspectionItemResult', N'Smooth', N'光洁', 1, N'冷轧拔首检检项结果：光洁', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'FirstInspectionItemResult' AND [Value] = N'SpotPrint')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'FirstInspectionItemResult', N'SpotPrint', N'点印', 2, N'冷轧拔首检检项结果：点印', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'FirstInspectionItemResult' AND [Value] = N'RollingBurr')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'FirstInspectionItemResult', N'RollingBurr', N'轧毛', 3, N'冷轧拔首检检项结果：轧毛', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                WHERE ([EnumKey] = N'ReportTemplateType' AND [Value] = N'ColdRollDrawFirstInspection')
                   OR [EnumKey] = N'FirstInspectionItemResult';
                """);

            migrationBuilder.DropTable(
                name: "ColdRollDrawFirstInspectionAttachment");

            migrationBuilder.DropTable(
                name: "ColdRollDrawFirstInspection");
        }
    }
}
