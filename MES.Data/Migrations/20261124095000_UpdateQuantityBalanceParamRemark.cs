using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateQuantityBalanceParamRemark : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「数量」语义=支数：数量均衡参数备注 → 支数均衡（仅替换前缀，保留公式说明）
            migrationBuilder.Sql(
                "UPDATE ConfigParameters SET Remark = REPLACE(Remark, N'数量均衡', N'支数均衡') " +
                "WHERE ParamKey IN (N'QuantityBalanceMinRatio', N'QuantityBalanceMaxRatio') AND Remark LIKE N'数量均衡%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE ConfigParameters SET Remark = REPLACE(Remark, N'支数均衡', N'数量均衡') " +
                "WHERE ParamKey IN (N'QuantityBalanceMinRatio', N'QuantityBalanceMaxRatio') AND Remark LIKE N'支数均衡%';");
        }
    }
}
