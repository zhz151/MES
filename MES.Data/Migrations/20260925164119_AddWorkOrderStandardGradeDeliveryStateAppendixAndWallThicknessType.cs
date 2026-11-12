using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderStandardGradeDeliveryStateAppendixAndWallThicknessType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryStateAppendix",
                table: "WorkOrder",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardGrade",
                table: "WorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WallThicknessType",
                table: "WorkOrder",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Bilateral");

            // ── 存量回填（幂等，仅对新列） ──────────────────────────────
            // 1) 壁厚类型：与 WallThicknessTypeHelper.Compute 同一判据
            //    （仅下偏差为 0 且上偏差非 0 → 正；仅上偏差为 0 且下偏差非 0 → 负；其余含双零 → 均）
            migrationBuilder.Sql("""
                UPDATE [WorkOrder] SET [WallThicknessType] = N'Positive'
                WHERE [WallThicknessMinus] = 0 AND [WallThicknessPlus] <> 0;

                UPDATE [WorkOrder] SET [WallThicknessType] = N'Negative'
                WHERE [WallThicknessPlus] = 0 AND [WallThicknessMinus] <> 0;
                """);

            // 2) 交态附录 / 标准牌号：自源订单项次回填
            //    OrderItemIds 存的是「项次序号 Sequence」逗号串，取首个序号定位源项次；
            //    同一工单内的项次在生成时已通过合并校验（两字段为合并字段），故首个即可代表全部。
            migrationBuilder.Sql("""
                WITH src AS (
                    SELECT
                        wo.[Id] AS WorkOrderId,
                        oi.[DeliveryStateAppendix] AS DeliveryStateAppendix,
                        oi.[StandardGrade] AS StandardGrade
                    FROM [WorkOrder] wo
                    INNER JOIN [SalesOrder] so ON so.[OrderNumber] = wo.[SalesOrderNo]
                    INNER JOIN [OrderItem] oi
                        ON oi.[SalesOrderId] = so.[Id]
                       AND oi.[Sequence] = TRY_CAST(
                               LEFT(
                                   wo.[OrderItemIds],
                                   CASE
                                       WHEN CHARINDEX(',', wo.[OrderItemIds] + N',') > 0
                                           THEN CHARINDEX(',', wo.[OrderItemIds] + N',') - 1
                                       ELSE LEN(wo.[OrderItemIds])
                                   END
                               ) AS int)
                    WHERE wo.[OrderItemIds] IS NOT NULL AND LEN(wo.[OrderItemIds]) > 0
                )
                UPDATE wo
                   SET wo.[DeliveryStateAppendix] = src.[DeliveryStateAppendix],
                       wo.[StandardGrade] = src.[StandardGrade]
                FROM [WorkOrder] wo
                INNER JOIN src ON src.WorkOrderId = wo.[Id]
                WHERE (wo.[DeliveryStateAppendix] IS NULL OR wo.[StandardGrade] IS NULL)
                  AND (src.[DeliveryStateAppendix] IS NOT NULL OR src.[StandardGrade] IS NOT NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryStateAppendix",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "StandardGrade",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "WallThicknessType",
                table: "WorkOrder");
        }
    }
}
