using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 「区域车间」字典种子（DictKey=WorkshopArea，共 7 行）：
    /// ① 委外单位档案里 IsWorkshop=1 的本厂车间（一厂/三厂/四厂/五厂）；
    /// ② 设备台账 Location 存量值（12#车间/2号车间/3#车间）。
    /// 值按 WorkshopAreaKeys.SeedNames 固定顺序落库；按 DisplayName 判重保证幂等。无 DDL。
    /// </summary>
    public partial class SeedWorkshopAreaDictValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
INSERT INTO [DictValueDefinitions]
    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
SELECT v.[DictKey], v.[Value], v.[DisplayName], v.[DisplayOrder], 1, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), ''
FROM (VALUES
    ('WorkshopArea', 'WA001', N'一厂',     1),
    ('WorkshopArea', 'WA002', N'三厂',     2),
    ('WorkshopArea', 'WA003', N'四厂',     3),
    ('WorkshopArea', 'WA004', N'五厂',     4),
    ('WorkshopArea', 'WA005', N'12#车间',  5),
    ('WorkshopArea', 'WA006', N'2号车间',  6),
    ('WorkshopArea', 'WA007', N'3#车间',   7)
) v([DictKey], [Value], [DisplayName], [DisplayOrder])
WHERE NOT EXISTS (
    SELECT 1 FROM [DictValueDefinitions] d
    WHERE d.[DictKey] = v.[DictKey] AND d.[DisplayName] = v.[DisplayName]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [DictValueDefinitions] WHERE [DictKey] = 'WorkshopArea';");
        }
    }
}
