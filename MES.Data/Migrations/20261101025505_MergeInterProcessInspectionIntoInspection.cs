using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-11-01「中途检」并入「表检」：
    ///   1) 三张工序组表的 InterProcessInspection 序号并入同一行已有的 Inspection（「表检」）列；
    ///   2) 过程检验记录的 SectionName 归一到工段 Key「Inspection」（成品检验记录存枚举名 VisualInspection，不受影响）；
    ///   3) 批次当前/下一工段快照归一；
    ///   4) 员工工段列表去重归一；
    ///   5) 删除「中途检」的标准工日行与工艺卡列配置行（同键「表检」行已存在）；
    ///   6) 删除三列。
    /// ⚠️ 真库实测：三表「同一行同时有两值」为 0 行，合并无冲突、无数据丢失。
    /// </summary>
    public partial class MergeInterProcessInspectionIntoInspection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------- 1. 工序组表：中途检序号并入「表检」列（同行无并存，仅补空） ----------
            migrationBuilder.Sql(@"
UPDATE [ProcessGroup]
SET [Inspection] = [InterProcessInspection]
WHERE [InterProcessInspection] IS NOT NULL AND [Inspection] IS NULL;

UPDATE [PiercingPlanProcessGroup]
SET [Inspection] = [InterProcessInspection]
WHERE [InterProcessInspection] IS NOT NULL AND [Inspection] IS NULL;

UPDATE [SemiPlanProcessGroup]
SET [Inspection] = [InterProcessInspection]
WHERE [InterProcessInspection] IS NOT NULL AND [Inspection] IS NULL;");

            // ---------- 2. 质量检验记录：工段 Key 归一（成品检验记录存 InspectionItem 枚举名，不受影响） ----------
            migrationBuilder.Sql(@"
UPDATE [QualityInspectionRecord]
SET [SectionName] = 'Inspection'
WHERE [SectionName] = 'InterProcessInspection';");

            // ---------- 3. 批次当前/下一工段快照归一 ----------
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch]
SET [CurrentSectionName] = 'Inspection'
WHERE [CurrentSectionName] = 'InterProcessInspection';

UPDATE [ProductionBatch]
SET [NextSectionName] = 'Inspection'
WHERE [NextSectionName] = 'InterProcessInspection';");

            // ---------- 4. 员工工段列表（CSV）：归一后按首次出现顺序去重 ----------
            migrationBuilder.Sql(@"
UPDATE e
SET [SectionName] = x.[NewValue]
FROM [Employees] e
CROSS APPLY (SELECT '[""' + REPLACE(REPLACE(e.[SectionName], 'InterProcessInspection', 'Inspection'), ',', '"",""') + '""]' AS [Json]) j0
CROSS APPLY (
    SELECT STRING_AGG(t.[value], ',') WITHIN GROUP (ORDER BY t.[pos]) AS [NewValue]
    FROM (
        SELECT j.[value] AS [value], MIN(j.[key]) AS [pos]
        FROM OPENJSON(j0.[Json]) j
        WHERE j.[value] <> ''
        GROUP BY j.[value]
    ) t
) x
WHERE e.[SectionName] LIKE '%InterProcessInspection%';");

            // ---------- 5. 删除「中途检」的标准工日行与工艺卡列配置行 ----------
            migrationBuilder.Sql(@"
DELETE FROM [StandardWorkDays]
WHERE [SectionKey] = 'InterProcessInspection'
  AND EXISTS (SELECT 1 FROM [StandardWorkDays] WHERE [SectionKey] = 'Inspection');

DELETE FROM [ProcessCardColumnDefinitions]
WHERE [BlockKey] = 'ProcessGroup'
  AND [FieldKey] = 'InterProcessInspection';");

            // ---------- 6. 删除已废弃列 ----------
            migrationBuilder.DropColumn(
                name: "InterProcessInspection",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "InterProcessInspection",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "InterProcessInspection",
                table: "PiercingPlanProcessGroup");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InterProcessInspection",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InterProcessInspection",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InterProcessInspection",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            // 结构可回滚，数据为「尽力还原」（合并后已无法区分原「中途检」与「表检」）：
            // 沿用 Phase0 口径——非成检生产模式的「表检」回退为「中途检」。
            migrationBuilder.Sql(@"
UPDATE [ProcessGroup]
SET [InterProcessInspection] = [Inspection], [Inspection] = NULL
WHERE [ProcessName] <> 'AdditionalFinalInspection'
  AND [Inspection] IS NOT NULL;

UPDATE [PiercingPlanProcessGroup]
SET [InterProcessInspection] = [Inspection], [Inspection] = NULL
WHERE [Inspection] IS NOT NULL;

UPDATE [SemiPlanProcessGroup]
SET [InterProcessInspection] = [Inspection], [Inspection] = NULL
WHERE [Inspection] IS NOT NULL;

UPDATE [QualityInspectionRecord]
SET [SectionName] = 'InterProcessInspection'
WHERE [SectionName] = 'Inspection';

UPDATE [ProductionBatch]
SET [CurrentSectionName] = 'InterProcessInspection'
WHERE [CurrentSectionName] = 'Inspection'
  AND ISNULL([CurrentGroupName], '') <> 'AdditionalFinalInspection';

UPDATE [ProductionBatch]
SET [NextSectionName] = 'InterProcessInspection'
WHERE [NextSectionName] = 'Inspection'
  AND [CurrentGroupName] IS NOT NULL
  AND [CurrentGroupName] <> 'AdditionalFinalInspection';");

            // 恢复「中途检」标准工日行（真库原值）与工艺卡列配置行
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [StandardWorkDays] WHERE [SectionKey] = 'InterProcessInspection')
BEGIN
    INSERT INTO [StandardWorkDays] ([SectionName], [SectionKey], [DisplayOrder], [IsEnabled], [StandardDays], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'中途检', 'InterProcessInspection', 29, 1, 0.25, N'3检验项', SYSDATETIMEOFFSET(), 'System', SYSDATETIMEOFFSET(), 'System');
END

IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = 'ProcessGroup' AND [FieldKey] = 'InterProcessInspection')
BEGIN
    INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES ('ProcessGroup', 'InterProcessInspection', N'中途检', 1, 1, 41, 1, SYSDATETIMEOFFSET(), 'System', SYSDATETIMEOFFSET(), 'System');
END");
        }
    }
}
