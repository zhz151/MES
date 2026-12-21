using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBatchColdRollPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BatchColdRollPlans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<int>(type: "int", nullable: false),
                    IsFlow = table.Column<bool>(type: "bit", nullable: false),
                    ScheduleTier = table.Column<int>(type: "int", nullable: false),
                    TargetProcessType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TargetSection = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TargetExecSpec = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TargetSequence = table.Column<decimal>(type: "decimal(18,1)", precision: 18, scale: 1, nullable: true),
                    CompletionGoal = table.Column<bool>(type: "bit", nullable: true),
                    OuterDiameterSpan = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BatchColdRollPlans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_BCRP_BatchId",
                table: "BatchColdRollPlans",
                column: "BatchId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BatchColdRollPlans");
        }
    }
}
