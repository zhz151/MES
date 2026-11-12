using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropEmployeeInspectionItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 员工工作范围统一为「生产工段(SectionName) ∩ 生产模式(GroupName)」，
            // 删除前把成检项目资质并入生产工段：VisualInspection(表检) -> Inspection 工段 Key。
            migrationBuilder.Sql(@"
WITH merged AS (
    SELECT e.Id,
           STRING_AGG(d.v, ',') WITHIN GROUP (ORDER BY d.v) AS NewSections
    FROM Employees e
    CROSS APPLY (
        SELECT DISTINCT LTRIM(RTRIM(s.value)) AS v
        FROM STRING_SPLIT(
                 ISNULL(e.SectionName, '') + ',' +
                 REPLACE(ISNULL(e.InspectionItems, ''), 'VisualInspection', 'Inspection'), ',') s
        WHERE LTRIM(RTRIM(s.value)) <> ''
    ) d
    WHERE e.InspectionItems IS NOT NULL AND LTRIM(RTRIM(e.InspectionItems)) <> ''
    GROUP BY e.Id
)
UPDATE e SET SectionName = m.NewSections
FROM Employees e
JOIN merged m ON m.Id = e.Id;
");

            migrationBuilder.DropColumn(
                name: "InspectionItems",
                table: "Employees");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "InspectionItems",
                table: "Employees",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
