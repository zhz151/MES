using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateProductionTypeDisplayNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「生产类型」（EnumKey=ProductionType）显示名改版 + 新增「半成品生产」：
            // ① 改名：在制生产→库料改制生产、库存→库料成检、外购→外购品成检、委外生产→委外品成检
            // ② 新增：SemiFinished = 半成品生产
            // ③ 重排显示顺序：荒管生产 → 半成品生产 → 库料改制生产 → 库料成检 → 外购品成检 → 委外品成检 → 对外加工
            // ⚠️ 显示名仅当库内仍为旧默认值时才改写，避免覆盖用户在「系统-枚举」页面自设的名称；
            //    显示顺序属本次改版设计，无条件重排。
            migrationBuilder.Sql("""
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 1 WHERE EnumKey = N'ProductionType' AND Value = N'RoughTube';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 3 WHERE EnumKey = N'ProductionType' AND Value = N'InProcess';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 4 WHERE EnumKey = N'ProductionType' AND Value = N'Inventory';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 5 WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 6 WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 7 WHERE EnumKey = N'ProductionType' AND Value = N'ExternalProcessing';

                UPDATE EnumDisplayDefinitions SET DisplayName = N'库料改制生产' WHERE EnumKey = N'ProductionType' AND Value = N'InProcess' AND DisplayName = N'在制生产';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'库料成检' WHERE EnumKey = N'ProductionType' AND Value = N'Inventory' AND DisplayName = N'库存';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'外购品成检' WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased' AND DisplayName = N'外购';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'委外品成检' WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract' AND DisplayName = N'委外生产';

                IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'ProductionType' AND Value = N'SemiFinished')
                    INSERT INTO EnumDisplayDefinitions (EnumKey, [Value], DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
                    VALUES (N'ProductionType', N'SemiFinished', N'半成品生产', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'ProductionType' AND Value = N'SemiFinished')
                    DELETE FROM EnumDisplayDefinitions WHERE EnumKey = N'ProductionType' AND Value = N'SemiFinished';

                UPDATE EnumDisplayDefinitions SET DisplayOrder = 2 WHERE EnumKey = N'ProductionType' AND Value = N'InProcess';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 3 WHERE EnumKey = N'ProductionType' AND Value = N'Inventory';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 4 WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 5 WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract';
                UPDATE EnumDisplayDefinitions SET DisplayOrder = 6 WHERE EnumKey = N'ProductionType' AND Value = N'ExternalProcessing';

                UPDATE EnumDisplayDefinitions SET DisplayName = N'在制生产' WHERE EnumKey = N'ProductionType' AND Value = N'InProcess' AND DisplayName = N'库料改制生产';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'库存' WHERE EnumKey = N'ProductionType' AND Value = N'Inventory' AND DisplayName = N'库料成检';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'外购' WHERE EnumKey = N'ProductionType' AND Value = N'OutsourcedPurchased' AND DisplayName = N'外购品成检';
                UPDATE EnumDisplayDefinitions SET DisplayName = N'委外生产' WHERE EnumKey = N'ProductionType' AND Value = N'Subcontract' AND DisplayName = N'委外品成检';
                """);
        }
    }
}
