using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 区域车间自通用字典迁出为实体表（2026-12-25）：
    /// 建表 WorkshopAreas → 搬 DictValueDefinitions(DictKey='WorkshopArea') 现有行 → 删旧字典行（消除「系统-字典」双入口）。
    /// 基础资料组与工位/员工同构：实体表 + 数据工具上传下载。
    /// </summary>
    public partial class AddWorkshopAreaEntity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkshopAreas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkshopAreas", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_WA_Name",
                table: "WorkshopAreas",
                column: "Name",
                unique: true);

            // 搬存量字典行 → 新实体表，然后删旧字典行
            migrationBuilder.Sql(@"
INSERT INTO [WorkshopAreas]
    ([Name], [Remark], [IsEnabled], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
SELECT d.[DisplayName], d.[Remark], d.[IsEnabled], d.[DisplayOrder], d.[CreatedTime], d.[CreatedBy], d.[UpdatedTime], d.[UpdatedBy]
FROM [DictValueDefinitions] d
WHERE d.[DictKey] = 'WorkshopArea'
  AND NOT EXISTS (SELECT 1 FROM [WorkshopAreas] w WHERE w.[Name] = d.[DisplayName]);");

            migrationBuilder.Sql("DELETE FROM [DictValueDefinitions] WHERE [DictKey] = 'WorkshopArea';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 反向回填字典行（Value 按显示顺序重编 WA001…），再删实体表
            migrationBuilder.Sql(@"
INSERT INTO [DictValueDefinitions]
    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
SELECT 'WorkshopArea',
       'WA' + RIGHT('000' + CAST(ROW_NUMBER() OVER (ORDER BY w.[DisplayOrder], w.[Id]) AS VARCHAR(10)), 3),
       w.[Name], w.[DisplayOrder], w.[IsEnabled], w.[Remark], w.[CreatedTime], w.[CreatedBy], w.[UpdatedTime], w.[UpdatedBy]
FROM [WorkshopAreas] w
WHERE NOT EXISTS (
    SELECT 1 FROM [DictValueDefinitions] d
    WHERE d.[DictKey] = 'WorkshopArea' AND d.[DisplayName] = w.[Name]);");

            migrationBuilder.DropTable(
                name: "WorkshopAreas");
        }
    }
}
