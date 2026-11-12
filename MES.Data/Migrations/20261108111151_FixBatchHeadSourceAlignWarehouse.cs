using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 纯数据修复（无 DDL）：批次头「投料信息」区的原料类型 / 炉号 / 工厂牌号
    /// 以「首条仓库投料行」的库存批次快照为准，消除历史漂移（真库 102 行）。
    /// 幂等：仅更新与快照不一致的行，重复执行无副作用。
    /// 修复前原值已导出：E:\Data\batch_head_align_rollback_20261108.csv
    /// </summary>
    public partial class FixBatchHeadSourceAlignWarehouse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE pb
SET pb.SourceMaterialType = x.SnapshotMaterialType,
    pb.SourceHeatNo       = x.SnapshotHeatNo,
    pb.SourcePlantGrade   = x.SnapshotPlantGrade
FROM ProductionBatch pb
CROSS APPLY (
    SELECT TOP 1 pbi.SnapshotMaterialType, pbi.SnapshotHeatNo, pbi.SnapshotPlantGrade
    FROM ProductionBatchInventory pbi
    WHERE pbi.ProductionBatchId = pb.Id
      AND pbi.SourceType = 'Warehouse'
    ORDER BY pbi.Id
) x
WHERE ISNULL(pb.SourcePlantGrade,'')   <> ISNULL(x.SnapshotPlantGrade,'')
   OR ISNULL(pb.SourceHeatNo,'')       <> ISNULL(x.SnapshotHeatNo,'')
   OR ISNULL(pb.SourceMaterialType,'') <> ISNULL(x.SnapshotMaterialType,'');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 数据口径对齐，不提供反向脚本；如需回滚请使用修复前导出的原值：
            // E:\Data\batch_head_align_rollback_20261108.csv
        }
    }
}
