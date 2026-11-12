using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePreOnlyAndPreAndFinalFromInspectionRequirementStage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 技术要求检验项阶段收敛为 2 值（是 / -）：删除原「预」(PreOnly) /「预+终」(PreAndFinal) 的枚举显示配置行
            //（用户 2026-10-12 拍板）。枚举成员已从 InspectionRequirementStage 删除，成检计划/生产记录相应分支同步删除。
            // ⚠️ 纯数据迁移：不改表结构；ProductRequirement 9 列实测仅含 None/FinalOnly，零行使用被删值。
            // ⚠️ DbInitializer 的 !Any() 种子不会补存量库，故存量库须由本迁移清理。
            migrationBuilder.Sql("""
                DELETE FROM [EnumDisplayDefinitions]
                 WHERE [EnumKey] = N'InspectionRequirementStage'
                   AND [Value] IN (N'PreOnly', N'PreAndFinal');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'InspectionRequirementStage' AND [Value] = N'PreOnly')
                BEGIN
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'InspectionRequirementStage', N'PreOnly', N'预', 3, N'仅预成检', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                END;
                IF NOT EXISTS (SELECT 1 FROM [EnumDisplayDefinitions] WHERE [EnumKey] = N'InspectionRequirementStage' AND [Value] = N'PreAndFinal')
                BEGIN
                    INSERT INTO [EnumDisplayDefinitions] ([EnumKey], [Value], [DisplayName], [DisplayOrder], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'InspectionRequirementStage', N'PreAndFinal', N'预+终', 4, N'预成检与正式成检均需', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                END;
                """);
        }
    }
}
