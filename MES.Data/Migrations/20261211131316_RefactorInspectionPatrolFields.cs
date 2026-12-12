using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorInspectionPatrolFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1. Ncr 新增来源巡检单外键列 =====
            migrationBuilder.AddColumn<int>(
                name: "InspectionPatrolId",
                table: "Ncr",
                type: "int",
                nullable: true);

            // ===== 2. 巡检主表新增字段（先加列，便于用明细回填巡检内容） =====
            migrationBuilder.AddColumn<string>(
                name: "InspectionContent",
                table: "InspectionPatrol",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ResultJudgment",
                table: "InspectionPatrol",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OnSiteAction",
                table: "InspectionPatrol",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NeedReportToNcr",
                table: "InspectionPatrol",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // ===== 3. 历史数据回填（明细子表删除前聚合「巡检项」→「巡检内容描述」） =====
            migrationBuilder.Sql(@"
UPDATE p
SET InspectionContent =
    CASE WHEN x.Content IS NULL OR x.Content = '' THEN N'（历史巡检记录）' ELSE x.Content END
FROM InspectionPatrol p
LEFT JOIN (
    SELECT PatrolId,
           STRING_AGG(ItemName + CASE WHEN Result IS NULL OR Result = '' THEN N'' ELSE N'：' + Result END, N'；')
               WITHIN GROUP (ORDER BY SortOrder, Id) AS Content
    FROM InspectionPatrolItem
    GROUP BY PatrolId
) x ON x.PatrolId = p.Id;
");

            // 结果判定：历史单无判定概念，统一按「合格」迁移，避免空串无法反序列化为枚举
            migrationBuilder.Sql(
                "UPDATE InspectionPatrol SET ResultJudgment = 'Pass' WHERE ResultJudgment = '' OR ResultJudgment IS NULL;");

            // ===== 4. 删除旧索引与旧列（含整改/闭环/产类；VerificationResult 语义已被 OnSiteAction 取代，直接删除） =====
            migrationBuilder.DropIndex(
                name: "IX_InspectionPatrol_IsClosed",
                table: "InspectionPatrol");

            migrationBuilder.DropIndex(
                name: "IX_InspectionPatrol_NeedRectification",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "IsClosed",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "NeedRectification",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "ProductStatus",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "RectificationDescription",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "RectificationOperator",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "VerificationResult",
                table: "InspectionPatrol");

            // ===== 5. 删除巡检明细子表 =====
            migrationBuilder.DropTable(
                name: "InspectionPatrolItem");

            // ===== 6. Ncr 外键索引 =====
            migrationBuilder.CreateIndex(
                name: "IX_Ncr_InspectionPatrolId",
                table: "Ncr",
                column: "InspectionPatrolId");

            // ⚠️ NO ACTION 而非 SET NULL：ProductionBatch → InspectionPatrol / → NonconformingFeedback
            // 两条 CASCADE 下再叠加 SET NULL 会触发多重级联路径（SQL Server 错误 1785）。
            // 「删除巡检单保留 Ncr」由服务层删除前把 Ncr.InspectionPatrolId 置空实现。
            migrationBuilder.AddForeignKey(
                name: "FK_Ncr_InspectionPatrol_InspectionPatrolId",
                table: "Ncr",
                column: "InspectionPatrolId",
                principalTable: "InspectionPatrol",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ncr_InspectionPatrol_InspectionPatrolId",
                table: "Ncr");

            migrationBuilder.DropIndex(
                name: "IX_Ncr_InspectionPatrolId",
                table: "Ncr");

            migrationBuilder.DropColumn(
                name: "InspectionPatrolId",
                table: "Ncr");

            migrationBuilder.DropColumn(
                name: "InspectionContent",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "ResultJudgment",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "OnSiteAction",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "NeedReportToNcr",
                table: "InspectionPatrol");

            migrationBuilder.AddColumn<bool>(
                name: "IsClosed",
                table: "InspectionPatrol",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NeedRectification",
                table: "InspectionPatrol",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ProductStatus",
                table: "InspectionPatrol",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RectificationDescription",
                table: "InspectionPatrol",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RectificationOperator",
                table: "InspectionPatrol",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationResult",
                table: "InspectionPatrol",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InspectionPatrolItem",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PatrolId = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ItemName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Result = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionPatrolItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InspectionPatrolItem_InspectionPatrol_PatrolId",
                        column: x => x.PatrolId,
                        principalTable: "InspectionPatrol",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionPatrol_IsClosed",
                table: "InspectionPatrol",
                column: "IsClosed");

            migrationBuilder.CreateIndex(
                name: "IX_InspectionPatrol_NeedRectification",
                table: "InspectionPatrol",
                column: "NeedRectification");

            migrationBuilder.CreateIndex(
                name: "IX_InspectionPatrolItem_PatrolId",
                table: "InspectionPatrolItem",
                column: "PatrolId");
        }
    }
}
