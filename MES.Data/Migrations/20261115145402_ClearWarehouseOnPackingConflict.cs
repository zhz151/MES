using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClearWarehouseOnPackingConflict : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-15：「包装入库」与「普通入库」在同一生产模式只能二选一。
            // 存量冲突行清空「普通入库」——真库实测 293 行，全部为「成检」生产模式。
            // 包装入库的数据源改为「成品包装」记录，普通入库保留给非成品入库场景。
            migrationBuilder.Sql(@"
UPDATE ProcessGroup
SET Warehouse = NULL
WHERE ISNULL(Packing, 0) > 0 AND ISNULL(Warehouse, 0) > 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据清理，不可逆：被清空的原「普通入库」值已随
            // E:\Data\MESSN_before_ClearWarehouseOnPacking_20261115.bak 备份保留。
        }
    }
}
