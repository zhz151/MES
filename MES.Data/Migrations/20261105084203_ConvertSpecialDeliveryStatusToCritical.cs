using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConvertSpecialDeliveryStatusToCritical : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-05：全仓删除「订成-非交付态」概念，其本质即「临界成品」，统一归入 Critical / CriticalFinished。
            // 存量枚举字符串值一次性归并（幂等）。
            migrationBuilder.Sql(
                "UPDATE [PurchaseFinishedPlan] SET [ProductType] = N'Critical' WHERE [ProductType] = N'SpecialDeliveryStatus';");
            migrationBuilder.Sql(
                "UPDATE [ProductionBatch] SET [ManufacturingItem] = N'CriticalFinished' WHERE [ManufacturingItem] = N'SpecialDeliveryStatus';");
            migrationBuilder.Sql(
                "UPDATE [QualityProcessTracking] SET [ManufacturingItem] = N'CriticalFinished' WHERE [ManufacturingItem] = N'SpecialDeliveryStatus';");
            migrationBuilder.Sql(
                "UPDATE [InventoryBatch] SET [MaterialType] = N'CriticalFinished' WHERE [MaterialType] = N'SpecialDeliveryStatus';");
            migrationBuilder.Sql(
                "UPDATE [PurchaseOrder] SET [MaterialCategory] = N'CriticalFinished' WHERE [MaterialCategory] = N'SpecialDeliveryStatus';");

            // DbInitializer 的枚举显示配置为 `!Any()` 幂等播种，不会清理存量库中的废弃行 → 迁移内显式删除（幂等）。
            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions]
WHERE [Value] = N'SpecialDeliveryStatus'
  AND [EnumKey] IN (N'FinishedProductType', N'MaterialType');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 无法区分原临界成品与新归入的临界成品，回滚时不还原（仅保证枚举值合法）。
        }
    }
}
