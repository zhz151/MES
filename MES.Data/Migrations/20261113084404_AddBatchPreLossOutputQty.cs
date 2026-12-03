using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBatchPreLossOutputQty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PreLossOutputQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            // 投料预损系数（幂等）：配置表仅在库表为空时由 DbInitializer 播种，存量库须靠迁移补齐
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'BatchPreLossRatio' AND [ParamKey] = N'ColdRollRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'BatchPreLossRatio', N'批次-投料预损系数', N'批次', N'ColdRollRatio', 0.005, N'冷轧类生产模式预损系数(拉断定尺管不可交付)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'BatchPreLossRatio' AND [ParamKey] = N'ColdDrawRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'BatchPreLossRatio', N'批次-投料预损系数', N'批次', N'ColdDrawRatio', 0.005, N'冷拔类生产模式预损系数(拉断定尺管不可交付)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'BatchPreLossRatio' AND [ParamKey] = N'FinalInspectionRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'BatchPreLossRatio', N'批次-投料预损系数', N'批次', N'FinalInspectionRatio', 0.005, N'成检生产模式预损系数(非外购批次)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'BatchPreLossRatio' AND [ParamKey] = N'FinalInspectionPurchaseRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'BatchPreLossRatio', N'批次-投料预损系数', N'批次', N'FinalInspectionPurchaseRatio', 0.001, N'成检生产模式预损系数(外购批次，通常已检验过)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreLossOutputQty",
                table: "ProductionBatch");
        }
    }
}
