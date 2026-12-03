using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEntrustedInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EntrustedInventoryBatchId",
                table: "ProductionBatchInventory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EntrustedOutboundRecordId",
                table: "ProductionBatchInventory",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EntrustedInventoryBatch",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntrustedBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CustomerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OrderNo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    ProcessingBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MaterialForm = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ManufacturingStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ManufacturingStatusAppendix = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    InitialQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    InitialWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false, defaultValue: 0m),
                    UnitWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    RemainingQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    RemainingWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false, defaultValue: 0m),
                    InboundDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntrustedInventoryBatch", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntrustedInventoryBatch_CustomerProfile_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "CustomerProfile",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "EntrustedOutboundRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntrustedInventoryBatchId = table.Column<int>(type: "int", nullable: false),
                    OutboundType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OrderNo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OutboundQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    OutboundWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false, defaultValue: 0m),
                    OutboundDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OperatorName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntrustedOutboundRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntrustedOutboundRecord_EntrustedInventoryBatch_EntrustedInventoryBatchId",
                        column: x => x.EntrustedInventoryBatchId,
                        principalTable: "EntrustedInventoryBatch",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PBI_EntrustedInventoryBatchId",
                table: "ProductionBatchInventory",
                column: "EntrustedInventoryBatchId");

            migrationBuilder.CreateIndex(
                name: "UK_PBI_EntrustedOutboundRecordId",
                table: "ProductionBatchInventory",
                column: "EntrustedOutboundRecordId",
                unique: true,
                filter: "[EntrustedOutboundRecordId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedInventoryBatch_CustomerId",
                table: "EntrustedInventoryBatch",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedInventoryBatch_OrderNo_Seq",
                table: "EntrustedInventoryBatch",
                columns: new[] { "OrderNo", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedInventoryBatch_ProcessingBatchNo",
                table: "EntrustedInventoryBatch",
                column: "ProcessingBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedInventoryBatch_Stage_Customer",
                table: "EntrustedInventoryBatch",
                columns: new[] { "Stage", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "UK_EntrustedInventoryBatch_No",
                table: "EntrustedInventoryBatch",
                column: "EntrustedBatchNo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedOutboundRecord_BatchId",
                table: "EntrustedOutboundRecord",
                column: "EntrustedInventoryBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_EntrustedOutboundRecord_OutboundDate",
                table: "EntrustedOutboundRecord",
                column: "OutboundDate");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionBatchInventory_EntrustedInventoryBatch_EntrustedInventoryBatchId",
                table: "ProductionBatchInventory",
                column: "EntrustedInventoryBatchId",
                principalTable: "EntrustedInventoryBatch",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionBatchInventory_EntrustedOutboundRecord_EntrustedOutboundRecordId",
                table: "ProductionBatchInventory",
                column: "EntrustedOutboundRecordId",
                principalTable: "EntrustedOutboundRecord",
                principalColumn: "Id");

            // 枚举显示配置：幂等补「对外加工」投料类型 + 两个新枚举（存量库 DbInitializer 的 !Any() 不会补）
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'BatchInputType' AND [Value] = 'EntrustedProcessing') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('BatchInputType', 'EntrustedProcessing', N'对外加工', 3, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");

            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInventoryStage' AND [Value] = 'Raw') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedInventoryStage', 'Raw', N'原料区', 1, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInventoryStage' AND [Value] = 'Finished') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedInventoryStage', 'Finished', N'成品区', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");

            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'RawIssue') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedOutboundType', 'RawIssue', N'对外原料生产出库', 1, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedOutboundType' AND [Value] = 'FinishedDeliver') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES ('EntrustedOutboundType', 'FinishedDeliver', N'对外成品交付出库', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回退枚举显示配置（仅删本迁移新增的行）
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'BatchInputType' AND [Value] = 'EntrustedProcessing';");
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedInventoryStage' AND [Value] IN ('Raw', 'Finished');");
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = 'EntrustedOutboundType' AND [Value] IN ('RawIssue', 'FinishedDeliver');");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionBatchInventory_EntrustedInventoryBatch_EntrustedInventoryBatchId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionBatchInventory_EntrustedOutboundRecord_EntrustedOutboundRecordId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropTable(
                name: "EntrustedOutboundRecord");

            migrationBuilder.DropTable(
                name: "EntrustedInventoryBatch");

            migrationBuilder.DropIndex(
                name: "IX_PBI_EntrustedInventoryBatchId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropIndex(
                name: "UK_PBI_EntrustedOutboundRecordId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "EntrustedInventoryBatchId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "EntrustedOutboundRecordId",
                table: "ProductionBatchInventory");
        }
    }
}
