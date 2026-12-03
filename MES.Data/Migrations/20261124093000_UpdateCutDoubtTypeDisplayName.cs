using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateCutDoubtTypeDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「数量」语义=支数：定尺存疑「疑问-数量」→「疑问-支数」
            // 仅在库内值仍为旧默认值时才改写，避免覆盖用户在「系统-枚举」页面自设的显示名
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'疑问-支数' " +
                "WHERE EnumKey = N'CutDoubtType' AND Value = N'QuantityMismatch' AND DisplayName = N'疑问-数量';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'疑问-数量' " +
                "WHERE EnumKey = N'CutDoubtType' AND Value = N'QuantityMismatch' AND DisplayName = N'疑问-支数';");
        }
    }
}
