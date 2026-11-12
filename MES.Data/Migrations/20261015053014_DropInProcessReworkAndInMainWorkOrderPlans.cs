using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInProcessReworkAndInMainWorkOrderPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InMainWorkOrderPlan");

            migrationBuilder.DropTable(
                name: "InProcessReworkPlanProcessGroup");

            migrationBuilder.DropTable(
                name: "InProcessReworkPlan");

            migrationBuilder.DropColumn(
                name: "InMainWorkOrderPlanTotalPieces",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InMainWorkOrderPlanTotalWeight",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InProcessReworkPlanTotalPieces",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InProcessReworkPlanTotalWeight",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InMainInputStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InMainInputWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InMainPlanWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InProcessReworkInputStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InProcessReworkInputWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InProcessReworkPlanWeight",
                table: "WorkOrderExecutionSummary");

            // 一并删除「在产改制 / 在产主工单」专用容差参数（两类用料已下线，代码零消费）
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters]
                WHERE [Category] = 'MaterialPlanTolerance'
                  AND [ParamKey] IN ('ProductionLower', 'ProductionUpper');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InMainWorkOrderPlanTotalPieces",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InMainWorkOrderPlanTotalWeight",
                table: "WorkOrderListSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InProcessReworkPlanTotalPieces",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InProcessReworkPlanTotalWeight",
                table: "WorkOrderListSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InMainInputStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "InMainInputWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "InMainPlanWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "InProcessReworkInputStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "InProcessReworkInputWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "InProcessReworkPlanWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "InMainWorkOrderPlan",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AllocatedQuantity = table.Column<int>(type: "int", nullable: true),
                    AllocatedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    MainWorkOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PlanDate = table.Column<DateTime>(type: "date", nullable: false),
                    PlanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Planned"),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ProductionRatio = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RequiredDate = table.Column<DateTime>(type: "date", nullable: true),
                    StandardCycle = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WorkOrderId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InMainWorkOrderPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InProcessReworkPlan",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchTagNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    InputMultiple = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    LengthStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PlanDate = table.Column<DateTime>(type: "date", nullable: false),
                    PlanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Planned"),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RequiredDate = table.Column<DateTime>(type: "date", nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    StandardCycle = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UsedQuantity = table.Column<int>(type: "int", nullable: true),
                    UsedWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    WorkOrderId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InProcessReworkPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InProcessReworkPlanProcessGroup",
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
                    InProcessReworkPlanId = table.Column<int>(type: "int", nullable: false),
                    InnerDieSpec = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    InnerGrinding = table.Column<int>(type: "int", nullable: true),
                    InnerPolish = table.Column<int>(type: "int", nullable: true),
                    Inspection = table.Column<int>(type: "int", nullable: true),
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
                    table.PrimaryKey("PK_InProcessReworkPlanProcessGroup", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InProcessReworkPlanProcessGroup_InProcessReworkPlan_InProcessReworkPlanId",
                        column: x => x.InProcessReworkPlanId,
                        principalTable: "InProcessReworkPlan",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InMainWorkOrderPlan_PlanStatus",
                table: "InMainWorkOrderPlan",
                column: "PlanStatus");

            migrationBuilder.CreateIndex(
                name: "IX_InMainWorkOrderPlan_ProductionBatchId",
                table: "InMainWorkOrderPlan",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_InMainWorkOrderPlan_WorkOrderId",
                table: "InMainWorkOrderPlan",
                column: "WorkOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_InProcessReworkPlan_PlanStatus",
                table: "InProcessReworkPlan",
                column: "PlanStatus");

            migrationBuilder.CreateIndex(
                name: "IX_InProcessReworkPlan_ProductionBatchId",
                table: "InProcessReworkPlan",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_InProcessReworkPlan_WorkOrderId",
                table: "InProcessReworkPlan",
                column: "WorkOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_InProcessReworkPlanPG_PlanId",
                table: "InProcessReworkPlanProcessGroup",
                column: "InProcessReworkPlanId");

            migrationBuilder.CreateIndex(
                name: "UK_InProcessReworkPlanPG_Seq",
                table: "InProcessReworkPlanProcessGroup",
                columns: new[] { "InProcessReworkPlanId", "SequenceNumber" },
                unique: true);

            // 撤销：恢复被删除的两个容差参数（沿用原种子值）
            migrationBuilder.Sql("""
                INSERT INTO [ConfigParameters]
                    ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                VALUES
                    ('MaterialPlanTolerance', '工单-用料计划执行容差', '工单', 'ProductionLower', 0.90, '对内-生产下限(90%)，在产改制/在产主工单', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), ''),
                    ('MaterialPlanTolerance', '工单-用料计划执行容差', '工单', 'ProductionUpper', 1.50, '对内-生产上限(150%)，在产改制/在产主工单', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }
    }
}
