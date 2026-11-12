using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePreInspectionEnumDisplay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-01：「预检」业务形态已删除，InspectionStage 只剩 FormalInspection。
            // DbInitializer 的枚举显示配置为 `!Any()` 幂等播种，不会清理存量库中的废弃行 → 迁移内显式删除（幂等）。
            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions]
WHERE [EnumKey] = N'InspectionStage' AND [Value] = N'PreInspection';
");

            // 兜底：该列若存在历史「预检」值，归一为空（非「成检」不应有成检类型）
            migrationBuilder.Sql(@"
UPDATE [ProductionBatch]
SET [InspectionStage] = NULL
WHERE [InspectionStage] IS NOT NULL AND [InspectionStage] <> N'FormalInspection';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 无可回滚内容：枚举值已在代码中删除，恢复该显示配置行也无意义。
        }
    }
}
