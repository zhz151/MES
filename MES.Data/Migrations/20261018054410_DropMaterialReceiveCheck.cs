using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropMaterialReceiveCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-10-18：「成检到料」报工模板类型随表一并删除，存量配置同步清理
            // ① 该类型的工位配置行直接删除（读列表时 Enum.Parse<ReportTemplateType> 会因未知值抛异常）
            migrationBuilder.Sql("DELETE FROM Workstations WHERE ReportType = 'MaterialReceiveCheck';");
            // ② 枚举显示定义中的旧档一并删除，避免配置页出现死档
            migrationBuilder.Sql("DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'ReportTemplateType' AND Value = 'MaterialReceiveCheck';");

            migrationBuilder.DropTable(
                name: "MaterialReceiveCheck");

            migrationBuilder.DropIndex(
                name: "IX_QPT_MaterialReceiveCheckId",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "Checker",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "IsForceCompleted",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "MaterialReceiveCheckId",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "MaterialReceiveCheckItems",
                table: "Employees");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Checker",
                table: "QualityProcessTracking",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsForceCompleted",
                table: "QualityProcessTracking",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaterialReceiveCheckId",
                table: "QualityProcessTracking",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MaterialReceiveCheckItems",
                table: "Employees",
                type: "bit",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MaterialReceiveCheck",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    Checker = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DataSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    IsForceCompleted = table.Column<bool>(type: "bit", nullable: false),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, defaultValue: "检验"),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ReceiveDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialReceiveCheck", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialReceiveCheck_ProcessGroup_ProcessGroupId",
                        column: x => x.ProcessGroupId,
                        principalTable: "ProcessGroup",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MaterialReceiveCheck_ProductionBatch_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QPT_MaterialReceiveCheckId",
                table: "QualityProcessTracking",
                column: "MaterialReceiveCheckId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReceiveCheck_ProductionBatchId",
                table: "MaterialReceiveCheck",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReceiveCheck_ProductionBatchNo",
                table: "MaterialReceiveCheck",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialReceiveCheck_ReceiveDate",
                table: "MaterialReceiveCheck",
                column: "ReceiveDate");

            migrationBuilder.CreateIndex(
                name: "UK_MaterialReceiveCheck_ProcessGroup",
                table: "MaterialReceiveCheck",
                column: "ProcessGroupId",
                unique: true);
        }
    }
}
