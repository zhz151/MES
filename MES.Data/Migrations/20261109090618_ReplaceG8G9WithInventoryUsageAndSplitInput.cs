using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 查询工单执行：用料计划及执行实况结构调整
    /// 1. G5~G7（圆棒穿孔 / 荒管采购 / 成品采购）「未开卡」1 列 → 「本工单未开卡 / 挪用其它未开卡」2 列
    /// 2. G8「库存使用」6 列 → 「库料使用」2 列（未开卡 + 本工单使用，入方视角）
    /// 3. G9「库料改制」6 列 → 「批号拆分投料」1 列
    /// 4. OutboundRecord 新增「领用去向」UsageDestination（可空兼容历史）
    ///
    /// ⚠️ 本迁移由人工重写：EF 自动生成时把 7 个 decimal(18,3) 同类型列按快照顺序错配成 RenameColumn，
    ///    例如 SemiOutUnopenedWeight → SplitInputWeight，语义完全无关。此处改为 Drop + Add。
    /// ⚠️ WorkOrderExecutionSummary 是物化读模型，列值可重算；删除后需点「即时更新」重新刷新。
    /// </summary>
    public partial class ReplaceG8G9WithInventoryUsageAndSplitInput : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1) OutboundRecord：领用去向（仅生产领料出库使用；可空兼容历史） =====
            migrationBuilder.AddColumn<string>(
                name: "UsageDestination",
                table: "OutboundRecord",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // ===== 2) 读模型：删除旧列（G5~G7 未开卡合计列 / G8 库存使用多余列 / G9 库料改制列） =====
            migrationBuilder.DropColumn(name: "PiercingOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutUnopenedWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(name: "InventoryOutStatus", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "InventoryOutOtherUsedWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(name: "ReworkOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkOutOtherUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkPlanInputStatus", table: "WorkOrderExecutionSummary");

            // ===== 3) 读模型：新增列 =====
            // G5~G7 未开卡拆两列
            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);

            // G9 批号拆分投料
            migrationBuilder.AddColumn<decimal>(
                name: "SplitInputWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);

            // ===== 4) 历史数据回填（幂等） =====
            // 4.1 生产领料出库单工单号为空 → 取关联入库批工单号
            //     （历史出库录入时工单号可能未填，出库单与入库批同工单是默认兜底口径）
            migrationBuilder.Sql(@"
UPDATE o
SET o.WorkOrderNo = b.WorkOrderNo
FROM OutboundRecord o
INNER JOIN InventoryBatch b ON b.Id = o.InventoryBatchId
WHERE o.OutboundType = 'ProductionPick'
  AND (o.WorkOrderNo IS NULL OR LTRIM(RTRIM(o.WorkOrderNo)) = '')
  AND b.WorkOrderNo IS NOT NULL
  AND LTRIM(RTRIM(b.WorkOrderNo)) <> '';
");

            // 4.2 领用去向回填
            //     本工单 = 出库单工单号与入库批工单号一致
            //     其它工单 = 两者都有值且不一致
            //     非工单 = 出库单工单号为空，或入库批本身无工单号
            migrationBuilder.Sql(@"
UPDATE o
SET o.UsageDestination = CASE
        WHEN o.WorkOrderNo IS NULL OR LTRIM(RTRIM(o.WorkOrderNo)) = '' THEN 'NotWorkOrder'
        WHEN b.WorkOrderNo IS NULL OR LTRIM(RTRIM(b.WorkOrderNo)) = '' THEN 'NotWorkOrder'
        WHEN o.WorkOrderNo = b.WorkOrderNo THEN 'SelfWorkOrder'
        ELSE 'OtherWorkOrder'
    END
FROM OutboundRecord o
INNER JOIN InventoryBatch b ON b.Id = o.InventoryBatchId
WHERE o.OutboundType = 'ProductionPick'
  AND o.UsageDestination IS NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SplitInputWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "PiercingOutOtherUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "PiercingOutSelfUnopenedWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<int>(
                name: "InventoryOutStatus", table: "WorkOrderExecutionSummary",
                type: "int", nullable: false, defaultValue: 0);
            migrationBuilder.AddColumn<decimal>(
                name: "InventoryOutOtherUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutSelfUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutOtherUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<int>(
                name: "ReworkPlanInputStatus", table: "WorkOrderExecutionSummary",
                type: "int", nullable: false, defaultValue: 0);

            migrationBuilder.DropColumn(name: "UsageDestination", table: "OutboundRecord");
        }
    }
}
