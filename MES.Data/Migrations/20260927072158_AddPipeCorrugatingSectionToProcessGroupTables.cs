using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPipeCorrugatingSectionToProcessGroupTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeCorrugating",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            // 工段配置表新增「打波」行（紧随「弯管」之后，默认不启用）——幂等
            // DisplayOrder 取 MAX+1：真库「弯管」= 46（最大）⇒ 打波 = 47，物理上紧随其后。
            // 全新库由 DbInitializer 种子先插入（DisplayOrder=33），此处 NOT EXISTS 直接跳过。
            migrationBuilder.Sql("""
                INSERT INTO [StandardWorkDays]
                    ([SectionName], [SectionKey], [DisplayOrder], [IsEnabled], [PlantGradePrefix], [StandardDays], [Remark],
                     [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT N'打波', N'PipeCorrugating',
                       (SELECT ISNULL(MAX([DisplayOrder]), 0) + 1 FROM [StandardWorkDays]),
                       0, NULL, 1, N'3附加工段',
                       SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                WHERE NOT EXISTS (
                    SELECT 1 FROM [StandardWorkDays] w WHERE w.[SectionKey] = N'PipeCorrugating'
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeCorrugating",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.Sql("""
                DELETE FROM [StandardWorkDays] WHERE [SectionKey] = N'PipeCorrugating';
                """);
        }
    }
}
