using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameProcessGroupChineseDisplayToProductionMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 全站中文显示「工序组」统一改为「生产模式」（派生词「工序名称」→「生产模式名称」）。
            // 纯数据、幂等：仅命中含旧词的存量行，重复执行无副作用。英文 Key / 字段名 / 路由均不变。

            migrationBuilder.Sql("""
                UPDATE [ProcessDefinitions]
                SET [Remark] = REPLACE(REPLACE([Remark], N'工序名称', N'生产模式名称'), N'工序组', N'生产模式')
                WHERE [Remark] LIKE N'%工序名称%' OR [Remark] LIKE N'%工序组%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [Remark] = REPLACE(REPLACE([Remark], N'工序名称', N'生产模式名称'), N'工序组', N'生产模式')
                WHERE [Remark] LIKE N'%工序名称%' OR [Remark] LIKE N'%工序组%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = REPLACE(REPLACE([Label], N'工序名称', N'生产模式名称'), N'工序组', N'生产模式')
                WHERE [Label] LIKE N'%工序名称%' OR [Label] LIKE N'%工序组%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessDefinitions]
                SET [Remark] = REPLACE(REPLACE([Remark], N'生产模式名称', N'工序名称'), N'生产模式', N'工序组')
                WHERE [Remark] LIKE N'%生产模式名称%' OR [Remark] LIKE N'%生产模式%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [Remark] = REPLACE(REPLACE([Remark], N'生产模式名称', N'工序名称'), N'生产模式', N'工序组')
                WHERE [Remark] LIKE N'%生产模式名称%' OR [Remark] LIKE N'%生产模式%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = REPLACE(REPLACE([Label], N'生产模式名称', N'工序名称'), N'生产模式', N'工序组')
                WHERE [Label] LIKE N'%生产模式名称%' OR [Label] LIKE N'%生产模式%';
                """);
        }
    }
}
