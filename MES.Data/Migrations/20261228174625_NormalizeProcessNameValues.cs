using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeProcessNameValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 生产模式名称历史混存（英文 Key 与配置显示名并存，如 ColdRoll60 / LG60），
            // 导致批次列表「当前生产模式」筛选下拉出现两个同名选项（且各自只命中一半数据）。
            // 按配置表 ProcessDefinitions 映射，把业务快照列中的英文 Key 归一为显示名（纯数据、幂等）：
            // 已归一行 ProcessName/CurrentGroupName 不再等于 ProcessKey，重复执行 0 行命中。
            migrationBuilder.Sql(@"
UPDATE r
SET r.ProcessName = pd.ProcessName
FROM ProductionRecord r
INNER JOIN ProcessDefinitions pd ON r.ProcessName = pd.ProcessKey
WHERE pd.ProcessKey <> pd.ProcessName;

UPDATE b
SET b.CurrentGroupName = pd.ProcessName
FROM ProductionBatch b
INNER JOIN ProcessDefinitions pd ON b.CurrentGroupName = pd.ProcessKey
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
