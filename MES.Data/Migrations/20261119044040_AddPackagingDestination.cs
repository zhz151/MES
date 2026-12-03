using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPackagingDestination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 一包一去向：成品库 / 备料库。默认值刻意用业务值（实体侧不配 HasDefaultValue，避免哨兵陷阱）。
            migrationBuilder.AddColumn<string>(
                name: "PackagingDestination",
                table: "FinishedPackagingRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinishedGoods");

            // 存量回填：制造物品为「备料」的包装记录一律归备料库，其余归成品库。
            migrationBuilder.Sql(@"
UPDATE [FinishedPackagingRecord]
SET [PackagingDestination] = CASE
        WHEN [ManufacturingItem] = N'Stock' THEN N'FinishedStock'
        ELSE N'FinishedGoods'
    END
WHERE [PackagingDestination] = N'FinishedGoods' AND [ManufacturingItem] = N'Stock';
");

            // 枚举显示名（DbInitializer 的 !Any() 只补空库，存量库必须在此幂等插入）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PackagingDestination' AND [Value] = N'FinishedGoods')
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'PackagingDestination', N'FinishedGoods', N'成品库', 1,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');

IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PackagingDestination' AND [Value] = N'FinishedStock')
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'PackagingDestination', N'FinishedStock', N'备料库', 2,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PackagingDestination';
");

            migrationBuilder.DropColumn(
                name: "PackagingDestination",
                table: "FinishedPackagingRecord");
        }
    }
}
