using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameExternalFgToPendingInspection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 纯数据迁移：外来待分流区 → 外来成品待检区（代码 EXTERNAL_FG 不变，仅改显示名）。
            // 2026-11-25 用户拍板：「待检」直指真实动作（进工艺卡检验），并点明是成品。
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [Name] = N'外来成品待检区', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'EXTERNAL_FG';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE [Warehouse] SET [Name] = N'外来待分流区', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'system' WHERE [Code] = N'EXTERNAL_FG';
");
        }
    }
}
