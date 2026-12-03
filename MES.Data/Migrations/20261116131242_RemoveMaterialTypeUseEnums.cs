using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-11-16：彻底删除 <c>MaterialType</c> 枚举，10 列改为 <c>MaterialForm</c>（荒管/半成品/成品管/圆棒）
    /// 或 <c>OrderMatch</c>（备料/订单成品/临界成品）。
    /// <para>
    /// 枚举均以字符串存储、列类型与长度不变，故无 DDL；本迁移只做存量数据重写：
    /// 旧 MaterialType 名（OrderFinished / CriticalFinished / Finished / Surplus …）→ 新枚举名。
    /// 每条语句幂等：重写后再执行为 0 行。
    /// </para>
    /// </summary>
    public partial class RemoveMaterialTypeUseEnums : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ── 1. 制造物品：旧 MaterialType 名 → OrderMatch（Stock=备料 / Order=订单成品 / Critical=临界成品）──
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch] SET [ManufacturingItem] = CASE [ManufacturingItem]
        WHEN N'OrderFinished'    THEN N'Order'
        WHEN N'CriticalFinished' THEN N'Critical'
        WHEN N'Finished'         THEN N'Stock'
        WHEN N'Surplus'          THEN N'Stock'
        ELSE [ManufacturingItem] END
WHERE [ManufacturingItem] IN (N'OrderFinished', N'CriticalFinished', N'Finished', N'Surplus');
");
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch] SET [ManufacturingItem] = N'Stock'
WHERE [ManufacturingItem] NOT IN (N'Stock', N'Order', N'Critical');
");

            // 成品包装记录的制造物品是开包时的字符串快照（实体仍为 string?），与新 OrderMatch 名对齐以便显示
            migrationBuilder.Sql(@"
UPDATE [FinishedPackagingRecord] SET [ManufacturingItem] = CASE [ManufacturingItem]
        WHEN N'OrderFinished'    THEN N'Order'
        WHEN N'CriticalFinished' THEN N'Critical'
        WHEN N'Finished'         THEN N'Stock'
        WHEN N'Surplus'          THEN N'Stock'
        ELSE [ManufacturingItem] END
WHERE [ManufacturingItem] IN (N'OrderFinished', N'CriticalFinished', N'Finished', N'Surplus');
");

            // ── 2. 物料形态：旧 MaterialType 名 → MaterialForm（RoughTube/SemiFinished/Finished/RoundBar）──
            // nullable = 该列允许为空（未知/历史脏值置 NULL，避免枚举反序列化抛异常）
            var formColumns = new (string Table, string Column, bool Nullable)[]
            {
                ("PurchaseOrder", "MaterialCategory", false),
                ("PurchaseSemiPlan", "RawMaterialType", false),
                ("SubcontractOrder", "OutMaterialCategory", false),
                ("SubcontractReturnItem", "MaterialCategory", false),
                ("FurnaceRegistration", "RawMaterialType", false),
                ("Ncr", "PipeCategory", false),
                ("RoundBarPiercingPlan", "RawMaterialType", false),
                ("ProductionBatch", "SourceMaterialType", true),
                ("SupplierProfile", "MaterialCategory", true),
            };

            foreach (var (table, column, nullable) in formColumns)
            {
                // 订单成品 / 临界成品 统一并入成品管
                migrationBuilder.Sql($@"
UPDATE [{table}] SET [{column}] = N'Finished'
WHERE [{column}] IN (N'OrderFinished', N'CriticalFinished');
");

                // 兜底：不在四档内的历史值（次品/在制/报废等）按列可空性处理
                migrationBuilder.Sql(nullable
                    ? $"UPDATE [{table}] SET [{column}] = NULL WHERE [{column}] IS NOT NULL AND [{column}] NOT IN (N'RoughTube', N'SemiFinished', N'Finished', N'RoundBar');"
                    : $"UPDATE [{table}] SET [{column}] = N'Finished' WHERE [{column}] NOT IN (N'RoughTube', N'SemiFinished', N'Finished', N'RoundBar');");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 反向映射（有损：MaterialForm.Finished 只能回退为 Finished，原始 OrderFinished/CriticalFinished 无法区分）
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch] SET [ManufacturingItem] = CASE [ManufacturingItem]
        WHEN N'Order'    THEN N'OrderFinished'
        WHEN N'Critical' THEN N'CriticalFinished'
        ELSE N'Finished' END
WHERE [ManufacturingItem] IN (N'Stock', N'Order', N'Critical');
");
            migrationBuilder.Sql(@"
UPDATE [FinishedPackagingRecord] SET [ManufacturingItem] = CASE [ManufacturingItem]
        WHEN N'Order'    THEN N'OrderFinished'
        WHEN N'Critical' THEN N'CriticalFinished'
        ELSE N'Finished' END
WHERE [ManufacturingItem] IN (N'Stock', N'Order', N'Critical');
");
        }
    }
}
