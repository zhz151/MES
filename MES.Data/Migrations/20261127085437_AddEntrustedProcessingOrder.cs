using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEntrustedProcessingOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EntrustedProcessingOrder",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CustomerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RegisterDate = table.Column<DateTime>(type: "date", nullable: false),
                    RequireDeliveryDate = table.Column<DateTime>(type: "date", nullable: true),
                    IncomingMaterialForm = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IncomingPlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    IncomingSpecification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IncomingQuantity = table.Column<int>(type: "int", nullable: false),
                    IncomingWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    IncomingManufacturingStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    IncomingManufacturingStatusAppendix = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ProcessContent = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DeliverySpecification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DeliveryManufacturingStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DeliveryManufacturingStatusAppendix = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DeliveryQuantity = table.Column<int>(type: "int", nullable: false),
                    DeliveryWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    RequiredDeliveryRate = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    PricingUnit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    IsForceCompleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntrustedProcessingOrder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntrustedProcessingOrder_CustomerProfile_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "CustomerProfile",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedProcessing_CustomerId",
                table: "EntrustedProcessingOrder",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedProcessing_RegisterDate",
                table: "EntrustedProcessingOrder",
                column: "RegisterDate");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedProcessing_Status",
                table: "EntrustedProcessingOrder",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UK_EntrustedProcessing_OrderNo_Seq",
                table: "EntrustedProcessingOrder",
                columns: new[] { "OrderNo", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EntrustedProcessingOrder");
        }
    }
}
