using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 工单号直接替换：{订单号}-{主号}-{次号} → {订单号}:{合项次}（用户 2026-10-12 拍板「直接替换，不新增字段」）。
    /// <para>⚠️ 纯数据迁移，不改表结构。执行顺序两条铁律：</para>
    /// <para>1) 冗余快照表必须先改（此时 JOIN 用的还是 WorkOrder 的旧号）；</para>
    /// <para>2) WorkOrder 本体必须最后改（否则冗余表的 JOIN 条件全部失配 → 静默改不到）。</para>
    /// <para>哨兵值「非工单」(WorkOrderNoSentinel.NotWorkOrder) 天然不匹配任何 WorkOrder → 保持原值（真库 47 行：
    /// ProductionBatch 32 / QualityProcessTracking 14 / Ncr 1）。</para>
    /// <para>⚠️ BatchWorkOrderLink（905 行）是死表（全仓无实体、无任何引用），其 RefWorkOrderNo 存旧 ERP 主号，
    /// 有意不纳入本次回填。新值最大长度 23 ≤ 列宽 50，唯一索引（WorkOrder 单列唯一 / ProductionBatchWorkOrder 复合）实测 0 冲突。</para>
    /// </summary>
    public partial class ReplaceWorkOrderNoWithOrderNoCombinedItemNos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- 1) 冗余快照表（14 张 · 按旧工单号 JOIN WorkOrder 取新号）----
            migrationBuilder.Sql("""
                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [WorkOrderListSummary] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [WorkOrderExecutionSummary] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [FixedLengthWorkOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [ProductionBatch] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [ProductionBatchWorkOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [QualityProcessTracking] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [InventoryBatch] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [OutboundRecord] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [Ncr] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [NonconformingFeedback] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [InspectionPatrol] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[MainWorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [InMainWorkOrderPlan] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[MainWorkOrderNo];

                UPDATE s SET s.[SourceWorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [PurchaseOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[SourceWorkOrderNo];

                UPDATE s SET s.[SourceWorkOrderNo] = w.[SalesOrderNo] + N':' + w.[CombinedItemNos]
                  FROM [SubcontractReturnItem] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[SourceWorkOrderNo];
                """);

            // ---- 2) WorkOrder 本体（必须最后；幂等：已为新格式者跳过）----
            migrationBuilder.Sql("""
                UPDATE [WorkOrder]
                   SET [WorkOrderNo] = [SalesOrderNo] + N':' + [CombinedItemNos]
                 WHERE [CombinedItemNos] IS NOT NULL AND [CombinedItemNos] <> N''
                   AND [WorkOrderNo] <> [SalesOrderNo] + N':' + [CombinedItemNos];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回退顺序与 Up 镜像：冗余表先按新号 JOIN（此时 WorkOrder 仍是新号）→ 本体最后改回旧格式。
            // 旧格式恒为 {订单号}-{主号}-{次号}（真库实测 ProductionSubNo 全非空，含非定尺的 F0）。
            migrationBuilder.Sql("""
                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [WorkOrderListSummary] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [WorkOrderExecutionSummary] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [FixedLengthWorkOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [ProductionBatch] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [ProductionBatchWorkOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [QualityProcessTracking] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [InventoryBatch] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [OutboundRecord] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [Ncr] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [NonconformingFeedback] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[WorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [InspectionPatrol] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[WorkOrderNo];

                UPDATE s SET s.[MainWorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [InMainWorkOrderPlan] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[MainWorkOrderNo];

                UPDATE s SET s.[SourceWorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [PurchaseOrder] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[SourceWorkOrderNo];

                UPDATE s SET s.[SourceWorkOrderNo] = w.[SalesOrderNo] + N'-' + w.[ProductionMainNo] + CASE WHEN w.[ProductionSubNo] IS NULL OR w.[ProductionSubNo] = N'' THEN N'' ELSE N'-' + w.[ProductionSubNo] END
                  FROM [SubcontractReturnItem] s JOIN [WorkOrder] w ON w.[WorkOrderNo] = s.[SourceWorkOrderNo];
                """);

            migrationBuilder.Sql("""
                UPDATE [WorkOrder]
                   SET [WorkOrderNo] = [SalesOrderNo] + N'-' + [ProductionMainNo]
                       + CASE WHEN [ProductionSubNo] IS NULL OR [ProductionSubNo] = N'' THEN N'' ELSE N'-' + [ProductionSubNo] END
                 WHERE [ProductionMainNo] IS NOT NULL AND [ProductionMainNo] <> N''
                   AND [WorkOrderNo] <> [SalesOrderNo] + N'-' + [ProductionMainNo]
                       + CASE WHEN [ProductionSubNo] IS NULL OR [ProductionSubNo] = N'' THEN N'' ELSE N'-' + [ProductionSubNo] END;
                """);
        }
    }
}
