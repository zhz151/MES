using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkOrderUnitClassAndCombinedItemNos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CombinedItemNos",
                table: "WorkOrderListSummary",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitClass",
                table: "WorkOrderListSummary",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "Y");

            migrationBuilder.AddColumn<string>(
                name: "CombinedItemNos",
                table: "WorkOrder",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "UnitClass",
                table: "WorkOrder",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "Y");

            // ===== 存量回填 =====
            // 单类由钢管制造类别推导（S=无缝管 / E=焊管 / Y=其它预留）。
            // 注意：UnitClass 列的 DEFAULT 'Y' 会把存量行全填为 Y，此处按 MaterialName 重算覆盖。
            migrationBuilder.Sql(
                "UPDATE [WorkOrder] SET [UnitClass] = CASE [MaterialName] " +
                "WHEN N'WeldedPipe' THEN N'E' WHEN N'SeamlessPipe' THEN N'S' ELSE N'Y' END;");

            migrationBuilder.Sql(
                "UPDATE [WorkOrderListSummary] SET [UnitClass] = CASE [MaterialName] " +
                "WHEN N'WeldedPipe' THEN N'E' WHEN N'SeamlessPipe' THEN N'S' ELSE N'Y' END;");

            // 合项次：由 OrderItemIds（逗号分隔的项次序号）一次性重算为压缩格式（升序去重 + 连续段用 "~" 压缩，
            // 段间用 ","，如 1~3 / 11,14~15），与 WorkOrderIdentityHelper.FormatCombinedItemNos 同口径。
            // 实现为 gaps-and-islands：拆分 → 去重升序 → 差值分组 → 每段 MIN/MAX → STRING_AGG 拼接。
            migrationBuilder.Sql(
                ";WITH [src] AS (" +
                "    SELECT w.[Id], TRY_CAST(LTRIM(RTRIM(s.[value])) AS INT) AS [Seq]" +
                "    FROM [WorkOrder] w" +
                "    CROSS APPLY STRING_SPLIT(w.[OrderItemIds], N',') s" +
                "    WHERE w.[OrderItemIds] IS NOT NULL AND w.[OrderItemIds] <> N''" +
                ")," +
                "[d] AS (" +
                "    SELECT DISTINCT [Id], [Seq] FROM [src] WHERE [Seq] IS NOT NULL AND [Seq] > 0" +
                ")," +
                "[grp] AS (" +
                "    SELECT [Id], [Seq], [Seq] - ROW_NUMBER() OVER (PARTITION BY [Id] ORDER BY [Seq]) AS [G] FROM [d]" +
                ")," +
                "[seg] AS (" +
                "    SELECT [Id], MIN([Seq]) AS [S], MAX([Seq]) AS [E] FROM [grp] GROUP BY [Id], [G]" +
                ")," +
                "[fmt] AS (" +
                "    SELECT [Id], STRING_AGG(CASE WHEN [S] = [E] THEN CAST([S] AS NVARCHAR(20))" +
                "                                 ELSE CAST([S] AS NVARCHAR(20)) + N'~' + CAST([E] AS NVARCHAR(20)) END, N',')" +
                "             WITHIN GROUP (ORDER BY [S]) AS [Combined]" +
                "    FROM [seg] GROUP BY [Id]" +
                ")" +
                "UPDATE w SET w.[CombinedItemNos] = ISNULL(f.[Combined], N'')" +
                "FROM [WorkOrder] w LEFT JOIN [fmt] f ON f.[Id] = w.[Id];");

            // WorkOrderListSummary 合项次与 WorkOrder 保持同源（列表页 DTO 取自该读模型）
            migrationBuilder.Sql(
                "UPDATE s SET s.[CombinedItemNos] = ISNULL(w.[CombinedItemNos], N'')" +
                "FROM [WorkOrderListSummary] s JOIN [WorkOrder] w ON w.[Id] = s.[WorkOrderId];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CombinedItemNos",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "UnitClass",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "CombinedItemNos",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "UnitClass",
                table: "WorkOrder");
        }
    }
}
