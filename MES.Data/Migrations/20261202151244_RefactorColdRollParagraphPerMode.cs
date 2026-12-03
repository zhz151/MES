using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorColdRollParagraphPerMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "KeySectionOrder",
                table: "SectionParagraphConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteByMode",
                table: "SectionParagraphConfigs",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // ========== 数据迁移：冷轧机台组/重点工段日产 → 段落日产（按生产模式逐行） ==========
            // 必须在 DropTable 之前执行（三辊/冷拔/110 的日产来自 DailyProductionCapacities）。
            // 已确认口径：60=7/50=6（旧 5060 池 13）；30=6/20=6（旧 2030 池取段落表 12）；
            // 110=3、三辊=0.5、冷拔=1.5；LG90/LD50/LD15 无历史值留空。
            migrationBuilder.Sql(@"
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

-- 旧重点工段日产表取值（表随后即删）
DECLARE @cap110 decimal(18,2) = (SELECT TOP 1 DailyCapacity FROM DailyProductionCapacities WHERE ProcessName IN (N'110', N'ColdRoll110'));
DECLARE @capThree decimal(18,2) = (SELECT TOP 1 DailyCapacity FROM DailyProductionCapacities WHERE ProcessName IN (N'ThreeRoll', N'ThreeRollColdRoll'));
DECLARE @capDraw decimal(18,2) = (SELECT TOP 1 DailyCapacity FROM DailyProductionCapacities WHERE ProcessName IN (N'Draw', N'ColdDraw'));

-- 1) 冷轧段落按生产模式逐行重建（缺失才插入，幂等）
INSERT INTO SectionParagraphConfigs
    (ParagraphName, ParagraphKey, CategoryType, DisplayOrder, DailyFlowTarget, LowerLimitDays, UpperLimitDays, CreatedBy, CreatedTime, UpdatedBy, UpdatedTime)
SELECT v.Name, v.[Key], N'Cold', v.Ord, v.Flow, v.Low, v.High, N'system', @now, N'system', @now
FROM (VALUES
    (N'冷轧110', N'ColdRoll110',       1, COALESCE(@cap110, 3.00),  NULL, NULL),
    (N'冷轧90',  N'ColdRoll90',        2, CAST(NULL AS decimal(18,2)), NULL, NULL),
    (N'60冷轧',  N'ColdRoll60',        3, 7.00, 3.00, 6.00),
    (N'50冷轧',  N'ColdRoll50',        4, 6.00, 3.00, 6.00),
    (N'30冷轧',  N'ColdRoll30',        5, 6.00, 3.00, 6.00),
    (N'20冷轧',  N'ColdRoll20',        6, 6.00, 3.00, 6.00),
    (N'LD50',    N'LD50',              7, CAST(NULL AS decimal(18,2)), NULL, NULL),
    (N'三辊冷轧', N'ThreeRollColdRoll', 8, COALESCE(@capThree, 0.50), NULL, NULL),
    (N'LD15',    N'LD15',              9, CAST(NULL AS decimal(18,2)), NULL, NULL),
    (N'冷拔',    N'ColdDraw',         10, COALESCE(@capDraw, 1.50),  NULL, NULL)
) v(Name, [Key], Ord, Flow, Low, High)
WHERE NOT EXISTS (SELECT 1 FROM SectionParagraphConfigs p WHERE p.CategoryType = N'Cold' AND p.ParagraphKey = v.[Key]);

-- 2) 显示名以生产模式配置为准（与同步逻辑一致）
UPDATE p SET p.ParagraphName = d.ProcessName
FROM SectionParagraphConfigs p
JOIN ProcessDefinitions d ON d.ProcessKey = p.ParagraphKey
WHERE p.CategoryType = N'Cold' AND NULLIF(d.ProcessName, N'') IS NOT NULL;

-- 3) 有向替代关系（仅 50→60、20→30 两条）
UPDATE SectionParagraphConfigs SET SubstituteByMode = N'ColdRoll60' WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdRoll50';
UPDATE SectionParagraphConfigs SET SubstituteByMode = N'ColdRoll30' WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdRoll20';

-- 4) 旧「重点工段」6 项 → KeySectionOrder（沿用旧行顺序：抛光、5060、2030、三辊、冷拔、110）
UPDATE SectionParagraphConfigs SET KeySectionOrder = 1 WHERE CategoryType = N'Section' AND ParagraphKey = N'OuterPolish';
UPDATE SectionParagraphConfigs SET KeySectionOrder = 2 WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdRoll60';
UPDATE SectionParagraphConfigs SET KeySectionOrder = 3 WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdRoll30';
UPDATE SectionParagraphConfigs SET KeySectionOrder = 4 WHERE CategoryType = N'Cold' AND ParagraphKey = N'ThreeRollColdRoll';
UPDATE SectionParagraphConfigs SET KeySectionOrder = 5 WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdDraw';
UPDATE SectionParagraphConfigs SET KeySectionOrder = 6 WHERE CategoryType = N'Cold' AND ParagraphKey = N'ColdRoll110';

-- 5) 删除旧机台组键冷轧段落（参数已迁移至新行）与重复的「工段类别-冷拔」段（已由生产模式承接）
DELETE FROM SectionParagraphConfigs
WHERE CategoryType = N'Cold' AND ParagraphKey IN (N'110', N'5060', N'2030', N'ThreeRoll', N'Draw');

DELETE FROM SectionParagraphConfigs
WHERE CategoryType = N'Section' AND ParagraphKey = N'ColdDraw';
");

            migrationBuilder.DropTable(
                name: "ColdRollMachineGroupConfig");

            migrationBuilder.DropTable(
                name: "DailyProductionCapacities");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeySectionOrder",
                table: "SectionParagraphConfigs");

            migrationBuilder.DropColumn(
                name: "SubstituteByMode",
                table: "SectionParagraphConfigs");

            migrationBuilder.CreateTable(
                name: "ColdRollMachineGroupConfig",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    GroupKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ProcessKeys = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SupplyTargetGroupKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ColdRollMachineGroupConfig", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DailyProductionCapacities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DailyCapacity = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyProductionCapacities", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_CRMG_GroupKey",
                table: "ColdRollMachineGroupConfig",
                column: "GroupKey",
                unique: true);
        }
    }
}
