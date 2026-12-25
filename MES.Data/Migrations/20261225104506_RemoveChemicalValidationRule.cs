using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveChemicalValidationRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChemicalValidationRule");

            // 2026-12-25：同步清理该细类的打印标题配置行（PrintTitleKeys 已删除 list.chemical-validation-rule）
            migrationBuilder.Sql(@"
DELETE FROM PrintTitleConfigs WHERE PrintKey = N'list.chemical-validation-rule';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChemicalValidationRule",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AlMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    AlMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CrMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CrMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CuMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CuMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    FeMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    FeMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MnMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MnMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MoMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MoMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NbMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NbMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NiMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    NiMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PRENMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SiMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SiMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    TiMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    TiMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    VMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    VMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    WMax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    WMin = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChemicalValidationRule", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_ChemicalValidationRule_PlantGrade",
                table: "ChemicalValidationRule",
                column: "PlantGrade",
                unique: true);

            migrationBuilder.Sql(@"
INSERT INTO PrintTitleConfigs (PrintKey, Title, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT N'list.chemical-validation-rule', N'神能-牌号验证规则', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
WHERE NOT EXISTS (SELECT 1 FROM PrintTitleConfigs WHERE PrintKey = N'list.chemical-validation-rule');
");
        }
    }
}
