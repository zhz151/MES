using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorNcrG1Fields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 新增 G1 三列：来源类型 / 工段 / 现场处理
            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "Ncr",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SectionName",
                table: "Ncr",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OnSiteAction",
                table: "Ncr",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // 存量回填：工段优先取来源单，其次沿用旧「反馈部门」自由文本
            migrationBuilder.Sql(@"
UPDATE n SET n.SectionName = CASE
        WHEN n.NonconformingFeedbackId IS NOT NULL THEN (SELECT TOP 1 f.SectionName FROM NonconformingFeedback f WHERE f.Id = n.NonconformingFeedbackId)
        WHEN n.InspectionPatrolId IS NOT NULL THEN (SELECT TOP 1 p.SectionName FROM InspectionPatrol p WHERE p.Id = n.InspectionPatrolId)
        ELSE NULL END
FROM Ncr n;
UPDATE Ncr SET SectionName = ReportDepartment WHERE SectionName IS NULL;

UPDATE Ncr SET SourceType = CASE
        WHEN NonconformingFeedbackId IS NOT NULL THEN 'NonconformingFeedback'
        WHEN InspectionPatrolId IS NOT NULL THEN 'InspectionPatrol'
        WHEN SourceGroupKey LIKE 'ProcessInspection|%' THEN 'ProcessInspection'
        WHEN SourceGroupKey LIKE 'FinalInspection|%' THEN 'FinalInspection'
        ELSE NULL END;

UPDATE n SET n.OnSiteAction = CASE
        WHEN n.NonconformingFeedbackId IS NOT NULL THEN (SELECT TOP 1 f.OnSiteAction FROM NonconformingFeedback f WHERE f.Id = n.NonconformingFeedbackId)
        WHEN n.InspectionPatrolId IS NOT NULL THEN (SELECT TOP 1 p.OnSiteAction FROM InspectionPatrol p WHERE p.Id = n.InspectionPatrolId)
        ELSE NULL END
FROM Ncr n;
");

            // 删除 G1 旧列（先删依赖索引）
            migrationBuilder.DropIndex(name: "IX_Ncr_FlowDirection", table: "Ncr");
            migrationBuilder.DropColumn(name: "ReportDepartment", table: "Ncr");
            migrationBuilder.DropColumn(name: "PipeCategory", table: "Ncr");
            migrationBuilder.DropColumn(name: "ConcessionQuantity", table: "Ncr");
            migrationBuilder.DropColumn(name: "ConcessionWeight", table: "Ncr");
            migrationBuilder.DropColumn(name: "ConcessionRemark", table: "Ncr");
            migrationBuilder.DropColumn(name: "FlowDirection", table: "Ncr");

            migrationBuilder.CreateIndex(
                name: "IX_Ncr_SourceType",
                table: "Ncr",
                column: "SourceType");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Ncr_SourceType", table: "Ncr");

            migrationBuilder.AddColumn<string>(
                name: "ReportDepartment",
                table: "Ncr",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PipeCategory",
                table: "Ncr",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "TubeBlank");

            migrationBuilder.AddColumn<int>(
                name: "ConcessionQuantity",
                table: "Ncr",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConcessionWeight",
                table: "Ncr",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConcessionRemark",
                table: "Ncr",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FlowDirection",
                table: "Ncr",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE Ncr SET ReportDepartment = SectionName;
UPDATE Ncr SET ConcessionRemark = OnSiteAction;
");

            migrationBuilder.DropColumn(name: "SectionName", table: "Ncr");
            migrationBuilder.DropColumn(name: "SourceType", table: "Ncr");
            migrationBuilder.DropColumn(name: "OnSiteAction", table: "Ncr");

            migrationBuilder.CreateIndex(
                name: "IX_Ncr_FlowDirection",
                table: "Ncr",
                column: "FlowDirection");
        }
    }
}
