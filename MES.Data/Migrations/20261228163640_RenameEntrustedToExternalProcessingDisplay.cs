using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameEntrustedToExternalProcessingDisplay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 前端显示文案「受托加工」统一改「对外加工」（纯数据、幂等）：
            // 库内存量显示串分布于 编号规则显示名 / 打印标题 / 配置参数类别与备注 / 枚举备注 四张表。
            // 其中「受托加工登记」在订单管理上下文统一改「对外加工列表」（打印标题同步）。

            // 打印标题：订单管理-对外加工列表（先于通用替换，避免被替成「对外加工登记」）
            migrationBuilder.Sql(@"
UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'受托加工登记', N'对外加工列表')
WHERE PrintKey = N'list.entrusted-processing' AND Title LIKE N'%受托加工登记%';

UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'受托加工', N'对外加工')
WHERE Title LIKE N'%受托加工%';
");

            // 编号规则显示名（对外加工单 / 对外加工库入库号）
            migrationBuilder.Sql(@"
UPDATE NumberingRuleConfigs
SET DisplayName = REPLACE(DisplayName, N'受托加工', N'对外加工')
WHERE DisplayName LIKE N'%受托加工%';
");

            // 配置参数类别显示名与备注（订单-对外加工阈值）
            migrationBuilder.Sql(@"
UPDATE ConfigParameters
SET CategoryDisplay = REPLACE(CategoryDisplay, N'受托加工', N'对外加工'),
    Remark = REPLACE(Remark, N'受托加工', N'对外加工')
WHERE CategoryDisplay LIKE N'%受托加工%' OR Remark LIKE N'%受托加工%';
");

            // 枚举备注（对外加工入库类型 / 对外加工库库区 / 对外加工出库类型 / 对外加工单状态）
            // 「批次投料类型：对外加工（受托加工客户来料）」避免替换后重复，改为「对外加工（客户来料）」
            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions
SET Remark = N'批次投料类型：对外加工（客户来料）'
WHERE EnumKey = N'BatchInputType' AND Value = N'EntrustedProcessing' AND Remark LIKE N'%受托加工%';

UPDATE EnumDisplayDefinitions
SET Remark = REPLACE(Remark, N'受托加工', N'对外加工')
WHERE Remark LIKE N'%受托加工%';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'对外加工列表', N'受托加工登记')
WHERE PrintKey = N'list.entrusted-processing' AND Title LIKE N'%对外加工列表%';

UPDATE PrintTitleConfigs
SET Title = REPLACE(Title, N'对外加工', N'受托加工')
WHERE Title LIKE N'%对外加工%';
");

            migrationBuilder.Sql(@"
UPDATE NumberingRuleConfigs
SET DisplayName = REPLACE(DisplayName, N'对外加工', N'受托加工')
WHERE DisplayName LIKE N'%对外加工%';
");

            migrationBuilder.Sql(@"
UPDATE ConfigParameters
SET CategoryDisplay = REPLACE(CategoryDisplay, N'对外加工', N'受托加工'),
    Remark = REPLACE(Remark, N'对外加工', N'受托加工')
WHERE CategoryDisplay LIKE N'%对外加工%' OR Remark LIKE N'%对外加工%';
");

            migrationBuilder.Sql(@"
UPDATE EnumDisplayDefinitions
SET Remark = REPLACE(Remark, N'对外加工', N'受托加工')
WHERE Remark LIKE N'%对外加工%';

UPDATE EnumDisplayDefinitions
SET Remark = N'批次投料类型：对外加工（受托加工客户来料）'
WHERE EnumKey = N'BatchInputType' AND Value = N'EntrustedProcessing' AND Remark LIKE N'%客户来料%';
");
        }
    }
}
