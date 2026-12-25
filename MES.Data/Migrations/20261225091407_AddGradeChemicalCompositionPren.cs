using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGradeChemicalCompositionPren : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PREN",
                table: "GradeChemicalComposition",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 反推填充：由「工厂牌号化分验证」ChemicalValidationRule.PRENMin 经 StandardGradeMapping 反推
            migrationBuilder.Sql(@"
UPDATE GradeChemicalComposition SET PREN = N'≥34' WHERE StandardGrade = N'022Cr22Ni5Mo3N' AND StandardGradeCategory = N'国牌';
UPDATE GradeChemicalComposition SET PREN = N'≥35' WHERE StandardGrade = N'022Cr23Ni5Mo3N' AND StandardGradeCategory = N'国牌';
UPDATE GradeChemicalComposition SET PREN = N'≥41' WHERE StandardGrade = N'022Cr25Ni7Mo4N' AND StandardGradeCategory = N'国牌';
UPDATE GradeChemicalComposition SET PREN = N'≥41' WHERE StandardGrade = N'1.4410' AND StandardGradeCategory = N'欧数';
UPDATE GradeChemicalComposition SET PREN = N'≥34' WHERE StandardGrade = N'1.4462' AND StandardGradeCategory = N'欧数';
UPDATE GradeChemicalComposition SET PREN = N'≥35' WHERE StandardGrade = N'S22053' AND StandardGradeCategory = N'国数';
UPDATE GradeChemicalComposition SET PREN = N'≥34' WHERE StandardGrade = N'S22253' AND StandardGradeCategory = N'国数';
UPDATE GradeChemicalComposition SET PREN = N'≥41' WHERE StandardGrade = N'S25073' AND StandardGradeCategory = N'国数';
UPDATE GradeChemicalComposition SET PREN = N'≥34' WHERE StandardGrade = N'S31803' AND StandardGradeCategory = N'美数';
UPDATE GradeChemicalComposition SET PREN = N'≥35' WHERE StandardGrade = N'S32205' AND StandardGradeCategory = N'美数';
UPDATE GradeChemicalComposition SET PREN = N'≥41' WHERE StandardGrade = N'S32750' AND StandardGradeCategory = N'美数';
UPDATE GradeChemicalComposition SET PREN = N'≥34' WHERE StandardGrade = N'X2CrNiMoN22-5-3' AND StandardGradeCategory = N'欧牌';
UPDATE GradeChemicalComposition SET PREN = N'≥41' WHERE StandardGrade = N'X2CrNiMoN25-7-4' AND StandardGradeCategory = N'欧牌';
");

            // 存量来料炉号登记 PREN 回填（Cr + 3.3*Mo + 16*N）
            migrationBuilder.Sql(@"
UPDATE FurnaceRegistration
SET PREN = CAST(Chromium + 3.3 * ISNULL(Molybdenum, 0) + 16 * ISNULL(Nitrogen, 0) AS decimal(18,6))
WHERE Chromium IS NOT NULL AND PREN IS NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PREN",
                table: "GradeChemicalComposition");
        }
    }
}
