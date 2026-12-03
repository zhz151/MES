using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateRawMaterialLockRemarkDisplayNamesToShortForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 原锁类型（RawMaterialLockRemarkKey）显示名由 6 字收敛为 4 字（2026-11-14 用户决策）：
            //   执行用料计划 → 执行用料 / 完善用料计划 → 完善用料（质量补料本就是 4 字，不动）
            // 仅改 DisplayName，DisplayOrder / Value 全部保持不变；幂等：行不存在时影响 0 行。
            migrationBuilder.Sql(@"
UPDATE [DictValueDefinitions] SET [DisplayName] = N'执行用料', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [DictKey] = 'RawMaterialLockRemarkKey' AND [Value] = 'ExecutePlan';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'完善用料', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [DictKey] = 'RawMaterialLockRemarkKey' AND [Value] = 'ImprovePlan';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE [DictValueDefinitions] SET [DisplayName] = N'执行用料计划', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [DictKey] = 'RawMaterialLockRemarkKey' AND [Value] = 'ExecutePlan';

UPDATE [DictValueDefinitions] SET [DisplayName] = N'完善用料计划', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [DictKey] = 'RawMaterialLockRemarkKey' AND [Value] = 'ImprovePlan';");
        }
    }
}
