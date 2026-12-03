using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 七库模型收尾（2026-11-19）：
    ///   ① InventoryBatch 新增「来源备注 / 生产类型」两列；
    ///   ② 新增「外来成品库 EXTERNAL_FG」（外购/委外成品，性质类似原料库），
    ///      备料成品库 FG_STOCK 内的外购/委外批次搬过去；
    ///   ③ 七库改名与固定显示顺序：圆棒 1 / 荒管 2 / 外来成品 3 / 订单成品 4 / 备料成品 5 / 成次品 6 / 余料 7；
    ///   ④ 入库来源收敛为 5 类（外购/委外/生产/检验/其它），删除
    ///      「转库入库 TransferIn / 客户退货 SalesReturn / 对外加工 ExternalProcessing」，
    ///      存量这三类一律归并为「其它」；
    ///   ⑤ 出库类型删除「转库出库 TransferOut」，存量出库记录归并为「其它出库 OtherOut」。
    /// </summary>
    public partial class AddExternalFgWarehouseAndInventorySourcePolish : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1. 新增两列 =====
            migrationBuilder.AddColumn<string>(
                name: "ProductionType",
                table: "InventoryBatch",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceRemark",
                table: "InventoryBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            // ===== 2. 新增外来成品库 + 七库改名与显示顺序 =====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Warehouse] WHERE [Code] = N'EXTERNAL_FG')
    INSERT INTO [Warehouse] ([Code], [Name], [SortOrder], [IsActive], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'EXTERNAL_FG', N'外来成品库', 3, 1, N'外购 / 委外成品（性质类似原料库，经检验合格后再转入成品库）',
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

UPDATE [Warehouse] SET [Name] = N'圆棒库',     [SortOrder] = 1 WHERE [Code] = N'ROUNDBAR';
UPDATE [Warehouse] SET [Name] = N'荒管库',     [SortOrder] = 2 WHERE [Code] = N'RAW';
UPDATE [Warehouse] SET [Name] = N'外来成品库', [SortOrder] = 3 WHERE [Code] = N'EXTERNAL_FG';
UPDATE [Warehouse] SET [Name] = N'订单成品库', [SortOrder] = 4 WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'备料成品库', [SortOrder] = 5 WHERE [Code] = N'FG_STOCK';
UPDATE [Warehouse] SET [Name] = N'成次品库',   [SortOrder] = 6 WHERE [Code] = N'DEFECT';
UPDATE [Warehouse] SET [Name] = N'余料库',     [SortOrder] = 7 WHERE [Code] = N'WIP';
");

            // ===== 3. 备料成品库内的外购/委外批次迁入外来成品库 =====
            migrationBuilder.Sql(@"
UPDATE ib
SET ib.[WarehouseId] = mfg.[Id]
FROM [InventoryBatch] ib
JOIN [Warehouse] src ON ib.[WarehouseId] = src.[Id]
JOIN [Warehouse] mfg ON mfg.[Code] = N'EXTERNAL_FG'
WHERE src.[Code] = N'FG_STOCK'
  AND ib.[InboundSource] IN (N'Purchase', N'Subcontract');
");

            // ===== 4. 入库来源收敛：三类归并为「其它」后删字典行 =====
            migrationBuilder.Sql(@"
UPDATE [InventoryBatch] SET [InboundSource] = N'Other'
WHERE [InboundSource] IN (N'TransferIn', N'SalesReturn', N'ExternalProcessing');

DELETE FROM [DictValueDefinitions]
WHERE [DictKey] = N'InboundSourceKey'
  AND [Value] IN (N'TransferIn', N'SalesReturn', N'ExternalProcessing');

UPDATE [DictValueDefinitions] SET [DisplayName] = N'外购', [DisplayOrder] = 1
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'Purchase';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'委外', [DisplayOrder] = 2
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'Subcontract';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'生产', [DisplayOrder] = 3
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'ProductionInbound';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'检验', [DisplayOrder] = 4
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'InspectionInbound';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'其它', [DisplayOrder] = 5
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'Other';
");

            // ===== 5. 出库类型删「转库出库」，存量记录归并为「其它出库」 =====
            migrationBuilder.Sql(@"
UPDATE [OutboundRecord] SET [OutboundType] = N'OtherOut'
WHERE [OutboundType] = N'TransferOut';

DELETE FROM [EnumDisplayDefinitions]
WHERE [EnumKey] = N'OutboundType' AND [Value] = N'TransferOut';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ===== 回退：外来成品库批次折回备料成品库并删除该库 =====
            migrationBuilder.Sql(@"
UPDATE ib
SET ib.[WarehouseId] = tgt.[Id]
FROM [InventoryBatch] ib
JOIN [Warehouse] w ON ib.[WarehouseId] = w.[Id]
JOIN [Warehouse] tgt ON tgt.[Code] = N'FG_STOCK'
WHERE w.[Code] = N'EXTERNAL_FG';

DELETE FROM [Warehouse] WHERE [Code] = N'EXTERNAL_FG';

UPDATE [Warehouse] SET [Name] = N'次品库',     [SortOrder] = 6 WHERE [Code] = N'DEFECT';
UPDATE [Warehouse] SET [Name] = N'备用成品库', [SortOrder] = 4 WHERE [Code] = N'FG_STOCK';
UPDATE [Warehouse] SET [Name] = N'订单成品库', [SortOrder] = 3 WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'余料库',     [SortOrder] = 5 WHERE [Code] = N'WIP';
");

            // ===== 回退：恢复三类入库来源字典 =====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'TransferIn')
    INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'InboundSourceKey', N'TransferIn', N'转库入库', 5, 1,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

IF NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'SalesReturn')
    INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'InboundSourceKey', N'SalesReturn', N'客户退货', 6, 1,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

IF NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'ExternalProcessing')
    INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'InboundSourceKey', N'ExternalProcessing', N'对外加工', 7, 1,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

UPDATE [DictValueDefinitions] SET [DisplayOrder] = 8
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'Other';
");

            // ===== 回退：恢复「转库出库」枚举显示行 =====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'OutboundType' AND [Value] = N'TransferOut')
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'OutboundType', N'TransferOut', N'转库出库', 6,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ===== 回退：删两列 =====
            migrationBuilder.DropColumn(
                name: "ProductionType",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "SourceRemark",
                table: "InventoryBatch");
        }
    }
}
