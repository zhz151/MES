using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameColdRollDrawDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 工段 ColdRollDraw 中文显示名「冷轧拔」→「冷轧」（2026-10-16）。
            // 纯数据、幂等：仅命中含旧名的存量行，重复执行无副作用。
            // 英文 Key / 字段名 / 路由 / 表名 / 代码标识符一律不变；代码侧改名见 SectionDefs.ColdRollDraw。
            // 存量库中仅两处含旧名：工艺卡列配置 Label、系统参数 Remark。

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'冷轧'
                WHERE [FieldKey] = N'ColdRollDraw' AND [Label] = N'冷轧拔';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [Remark] = N'冷轧完工显示比率'
                WHERE [ParamKey] = N'ColdRollCompleteRatio' AND [Remark] LIKE N'%冷轧拔%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'冷轧拔'
                WHERE [FieldKey] = N'ColdRollDraw' AND [Label] = N'冷轧';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [Remark] = N'冷轧拔完工显示比率'
                WHERE [ParamKey] = N'ColdRollCompleteRatio' AND [Remark] = N'冷轧完工显示比率';
                """);
        }
    }
}
