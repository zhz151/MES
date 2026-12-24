using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesOrderNumberingRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 新增销售订单编号规则（第 1 行），既有 16 行显示顺序整体顺移 +1（幂等：仅首次插入时顺移）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM NumberingRuleConfigs WHERE RuleKey = N'SalesOrder')
BEGIN
    UPDATE NumberingRuleConfigs SET DisplayOrder = DisplayOrder + 1 WHERE RuleKey <> N'SalesOrder';
    INSERT INTO NumberingRuleConfigs
        (RuleKey, DisplayName, Prefix, DateFormat, PrefixDateSeparator, SeqSeparator, SeqDigits, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES
        (N'SalesOrder', N'销售订单', N'A', N'yyMM', N'', N'', 3, 1, N'如 A2612001', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
END
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 对称回滚：删除销售订单规则，剩余规则显示顺序顺移 -1
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM NumberingRuleConfigs WHERE RuleKey = N'SalesOrder')
BEGIN
    DELETE FROM NumberingRuleConfigs WHERE RuleKey = N'SalesOrder';
    UPDATE NumberingRuleConfigs SET DisplayOrder = DisplayOrder - 1 WHERE DisplayOrder > 1;
END
");
        }
    }
}
