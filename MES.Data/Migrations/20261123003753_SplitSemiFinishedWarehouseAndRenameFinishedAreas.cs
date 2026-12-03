using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-11-23：仓库管理菜单重组的数据迁移（无 DDL，纯数据，幂等）。
    /// <para>
    /// ① 四个成品区仅改显示名（Code / 路由 / 常量均不变）；
    /// ② 新建「半成品库 SEMI」，并把荒管库中物料形态为半成品的库存批次迁入；
    /// ③ 重置 8 库 SortOrder。
    /// </para>
    /// </summary>
    public partial class SplitSemiFinishedWarehouseAndRenameFinishedAreas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ① 四个成品区改名（只改显示名）
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [Name] = N'外来待分流区', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'EXTERNAL_FG';
UPDATE [Warehouse] SET [Name] = N'订单成品区',   [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'备料成品区',   [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'FG_STOCK';
UPDATE [Warehouse] SET [Name] = N'成品不合格区', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'DEFECT';
");

            // ② 新建半成品库（幂等）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Warehouse] WHERE [Code] = N'SEMI')
BEGIN
    INSERT INTO [Warehouse] ([Code], [Name], [SortOrder], [IsActive], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'SEMI', N'半成品库', 3, 1,
            N'半成品（含次品与报废；2026-11-23 由荒管库按物料层拆出）',
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
END
");

            // ③ 重置 8 库显示顺序
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [SortOrder] =
    CASE [Code]
        WHEN N'ROUNDBAR'     THEN 1
        WHEN N'RAW'          THEN 2
        WHEN N'SEMI'         THEN 3
        WHEN N'WIP'          THEN 4
        WHEN N'EXTERNAL_FG'  THEN 5
        WHEN N'FG'           THEN 6
        WHEN N'FG_STOCK'     THEN 7
        WHEN N'DEFECT'       THEN 8
        ELSE [SortOrder]
    END
WHERE [Code] IN (N'ROUNDBAR', N'RAW', N'SEMI', N'WIP', N'EXTERNAL_FG', N'FG', N'FG_STOCK', N'DEFECT');
");

            // ④ 荒管库中的半成品库存批次迁入半成品库（入库/出库历史经 InventoryBatch 关联自动跟随）
            migrationBuilder.Sql(@"
UPDATE b
SET b.[WarehouseId] = semi.[Id]
FROM [InventoryBatch] b
JOIN [Warehouse] raw ON raw.[Code] = N'RAW'
JOIN [Warehouse] semi ON semi.[Code] = N'SEMI'
WHERE b.[WarehouseId] = raw.[Id] AND b.[MaterialForm] = N'SemiFinished';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ④ 半成品批回迁荒管库（先回迁，避免删除 SEMI 时外键冲突）
            migrationBuilder.Sql(@"
UPDATE b
SET b.[WarehouseId] = raw.[Id]
FROM [InventoryBatch] b
JOIN [Warehouse] raw ON raw.[Code] = N'RAW'
JOIN [Warehouse] semi ON semi.[Code] = N'SEMI'
WHERE b.[WarehouseId] = semi.[Id];
");

            // ② 删除半成品库
            migrationBuilder.Sql("DELETE FROM [Warehouse] WHERE [Code] = N'SEMI';");

            // ① 恢复四个成品区旧名
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [Name] = N'外来成品库', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'EXTERNAL_FG';
UPDATE [Warehouse] SET [Name] = N'订单成品库', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'FG';
UPDATE [Warehouse] SET [Name] = N'备料成品库', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'FG_STOCK';
UPDATE [Warehouse] SET [Name] = N'成次品库',   [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'DEFECT';
");

            // ③ 恢复旧显示顺序
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [SortOrder] =
    CASE [Code]
        WHEN N'ROUNDBAR'     THEN 1
        WHEN N'RAW'          THEN 2
        WHEN N'EXTERNAL_FG'  THEN 3
        WHEN N'FG'           THEN 4
        WHEN N'FG_STOCK'     THEN 5
        WHEN N'DEFECT'       THEN 6
        WHEN N'WIP'          THEN 7
        ELSE [SortOrder]
    END
WHERE [Code] IN (N'ROUNDBAR', N'RAW', N'EXTERNAL_FG', N'FG', N'FG_STOCK', N'DEFECT', N'WIP');
");
        }
    }
}
