using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeCutLineProcessNameValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 定尺子表生产模式名称历史残留英文 Key（ColdRoll20/ColdRoll30 共 8 条），
            // 与 20261228174625_NormalizeProcessNameValues（ProductionRecord/ProductionBatch）同源同口径：
            // 按 ProcessDefinitions 映射把英文 Key 归一为配置显示名（纯数据、幂等，重复执行 0 行命中）。
            migrationBuilder.Sql(@"
UPDATE cl
SET cl.ProcessName = pd.ProcessName
FROM ProductionRecordCutLine cl
INNER JOIN ProcessDefinitions pd ON cl.ProcessName = pd.ProcessKey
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
