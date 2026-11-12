using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchTechRequirementAndDropOrderItemIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrderItemIds",
                table: "ProductionBatch");

            migrationBuilder.AddColumn<string>(
                name: "ColorMarkRequirement",
                table: "ProductionBatch",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryStateAppendix",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EddyCurrent",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "Endoscopy",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "HydrostaticTest",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "LengthDeviation",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OtherRequirement",
                table: "ProductionBatch",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ovality",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PipeCap",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PmiInspection",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "PortColoring",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "PrintingContent",
                table: "ProductionBatch",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RadiographicTest",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "Roughness",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Straightness",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SurfaceInspection",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "SurfaceQuality",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UltrasonicTest",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            migrationBuilder.AddColumn<string>(
                name: "UnderwaterPressure",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");

            // 存量回填①：交态附录 ← 工单（批次开卡快照语义，工单已含该列）
            migrationBuilder.Sql(@"
UPDATE pb
SET pb.DeliveryStateAppendix = w.DeliveryStateAppendix
FROM ProductionBatch pb
INNER JOIN WorkOrder w ON w.WorkOrderNo = pb.WorkOrderNo
WHERE pb.DeliveryStateAppendix IS NULL
  AND w.DeliveryStateAppendix IS NOT NULL
  AND w.DeliveryStateAppendix <> '';");

            // 存量回填②：18 列技术要求 ← 订单技术要求
            // 关联链：批次 WorkOrderNo → 工单 (SalesOrderNo, OrderItemIds=项次序号逗号分隔)
            //        → OrderItem(OrderNumber, Sequence) → ProductRequirement.OrderItemId
            // 项次取首个序号（与 BatchService.LoadProductRequirementAsync 同口径）
            migrationBuilder.Sql(@"
UPDATE pb
SET pb.SurfaceQuality       = pr.SurfaceQuality,
    pb.LengthDeviation      = pr.LengthDeviation,
    pb.Straightness         = pr.Straightness,
    pb.Ovality              = pr.Ovality,
    pb.Roughness            = pr.Roughness,
    pb.PipeCap              = pr.PipeCap,
    pb.PmiInspection        = pr.PmiInspection,
    pb.SurfaceInspection    = pr.SurfaceInspection,
    pb.Endoscopy            = pr.Endoscopy,
    pb.HydrostaticTest      = pr.HydrostaticTest,
    pb.UnderwaterPressure   = pr.UnderwaterPressure,
    pb.EddyCurrent          = pr.EddyCurrent,
    pb.UltrasonicTest       = pr.UltrasonicTest,
    pb.PortColoring         = pr.PortColoring,
    pb.RadiographicTest     = pr.RadiographicTest,
    pb.PrintingContent      = pr.PrintingContent,
    pb.ColorMarkRequirement = pr.ColorMarkRequirement,
    pb.OtherRequirement     = pr.OtherRequirement
FROM ProductionBatch pb
INNER JOIN WorkOrder w ON w.WorkOrderNo = pb.WorkOrderNo
INNER JOIN OrderItem oi
    ON oi.OrderNumber = w.SalesOrderNo
   AND oi.Sequence = TRY_CONVERT(int, LTRIM(RTRIM(LEFT(w.OrderItemIds, CHARINDEX(',', w.OrderItemIds + ',') - 1))))
INNER JOIN ProductRequirement pr ON pr.OrderItemId = oi.Id
WHERE w.OrderItemIds IS NOT NULL AND w.OrderItemIds <> '';");

            // 存量清理：工艺卡「工单信息」区块的「项次ID」列配置行（字段已从实体删除）
            migrationBuilder.Sql(@"
DELETE FROM ProcessCardColumnDefinitions
WHERE BlockKey = 'WorkOrder' AND FieldKey = 'OrderItemIds';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColorMarkRequirement",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "DeliveryStateAppendix",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "HydrostaticTest",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "LengthDeviation",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "OtherRequirement",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "Ovality",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "PipeCap",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "PmiInspection",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "PrintingContent",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "RadiographicTest",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "Roughness",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "Straightness",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "SurfaceInspection",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "SurfaceQuality",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "UltrasonicTest",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "UnderwaterPressure",
                table: "ProductionBatch");

            migrationBuilder.AddColumn<string>(
                name: "OrderItemIds",
                table: "ProductionBatch",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");
        }
    }
}
