using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// 2026-11-23 回退：仓库侧「委外制成品」与后续「独立委外制成品实体 + WZ 单号」方案不匹配，
    /// 整体删除。纯数据、幂等、无 DDL。
    /// <para>
    /// 1) 把真实库中 Id=1115（181#:3）那条荒管委外出库回退为「委外穿孔 SubcontractOut」；
    /// 2) 删除 InboundSourceKey 字典的 SubcontractManufacturing 条目；
    /// 3) 删除 OutboundType 枚举显示的 SubcontractManufacturingOut 条目；
    /// 4) DisplayOrder 恢复 1~5 紧凑序列。
    /// </para>
    /// <para>
    /// ⚠️ 「委外穿孔」显示名保留不回退（圆棒穿孔模块独立使用，不属本次删除范围）。
    /// </para>
    /// </remarks>
    public partial class RemoveSubcontractManufacturingSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- 1) 出库记录回退（严格判据，防误改其它数据） ----
            migrationBuilder.Sql(@"
UPDATE OutboundRecord SET OutboundType = N'SubcontractOut'
WHERE Id = 1115 AND OutboundType = N'SubcontractManufacturingOut'
  AND WorkOrderNo = N'181#:3' AND SourceOrderNo IS NULL;
");

            // ---- 2) 删除入库来源字典条目，并恢复紧凑顺序 ----
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions
WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing';

UPDATE DictValueDefinitions SET DisplayOrder = 3
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound';

UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound';

UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other';
");

            // ---- 3) 删除出库类型枚举显示条目，并恢复紧凑顺序 ----
            migrationBuilder.Sql(@"
DELETE FROM EnumDisplayDefinitions
WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut';

UPDATE EnumDisplayDefinitions SET DisplayOrder = 5
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ---- 3) 恢复出库类型枚举显示 ----
            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions SET DisplayOrder = 6
WHERE EnumKey = N'OutboundType' AND Value = N'OtherOut';

IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'OutboundType' AND Value = N'SubcontractManufacturingOut')
INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'OutboundType', N'SubcontractManufacturingOut', N'委外制成品', 5, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ---- 2) 恢复入库来源字典 ----
            migrationBuilder.Sql(@"
UPDATE DictValueDefinitions SET DisplayOrder = 4
WHERE DictKey = N'InboundSourceKey' AND Value = N'ProductionInbound';

UPDATE DictValueDefinitions SET DisplayOrder = 5
WHERE DictKey = N'InboundSourceKey' AND Value = N'InspectionInbound';

UPDATE DictValueDefinitions SET DisplayOrder = 6
WHERE DictKey = N'InboundSourceKey' AND Value = N'Other';

IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions WHERE DictKey = N'InboundSourceKey' AND Value = N'SubcontractManufacturing')
INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'InboundSourceKey', N'SubcontractManufacturing', N'委外制成品', 3, 1, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");

            // ---- 1) 出库记录改回委外制成品 ----
            migrationBuilder.Sql(@"
UPDATE OutboundRecord SET OutboundType = N'SubcontractManufacturingOut'
WHERE Id = 1115 AND OutboundType = N'SubcontractOut'
  AND WorkOrderNo = N'181#:3' AND SourceOrderNo IS NULL;
");
        }
    }
}
