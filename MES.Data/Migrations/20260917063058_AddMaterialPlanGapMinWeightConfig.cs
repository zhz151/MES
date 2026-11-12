using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMaterialPlanGapMinWeightConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 补齐真库 ConfigParameters 缺失的 MaterialPlanTolerance.GapMinWeight 键（种子后新增、种子 !Any() 幂等不补）。
            // 语义：缺口绝对下限(kg)。忽略条件 = (缺口 ≤ 基准 × InputConsistencyTolerance) 且 (缺口 ≤ GapMinWeight)；
            // 计入条件 = 缺口 > 基准 × 比例容差 或 缺口 > GapMinWeight。
            // 三处共用：未购量（逐档三档）、原料未至 TotalMissingWeight、到料实投一致性档位门控（错误-无需投料）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ConfigParameters] WHERE [Category] = 'MaterialPlanTolerance' AND [ParamKey] = 'GapMinWeight')
                    INSERT INTO [ConfigParameters] ([Category], [CategoryDisplay], [Context], [ParamKey], [ParamValue], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES ('MaterialPlanTolerance', '工单-用料计划执行容差', '工单', 'GapMinWeight', 200, '缺口绝对下限(kg)：缺口须同时≤比例容差且≤本值才忽略（未购量/原料未至/一致性档位共用）', SYSDATETIMEOFFSET(), '', SYSDATETIMEOFFSET(), '');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 撤销：删除本迁移补齐的配置键
            migrationBuilder.Sql("""
                DELETE FROM [ConfigParameters]
                WHERE [Category] = 'MaterialPlanTolerance' AND [ParamKey] = 'GapMinWeight';
                """);
        }
    }
}
