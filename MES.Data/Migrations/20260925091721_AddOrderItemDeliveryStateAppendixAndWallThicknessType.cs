using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderItemDeliveryStateAppendixAndWallThicknessType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryStateAppendix",
                table: "OrderItem",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WallThicknessType",
                table: "OrderItem",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Bilateral");

            // 新增枚举值不触发 DbInitializer 的 !Any() 种子（存量库已有 EnumDisplayDefinitions 数据），
            // 故此处补数据迁移（幂等）。DisplayOrder 与 EnumHelper 声明顺序一致。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'WallThicknessType' AND [Value] = N'Bilateral')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WallThicknessType', N'Bilateral', N'均', 1, NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'WallThicknessType' AND [Value] = N'Positive')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WallThicknessType', N'Positive', N'正', 2, NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'WallThicknessType' AND [Value] = N'Negative')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WallThicknessType', N'Negative', N'负', 3, NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);

            // 存量回填：与 WallThicknessTypeHelper.Compute 同口径（下偏差为 0 且上偏差非 0 → 正；
            // 上偏差为 0 且下偏差非 0 → 负；其余含双零 → 均 = 列默认值，无需 UPDATE）。
            migrationBuilder.Sql("""
                UPDATE [OrderItem] SET [WallThicknessType] = N'Positive'
                WHERE [WallThicknessMinus] = 0 AND [WallThicknessPlus] <> 0;

                UPDATE [OrderItem] SET [WallThicknessType] = N'Negative'
                WHERE [WallThicknessPlus] = 0 AND [WallThicknessMinus] <> 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                WHERE [EnumKey] = N'WallThicknessType' AND [CreatedBy] = N'System';
                """);

            migrationBuilder.DropColumn(
                name: "DeliveryStateAppendix",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "WallThicknessType",
                table: "OrderItem");
        }
    }
}
