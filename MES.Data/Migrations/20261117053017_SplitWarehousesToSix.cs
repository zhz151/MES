using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 六库划分（纯数据迁移，零 DDL）：
    ///   圆棒库 ROUNDBAR / 荒管库 RAW / 订单成品库 FG / 备用成品库 FG_STOCK / 余料库 WIP / 次品库 DEFECT
    /// 库房完全由「形态 × 质量 × 是否绑定工单」推导，入库来源不再参与分库；
    /// 余料提升为独立物料形态（<c>MaterialForm.Surplus</c>），切割本身属于生产。
    /// </summary>
    public partial class SplitWarehousesToSix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1. 存量库位改名 + 固定显示顺序 =====
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [Name] = N'荒管库',     [SortOrder] = 2 WHERE [Code] = N'RAW';
UPDATE [Warehouse] SET [Name] = N'订单成品库', [SortOrder] = 3 WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'余料库',     [SortOrder] = 5 WHERE [Code] = N'WIP';
UPDATE [Warehouse] SET [Name] = N'次品库',     [SortOrder] = 6 WHERE [Code] = N'DEFECT';
");

            // ===== 2. 新增「圆棒库」「备用成品库」 =====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Warehouse] WHERE [Code] = N'ROUNDBAR')
    INSERT INTO [Warehouse] ([Code], [Name], [SortOrder], [IsActive], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'ROUNDBAR', N'圆棒库', 1, 1, N'来料圆棒 + 生产发现的次品圆棒',
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

IF NOT EXISTS (SELECT 1 FROM [Warehouse] WHERE [Code] = N'FG_STOCK')
    INSERT INTO [Warehouse] ([Code], [Name], [SortOrder], [IsActive], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'FG_STOCK', N'备用成品库', 4, 1, N'外购 + 自产的备用成品（未绑定工单，合格）',
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ===== 3. 存量库存按「形态 × 质量 × 是否绑定工单」重新归库（仅限六库内互调，自定义库不动） =====
            //   圆棒 → 圆棒库；荒管/半成品 → 荒管库；余料 → 余料库；
            //   成品次品/报废 → 次品库；成品合格且绑定工单 → 订单成品库；成品合格且无工单 → 备用成品库。
            //   形态为空的行无法判定，一律不动。
            migrationBuilder.Sql(@"
UPDATE ib
SET ib.[WarehouseId] = tgt.[Id]
FROM [InventoryBatch] ib
JOIN [Warehouse] w ON ib.[WarehouseId] = w.[Id]
CROSS APPLY (SELECT [Code] = CASE
        WHEN ib.[MaterialForm] = N'RoundBar'                                    THEN N'ROUNDBAR'
        WHEN ib.[MaterialForm] IN (N'RoughTube', N'SemiFinished')               THEN N'RAW'
        WHEN ib.[MaterialForm] = N'Surplus'                                     THEN N'WIP'
        WHEN ib.[MaterialForm] = N'Finished' AND ib.[QualityStatus] IN (N'Defect', N'Scrap') THEN N'DEFECT'
        WHEN ib.[MaterialForm] = N'Finished' AND ib.[QualityStatus] = N'Qualified'
             AND (ib.[WorkOrderNo] IS NULL OR LTRIM(RTRIM(ib.[WorkOrderNo])) = N'')       THEN N'FG_STOCK'
        WHEN ib.[MaterialForm] = N'Finished'                                    THEN N'FG'
        ELSE NULL
    END) c
JOIN [Warehouse] tgt ON tgt.[Code] = c.[Code]
WHERE w.[Code] IN (N'ROUNDBAR', N'RAW', N'FG', N'FG_STOCK', N'WIP', N'DEFECT')
  AND ib.[WarehouseId] <> tgt.[Id];
");

            // ===== 4. 入库来源字典：删「切割余料」，补「转库入库 / 客户退货 / 对外加工」，并正名 =====
            migrationBuilder.Sql(@"
DELETE FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'CutSurplus';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'生产', [DisplayOrder] = 3
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'ProductionInbound';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'检验', [DisplayOrder] = 4
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'InspectionInbound';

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

            // ===== 5. 出库类型：补「转库出库」（与 TransferIn 成对，防只进不出虚增库存） =====
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'OutboundType' AND [Value] = N'TransferOut')
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'OutboundType', N'TransferOut', N'转库出库', 6,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ===== 回退：库存折回四库（圆棒→荒管库、备用成品→订单成品库），删两库，恢复旧名 =====
            migrationBuilder.Sql(@"
UPDATE ib
SET ib.[WarehouseId] = tgt.[Id]
FROM [InventoryBatch] ib
JOIN [Warehouse] w ON ib.[WarehouseId] = w.[Id]
JOIN [Warehouse] tgt ON tgt.[Code] = CASE w.[Code] WHEN N'ROUNDBAR' THEN N'RAW' ELSE N'FG' END
WHERE w.[Code] IN (N'ROUNDBAR', N'FG_STOCK');

DELETE FROM [Warehouse] WHERE [Code] IN (N'ROUNDBAR', N'FG_STOCK');

UPDATE [Warehouse] SET [Name] = N'原料库', [SortOrder] = 1 WHERE [Code] = N'RAW';
UPDATE [Warehouse] SET [Name] = N'成品库', [SortOrder] = 2 WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'余料库', [SortOrder] = 3 WHERE [Code] = N'WIP';
UPDATE [Warehouse] SET [Name] = N'次品库', [SortOrder] = 4 WHERE [Code] = N'DEFECT';
");

            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'OutboundType' AND [Value] = N'TransferOut';

DELETE FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] IN (N'TransferIn', N'SalesReturn', N'ExternalProcessing');

UPDATE [DictValueDefinitions] SET [DisplayName] = N'生产入库', [DisplayOrder] = 3
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'ProductionInbound';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'检验入库', [DisplayOrder] = 4
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'InspectionInbound';

IF NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'CutSurplus')
    INSERT INTO [DictValueDefinitions] ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'InboundSourceKey', N'CutSurplus', N'切割余料', 5, 1,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

UPDATE [DictValueDefinitions] SET [DisplayOrder] = 6
WHERE [DictKey] = N'InboundSourceKey' AND [Value] = N'Other';
");
        }
    }
}
