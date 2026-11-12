using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVendorToSectionOutsourceUniqueKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 真库现状：模型中声明过的 UK_SectionOutsource_Section 从未被任何迁移创建过（EF 快照已含该索引，
            // migrations add 因此检测不到漂移），实际只有非唯一索引 IX_SectionOutsource_Section。
            // 两个名字都按存在性删除，避免 DropIndex 因索引不存在而失败。
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UK_SectionOutsource_Section' AND object_id = OBJECT_ID('SectionOutsource'))
    DROP INDEX [UK_SectionOutsource_Section] ON [SectionOutsource];
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SectionOutsource_Section' AND object_id = OBJECT_ID('SectionOutsource'))
    DROP INDEX [IX_SectionOutsource_Section] ON [SectionOutsource];
");

            migrationBuilder.CreateIndex(
                name: "UK_SectionOutsource_Section_Vendor",
                table: "SectionOutsource",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName", "OutsourceVendor" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_SectionOutsource_Section_Vendor",
                table: "SectionOutsource");

            migrationBuilder.CreateIndex(
                name: "UK_SectionOutsource_Section",
                table: "SectionOutsource",
                columns: new[] { "ProductionBatchId", "ProcessGroupId", "SectionName" },
                unique: true);
        }
    }
}
