using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateOutsourceRecoveryRatioTo95 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 纯数据迁移（零 DDL）：工段委外完工阈值统一为 95%（分子 = 正常回收 + 未加工退回）。
            // 仅下调大于 0.95 的存量值（历史默认 0.99 / 真库实际 0.98），不抬高现场已自定义的更严格阈值。
            migrationBuilder.Sql(
                """
                UPDATE ConfigParameters
                SET ParamValue = 0.95
                WHERE Category = 'WarehouseThreshold'
                  AND ParamKey = 'OutsourceRecoveryRatio'
                  AND ParamValue > 0.95;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回退：仅当值仍为 0.95 时还原历史默认 0.99（现场自定义值不动）
            migrationBuilder.Sql(
                """
                UPDATE ConfigParameters
                SET ParamValue = 0.99
                WHERE Category = 'WarehouseThreshold'
                  AND ParamKey = 'OutsourceRecoveryRatio'
                  AND ParamValue = 0.95;
                """);
        }
    }
}
