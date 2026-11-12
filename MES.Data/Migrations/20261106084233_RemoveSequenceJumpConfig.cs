using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSequenceJumpConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「执行序号跳跃」规则 2026-11-06 全线废弃（生产报工 / 去油酸洗 / 过程检验），
            // 配置项不再被任何服务读取，删除存量行避免在「系统-全局参数」页留下无效配置
            migrationBuilder.Sql(
                "DELETE FROM [ConfigParameters] WHERE [Category] = N'SequenceJump';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚：恢复默认值行（幂等，已存在则不插入）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'SequenceJump' AND [ParamKey] = N'MaxJump')
    INSERT INTO [ConfigParameters]
        ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES
        (N'SequenceJump', N'批次-生产模式记录跳号', N'批次', N'MaxJump', 7, N'最大序号跳跃值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }
    }
}
