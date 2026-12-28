using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeOutsourceAndInspectionProcessNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 生产模式名称历史混存（英文 Key 与配置显示名并存），与 20261228174625 / 20261228180837 同源同口径：
            // 尾部残留的英文 Key 按 ProcessDefinitions 映射归一为配置显示名（纯数据、幂等，重复执行 0 行命中）：
            //   SectionOutsource.ProcessName / EndProcessName（ColdRoll20/ColdRoll30/ColdRoll60/LD15 等）
            //   QualityInspectionRecord.ProcessName（AdditionalFinalInspection 共 26 条）
            migrationBuilder.Sql(@"
UPDATE so
SET so.ProcessName = pd.ProcessName
FROM SectionOutsource so
INNER JOIN ProcessDefinitions pd ON so.ProcessName = pd.ProcessKey
WHERE pd.ProcessKey <> pd.ProcessName;

UPDATE so
SET so.EndProcessName = pd.ProcessName
FROM SectionOutsource so
INNER JOIN ProcessDefinitions pd ON so.EndProcessName = pd.ProcessKey
WHERE pd.ProcessKey <> pd.ProcessName;

UPDATE q
SET q.ProcessName = pd.ProcessName
FROM QualityInspectionRecord q
INNER JOIN ProcessDefinitions pd ON q.ProcessName = pd.ProcessKey
WHERE pd.ProcessKey <> pd.ProcessName;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 归一后无法区分哪些行原本存的是英文 Key（且新写入本就存显示名），
            // 反向还原会污染正常数据，故 Down 有意留空。
        }
    }
}
