using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RoundWeightColumnsToOneDecimal : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// 全库重量列存量值统一四舍五入到 1 位小数（2026-09-25 用户拍板「所有重量值最多 1 位小数」）。
        /// 写入侧已由 AppDbContext.SaveChangesAsync 统一收口，本迁移只负责**存量**数据对齐。
        /// 仅对实测存在超 1 位小数的列执行 UPDATE（幂等，重复执行无副作用）。
        /// SQL Server 的 ROUND 为「四舍五入远离零」，与 C# MidpointRounding.AwayFromZero 一致。
        /// ⚠️ 会打破「Σ各段 == 叶重」等守恒等式的末位差（≤0.05×N），已确认为可接受代价。
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- 工单
                UPDATE [WorkOrder] SET [TotalWeight] = ROUND([TotalWeight], 1) WHERE [TotalWeight] <> ROUND([TotalWeight], 1);

                -- 生产批次
                UPDATE [ProductionBatch] SET [TotalWeight] = ROUND([TotalWeight], 1) WHERE [TotalWeight] <> ROUND([TotalWeight], 1);
                UPDATE [ProductionBatch] SET [SourceUnitWeight] = ROUND([SourceUnitWeight], 1) WHERE [SourceUnitWeight] IS NOT NULL AND [SourceUnitWeight] <> ROUND([SourceUnitWeight], 1);

                -- 生产批次-工单关联（快照重量）
                UPDATE [ProductionBatchWorkOrder] SET [SnapshotTotalWeight] = ROUND([SnapshotTotalWeight], 1) WHERE [SnapshotTotalWeight] IS NOT NULL AND [SnapshotTotalWeight] <> ROUND([SnapshotTotalWeight], 1);

                -- 批次工单关联
                UPDATE [BatchWorkOrderLink] SET [FinishedWeight] = ROUND([FinishedWeight], 1) WHERE [FinishedWeight] IS NOT NULL AND [FinishedWeight] <> ROUND([FinishedWeight], 1);

                -- 生产记录
                UPDATE [ProductionRecord] SET [Weight] = ROUND([Weight], 1) WHERE [Weight] IS NOT NULL AND [Weight] <> ROUND([Weight], 1);

                -- 库存批次
                UPDATE [InventoryBatch] SET [UnitWeight] = ROUND([UnitWeight], 1) WHERE [UnitWeight] IS NOT NULL AND [UnitWeight] <> ROUND([UnitWeight], 1);

                -- 采购半成品计划
                UPDATE [PurchaseSemiPlan] SET [UnitWeight] = ROUND([UnitWeight], 1) WHERE [UnitWeight] IS NOT NULL AND [UnitWeight] <> ROUND([UnitWeight], 1);
                UPDATE [PurchaseSemiPlan] SET [RawUnitWeight] = ROUND([RawUnitWeight], 1) WHERE [RawUnitWeight] IS NOT NULL AND [RawUnitWeight] <> ROUND([RawUnitWeight], 1);
                UPDATE [PurchaseSemiPlan] SET [RequiredWeight] = ROUND([RequiredWeight], 1) WHERE [RequiredWeight] <> ROUND([RequiredWeight], 1);
                UPDATE [PurchaseSemiPlan] SET [RequiredUnitWeight] = ROUND([RequiredUnitWeight], 1) WHERE [RequiredUnitWeight] IS NOT NULL AND [RequiredUnitWeight] <> ROUND([RequiredUnitWeight], 1);

                -- 圆钢穿孔计划
                UPDATE [RoundBarPiercingPlan] SET [UnitWeight] = ROUND([UnitWeight], 1) WHERE [UnitWeight] IS NOT NULL AND [UnitWeight] <> ROUND([UnitWeight], 1);
                UPDATE [RoundBarPiercingPlan] SET [RawUnitWeight] = ROUND([RawUnitWeight], 1) WHERE [RawUnitWeight] IS NOT NULL AND [RawUnitWeight] <> ROUND([RawUnitWeight], 1);
                UPDATE [RoundBarPiercingPlan] SET [RequiredWeight] = ROUND([RequiredWeight], 1) WHERE [RequiredWeight] <> ROUND([RequiredWeight], 1);
                UPDATE [RoundBarPiercingPlan] SET [RequiredUnitWeight] = ROUND([RequiredUnitWeight], 1) WHERE [RequiredUnitWeight] IS NOT NULL AND [RequiredUnitWeight] <> ROUND([RequiredUnitWeight], 1);

                -- 点蚀试验
                UPDATE [PittingCorrosionTest] SET [FinalWeight] = ROUND([FinalWeight], 1) WHERE [FinalWeight] IS NOT NULL AND [FinalWeight] <> ROUND([FinalWeight], 1);

                -- 读模型：工单执行汇总（重算路径会再对齐一次，此处先纠正存量）
                UPDATE [WorkOrderExecutionSummary] SET [TotalWeight] = ROUND([TotalWeight], 1) WHERE [TotalWeight] <> ROUND([TotalWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [TheoreticalOutputWeight] = ROUND([TheoreticalOutputWeight], 1) WHERE [TheoreticalOutputWeight] <> ROUND([TheoreticalOutputWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [ValidOutputWeight] = ROUND([ValidOutputWeight], 1) WHERE [ValidOutputWeight] <> ROUND([ValidOutputWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [PiercingPlanWeight] = ROUND([PiercingPlanWeight], 1) WHERE [PiercingPlanWeight] <> ROUND([PiercingPlanWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [SemiPlanWeight] = ROUND([SemiPlanWeight], 1) WHERE [SemiPlanWeight] <> ROUND([SemiPlanWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [PendingReworkOutputWeight] = ROUND([PendingReworkOutputWeight], 1) WHERE [PendingReworkOutputWeight] IS NOT NULL AND [PendingReworkOutputWeight] <> ROUND([PendingReworkOutputWeight], 1);
                UPDATE [WorkOrderExecutionSummary] SET [ReworkTheoreticalProduceWeight] = ROUND([ReworkTheoreticalProduceWeight], 1) WHERE [ReworkTheoreticalProduceWeight] IS NOT NULL AND [ReworkTheoreticalProduceWeight] <> ROUND([ReworkTheoreticalProduceWeight], 1);

                -- 读模型：工单列表汇总
                UPDATE [WorkOrderListSummary] SET [TotalWeight] = ROUND([TotalWeight], 1) WHERE [TotalWeight] <> ROUND([TotalWeight], 1);
                UPDATE [WorkOrderListSummary] SET [SemiPlanTotalWeight] = ROUND([SemiPlanTotalWeight], 1) WHERE [SemiPlanTotalWeight] IS NOT NULL AND [SemiPlanTotalWeight] <> ROUND([SemiPlanTotalWeight], 1);
                UPDATE [WorkOrderListSummary] SET [PiercingPlanTotalWeight] = ROUND([PiercingPlanTotalWeight], 1) WHERE [PiercingPlanTotalWeight] IS NOT NULL AND [PiercingPlanTotalWeight] <> ROUND([PiercingPlanTotalWeight], 1);
                """);
        }

        /// <inheritdoc />
        /// <remarks>不可逆：四舍五入会永久丢弃被舍弃的小数位，故不做回滚。</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
