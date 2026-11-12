using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSuggestedSolutionTempToStandardGradeMapping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "SuggestedSolutionTemp",
                table: "StandardGradeMapping",
                type: "decimal(18,1)",
                nullable: true);

            // 存量回填：取「热处理温度」区间（形如 1020~1100）的最小值与最大值中间值。
            // 本 SQL 只覆盖现行数据形态（纯「数值~数值」，真库 128 行中 127 行属此类、1 行为空串→留 NULL）；
            // 运行期统一出口是 MES.Core.Helpers.SolutionTemperatureHelper（抽取全部数字，口径更宽），
            // 未来若录入带前缀/单位的文本，以保存或导入时算得的值为准。
            // 幂等：只补 SuggestedSolutionTemp 为空的行，可重复执行。
            migrationBuilder.Sql(@"
                UPDATE StandardGradeMapping
                SET SuggestedSolutionTemp = (
                        TRY_CAST(LEFT(HeatTreatment, CHARINDEX('~', HeatTreatment) - 1) AS decimal(18,1))
                      + TRY_CAST(SUBSTRING(HeatTreatment, CHARINDEX('~', HeatTreatment) + 1, 20) AS decimal(18,1))
                    ) / 2
                WHERE SuggestedSolutionTemp IS NULL
                  AND HeatTreatment IS NOT NULL
                  AND CHARINDEX('~', HeatTreatment) > 0
                  AND TRY_CAST(LEFT(HeatTreatment, CHARINDEX('~', HeatTreatment) - 1) AS decimal(18,1)) IS NOT NULL
                  AND TRY_CAST(SUBSTRING(HeatTreatment, CHARINDEX('~', HeatTreatment) + 1, 20) AS decimal(18,1)) IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SuggestedSolutionTemp",
                table: "StandardGradeMapping");
        }
    }
}
