using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentScanActiveWindowHoursConfig : Migration
    {
        /// <summary>
        /// 设备阈值新增 ScanActiveWindowHours（设备轧拉看板在产活跃窗口，单位小时，默认 14）。
        /// 纯数据迁移：幂等插入，不涉及任何 DDL。
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'ScanActiveWindowHours')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('EquipmentThreshold', '设备-设备阈值', '设备', 'ScanActiveWindowHours', 14, '设备轧拉看板在产活跃窗口(小时)：扫码首检时/扫码报工时取最大值，超窗视为设备空置（依班次可调 8/12/14…）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <summary>回滚：删除本次新增的配置键（不触碰同类目其它键）。</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters] WHERE [Category] = 'EquipmentThreshold' AND [ParamKey] = 'ScanActiveWindowHours';
                """);
        }
    }
}
