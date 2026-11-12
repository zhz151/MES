using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRoundBarMaterialName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 物料名称（PipeManufacturingType）新增「圆棒」= 外购车削后转售、只登记不生产。
            // 新增枚举值不触发 DbInitializer 的 !Any() 种子（存量库已有数据），故此处补数据迁移。
            // 纯数据迁移，无 DDL，幂等。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'PipeManufacturingType' AND [Value] = N'RoundBar')
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'PipeManufacturingType', N'RoundBar', N'圆棒', 3, NULL, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                WHERE [EnumKey] = N'PipeManufacturingType' AND [Value] = N'RoundBar' AND [CreatedBy] = N'System';
                """);
        }
    }
}
