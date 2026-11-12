using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 工段稳定 Key 与中文名统一（纯数据迁移，无 DDL）。
    /// 背景：2026-10-18 用户确认只调整 6 个「英文 Key 与中文名不统一」的工段槽位
    /// （显示顺序 1、13、14、29、37、38），只改存储 Key，ProcessGroup 等实体的属性名/数据库列名一律不动。
    /// 旧 → 新：
    ///   ColdRollDraw → ColdRolling      （冷轧）
    ///   Cut          → CutToLength      （定尺）
    ///   Cut2         → EndCutting       （切头尾）
    ///   Printing     → InspectionSpare1 （备用3）
    ///   ColorMark    → InspectionSpare2 （备用4）
    ///   Dimension    → InterProcessInspection（中途检）
    /// 迁移要点：
    ///   1. 全部按精确值/边界（逗号、JSON 引号）匹配，禁止裸 REPLACE —— "Cut" 是 "Cut2" 的子串；
    ///   2. 多值列（Employees/Workstations/OutsourceVendorProfile.SectionName）先包一层逗号再替换，保证整词命中；
    ///   3. 幂等：WHERE 只命中旧值，重复执行不会二次改写。
    /// ⚠️ EnumDisplayDefinitions 中 InspectionItem 的 Value='Dimension' 属检验项枚举（尺寸），与本迁移无关，不得改。
    /// ⚠️ 各 *_bak_* / *_Backup_* 历史备份表为归档快照，有意不修改。
    /// </summary>
    public partial class RenameSectionKeys : Migration
    {
        private const string OldKeys =
            "'ColdRollDraw','Cut','Cut2','Printing','ColorMark','Dimension'";

        private const string NewKeys =
            "'ColdRolling','CutToLength','EndCutting','InspectionSpare1','InspectionSpare2','InterProcessInspection'";

        private const string CaseForward = @"
CASE [SectionName]
    WHEN 'ColdRollDraw' THEN 'ColdRolling'
    WHEN 'Cut' THEN 'CutToLength'
    WHEN 'Cut2' THEN 'EndCutting'
    WHEN 'Printing' THEN 'InspectionSpare1'
    WHEN 'ColorMark' THEN 'InspectionSpare2'
    WHEN 'Dimension' THEN 'InterProcessInspection'
END";

        private const string CaseBackward = @"
CASE [SectionName]
    WHEN 'ColdRolling' THEN 'ColdRollDraw'
    WHEN 'CutToLength' THEN 'Cut'
    WHEN 'EndCutting' THEN 'Cut2'
    WHEN 'InspectionSpare1' THEN 'Printing'
    WHEN 'InspectionSpare2' THEN 'ColorMark'
    WHEN 'InterProcessInspection' THEN 'Dimension'
END";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------- 1. 工段定义主数据 ----------
            migrationBuilder.Sql($@"
UPDATE [StandardWorkDays]
SET [SectionKey] = CASE [SectionKey]
    WHEN 'ColdRollDraw' THEN 'ColdRolling'
    WHEN 'Cut' THEN 'CutToLength'
    WHEN 'Cut2' THEN 'EndCutting'
    WHEN 'Printing' THEN 'InspectionSpare1'
    WHEN 'ColorMark' THEN 'InspectionSpare2'
    WHEN 'Dimension' THEN 'InterProcessInspection'
END
WHERE [SectionKey] IN ({OldKeys});");

            // ---------- 2. 单值工段 Key 快照列 ----------
            migrationBuilder.Sql($@"
UPDATE [ProductionRecord] SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [SectionOutsource] SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [ProductionBatch]  SET [CurrentSectionName] = {CaseForward.Replace("[SectionName]", "[CurrentSectionName]")} WHERE [CurrentSectionName] IN ({OldKeys});
UPDATE [ProductionBatch]  SET [NextSectionName]    = {CaseForward.Replace("[SectionName]", "[NextSectionName]")} WHERE [NextSectionName] IN ({OldKeys});
UPDATE [ProcessInspection] SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [PicklingInRecord]  SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [PicklingOutRecord] SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [InspectionPatrol]  SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [NonconformingFeedback] SET [SectionName] = {CaseForward} WHERE [SectionName] IN ({OldKeys});
UPDATE [PieceRateProductionCategories] SET [SectionKey] = {CaseForward.Replace("[SectionName]", "[SectionKey]")} WHERE [SectionKey] IN ({OldKeys});
UPDATE [SectionParagraphConfigs] SET [ParagraphKey] = {CaseForward.Replace("[SectionName]", "[ParagraphKey]")} WHERE [CategoryType] = 'Section' AND [ParagraphKey] IN ({OldKeys});
UPDATE [ProcessCardColumnDefinitions] SET [FieldKey] = {CaseForward.Replace("[SectionName]", "[FieldKey]")} WHERE [FieldKey] IN ({OldKeys});");

            // ---------- 3. 多值工段 Key 列（逗号列表，按整词边界替换） ----------
            migrationBuilder.Sql($@"
UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [Employees] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRollDraw,', ',ColdRolling,'),
    ',Cut2,', ',EndCutting,'),
    ',Cut,', ',CutToLength,'),
    ',Printing,', ',InspectionSpare1,'),
    ',ColorMark,', ',InspectionSpare2,'),
    ',Dimension,', ',InterProcessInspection,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRollDraw,%' OR x.[s] LIKE '%,Cut2,%' OR x.[s] LIKE '%,Cut,%'
   OR x.[s] LIKE '%,Printing,%' OR x.[s] LIKE '%,ColorMark,%' OR x.[s] LIKE '%,Dimension,%';

UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [Workstations] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRollDraw,', ',ColdRolling,'),
    ',Cut2,', ',EndCutting,'),
    ',Cut,', ',CutToLength,'),
    ',Printing,', ',InspectionSpare1,'),
    ',ColorMark,', ',InspectionSpare2,'),
    ',Dimension,', ',InterProcessInspection,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRollDraw,%' OR x.[s] LIKE '%,Cut2,%' OR x.[s] LIKE '%,Cut,%'
   OR x.[s] LIKE '%,Printing,%' OR x.[s] LIKE '%,ColorMark,%' OR x.[s] LIKE '%,Dimension,%';

UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [OutsourceVendorProfile] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRollDraw,', ',ColdRolling,'),
    ',Cut2,', ',EndCutting,'),
    ',Cut,', ',CutToLength,'),
    ',Printing,', ',InspectionSpare1,'),
    ',ColorMark,', ',InspectionSpare2,'),
    ',Dimension,', ',InterProcessInspection,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRollDraw,%' OR x.[s] LIKE '%,Cut2,%' OR x.[s] LIKE '%,Cut,%'
   OR x.[s] LIKE '%,Printing,%' OR x.[s] LIKE '%,ColorMark,%' OR x.[s] LIKE '%,Dimension,%';");

            // ---------- 4. 生产模式默认工段 JSON 数组 ----------
            migrationBuilder.Sql(@"
UPDATE [ProcessDefinitions]
SET [DefaultSections] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([DefaultSections],
    '""ColdRollDraw""', '""ColdRolling""'),
    '""Cut2""', '""EndCutting""'),
    '""Cut""', '""CutToLength""'),
    '""Printing""', '""InspectionSpare1""'),
    '""ColorMark""', '""InspectionSpare2""'),
    '""Dimension""', '""InterProcessInspection""')
WHERE [DefaultSections] LIKE '%""ColdRollDraw""%' OR [DefaultSections] LIKE '%""Cut2""%'
   OR [DefaultSections] LIKE '%""Cut""%' OR [DefaultSections] LIKE '%""Printing""%'
   OR [DefaultSections] LIKE '%""ColorMark""%' OR [DefaultSections] LIKE '%""Dimension""%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
UPDATE [StandardWorkDays]
SET [SectionKey] = CASE [SectionKey]
    WHEN 'ColdRolling' THEN 'ColdRollDraw'
    WHEN 'CutToLength' THEN 'Cut'
    WHEN 'EndCutting' THEN 'Cut2'
    WHEN 'InspectionSpare1' THEN 'Printing'
    WHEN 'InspectionSpare2' THEN 'ColorMark'
    WHEN 'InterProcessInspection' THEN 'Dimension'
