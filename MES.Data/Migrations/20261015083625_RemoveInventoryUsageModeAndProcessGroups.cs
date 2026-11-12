using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveInventoryUsageModeAndProcessGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "UsageMode",
                table: "InventoryPlan");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UsageMode",
                table: "InventoryPlan",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "All");

            migrationBuilder.CreateTable(
                name: "InventoryPlanProcessGroup",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BrightAnnealing = table.Column<int>(type: "int", nullable: true),
                    Chamfering = table.Column<int>(type: "int", nullable: true),
                    ClothPolish = table.Column<int>(type: "int", nullable: true),
                    ColdDraw = table.Column<int>(type: "int", nullable: true),
                    ColdRollDraw = table.Column<int>(type: "int", nullable: true),
                    ColorMark = table.Column<int>(type: "int", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Cut = table.Column<int>(type: "int", nullable: true),
                    Cut2 = table.Column<int>(type: "int", nullable: true),
                    CuttingTreatment = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Degrease = table.Column<int>(type: "int", nullable: true),
                    Dimension = table.Column<int>(type: "int", nullable: true),
                    EddyCurrent = table.Column<int>(type: "int", nullable: true),
                    EmulsionWash = table.Column<int>(type: "int", nullable: true),
                    Endoscopy = table.Column<int>(type: "int", nullable: true),
                    Extra1 = table.Column<int>(type: "int", nullable: true),
                    Extra2 = table.Column<int>(type: "int", nullable: true),
                    HeatTreatmentSoak = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    HeatTreatmentTemp = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    HydrostaticPressure = table.Column<int>(type: "int", nullable: true),
                    InnerDieSpec = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    InnerGrinding = table.Column<int>(type: "int", nullable: true),
                    InnerPolish = table.Column<int>(type: "int", nullable: true),
                    Inspection = table.Column<int>(type: "int", nullable: true),
                    InventoryPlanId = table.Column<int>(type: "int", nullable: false),
                    Lubrication = table.Column<int>(type: "int", nullable: true),
                    ManufacturingLength = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ManufacturingSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OilPipeCut = table.Column<int>(type: "int", nullable: true),
                    OtherDeformation = table.Column<int>(type: "int", nullable: true),
                    OuterDiameterTolerance = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    OuterPolish = table.Column<int>(type: "int", nullable: true),
                    OuterSpotGrinding = table.Column<int>(type: "int", nullable: true),
                    PMIInspection = table.Column<int>(type: "int", nullable: true),
                    Packing = table.Column<int>(type: "int", nullable: true),
                    Pickle = table.Column<int>(type: "int", nullable: true),
                    PortColoring = table.Column<int>(type: "int", nullable: true),
                    Printing = table.Column<int>(type: "int", nullable: true),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SandBlasting = table.Column<int>(type: "int", nullable: true),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    ShotBlasting = table.Column<int>(type: "int", nullable: true),
                    Solution = table.Column<int>(type: "int", nullable: true),
                    Straighten = table.Column<int>(type: "int", nullable: true),
                    ThicknessMeasure = table.Column<int>(type: "int", nullable: true),
                    Ultrasonic = table.Column<int>(type: "int", nullable: true),
                    UltrasonicWash = table.Column<int>(type: "int", nullable: true),
                    UnderwaterPneumatic = table.Column<int>(type: "int", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WallThicknessTolerance = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Warehouse = table.Column<int>(type: "int", nullable: true),
                    Welding = table.Column<int>(type: "int", nullable: true),
                    WeldingHead = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryPlanProcessGroup", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryPlanProcessGroup_InventoryPlan_InventoryPlanId",
                        column: x => x.InventoryPlanId,
                        principalTable: "InventoryPlan",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryPlanProcessGroup_PlanId",
                table: "InventoryPlanProcessGroup",
                column: "InventoryPlanId");

            migrationBuilder.CreateIndex(
                name: "UK_InventoryPlanProcessGroup_Seq",
                table: "InventoryPlanProcessGroup",
                columns: new[] { "InventoryPlanId", "SequenceNumber" },
                unique: true);
        }
    }
}
