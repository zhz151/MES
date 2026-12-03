using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class Stage6_DropMaterialTypeAndAddDimensionSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 先加三维快照列
            migrationBuilder.AddColumn<string>(
                name: "SnapshotMaterialForm",
                table: "ProductionBatchInventory",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotMaterialOrigin",
                table: "ProductionBatchInventory",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SnapshotQualityStatus",
                table: "ProductionBatchInventory",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // 2) 从关联库存批次回填三维快照（生产库 294 行全部可关联，且快照类型与批次类型一致）
            migrationBuilder.Sql(@"
UPDATE p
SET p.SnapshotMaterialForm = b.MaterialForm,
    p.SnapshotQualityStatus = b.QualityStatus,
    p.SnapshotMaterialOrigin = b.MaterialOrigin
FROM ProductionBatchInventory p
INNER JOIN InventoryBatch b ON b.Id = p.InventoryBatchId;");

            // 3) 再删旧列
            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_MaterialType",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "SnapshotMaterialType",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "MaterialType",
                table: "InventoryBatch");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_MaterialForm",
                table: "InventoryBatch",
                column: "MaterialForm");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_QualityStatus",
                table: "InventoryBatch",
                column: "QualityStatus");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_MaterialForm",
                table: "InventoryBatch");

            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_QualityStatus",
                table: "InventoryBatch");

            migrationBuilder.AddColumn<string>(
                name: "SnapshotMaterialType",
                table: "ProductionBatchInventory",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialType",
                table: "InventoryBatch",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            // 三维 → 旧类型字符串回填（Down 为有损回滚：OrderFinished/CriticalFinished
            // 无工单状态快照可还原，一律回落 Finished；必要时用删列前的整库备份恢复）
            migrationBuilder.Sql(@"
UPDATE ProductionBatchInventory
SET SnapshotMaterialType = CASE
    WHEN SnapshotQualityStatus = 'Scrap' THEN 'Scrap'
    WHEN SnapshotMaterialOrigin = 'CutSurplus' THEN 'Surplus'
    WHEN SnapshotQualityStatus = 'Defect' THEN CASE SnapshotMaterialForm
        WHEN 'RoughTube' THEN 'DefectRoughTube'
        WHEN 'SemiFinished' THEN 'DefectSemi'
        WHEN 'Finished' THEN 'DefectFinished'
        WHEN 'RoundBar' THEN 'DefectRoundBar'
        ELSE NULL END
    WHEN SnapshotMaterialForm = 'Finished' THEN 'Finished'
    WHEN SnapshotMaterialForm = 'RoughTube' THEN 'RoughTube'
    WHEN SnapshotMaterialForm = 'SemiFinished' THEN 'SemiFinished'
    WHEN SnapshotMaterialForm = 'RoundBar' THEN 'RoundBar'
    ELSE NULL END;

UPDATE InventoryBatch
SET MaterialType = CASE
    WHEN QualityStatus = 'Scrap' THEN 'Scrap'
    WHEN MaterialOrigin = 'CutSurplus' THEN 'Surplus'
    WHEN QualityStatus = 'Defect' THEN CASE MaterialForm
        WHEN 'RoughTube' THEN 'DefectRoughTube'
        WHEN 'SemiFinished' THEN 'DefectSemi'
        WHEN 'Finished' THEN 'DefectFinished'
        WHEN 'RoundBar' THEN 'DefectRoundBar'
        ELSE 'Finished' END
    WHEN MaterialForm = 'Finished' THEN 'Finished'
    WHEN MaterialForm = 'RoughTube' THEN 'RoughTube'
    WHEN MaterialForm = 'SemiFinished' THEN 'SemiFinished'
    WHEN MaterialForm = 'RoundBar' THEN 'RoundBar'
    ELSE 'Finished' END;");

            // 回填完成后再删三维列
            migrationBuilder.DropColumn(
                name: "SnapshotMaterialForm",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "SnapshotMaterialOrigin",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "SnapshotQualityStatus",
                table: "ProductionBatchInventory");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_MaterialType",
                table: "InventoryBatch",
                column: "MaterialType");
        }
    }
}
