using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UpdateInspectionRequirementStageFinalOnlyDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 技术要求检验项阶段：FinalOnly 中文显示名「终」→「是」（用户 2026-10-12 拍板）。
            // 仅改显示名，枚举值/列不变；技术要求页下拉同步收敛为「是 / -」两项（预/预+终 仍保留供成检计划 R17 消费）。
            // 同步 EnumHelper 静态注册兜底；配置表行由本迁移幂等更新（DbInitializer 的 !Any() 种子不会补存量库）。
            migrationBuilder.Sql("""
                UPDATE [EnumDisplayDefinitions]
                   SET [DisplayName] = N'是',
                       [Remark] = N'需要·正式成检',
                       [UpdatedTime] = SYSDATETIMEOFFSET(),
                       [UpdatedBy] = N'System'
                 WHERE [EnumKey] = N'InspectionRequirementStage'
                   AND [Value] = N'FinalOnly';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [EnumDisplayDefinitions]
                   SET [DisplayName] = N'终',
                       [Remark] = N'仅正式成检',
                       [UpdatedTime] = SYSDATETIMEOFFSET(),
                       [UpdatedBy] = N'System'
                 WHERE [EnumKey] = N'InspectionRequirementStage'
                   AND [Value] = N'FinalOnly';
                """);
        }
    }
}
