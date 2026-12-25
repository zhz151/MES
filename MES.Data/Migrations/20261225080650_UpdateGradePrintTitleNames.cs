using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateGradePrintTitleNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-25：菜单「工厂牌号对照」更名「工厂牌号」、「牌号物理性能」更名「标准牌号物理性能」，
            // 同步已落库的打印标题配置行（PrintTitleItems 默认标题已同步改）。
            migrationBuilder.Sql(@"
UPDATE PrintTitleConfigs SET Title = N'神能-标准牌号物理性能' WHERE PrintKey = N'list.grade-physical-property';
UPDATE PrintTitleConfigs SET Title = N'神能-工厂牌号' WHERE PrintKey = N'list.grade-mapping';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE PrintTitleConfigs SET Title = N'神能-牌号物理性能' WHERE PrintKey = N'list.grade-physical-property';
UPDATE PrintTitleConfigs SET Title = N'神能-工厂牌号对照' WHERE PrintKey = N'list.grade-mapping';
");
        }
    }
}
