using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractFinishedOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubcontractFinishedOrder",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    SupplierName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OrderDate = table.Column<DateTime>(type: "date", nullable: false),
                    OutMaterialForm = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OutPlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    OutSpecification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OutQuantity = table.Column<int>(type: "int", nullable: false),
                    OutWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    ProcessContent = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RequiredRecoveryRate = table.Column<decimal>(type: "decimal(5,1)", nullable: false),
                    RequireRecoveryDate = table.Column<DateTime>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Sent"),
                    InQuantity = table.Column<int>(type: "int", nullable: true),
                    InWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractFinishedOrder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubcontractFinishedOrder_SupplierProfile_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "SupplierProfile",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractFinishedOrder_Status",
                table: "SubcontractFinishedOrder",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractFinishedOrder_SupplierId",
                table: "SubcontractFinishedOrder",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "UK_SubcontractFinishedOrder_OrderNo",
                table: "SubcontractFinishedOrder",
                column: "OrderNo",
                unique: true);

            // ---- 数据：回插「委外制成品」入库来源字典与出库类型枚举显示（幂等） ----
            migrationBuilder.Sql(@"
UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound';
UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound';
UPDATE DictValueDefinitions SET DisplayOrder = 6
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other';

IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing')
INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'InboundSourceKey', N'SubcontractManufacturing', N'委外制成品', 3, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

UPDATE EnumDisplayDefinitions SET DisplayOrder = 6
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut';

IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut')
INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'OutboundType', N'SubcontractManufacturingOut', N'委外制成品', 5, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubcontractFinishedOrder");

            // ---- 数据回退：删委外制成品条目，恢复 1~5 紧凑顺序 ----
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions
WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing';

UPDATE DictValueDefinitions SET DisplayOrder = 3
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound';
UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound';
UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other';

DELETE FROM EnumDisplayDefinitions
WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut';

UPDATE EnumDisplayDefinitions SET DisplayOrder = 5
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut';
");
        }
    }
}
