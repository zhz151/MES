using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 委外订单级完成线已统一为采购口径（PurchaseThreshold/PurchaseCompleteRatio 0.965 +
    /// PurchaseCompleteDeviation 200kg），SubcontractThreshold/SubcontractCompleteRatio 无任何消费方，
    /// 删除存量行避免在「系统-全局参数」页留下无效配置。纯数据迁移，无 DDL。
    /// </summary>
    public partial class RemoveSubcontractCompleteRatioConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DELETE FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractCompleteRatio';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚：恢复默认值行（幂等，已存在则不插入）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'SubcontractThreshold' AND [ParamKey] = N'SubcontractCompleteRatio')
    INSERT INTO [ConfigParameters]
        ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES
        (N'SubcontractThreshold', N'物料-委外阈值', N'物料', N'SubcontractCompleteRatio', 0.95, N'委外完工比率阈值', SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system');");
        }
    }
}
