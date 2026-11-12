using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBatchQuantityBalanceFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "QuantityBalance",
                table: "ProductionBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RealtimeTheoreticalDefectQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RealtimeTheoreticalDefectWeight",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            // 数量均衡阈值（幂等）：配置表仅在库表为空时由 DbInitializer 播种，存量库须靠迁移补齐
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold' AND [ParamKey] = N'QuantityBalanceMinRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'QuantityBalanceMinRatio', 0.92, N'数量均衡下限比率((实时理论次成支+实时理论成品支)/投料理论成品支)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = N'ProductionThreshold' AND [ParamKey] = N'QuantityBalanceMaxRatio')
    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES (N'ProductionThreshold', N'批次-生产阈值', N'批次', N'QuantityBalanceMaxRatio', 1.08, N'数量均衡上限比率((实时理论次成支+实时理论成品支)/投料理论成品支)', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuantityBalance",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "RealtimeTheoreticalDefectQty",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "RealtimeTheoreticalDefectWeight",
                table: "ProductionBatch");
        }
    }
}
