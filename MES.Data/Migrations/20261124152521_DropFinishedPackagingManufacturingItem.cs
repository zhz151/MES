using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 成品包装：删除「制造物品」列（2026-11-24）。
    /// <para>包装单据不再承载生产追溯（制造物品 / 标准牌号 / 产品标准 / 生产工单号均已移出），
    /// 来源工单经生产批号反查生产批次可得；入库向锁定改按「归属工单是否为空」判定。</para>
    /// <para>同批数据修正：备料成品区去向的历史行归属工单一律置空（备料成品不属于某个工单）；
    /// 入库向枚举显示名与仓库区域命名对齐（成品库→订单成品区、备料库→备料成品区）。</para>
    /// </summary>
    public partial class DropFinishedPackagingManufacturingItem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 备料成品区去向的历史数据：归属工单恒为空
            migrationBuilder.Sql(
                "UPDATE FinishedPackagingRecord SET WorkOrderNo = NULL " +
                "WHERE PackagingDestination = N'FinishedStock' AND WorkOrderNo IS NOT NULL;");

            // 2) 入库向枚举显示名与「仓库管理」区域命名对齐（幂等：仅在旧显示名时更新）
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'订单成品区' " +
                "WHERE EnumKey = N'PackagingDestination' AND Value = N'FinishedGoods' AND DisplayName = N'成品库';");
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'备料成品区' " +
                "WHERE EnumKey = N'PackagingDestination' AND Value = N'FinishedStock' AND DisplayName = N'备料库';");

            // 3) 删除已被弃用的快照列
            migrationBuilder.DropColumn(
                name: "ManufacturingItem",
                table: "FinishedPackagingRecord");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManufacturingItem",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 按入库向回填（旧口径：备料库 = 备料 / 其余 = 订单）
            migrationBuilder.Sql(
                "UPDATE FinishedPackagingRecord SET ManufacturingItem = N'Stock' " +
                "WHERE PackagingDestination = N'FinishedStock';");
            migrationBuilder.Sql(
                "UPDATE FinishedPackagingRecord SET ManufacturingItem = N'Order' " +
                "WHERE ManufacturingItem IS NULL;");

            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'成品库' " +
                "WHERE EnumKey = N'PackagingDestination' AND Value = N'FinishedGoods' AND DisplayName = N'订单成品区';");
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'备料库' " +
                "WHERE EnumKey = N'PackagingDestination' AND Value = N'FinishedStock' AND DisplayName = N'备料成品区';");
        }
    }
}
