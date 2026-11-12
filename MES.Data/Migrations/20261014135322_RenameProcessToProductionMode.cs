using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameProcessToProductionMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 全站中文显示「工序」统一改为「生产模式」（派生词「工序名称」→「生产模式名称」）。
            // 纯数据、幂等：仅命中含旧词的存量行，重复执行无副作用。英文 Key / 字段名 / 路由均不变。
            // 占位保护：「生产工序」（生产步骤义）与「工序卡」（实为「工艺卡」笔误）不改。

            migrationBuilder.Sql("""
                UPDATE [ProcessDefinitions]
                SET [Remark] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([Remark], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'工序', N'生产模式'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [Remark] LIKE N'%工序%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [CategoryDisplay] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([CategoryDisplay], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'工序', N'生产模式'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [CategoryDisplay] LIKE N'%工序%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([Label], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'工序', N'生产模式'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [Label] LIKE N'%工序%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessDefinitions]
                SET [Remark] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([Remark], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'生产模式', N'工序'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [Remark] LIKE N'%生产模式%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [CategoryDisplay] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([CategoryDisplay], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'生产模式', N'工序'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [CategoryDisplay] LIKE N'%生产模式%';
                """);

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([Label], N'生产工序', NCHAR(1)), N'工序卡', NCHAR(2)), N'生产模式', N'工序'), NCHAR(1), N'生产工序'), NCHAR(2), N'工序卡')
                WHERE [Label] LIKE N'%生产模式%';
                """);
        }
    }
}
