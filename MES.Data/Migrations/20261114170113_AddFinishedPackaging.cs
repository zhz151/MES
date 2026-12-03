using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinishedPackaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FinishedPackagingRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PackagingDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Operator = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    AdditionalBatchNos = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    Weight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    PackageRemark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ManufacturingItem = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    HeatNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    StandardGrade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StandardCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DeliveryState = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DeliveryStateAppendix = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LengthStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Meters = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    TheoreticalWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinishedPackagingRecord", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FinishedPackagingCutLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FinishedPackagingRecordId = table.Column<int>(type: "int", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    OrderItemSequence = table.Column<int>(type: "int", nullable: true),
                    Length = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FinishedPackagingCutLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FinishedPackagingCutLine_FinishedPackagingRecord_FinishedPackagingRecordId",
                        column: x => x.FinishedPackagingRecordId,
                        principalTable: "FinishedPackagingRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FinishedPackagingCutLine_RecordId",
                table: "FinishedPackagingCutLine",
                column: "FinishedPackagingRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_FinishedPackagingRecord_PackagingDate",
                table: "FinishedPackagingRecord",
                column: "PackagingDate");

            migrationBuilder.CreateIndex(
                name: "IX_FinishedPackagingRecord_ProductionBatchNo",
                table: "FinishedPackagingRecord",
                column: "ProductionBatchNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FinishedPackagingCutLine");

            migrationBuilder.DropTable(
                name: "FinishedPackagingRecord");
        }
    }
}
