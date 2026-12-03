using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ShrinkProductionTypeDisplayNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「生产类型」（EnumKey=ProductionType）显示名再精简一版（仅为措辞缩短，语义与顺序不变）：
            //   库料改制生产 → 库料改制、外购品成检 → 外购成检、委外品成检 → 委外成检
            // ⚠️ 仅当库内仍为上版显示名时才改写，避免覆盖用户在「系统-枚举」页面自设的名称。
            migrationBuilder.Sql("""
                UPDATE EnumDisplayDefinitions SET DisplayName = N'库料改制' WHERE EnumKey = N'ProductionType' AND Value = N'InProcess' AND DisplayName = N'库料改制生产';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'外购成检' WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased' AND DisplayName = N'外购品成检';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'委外成检' WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract' AND DisplayName = N'委外品成检';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE EnumDisplayDefinitions SET DisplayName = N'库料改制生产' WHERE EnumKey = N'ProductionType' AND Value = N'InProcess' AND DisplayName = N'库料改制';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'外购品成检' WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased' AND DisplayName = N'外购成检';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'委外品成检' WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract' AND DisplayName = N'委外成检';
                """);
        }
    }
}
