using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RestructurePendingSectionsToJson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 先加 JSON 单列
            migrationBuilder.AddColumn<string>(
                name: "PendingSections",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(max)",
                nullable: true);

            // 2) 把旧 8 个待量列搬迁进 JSON（旧名 → 生产模式英文 Key）。
            //    别名即 JSON 属性名；仅对至少一列非空的行写值，全空行保持 NULL。
            migrationBuilder.Sql(@"
UPDATE w
SET w.[PendingSections] = (
    SELECT
        w.[PendingSectionRoughTube]    AS [RoughTubeProcessing],
        w.[PendingSectionWarehouseFix] AS [InProcessRepair],
        w.[PendingSection60Roll]       AS [ColdRoll60],
        w.[PendingSection50Roll]       AS [ColdRoll50],
        w.[PendingSection30Roll]       AS [ColdRoll30],
        w.[PendingSection20Roll]       AS [ColdRoll20],
        w.[PendingSectionThreeRoll]    AS [ThreeRollColdRoll],
        w.[PendingSectionDrawBench]    AS [ColdDraw]
    FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
)
FROM [WorkOrderExecutionSummary] w
WHERE w.[PendingSectionRoughTube]    IS NOT NULL
   OR w.[PendingSectionWarehouseFix] IS NOT NULL
   OR w.[PendingSection60Roll]       IS NOT NULL
   OR w.[PendingSection50Roll]       IS NOT NULL
   OR w.[PendingSection30Roll]       IS NOT NULL
   OR w.[PendingSection20Roll]       IS NOT NULL
   OR w.[PendingSectionThreeRoll]    IS NOT NULL
   OR w.[PendingSectionDrawBench]    IS NOT NULL;");

            // 3) 删除旧 8 列
            migrationBuilder.DropColumn(
                name: "PendingSection20Roll",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSection30Roll",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSection50Roll",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSection60Roll",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSectionDrawBench",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSectionRoughTube",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSectionThreeRoll",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingSectionWarehouseFix",
                table: "WorkOrderExecutionSummary");

            // 4) 清除「生产收尾」字典项（该特殊关注值已彻底废弃）
            migrationBuilder.Sql(@"
DELETE FROM [DictValueDefinitions]
WHERE [DictKey] = N'ProductionAttentionKey' AND [Value] = N'ProductionFinish';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1) 先重建旧 8 列
            migrationBuilder.AddColumn<decimal>(
                name: "PendingSection20Roll",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSection30Roll",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSection50Roll",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSection60Roll",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSectionDrawBench",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSectionRoughTube",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSectionThreeRoll",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingSectionWarehouseFix",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            // 2) 从 JSON 回搬旧 8 列（生产模式英文 Key → 旧名）
            migrationBuilder.Sql(@"
UPDATE [WorkOrderExecutionSummary]
SET [PendingSectionRoughTube]    = TRY_CAST(JSON_VALUE([PendingSections], '$.RoughTubeProcessing')  AS decimal(18,3)),
    [PendingSectionWarehouseFix] = TRY_CAST(JSON_VALUE([PendingSections], '$.InProcessRepair')      AS decimal(18,3)),
    [PendingSection60Roll]       = TRY_CAST(JSON_VALUE([PendingSections], '$.ColdRoll60')           AS decimal(18,3)),
    [PendingSection50Roll]       = TRY_CAST(JSON_VALUE([PendingSections], '$.ColdRoll50')           AS decimal(18,3)),
    [PendingSection30Roll]       = TRY_CAST(JSON_VALUE([PendingSections], '$.ColdRoll30')           AS decimal(18,3)),
    [PendingSection20Roll]       = TRY_CAST(JSON_VALUE([PendingSections], '$.ColdRoll20')           AS decimal(18,3)),
    [PendingSectionThreeRoll]    = TRY_CAST(JSON_VALUE([PendingSections], '$.ThreeRollColdRoll')    AS decimal(18,3)),
    [PendingSectionDrawBench]    = TRY_CAST(JSON_VALUE([PendingSections], '$.ColdDraw')             AS decimal(18,3))
WHERE [PendingSections] IS NOT NULL;");

            // 3) 删除 JSON 列
            migrationBuilder.DropColumn(
                name: "PendingSections",
                table: "WorkOrderExecutionSummary");

            // 4) 恢复「生产收尾」字典项
            migrationBuilder.Sql(@"
INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
SELECT N'ProductionAttentionKey', N'ProductionFinish', N'生产收尾', 1, 1, NULL, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N''
WHERE NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE [DictKey] = N'ProductionAttentionKey' AND [Value] = N'ProductionFinish');");
        }
    }
}
