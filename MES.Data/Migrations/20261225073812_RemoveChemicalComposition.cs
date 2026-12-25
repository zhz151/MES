using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveChemicalComposition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChemicalComposition");

            // 2026-12-25：同步清理该细类的打印标题配置行（PrintTitleItems 已删除 list.chemical-composition）
            migrationBuilder.Sql(@"
DELETE FROM PrintTitleConfigs WHERE PrintKey = N'list.chemical-composition';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChemicalComposition",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Aluminum = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Carbon = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Chromium = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Copper = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Iron = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Manganese = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Molybdenum = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Nickel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Niobium = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Nitrogen = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PREN = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Phosphorus = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Silicon = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Sulfur = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Titanium = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Tungsten = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Vanadium = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChemicalComposition", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_ChemicalComposition_PlantGrade",
                table: "ChemicalComposition",
                column: "PlantGrade",
                unique: true);

            migrationBuilder.Sql(@"
INSERT INTO PrintTitleConfigs (PrintKey, Title, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT N'list.chemical-composition', N'神能-工厂牌号化学成分', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
WHERE NOT EXISTS (SELECT 1 FROM PrintTitleConfigs WHERE PrintKey = N'list.chemical-composition');
");
        }
    }
}
