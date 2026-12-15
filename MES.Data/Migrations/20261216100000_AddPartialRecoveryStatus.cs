using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPartialRecoveryStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「厂内委外」（Virtual）显示名由「免回收」改为「厂内委外」（枚举 Key 不变）
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'厂内委外' " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Virtual' AND DisplayName <> N'厂内委外';");

            // 新增「部分回收」（PartialRecovery）显示定义（排序：待回收 1 / 部分回收 2 / 已回收 3 / 厂内委外 4）
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayOrder = 3 " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Recovered' AND DisplayOrder <> 3;");

            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'PartialRecovery') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES (N'SectionOutsourceStatus', N'PartialRecovery', N'部分回收', 2, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");

            // 存量回填：已有回收记录但当前仍为「待回收/厂内委外」的记录 → 部分回收
            migrationBuilder.Sql(
                "UPDATE so SET Status = N'PartialRecovery' " +
                "FROM SectionOutsource so " +
                "WHERE so.Status IN (N'PendingRecovery', N'Virtual') " +
                "AND EXISTS (SELECT 1 FROM OutsourceRecovery r WHERE r.SectionOutsourceId = so.Id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 部分回收回退：厂内 → Virtual，其余 → PendingRecovery
            migrationBuilder.Sql(
                "UPDATE SectionOutsource SET Status = CASE WHEN IsInternal = 1 THEN N'Virtual' ELSE N'PendingRecovery' END " +
                "WHERE Status = N'PartialRecovery';");

            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'PartialRecovery';");

            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayOrder = 2 " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Recovered';");

            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'免回收' " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Virtual';");
        }
    }
}
