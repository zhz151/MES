using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameColdRoll20DisplayNameToLG15 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 生产模式 ColdRoll20 中文显示名 LG20 → LG15（纯数据、幂等）：
            // 配置表 + 业务快照表/读模型存量值统一改名
            migrationBuilder.Sql(@"
UPDATE ProcessDefinitions SET ProcessName = N'LG15' WHERE ProcessKey = N'ColdRoll20' AND ProcessName = N'LG20';
UPDATE SectionParagraphConfigs SET ParagraphName = N'LG15' WHERE ParagraphKey = N'ColdRoll20' AND ParagraphName = N'LG20';
UPDATE ProcessGroup SET ProcessName = N'LG15' WHERE ProcessName = N'LG20';
UPDATE ProductionBatch SET CurrentGroupName = N'LG15' WHERE CurrentGroupName = N'LG20';
UPDATE ProductionRecord SET ProcessName = N'LG15' WHERE ProcessName = N'LG20';
UPDATE WorkOrderExecutionSummary SET NextProcess = N'LG15' WHERE NextProcess = N'LG20';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ProcessDefinitions SET ProcessName = N'LG20' WHERE ProcessKey = N'ColdRoll20' AND ProcessName = N'LG15';
UPDATE SectionParagraphConfigs SET ParagraphName = N'LG20' WHERE ParagraphKey = N'ColdRoll20' AND ParagraphName = N'LG15';
UPDATE ProcessGroup SET ProcessName = N'LG20' WHERE ProcessName = N'LG15';
UPDATE ProductionBatch SET CurrentGroupName = N'LG20' WHERE CurrentGroupName = N'LG15';
UPDATE ProductionRecord SET ProcessName = N'LG20' WHERE ProcessName = N'LG15';
UPDATE WorkOrderExecutionSummary SET NextProcess = N'LG20' WHERE NextProcess = N'LG15';
");
        }
    }
}
