using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeleteInProgressAndRenameVirtualStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 删除已废弃的「在轧」（InProgress）显示定义
            migrationBuilder.Sql(
                "DELETE FROM EnumDisplayDefinitions WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'InProgress';");

            // 「略」（Virtual）显示名改为「免回收」
            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'免回收' " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Virtual' AND DisplayName <> N'免回收';");

            // 存量厂内虚拟发外且未回收的记录：PendingRecovery → Virtual（免回收）
            migrationBuilder.Sql(
                "UPDATE SectionOutsource SET Status = N'Virtual' " +
                "WHERE IsInternal = 1 AND Status = N'PendingRecovery';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE SectionOutsource SET Status = N'PendingRecovery' " +
                "WHERE IsInternal = 1 AND Status = N'Virtual';");

            migrationBuilder.Sql(
                "UPDATE EnumDisplayDefinitions SET DisplayName = N'略' " +
                "WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'Virtual';");

            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM EnumDisplayDefinitions WHERE EnumKey = N'SectionOutsourceStatus' AND Value = N'InProgress') " +
                "INSERT INTO EnumDisplayDefinitions (EnumKey, Value, DisplayName, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy) " +
                "VALUES (N'SectionOutsourceStatus', N'InProgress', N'在轧', 3, NULL, SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }
    }
}
