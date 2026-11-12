using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class BackfillInspectionManufacturingSpecAndProductStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-03：检验记录「制造规格 / 产类」两列此前仅过程检验写入，
            // 成品检验（成检模式）恒为 null。此迁移按生产模式快照回填存量：
            // 1) 制造规格 ← 所属生产模式（ProcessGroup）的制造规格
            migrationBuilder.Sql(@"
UPDATE r
SET r.ManufacturingSpec = pg.ManufacturingSpec
FROM QualityInspectionRecord AS r
INNER JOIN ProcessGroup AS pg ON pg.Id = r.ProcessGroupId
WHERE (r.ManufacturingSpec IS NULL OR r.ManufacturingSpec = '')
  AND pg.ManufacturingSpec IS NOT NULL AND pg.ManufacturingSpec <> '';
");

            // 2) 产类 ← 上述记录制造规格 == 批次成品规格，按 ProductStatusHelper 口径判为「成品」
            migrationBuilder.Sql(@"
UPDATE r
SET r.ProductStatus = 'Finished'
FROM QualityInspectionRecord AS r
INNER JOIN ProductionBatch AS pb ON pb.Id = r.ProductionBatchId
WHERE (r.ProductStatus IS NULL OR r.ProductStatus = '')
  AND r.ManufacturingSpec IS NOT NULL AND r.ManufacturingSpec <> ''
  AND pb.Specification IS NOT NULL
  AND r.ManufacturingSpec = pb.Specification;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 数据回填不可逆：Down 有意留空（避免把后续人工维护的值一并清空）
        }
    }
}