END
WHERE [SectionKey] IN ({NewKeys});");

            migrationBuilder.Sql($@"
UPDATE [ProductionRecord] SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [SectionOutsource] SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [ProductionBatch]  SET [CurrentSectionName] = {CaseBackward.Replace("[SectionName]", "[CurrentSectionName]")} WHERE [CurrentSectionName] IN ({NewKeys});
UPDATE [ProductionBatch]  SET [NextSectionName]    = {CaseBackward.Replace("[SectionName]", "[NextSectionName]")} WHERE [NextSectionName] IN ({NewKeys});
UPDATE [ProcessInspection] SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [PicklingInRecord]  SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [PicklingOutRecord] SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [InspectionPatrol]  SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [NonconformingFeedback] SET [SectionName] = {CaseBackward} WHERE [SectionName] IN ({NewKeys});
UPDATE [PieceRateProductionCategories] SET [SectionKey] = {CaseBackward.Replace("[SectionName]", "[SectionKey]")} WHERE [SectionKey] IN ({NewKeys});
UPDATE [SectionParagraphConfigs] SET [ParagraphKey] = {CaseBackward.Replace("[SectionName]", "[ParagraphKey]")} WHERE [CategoryType] = 'Section' AND [ParagraphKey] IN ({NewKeys});
UPDATE [ProcessCardColumnDefinitions] SET [FieldKey] = {CaseBackward.Replace("[SectionName]", "[FieldKey]")} WHERE [FieldKey] IN ({NewKeys});");

            migrationBuilder.Sql(@"
UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [Employees] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRolling,', ',ColdRollDraw,'),
    ',EndCutting,', ',Cut2,'),
    ',CutToLength,', ',Cut,'),
    ',InspectionSpare1,', ',Printing,'),
    ',InspectionSpare2,', ',ColorMark,'),
    ',InterProcessInspection,', ',Dimension,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRolling,%' OR x.[s] LIKE '%,EndCutting,%' OR x.[s] LIKE '%,CutToLength,%'
   OR x.[s] LIKE '%,InspectionSpare1,%' OR x.[s] LIKE '%,InspectionSpare2,%' OR x.[s] LIKE '%,InterProcessInspection,%';

UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [Workstations] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRolling,', ',ColdRollDraw,'),
    ',EndCutting,', ',Cut2,'),
    ',CutToLength,', ',Cut,'),
    ',InspectionSpare1,', ',Printing,'),
    ',InspectionSpare2,', ',ColorMark,'),
    ',InterProcessInspection,', ',Dimension,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRolling,%' OR x.[s] LIKE '%,EndCutting,%' OR x.[s] LIKE '%,CutToLength,%'
   OR x.[s] LIKE '%,InspectionSpare1,%' OR x.[s] LIKE '%,InspectionSpare2,%' OR x.[s] LIKE '%,InterProcessInspection,%';

UPDATE t
SET [SectionName] = SUBSTRING(v.[s], 2, LEN(v.[s]) - 2)
FROM [OutsourceVendorProfile] t
CROSS APPLY (SELECT ',' + t.[SectionName] + ',' AS [s]) x
CROSS APPLY (SELECT REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(x.[s],
    ',ColdRolling,', ',ColdRollDraw,'),
    ',EndCutting,', ',Cut2,'),
    ',CutToLength,', ',Cut,'),
    ',InspectionSpare1,', ',Printing,'),
    ',InspectionSpare2,', ',ColorMark,'),
    ',InterProcessInspection,', ',Dimension,') AS [s]) v
WHERE x.[s] LIKE '%,ColdRolling,%' OR x.[s] LIKE '%,EndCutting,%' OR x.[s] LIKE '%,CutToLength,%'
   OR x.[s] LIKE '%,InspectionSpare1,%' OR x.[s] LIKE '%,InspectionSpare2,%' OR x.[s] LIKE '%,InterProcessInspection,%';");

            migrationBuilder.Sql(@"
UPDATE [ProcessDefinitions]
SET [DefaultSections] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([DefaultSections],
    '""ColdRolling""', '""ColdRollDraw""'),
    '""EndCutting""', '""Cut2""'),
    '""CutToLength""', '""Cut""'),
    '""InspectionSpare1""', '""Printing""'),
    '""InspectionSpare2""', '""ColorMark""'),
    '""InterProcessInspection""', '""Dimension""')
WHERE [DefaultSections] LIKE '%""ColdRolling""%' OR [DefaultSections] LIKE '%""EndCutting""%'
   OR [DefaultSections] LIKE '%""CutToLength""%' OR [DefaultSections] LIKE '%""InspectionSpare1""%'
   OR [DefaultSections] LIKE '%""InspectionSpare2""%' OR [DefaultSections] LIKE '%""InterProcessInspection""%';");
        }
    }
}
