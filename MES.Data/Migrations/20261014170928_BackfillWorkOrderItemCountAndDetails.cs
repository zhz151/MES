using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class BackfillWorkOrderItemCountAndDetails : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// 一次性回填 WorkOrder 的两个派生列（2026-10-15）。
        ///
        /// 背景：`TotalItemCount` / `ItemDetails` 是后加的列，早于其上线时创建的工单取默认值（0 / NULL），
        /// 故存量中存在缺口 —— 真库实测 `TotalItemCount = 0` 共 327 行；`ItemDetails` 为空共 337 行，
        /// 其中定尺族（Fixed / MultiFixed）173 行属缺口（其余 NonFixed / Range 为空属**设计如此**，不处理）。
        ///
        /// 口径与运行时 `WorkOrderService.CalculateAggregates` 完全一致：
        ///  · TotalItemCount = 本工单 `OrderItemIds` 在其所属订单（`SalesOrderNo`）内匹配到的 OrderItem 去重条数
        ///    （`OrderItem.Sequence` 是「项次号（订单内唯一）」，跨订单会重复，**必须带订单号限定**，否则会串到其它订单）；
        ///  · ItemDetails = 仅当工单级长度状态 ∈ {Fixed, MultiFixed}（等价于首项次级 Fixed）时生成；
        ///    逐项拼接 `{项次号}项,{最大长度}mm,{支数}支;`，仅收 `Quantity > 0 且 MaxLength > 0` 的项次，
        ///    顺序取 `OrderItemIds` 中的出现次序；无有效项次则保持 NULL。
        ///
        /// ⚠️ `MaxLength` 为 decimal(18,2)，C# 侧用 `{MaxLength:G29}` 输出会去掉末尾多余的 0
        /// （6183.00 → 6183、9605.80 → 9605.8），故 SQL 侧用
        /// `LEFT(v, LEN(v) - PATINDEX('%[^0]%', REVERSE(v)) + 1)` 去尾零，再单独剥掉可能残留的结尾小数点。
        /// 该公式已用真库 90 行「既有 ItemDetails」做对照回算，**0 处不一致**。
        ///
        /// 幂等：只更新当前仍为 0 / 空的缺口行，重复执行无副作用；不改动已有非空值。
        /// ⚠️ 依赖 `STRING_SPLIT(..., ',', 1)` 的序号参数，需数据库兼容级别 ≥ 160（本项目真库为 160）。
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- ① 总项次数：按 OrderItemIds 于本工单所属订单内匹配 OrderItem.Sequence 去重计数
                UPDATE w
                SET w.[TotalItemCount] = c.[Cnt]
                FROM [WorkOrder] w
                JOIN (
                    SELECT w2.[Id], COUNT(DISTINCT oi.[Id]) AS [Cnt]
                    FROM [WorkOrder] w2
                    CROSS APPLY STRING_SPLIT(w2.[OrderItemIds], ',') s
                    JOIN [OrderItem] oi ON oi.[Sequence] = TRY_CAST(LTRIM(RTRIM(s.[value])) AS int)
                    JOIN [SalesOrder] so ON so.[Id] = oi.[SalesOrderId] AND so.[OrderNumber] = w2.[SalesOrderNo]
                    WHERE w2.[TotalItemCount] = 0
                      AND w2.[OrderItemIds] IS NOT NULL AND w2.[OrderItemIds] <> ''
                    GROUP BY w2.[Id]
                ) c ON c.[Id] = w.[Id];

                -- ② 明细：仅定尺族工单且当前为空时回填
                UPDATE w
                SET w.[ItemDetails] = d.[Details]
                FROM [WorkOrder] w
                JOIN (
                    SELECT w2.[Id],
                           STRING_AGG(CONCAT(
                               oi.[Sequence], N'项,',
                               CASE WHEN RIGHT(x.[v], 1) = '.' THEN LEFT(x.[v], LEN(x.[v]) - 1) ELSE x.[v] END,
                               N'mm,', oi.[Quantity], N'支;'), N'')
                             WITHIN GROUP (ORDER BY s.[ordinal]) AS [Details]
                    FROM [WorkOrder] w2
                    CROSS APPLY STRING_SPLIT(w2.[OrderItemIds], ',', 1) s
                    JOIN [OrderItem] oi ON oi.[Sequence] = TRY_CAST(LTRIM(RTRIM(s.[value])) AS int)
                    JOIN [SalesOrder] so ON so.[Id] = oi.[SalesOrderId] AND so.[OrderNumber] = w2.[SalesOrderNo]
                    CROSS APPLY (
                        SELECT LEFT(CONVERT(varchar(50), oi.[MaxLength]),
                                    LEN(CONVERT(varchar(50), oi.[MaxLength]))
                                    - PATINDEX('%[^0]%', REVERSE(CONVERT(varchar(50), oi.[MaxLength]))) + 1) AS [v]
                    ) x
                    WHERE (w2.[ItemDetails] IS NULL OR w2.[ItemDetails] = N'')
                      AND w2.[LengthStatus] IN (N'Fixed', N'MultiFixed')
                      AND oi.[Quantity] IS NOT NULL AND oi.[Quantity] > 0
                      AND oi.[MaxLength] IS NOT NULL AND oi.[MaxLength] > 0
                    GROUP BY w2.[Id]
                ) d ON d.[Id] = w.[Id];
                """);
        }

        /// <inheritdoc />
        /// <remarks>不可逆：回填只补空缺，未覆盖原有非空值，故不回滚。</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
