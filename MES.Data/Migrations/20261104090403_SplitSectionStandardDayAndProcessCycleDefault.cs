using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 2026-11-04 「生产参数」拆分：
    /// ① 工段标准天数自 StandardWorkDays 拆到 SectionStandardDays（按 SectionKey 关联）；
    /// ② 默认工艺周期自全局参数 DefaultValue 类目拆到 ProcessCycleDefaults（单行）。
    /// 顺序必须「先建表 → 搬数据 → 再删列/删旧参数行」，否则数据丢失。
    /// </summary>
    public partial class SplitSectionStandardDayAndProcessCycleDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProcessCycleDefaults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StandardCycle = table.Column<int>(type: "int", nullable: false),
                    DefaultProcessCycle = table.Column<int>(type: "int", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessCycleDefaults", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SectionStandardDays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SectionKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    StandardDays = table.Column<double>(type: "float", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SectionStandardDays", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_SSD_SectionKey",
                table: "SectionStandardDays",
                column: "SectionKey",
                unique: true);

            // ① 工段天数搬迁：仅搬 SectionKey 非空的行（新表以 SectionKey 为关联键）
            migrationBuilder.Sql(@"
INSERT INTO SectionStandardDays (SectionKey, StandardDays, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT s.SectionKey, s.StandardDays, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM StandardWorkDays s
WHERE s.SectionKey IS NOT NULL AND LTRIM(RTRIM(s.SectionKey)) <> '';
");

            // ② 默认天数搬迁：优先沿用全局参数现值，缺失则用内置默认 3 / 22
            migrationBuilder.Sql(@"
INSERT INTO ProcessCycleDefaults (StandardCycle, DefaultProcessCycle, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT
    ISNULL((SELECT TOP 1 CAST(p.ParamValue AS int) FROM ConfigParameters p
            WHERE p.Category = 'DefaultValue' AND p.ParamKey = 'StandardCycle'), 3),
    ISNULL((SELECT TOP 1 CAST(p.ParamValue AS int) FROM ConfigParameters p
            WHERE p.Category = 'DefaultValue' AND p.ParamKey = 'DefaultProcessCycle'), 22),
    NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
WHERE NOT EXISTS (SELECT 1 FROM ProcessCycleDefaults);
");

            // ③ 删除已迁出的旧参数行（BatchMaxSequence 仍留在全局参数）
            migrationBuilder.Sql(@"
DELETE FROM ConfigParameters
WHERE Category = 'DefaultValue' AND ParamKey IN ('StandardCycle', 'DefaultProcessCycle');
");

            // ④ 最后删旧列
            migrationBuilder.DropColumn(
                name: "StandardDays",
                table: "StandardWorkDays");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "StandardDays",
                table: "StandardWorkDays",
                type: "float",
                nullable: false,
                defaultValue: 0.0);

            // 回填工段天数（按 SectionKey 关联）
            migrationBuilder.Sql(@"
UPDATE s
SET s.StandardDays = d.StandardDays
FROM StandardWorkDays s
INNER JOIN SectionStandardDays d ON d.SectionKey = s.SectionKey;
");

            // 回填全局参数两键（Category/Remark 与种子口径一致）
            migrationBuilder.Sql(@"
INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT 'DefaultValue', NULL, NULL, 'StandardCycle', c.StandardCycle, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM ProcessCycleDefaults c
WHERE NOT EXISTS (SELECT 1 FROM ConfigParameters p WHERE p.Category = 'DefaultValue' AND p.ParamKey = 'StandardCycle');

INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT 'DefaultValue', NULL, NULL, 'DefaultProcessCycle', c.DefaultProcessCycle, NULL, SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system'
FROM ProcessCycleDefaults c
WHERE NOT EXISTS (SELECT 1 FROM ConfigParameters p WHERE p.Category = 'DefaultValue' AND p.ParamKey = 'DefaultProcessCycle');
");

            migrationBuilder.DropTable(
                name: "ProcessCycleDefaults");

            migrationBuilder.DropTable(
                name: "SectionStandardDays");
        }
    }
}
