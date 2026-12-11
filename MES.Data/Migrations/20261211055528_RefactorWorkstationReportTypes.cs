using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorWorkstationReportTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1. 报工模板类型 7 值 → 6 值 =====
            // 过程检验 / 成品检验 并入普通报工（检验项由 SectionName 表达）
            migrationBuilder.Sql(@"
UPDATE Workstations SET ReportType = 'ProductionRecord'
WHERE ReportType IN ('ProcessInspection', 'FinalInspection');

-- 入缸 / 出缸完工 → 入缸完工（扫码时选动作）
UPDATE Workstations SET ReportType = 'PicklingInOut'
WHERE ReportType IN ('PicklingInRecord', 'PicklingOutRecord');

-- 工段委外 / 委外回收 → 委外收发（扫码时选动作，工位不绑定工段）
UPDATE Workstations SET ReportType = 'SubcontractInOut', SectionName = NULL
WHERE ReportType IN ('SectionOutsource', 'OutsourceRecovery');
");

            // ===== 2. 同工段多机台工位合并为 1 行（设备改扫码时选择）=====
            migrationBuilder.Sql(@"
DELETE FROM Workstations WHERE Code IN (
    'SC006', 'SC007', 'SC008',              -- 外抛光 4 台合并保留 SC005
    'SC012', 'SC013', 'SC014', 'SC015', 'SC016', 'SC017', 'SC018', 'SC019', 'SC020', -- 冷轧 10 台合并保留 SC011
    'SC022',                                -- 冷拔 2 台合并保留 SC021
    'SX003',                                -- 酸洗入缸/完工合并保留 SX001
    'SX004',                                -- 去油入缸/完工合并保留 SX002
    'WW002',                                -- 委外发出/回收合并保留 WW001
    'CJ002'                                 -- 成品表检与 GC001 重复，保留 GC001 为表检工位
);

-- 定尺正名（原「断切」）
UPDATE Workstations SET Name = '定尺'       WHERE Code = 'SC001';
-- 冷拔工段归位（原误配 ColdRolling）
UPDATE Workstations SET SectionName = 'ColdDraw' WHERE Code = 'SC021';
-- 合并后的工位更名
UPDATE Workstations SET Name = '酸洗'       WHERE Code = 'SX001';
UPDATE Workstations SET Name = '去油'       WHERE Code = 'SX002';
UPDATE Workstations SET Name = '委外收发'   WHERE Code = 'WW001';
UPDATE Workstations SET Name = '表检'       WHERE Code = 'GC001';
");

            // ===== 3. 补齐启用工段工位 + 新增 称重/巡检/自检 工位 =====
            migrationBuilder.Sql(@"
INSERT INTO Workstations (Code, Name, SectionName, ReportType, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT v.Code, v.Name, v.SectionName, v.ReportType, 1, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM (VALUES
    ('SC023', '其它变形', 'OtherDeformation', 'ProductionRecord'),
    ('SC024', '清洁',     'ClothPolish',      'ProductionRecord'),
    ('SC025', '光亮退火', 'BrightAnnealing',   'ProductionRecord'),
    ('SC026', '切头尾',   'EndCutting',        'ProductionRecord'),
    ('SC027', '倒角',     'Chamfering',        'ProductionRecord'),
    ('SC028', '内抛',     'InnerPolish',       'ProductionRecord'),
    ('SC029', '内修',     'InnerGrinding',     'ProductionRecord'),
    ('CH001', '坯料称重', NULL,               'BilletWeighing'),
    ('XJ001', '巡检',     NULL,               'Patrol'),
    ('ZJ001', '自检',     NULL,               'SelfInspection')
) AS v(Code, Name, SectionName, ReportType)
WHERE NOT EXISTS (
    SELECT 1 FROM Workstations w
    WHERE w.Code = v.Code
       -- 同一生产工段已有工位时不再补建（否则 SC029 内修会与存量 SC009 内修磨重复）
       OR (v.SectionName IS NOT NULL
           AND w.ReportType = 'ProductionRecord'
           AND w.SectionName = v.SectionName)
);
");

            // 内修磨工段启用（此前显示禁用，实际现场在用）
            migrationBuilder.Sql(@"
UPDATE StandardWorkDays SET IsEnabled = 1 WHERE SectionKey = 'InnerGrinding' AND IsEnabled = 0;
");

            // ===== 4. 枚举显示定义同步（DbInitializer 的 !Any() 不补存量库）=====
            migrationBuilder.Sql(@"
DELETE FROM EnumDisplayDefinitions
WHERE EnumKey = 'ReportTemplateType'
  AND Value IN ('PicklingInRecord', 'PicklingOutRecord', 'SectionOutsource',
                'OutsourceRecovery', 'ProcessInspection', 'FinalInspection');

UPDATE EnumDisplayDefinitions SET DisplayName = '普通报工'
WHERE EnumKey = 'ReportTemplateType' AND Value = 'ProductionRecord';

INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT 'ReportTemplateType', v.Value, v.DisplayName, v.DisplayOrder, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM (VALUES
    ('ProductionRecord', '普通报工', 1),
    ('PicklingInOut',     '入缸完工', 2),
    ('SubcontractInOut',  '委外收发', 3),
    ('BilletWeighing',    '坯料称重', 4),
    ('Patrol',            '巡检',     5),
    ('SelfInspection',    '自检',     6)
) AS v(Value, DisplayName, DisplayOrder)
WHERE NOT EXISTS (
    SELECT 1 FROM EnumDisplayDefinitions d
    WHERE d.EnumKey = 'ReportTemplateType' AND d.Value = v.Value);
");

            // ===== 5. 删除工位设备名称列（设备改扫码阶段选择）=====
            migrationBuilder.DropColumn(
                name: "EquipmentName",
                table: "Workstations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EquipmentName",
                table: "Workstations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 枚举显示定义回退（恢复 7 值模型）
            migrationBuilder.Sql(@"
DELETE FROM EnumDisplayDefinitions
WHERE EnumKey = 'ReportTemplateType'
  AND Value IN ('PicklingInOut', 'SubcontractInOut', 'BilletWeighing', 'Patrol', 'SelfInspection');

INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT 'ReportTemplateType', v.Value, v.DisplayName, v.DisplayOrder, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM (VALUES
    ('PicklingInRecord',  '入缸',     2),
    ('PicklingOutRecord', '出缸完工', 3),
    ('SectionOutsource',  '工段委外', 4),
    ('OutsourceRecovery', '委外回收', 5),
    ('ProcessInspection', '过程检验', 6),
    ('FinalInspection',   '成品检验', 7)
) AS v(Value, DisplayName, DisplayOrder)
WHERE NOT EXISTS (
    SELECT 1 FROM EnumDisplayDefinitions d
    WHERE d.EnumKey = 'ReportTemplateType' AND d.Value = v.Value);
");

            // 工位类型/工段尽量回退（合并删除的行不可恢复）
            migrationBuilder.Sql(@"
UPDATE Workstations SET ReportType = 'FinalInspection'
WHERE ReportType = 'ProductionRecord' AND SectionName IS NOT NULL;
UPDATE Workstations SET ReportType = 'PicklingInRecord'
WHERE ReportType = 'PicklingInOut';
UPDATE Workstations SET ReportType = 'SectionOutsource'
WHERE ReportType = 'SubcontractInOut';
");
        }
    }
}
