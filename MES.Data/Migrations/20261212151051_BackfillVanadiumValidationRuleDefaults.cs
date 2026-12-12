using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class BackfillVanadiumValidationRuleDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 存量化分验证规则补 V(钒) 默认允许范围 0~100（与新建页默认值一致）；
            // 只覆盖空值，已人工配置的上下限不触碰，幂等可重跑。
            migrationBuilder.Sql(@"
                UPDATE ChemicalValidationRule
                SET VMin = ISNULL(VMin, '0'),
                    VMax = ISNULL(VMax, '100');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据回填，无法区分人工维护与本次默认值，不做回退。
        }
    }
}
