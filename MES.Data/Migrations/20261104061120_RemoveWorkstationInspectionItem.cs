using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 工位检验项并入工段列（2026-11-04）：
    /// 成品检验工位的检验项 Key 由 InspectionItem 迁入 SectionName，再删除 InspectionItem 列。
    /// 存量值统一归一为工段 Key（历史枚举名 VisualInspection → Inspection）。
    /// </summary>
    public partial class RemoveWorkstationInspectionItem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 先回填：成品检验工位的检验项是业务绑定值，覆盖原 SectionName（该列此前对成检不消费）
            migrationBuilder.Sql(@"
UPDATE [Workstations]
SET [SectionName] = [InspectionItem]
WHERE [ReportType] = 'FinalInspection'
  AND [InspectionItem] IS NOT NULL
  AND LTRIM(RTRIM([InspectionItem])) <> '';");

            // 2) 归一历史枚举名为工段 Key（与 InspectionItemDefs.ToSectionKey 口径一致）
            migrationBuilder.Sql(@"
UPDATE [Workstations]
SET [SectionName] = 'Inspection'
WHERE [SectionName] = 'VisualInspection';");

            // 3) 删除被合并的列
            migrationBuilder.DropColumn(
                name: "InspectionItem",
                table: "Workstations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InspectionItem",
                table: "Workstations",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // 回滚时按同一口径还原检验项列（成检工位的工段列即检验项 Key）
            migrationBuilder.Sql(@"
UPDATE [Workstations]
SET [InspectionItem] = [SectionName]
WHERE [ReportType] = 'FinalInspection'
  AND [SectionName] IS NOT NULL
  AND LTRIM(RTRIM([SectionName])) <> '';");
        }
    }
}
