using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class CleanupDeadConfigRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ① 字典配置清理：ProductionOverviewRowKey|Polish（「汇总行」字典组）全仓无消费，整组删除
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions
WHERE DictKey = N'ProductionOverviewRowKey' AND Value = N'Polish';");

            // ② 化验验证规则清理：PlantGrade = 27603 在 StandardGradeMapping 中无对应牌号（孤立规则）
            migrationBuilder.Sql(@"
DELETE FROM ChemicalValidationRule
WHERE PlantGrade = N'27603';");

            // ③ 数据库遗留历史备份表清理（运行期零引用，非 EF 实体）
            migrationBuilder.Sql(@"
DROP TABLE IF EXISTS [_bak_batch_status_20261101];
DROP TABLE IF EXISTS [BatchPlanSchedules_bak_20261221];
DROP TABLE IF EXISTS [BatchPlanSchedules_OrphanBak_20261221];
DROP TABLE IF EXISTS [CustomerProfile_bak_CU_20261221];
DROP TABLE IF EXISTS [InventoryBatch_Bak_InboundSource_20261116];
DROP TABLE IF EXISTS [InventoryBatch_del_bak_20261116];
DROP TABLE IF EXISTS [InventoryBatch_OrderMatch_bak_20261116];
DROP TABLE IF EXISTS [MaterialReceiveCheck_bak20261018];
DROP TABLE IF EXISTS [OutboundRecord_del_bak_20261116];
DROP TABLE IF EXISTS [PicklingInRecord_bak_20260906];
DROP TABLE IF EXISTS [PicklingOutRecord_bak_20260906];
DROP TABLE IF EXISTS [PieceRateStandards_Backup_20260902];
DROP TABLE IF EXISTS [ProductRequirement_Backup_20260925];
DROP TABLE IF EXISTS [ProductRequirement_Backup_20260926];
DROP TABLE IF EXISTS [SectionParagraphConfigs_bak_20261203];
DROP TABLE IF EXISTS [Workstations_bak_20261222];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据清理，不可逆：死配置行与历史备份表删除后不恢复。
        }
    }
}
