using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// 拆分「委外」为「委外穿孔」（原 Subcontract，圆棒送外部穿孔）+「委外制成品」
    /// （新增 SubcontractManufacturing，荒管等送外部制造成品，无委外单、按工单号对应）。
    /// 纯数据、幂等、无 DDL。出库侧同步：SubcontractOut 显示名改「委外穿孔」+ 新增
    /// SubcontractManufacturingOut；并把真实库中 181#:3 那条荒管委外出库（Id=1115）重分类。
    /// </remarks>
    public partial class AddSubcontractManufacturingSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- 1) 入库来源字典：委外 → 委外穿孔；新增委外制成品 ----
            migrationBuilder.Sql(@"
UPDATE DictValueDefinitions SET DisplayName = N'委外穿孔'
WHERE DictKey = N'InboundSourceKey' AND Value = N'Subcontract' AND DisplayName <> N'委外穿孔';

UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound' AND DisplayOrder = 3;

UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound' AND DisplayOrder = 4;

UPDATE DictValueDefinitions SET DisplayOrder = 6
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other' AND DisplayOrder = 5;

IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing')
INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'InboundSourceKey', N'SubcontractManufacturing', N'委外制成品', 3, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ---- 2) 出库类型枚举显示：委外出库 → 委外穿孔；新增委外制成品 ----
            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions SET DisplayName = N'委外穿孔'
WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractOut' AND DisplayName <> N'委外穿孔';

UPDATE EnumDisplayDefinitions SET DisplayOrder = 6
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut' AND DisplayOrder = 5;

IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut')
INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'OutboundType', N'SubcontractManufacturingOut', N'委外制成品', 5, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ---- 3) 重分类真实库中那条荒管委外出库（181#:3，无委外单）→ 委外制成品 ----
            migrationBuilder.Sql(@"
UPDATE OutboundRecord SET OutboundType = N'SubcontractManufacturingOut'
WHERE Id = 1115 AND OutboundType = N'SubcontractOut' AND WorkOrderNo = N'181#:3' AND SourceOrderNo IS NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ---- 3) 回退重分类 ----
            migrationBuilder.Sql(@"
UPDATE OutboundRecord SET OutboundType = N'SubcontractOut'
WHERE Id = 1115 AND OutboundType = N'SubcontractManufacturingOut';
");

            // ---- 2) 回退出库类型枚举 ----
            migrationBuilder.Sql(@"
DELETE FROM EnumDisplayDefinitions WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut';
UPDATE EnumDisplayDefinitions SET DisplayName = N'委外出库'
WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractOut' AND DisplayName = N'委外穿孔';
UPDATE EnumDisplayDefinitions SET DisplayOrder = 5
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut' AND DisplayOrder = 6;
");

            // ---- 1) 回退入库来源字典 ----
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing';
UPDATE DictValueDefinitions SET DisplayName = N'委外'
WHERE DictKey = N'InboundSourceKey' AND Value = N'Subcontract' AND DisplayName = N'委外穿孔';
UPDATE DictValueDefinitions SET DisplayOrder = 3
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound' AND DisplayOrder = 4;
UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound' AND DisplayOrder = 5;
UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other' AND DisplayOrder = 6;
");
        }
    }
}
