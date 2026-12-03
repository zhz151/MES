using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 阶段 6 收尾（2026-11-16）：物料维度由三维降为二维。
    /// <para>
    /// ① 「切割余料」并入入库来源：`InventoryBatch.MaterialOrigin = 'CutSurplus'` 的存量行改写
    ///    `InboundSource = 'CutSurplus'`（真库现有 0 行，防御性保留），随后删除
    ///    `InventoryBatch.MaterialOrigin` 与 `ProductionBatchInventory.SnapshotMaterialOrigin` 两列。
    /// ② 入库来源由枚举改为字典：清 `EnumDisplayDefinitions(EnumKey='InboundSource')`、
    ///    清 `DictValueDefinitions(DictKey='MaterialOriginKey')`，幂等补 6 个 `InboundSourceKey` 字典行。
    ///    Value 沿用原枚举名 → 存量 `InventoryBatch.InboundSource` 值零迁移。
    /// </para>
    /// </summary>
    public partial class DropMaterialOriginAndInboundSourceToDict : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1) 切割余料并入入库来源（须在删列之前）=====
            migrationBuilder.Sql("""
                UPDATE [InventoryBatch]
                   SET [InboundSource] = N'CutSurplus',
                       [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                 WHERE [MaterialOrigin] = N'CutSurplus';
                """);

            // ===== 2) 删物料产生方式两列 =====
            migrationBuilder.DropColumn(
                name: "SnapshotMaterialOrigin",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "MaterialOrigin",
                table: "InventoryBatch");

            // ===== 3) 入库来源转字典：清旧配置 =====
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'InboundSource';
                DELETE FROM [DictValueDefinitions]   WHERE [DictKey] = N'MaterialOriginKey';
                """);

            // ===== 4) 入库来源字典默认行（DictKey=InboundSourceKey，6 行）=====
            migrationBuilder.Sql("""
                INSERT INTO [DictValueDefinitions]
                    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.DictKey, v.Value, v.DisplayName, v.DisplayOrder, 1, NULL, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N''
                  FROM (VALUES
                        (N'InboundSourceKey', N'Purchase',          N'外购',     1),
                        (N'InboundSourceKey', N'Subcontract',       N'委外',     2),
                        (N'InboundSourceKey', N'ProductionInbound', N'生产入库', 3),
                        (N'InboundSourceKey', N'InspectionInbound', N'检验入库', 4),
                        (N'InboundSourceKey', N'CutSurplus',        N'切割余料', 5),
                        (N'InboundSourceKey', N'Other',             N'其它',     6)
                       ) AS v(DictKey, Value, DisplayName, DisplayOrder)
                 WHERE NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] d
                                    WHERE d.[DictKey] = v.DictKey AND d.[Value] = v.Value);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SnapshotMaterialOrigin",
                table: "ProductionBatchInventory",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaterialOrigin",
                table: "InventoryBatch",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // 回退：还原物料产生方式字典 + 入库来源枚举显示行（切割余料的来源值不回退为三维）
            migrationBuilder.Sql("""
                DELETE FROM [DictValueDefinitions] WHERE [DictKey] = N'InboundSourceKey';

                INSERT INTO [DictValueDefinitions]
                    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.DictKey, v.Value, v.DisplayName, v.DisplayOrder, 1, NULL, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N''
                  FROM (VALUES
                        (N'MaterialOriginKey', N'Purchased',           N'外购',     1),
                        (N'MaterialOriginKey', N'SelfProduced',        N'自产',     2),
                        (N'MaterialOriginKey', N'SubcontractRecovery', N'委外回收', 3),
                        (N'MaterialOriginKey', N'CutSurplus',          N'切割余料', 4)
                       ) AS v(DictKey, Value, DisplayName, DisplayOrder)
                 WHERE NOT EXISTS (SELECT 1 FROM [DictValueDefinitions] d
                                    WHERE d.[DictKey] = v.DictKey AND d.[Value] = v.Value);

                DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'InboundSource';

                INSERT INTO [EnumDisplayDefinitions]
                    ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.EnumKey, v.Value, v.DisplayName, v.DisplayOrder, NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                  FROM (VALUES
                        (N'InboundSource', N'Purchase',          N'外购',     1),
                        (N'InboundSource', N'Subcontract',       N'委外',     2),
                        (N'InboundSource', N'ProductionInbound', N'生产入库', 3),
                        (N'InboundSource', N'InspectionInbound', N'检验入库', 4),
                        (N'InboundSource', N'Other',             N'其它',     5)
                       ) AS v(EnumKey, Value, DisplayName, DisplayOrder)
                 WHERE NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] e
                                    WHERE e.[EnumKey] = v.EnumKey AND e.[Value] = v.Value);
                """);
        }
    }
}
