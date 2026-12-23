using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateScanActiveWindowHoursDefaultTo12 : Migration
    {
        /// <summary>
        /// 设备轧拉看板在产活跃窗口默认值 14 → 12 小时。
        /// 纯数据迁移：只改仍为原默认值 14 的那一行（已按班次手改过的不覆盖）。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [ParamValue] = 12, [UpdatedTime] = SYSDATETIMEOFFSET()
                WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'ScanActiveWindowHours' AND [ParamValue] = 14;
                """);
        }

        /// <summary>回滚：把 12 改回 14（同样只动当前为 12 的行）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ConfigParameters]
                SET [ParamValue] = 14, [UpdatedTime] = SYSDATETIMEOFFSET()
                WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'ScanActiveWindowHours' AND [ParamValue] = 12;
                """);
        }
    }
}
