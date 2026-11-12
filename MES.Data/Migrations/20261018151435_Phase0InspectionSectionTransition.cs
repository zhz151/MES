using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// Phase 0：检验记录合并前口径切换。
    /// 1) 非成检生产模式的「表检」工段切换为「中途检」（ProcessGroup.Inspection → Dimension）；
    /// 2) 存量过程检验记录工段改名 Inspection → InterProcessInspection；
    /// 3) 批次当前/下一工段快照同步改名（成检批次保留「表检」）；
    /// 4) 工艺卡列标签「尺寸」→「中途检」；
    /// 5) 8 条水压记录对应生产模式补 HydrostaticPressure 序号（数据修复）；
    /// 6) 清理「尺寸」检验项存量配置（枚举显示定义 / 员工检验项目 / 工位 / 成检计件类别）；
    /// 7) 删除 ProcessInspection.InspectionItem 列与 QualityProcessTracking.DimensionDate 列。
    /// </summary>
    public partial class Phase0InspectionSectionTransition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------- 1. 非成检生产模式：表检（Inspection）→ 中途检（Dimension） ----------
            migrationBuilder.Sql(@"
UPDATE [ProcessGroup]
SET [Dimension] = [Inspection], [Inspection] = NULL
WHERE [ProcessName] <> 'AdditionalFinalInspection'
  AND [Inspection] IS NOT NULL
  AND [Dimension] IS NULL;");

            // ---------- 2. 存量过程检验记录工段改名 ----------
            migrationBuilder.Sql(@"
UPDATE [ProcessInspection]
SET [SectionName] = 'InterProcessInspection'
WHERE [SectionName] = 'Inspection';");

            // ---------- 3. 批次当前/下一工段快照同步（成检批次保留表检） ----------
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch]
SET [CurrentSectionName] = 'InterProcessInspection'
WHERE [CurrentSectionName] = 'Inspection'
  AND ISNULL([CurrentGroupName], '') <> 'AdditionalFinalInspection';

UPDATE [ProductionBatch]
SET [NextSectionName] = 'InterProcessInspection'
WHERE [NextSectionName] = 'Inspection'
  AND [CurrentGroupName] IS NOT NULL
  AND [CurrentGroupName] <> 'AdditionalFinalInspection';");

            // ---------- 4. 工艺卡列标签：尺寸 → 中途检 ----------
            migrationBuilder.Sql(@"
UPDATE [ProcessCardColumnDefinitions]
SET [Label] = N'中途检'
WHERE [BlockKey] = 'ProcessGroup'
  AND [FieldKey] = 'InterProcessInspection'
  AND ([Label] = N'尺寸' OR [Label] IS NULL);");

            // ---------- 5. 水压序号数据修复（8 条记录对应 6 个生产模式） ----------
            // 成检模式惯例：表检=1、内窥=2、水压=3
            migrationBuilder.Sql(@"
UPDATE [ProcessGroup] SET [HydrostaticPressure] = 3
WHERE [Id] IN (6250, 6299, 6300) AND [HydrostaticPressure] IS NULL;

-- 非成检模式：冷轧拔=1、整直=4，水压排在 5
UPDATE [ProcessGroup] SET [HydrostaticPressure] = 5
WHERE [Id] IN (3779, 3780, 3781) AND [HydrostaticPressure] IS NULL;");

            // ---------- 6. 清理「尺寸」检验项存量配置 ----------
            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions]
WHERE [EnumKey] = 'InspectionItem' AND [Value] = 'Dimension';

UPDATE [Workstations]
SET [InspectionItem] = 'VisualInspection'
WHERE [InspectionItem] = 'Dimension';

UPDATE t
SET [InspectionItems] = NULLIF(SUBSTRING(v.[s], 2, LEN(v.[s]) - 2), '')
FROM [Employees] t
CROSS APPLY (SELECT ',' + t.[InspectionItems] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(x.[s], ',Dimension,', ',') AS [s]) v
WHERE t.[InspectionItems] LIKE '%Dimension%';

DELETE FROM [PieceRateFinalInspectionCategoryTiers]
WHERE [CategoryId] IN (SELECT [Id] FROM [PieceRateFinalInspectionCategories] WHERE [ItemKey] = 'Dimension');

DELETE FROM [PieceRateFinalInspectionCategories] WHERE [ItemKey] = 'Dimension';");

            // ---------- 7. 删除已废弃列 ----------
            migrationBuilder.DropColumn(
                name: "DimensionDate",
                table: "QualityProcessTracking");

            migrationBuilder.DropColumn(
                name: "InspectionItem",
                table: "ProcessInspection");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DimensionDate",
                table: "QualityProcessTracking",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionItem",
                table: "ProcessInspection",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 恢复流程工段口径
            migrationBuilder.Sql(@"
UPDATE [ProcessGroup]
SET [Inspection] = [Dimension], [Dimension] = NULL
WHERE [ProcessName] <> 'AdditionalFinalInspection'
  AND [Dimension] IS NOT NULL;

UPDATE [ProcessInspection]
SET [SectionName] = 'Inspection'
WHERE [SectionName] = 'InterProcessInspection';

UPDATE [ProductionBatch]
SET [CurrentSectionName] = 'Inspection'
WHERE [CurrentSectionName] = 'InterProcessInspection'
  AND ISNULL([CurrentGroupName], '') <> 'AdditionalFinalInspection';

UPDATE [ProductionBatch]
SET [NextSectionName] = 'Inspection'
WHERE [NextSectionName] = 'InterProcessInspection'
  AND [CurrentGroupName] IS NOT NULL
  AND [CurrentGroupName] <> 'AdditionalFinalInspection';

UPDATE [ProcessCardColumnDefinitions]
SET [Label] = N'尺寸'
WHERE [BlockKey] = 'ProcessGroup'
  AND [FieldKey] = 'InterProcessInspection'
  AND [Label] = N'中途检';

IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = 'InspectionItem' AND [Value] = 'Dimension')
BEGIN
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES ('InspectionItem', 'Dimension', N'尺寸', 3, NULL, GETDATE(), 'system', GETDATE(), 'system');
END");
        }
    }
}
