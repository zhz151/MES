using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 供应商名称全面改用「简称」（纯数据迁移，无 DDL）。
    /// 口径：全站除「供应商管理」列表（同时展示全称+简称）外，其余位置一律显示/存简称；档案无简称时回退全称。
    /// 采购单/委外单的 SupplierName 是 SupplierProfile 的快照文本，按外键 SupplierId JOIN 回填（真库实测无孤儿行）；
    /// 库存批次/生产批次的 SourceName 是自由文本，只转换「精确等于某档案全称」的值，检验-*/生产工段-* 等非供应商值不动。
    /// </summary>
    public partial class SwitchSupplierNameToShortName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- 1. 采购订单：按外键 SupplierId 回填（简称优先，无简称回退全称）
                UPDATE p
                SET p.[SupplierName] = ISNULL(NULLIF(LTRIM(RTRIM(s.[ShortName])), ''), s.[SupplierName])
                FROM [PurchaseOrder] p
                INNER JOIN [SupplierProfile] s ON s.[Id] = p.[SupplierId]
                WHERE ISNULL(p.[SupplierName], '') <> ISNULL(NULLIF(LTRIM(RTRIM(s.[ShortName])), ''), s.[SupplierName]);

                -- 2. 委外订单：同上
                UPDATE w
                SET w.[SupplierName] = ISNULL(NULLIF(LTRIM(RTRIM(s.[ShortName])), ''), s.[SupplierName])
                FROM [SubcontractOrder] w
                INNER JOIN [SupplierProfile] s ON s.[Id] = w.[SupplierId]
                WHERE ISNULL(w.[SupplierName], '') <> ISNULL(NULLIF(LTRIM(RTRIM(s.[ShortName])), ''), s.[SupplierName]);

                -- 3. 库存批次来源（来料单位）：仅转换精确命中档案全称的值
                UPDATE b
                SET b.[SourceName] = s.[ShortName]
                FROM [InventoryBatch] b
                INNER JOIN [SupplierProfile] s ON s.[SupplierName] = b.[SourceName]
                WHERE NULLIF(LTRIM(RTRIM(s.[ShortName])), '') IS NOT NULL
                  AND b.[SourceName] <> s.[ShortName];

                -- 4. 生产批次来源：同上
                UPDATE b
                SET b.[SourceName] = s.[ShortName]
                FROM [ProductionBatch] b
                INNER JOIN [SupplierProfile] s ON s.[SupplierName] = b.[SourceName]
                WHERE NULLIF(LTRIM(RTRIM(s.[ShortName])), '') IS NOT NULL
                  AND b.[SourceName] <> s.[ShortName];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 无安全逆操作：上线前 SourceName 本就混存全称与简称，无法区分「本次由全称转来的行」与「原本就是简称的行」。
        }
    }
}
