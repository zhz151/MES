using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceSingleFinalInspectionProcessGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「终检」概念删除（2026-10-18）：InspectionType.FormalInspection 显示名统一为「成检」
            migrationBuilder.Sql(@"
UPDATE [EnumDisplayDefinitions]
SET [DisplayName] = N'成检',
    [UpdatedTime] = SYSDATETIMEOFFSET(),
    [UpdatedBy] = N'migration-20261018'
WHERE [EnumKey] = N'InspectionType' AND [Value] = N'FormalInspection';");

            migrationBuilder.CreateIndex(
                name: "UX_ProcessGroup_FinalInspection",
                table: "ProcessGroup",
                columns: new[] { "ProductionBatchId", "ProcessName" },
                unique: true,
                filter: "[ProcessName] = 'AdditionalFinalInspection'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_ProcessGroup_FinalInspection",
                table: "ProcessGroup");

            migrationBuilder.Sql(@"
UPDATE [EnumDisplayDefinitions]
SET [DisplayName] = N'终检',
    [UpdatedTime] = SYSDATETIMEOFFSET(),
    [UpdatedBy] = N'migration-20261018'
WHERE [EnumKey] = N'InspectionType' AND [Value] = N'FormalInspection';");
        }
    }
}
