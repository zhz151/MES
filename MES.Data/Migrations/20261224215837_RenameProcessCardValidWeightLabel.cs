using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameProcessCardValidWeightLabel : Migration
    {
        /// <summary>
        /// 2026-12-24：工艺卡「有效原料重量(kg)」列显示名限定 ≤9 字 → 「有效原料(kg)」。
        /// 纯数据迁移：只改仍为旧名的配置行（幂等）。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'有效原料(kg)'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'CurrentValidWeight' AND [Label] = N'有效原料重量(kg)';
                """);
        }

        /// <summary>回滚：把显示名改回旧名（只动当前为新名的行）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'有效原料重量(kg)'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'CurrentValidWeight' AND [Label] = N'有效原料(kg)';
                """);
        }
    }
}
