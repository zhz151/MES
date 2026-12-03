using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 「成检」生产模式（AdditionalFinalInspection）在「普通入库」前插入「包装入库」（2026-11-15）。
    /// <para>
    /// 纯数据迁移，零 DDL：<c>Packing = 原 Warehouse</c>、<c>Warehouse = 原值 + 1</c>，
    /// 与 <c>FinalInspectionSectionDefaults</c> 的新工段顺序（表检→内窥→[水压]→包装入库→普通入库）对齐。
    /// </para>
    /// <para>
    /// 排除批次 <c>2611-0003</c>（用户点名：该批次为人工配置的对照样本，保持原样）。
    /// 前置条件经真库核对：294 行成检工序组，<c>Packing</c> 全为 NULL、<c>Warehouse</c> 恒为本行最大序号
    /// → +1 不会与任何既有工段序号冲突；排除该批后影响 293 行。
    /// </para>
    /// <para>
    /// 幂等：<c>Packing IS NULL</c> 守卫 —— 重复执行不会二次 +1。
    /// </para>
    /// </summary>
    public partial class AddPackingSectionToFinalInspectionGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE g
SET g.Packing   = g.Warehouse,
    g.Warehouse = g.Warehouse + 1
FROM ProcessGroup g
INNER JOIN ProductionBatch b ON b.Id = g.ProductionBatchId
WHERE g.ProcessName = 'AdditionalFinalInspection'
  AND g.Packing IS NULL
  AND g.Warehouse IS NOT NULL
  AND b.ProductionBatchNo <> '2611-0003';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 只回退仍保持「成检新增形态」的行（Warehouse = Packing + 1），
            // 避免把迁移后人工调整过的工序组改坏。
            migrationBuilder.Sql(@"
UPDATE g
SET g.Warehouse = g.Packing,
    g.Packing   = NULL
FROM ProcessGroup g
INNER JOIN ProductionBatch b ON b.Id = g.ProductionBatchId
WHERE g.ProcessName = 'AdditionalFinalInspection'
  AND g.Packing IS NOT NULL
  AND g.Warehouse = g.Packing + 1
  AND b.ProductionBatchNo <> '2611-0003';
");
        }
    }
}
