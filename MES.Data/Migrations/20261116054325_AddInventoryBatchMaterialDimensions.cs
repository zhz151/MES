using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBatchMaterialDimensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryState",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryStateAppendix",
                table: "InventoryBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialForm",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialOrigin",
                table: "InventoryBatch",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OrderMatch",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QualityStatus",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // ===== 数据回填：MaterialType 14 值 → 新三维属性（幂等，仅处理新列为 NULL 的行）=====
            // MaterialForm 形态：把 Defect*/别名 前缀剥离后的外形归一到 4 档；Surplus/Scrap 形态待人工确认，保持 NULL。
            migrationBuilder.Sql(@"
UPDATE InventoryBatch
SET MaterialForm = CASE MaterialType
    WHEN N'Finished' THEN N'Finished'
    WHEN N'OrderFinished' THEN N'Finished'
    WHEN N'OrderFinishedProduct' THEN N'Finished'
    WHEN N'PreparedMaterial' THEN N'Finished'
    WHEN N'PreparedFinished' THEN N'Finished'
    WHEN N'StockFinished' THEN N'Finished'
    WHEN N'CriticalFinished' THEN N'Finished'
    WHEN N'DefectFinished' THEN N'Finished'
    WHEN N'SemiFinished' THEN N'SemiFinished'
    WHEN N'IntermediateProduct' THEN N'SemiFinished'
    WHEN N'DefectSemi' THEN N'SemiFinished'
    WHEN N'RoughTube' THEN N'RoughTube'
    WHEN N'DefectRoughTube' THEN N'RoughTube'
    WHEN N'RoundBar' THEN N'RoundBar'
    WHEN N'DefectRoundBar' THEN N'RoundBar'
    ELSE NULL
END
WHERE MaterialForm IS NULL AND MaterialType IS NOT NULL AND MaterialType <> N'';
");

            // QualityStatus 质量等级：Defect* → 次品、Scrap → 报废、其余已知库存取值 → 合格。
            migrationBuilder.Sql(@"
UPDATE InventoryBatch
SET QualityStatus = CASE
    WHEN MaterialType LIKE N'Defect%' THEN N'Defect'
    WHEN MaterialType = N'Scrap' THEN N'Scrap'
    WHEN MaterialType IN (N'Finished', N'OrderFinished', N'OrderFinishedProduct', N'PreparedMaterial',
                          N'PreparedFinished', N'StockFinished', N'CriticalFinished', N'SemiFinished',
                          N'IntermediateProduct', N'RoughTube', N'RoundBar', N'Surplus', N'SurplusStock')
        THEN N'Qualified'
    ELSE NULL
END
WHERE QualityStatus IS NULL AND MaterialType IS NOT NULL AND MaterialType <> N'';
");

            // OrderMatch 订单符合度：OrderFinished → 订单成品、CriticalFinished → 临界成品、其余库存取值 → 备料；Scrap 不适用保持 NULL。
            migrationBuilder.Sql(@"
UPDATE InventoryBatch
SET OrderMatch = CASE
    WHEN MaterialType IN (N'OrderFinished', N'OrderFinishedProduct') THEN N'Order'
    WHEN MaterialType = N'CriticalFinished' THEN N'Critical'
    WHEN MaterialType IN (N'Finished', N'PreparedMaterial', N'PreparedFinished', N'StockFinished',
                          N'DefectFinished', N'SemiFinished', N'IntermediateProduct', N'DefectSemi',
                          N'RoughTube', N'DefectRoughTube', N'RoundBar', N'DefectRoundBar',
                          N'Surplus', N'SurplusStock')
        THEN N'Stock'
    ELSE NULL
END
WHERE OrderMatch IS NULL AND MaterialType IS NOT NULL AND MaterialType <> N'';
");

            // MaterialOrigin 产生方式：Surplus 固定切割余料；其余按入库来源推导（Purchase/Subcontract/生产·检验入库）；
            // 入库来源为 Other 且非 Surplus 的行（真库 3 行 Defect*）无法可靠判定，保持 NULL 待人工补。
            migrationBuilder.Sql(@"
UPDATE InventoryBatch
SET MaterialOrigin = CASE
    WHEN MaterialType IN (N'Surplus', N'SurplusStock') THEN N'CutSurplus'
    WHEN InboundSource = N'Purchase' THEN N'Purchased'
    WHEN InboundSource = N'Subcontract' THEN N'SubcontractRecovery'
    WHEN InboundSource IN (N'ProductionInbound', N'InspectionInbound') THEN N'SelfProduced'
    ELSE NULL
END
WHERE MaterialOrigin IS NULL AND MaterialType IS NOT NULL AND MaterialType <> N'';
");

            // ===== 字典种子：MaterialOriginKey 4 行（DictValueDefaults 新增字典，存量库 !Any() 种子不会补）=====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'MaterialOriginKey' AND Value = N'Purchased')
    INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'MaterialOriginKey', N'Purchased', N'外购', 1, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'MaterialOriginKey' AND Value = N'SelfProduced')
    INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'MaterialOriginKey', N'SelfProduced', N'自产', 2, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'MaterialOriginKey' AND Value = N'SubcontractRecovery')
    INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'MaterialOriginKey', N'SubcontractRecovery', N'委外回收', 3, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'MaterialOriginKey' AND Value = N'CutSurplus')
    INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'MaterialOriginKey', N'CutSurplus', N'切割余料', 4, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryState",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "DeliveryStateAppendix",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "MaterialForm",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "MaterialOrigin",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "OrderMatch",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "QualityStatus",
                table: "InventoryBatch");

            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions WHERE DictKey = N'MaterialOriginKey';
");
        }
    }
}
