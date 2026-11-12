using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPipeFinningSectionToProcessGroupTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PipeFinning",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeFinning",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeFinning",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeFinning",
                table: "InventoryPlanProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipeFinning",
                table: "InProcessReworkPlanProcessGroup",
                type: "int",
                nullable: true);

            // 工段配置表新增「打翅」行（紧随「打波」之后，默认不启用）——幂等
            // DisplayOrder 取 MAX+1：真库「打波」= 47（最大）⇒ 打翅 = 48，物理上紧随其后。
            // 全新库由 DbInitializer 种子先插入（DisplayOrder=34），此处 NOT EXISTS 直接跳过。
            migrationBuilder.Sql("""
                INSERT INTO [StandardWorkDays]
                    ([SectionName], [SectionKey], [DisplayOrder], [IsEnabled], [PlantGradePrefix], [StandardDays], [Remark],
                     [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT N'打翅', N'PipeFinning',
                       (SELECT ISNULL(MAX([DisplayOrder]), 0) + 1 FROM [StandardWorkDays]),
                       0, NULL, 1, N'3附加工段',
                       SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                WHERE NOT EXISTS (
                    SELECT 1 FROM [StandardWorkDays] w WHERE w.[SectionKey] = N'PipeFinning'
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PipeFinning",
                table: "SemiPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeFinning",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeFinning",
                table: "PiercingPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeFinning",
                table: "InventoryPlanProcessGroup");

            migrationBuilder.DropColumn(
                name: "PipeFinning",
                table: "InProcessReworkPlanProcessGroup");

            migrationBuilder.Sql("""
                DELETE FROM [StandardWorkDays] WHERE [SectionKey] = N'PipeFinning';
                """);
        }
    }
}
