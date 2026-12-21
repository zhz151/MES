using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSpacesFromPrintTitles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 打印标题默认值统一去空格（纯数据·幂等）：
            // 订单打印配置（销售订单标题「销 售 订 单」→「销售订单」、技术要求标题「技 术 要 求」→「技术要求」）
            migrationBuilder.Sql(@"
UPDATE [OrderPrintSettings]
SET [Value] = REPLACE([Value], N' ', N'')
WHERE [Key] IN (N'OrderTitle', N'RequirementTitle')
  AND [Value] LIKE N'% %';");

            // 工艺流转卡主标题「常州神能金属制品有限公司\n工 艺 流 转 卡」→ 去字间空格（保留换行）
            migrationBuilder.Sql(@"
UPDATE [ProcessCardStyleDefinitions]
SET [Value] = REPLACE([Value], N' ', N'')
WHERE [Key] = N'HeaderTitle'
  AND [Value] LIKE N'% %';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据去空格，原值不可逆，无回滚。
        }
    }
}
