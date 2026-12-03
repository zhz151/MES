using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEntrustedPackagingNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PackagingNo",
                table: "EntrustedInventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // 入库向新增「对外库」枚举显示名（DbInitializer 的 !Any() 只补空库，存量库必须在此幂等插入）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PackagingDestination' AND [Value] = N'EntrustedFinished')
    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'PackagingDestination', N'EntrustedFinished', N'对外库', 3,
            SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PackagingDestination' AND [Value] = N'EntrustedFinished';
");

            migrationBuilder.DropColumn(
                name: "PackagingNo",
                table: "EntrustedInventoryBatch");
        }
    }
}
