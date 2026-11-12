using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropPayrollContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AttendanceRecords");

            migrationBuilder.DropTable(
                name: "PayrollAllowanceRecords");

            migrationBuilder.DropTable(
                name: "PayrollAttendanceWageRecords");

            migrationBuilder.DropTable(
                name: "PayrollCollectiveScores");

            migrationBuilder.DropTable(
                name: "PayrollCollectiveWageRecords");

            migrationBuilder.DropTable(
                name: "PayrollDailyWageRecords");

            migrationBuilder.DropTable(
                name: "PayrollMiscWorkRecords");

            migrationBuilder.DropTable(
                name: "PayrollMonthlySummaryRecords");

            migrationBuilder.DropTable(
                name: "PieceRateFinalInspectionCategoryTiers");

            migrationBuilder.DropTable(
                name: "PieceRateProductionCategoryKeys");

            migrationBuilder.DropTable(
                name: "PieceRateProductionCategoryTiers");

            migrationBuilder.DropTable(
                name: "PieceRateFinalInspectionCategories");

            migrationBuilder.DropTable(
                name: "PieceRateProductionCategories");

            // 员工「岗位类别 Department」「岗位 Position」由字典英文 Key 改为自由文本直存直显：
            // 删列前把存量英文 Key 就地翻译为配置表里的中文显示名（DictValueDefinitions 被用户改过名，
            // 必须以 DisplayName 为准，不能硬编码常量类的默认中文；常量类 PositionKeys/PositionCategoryKeys 已随上下文删除）。
            migrationBuilder.Sql(@"
UPDATE e SET e.Department = d.DisplayName
FROM Employees AS e
INNER JOIN DictValueDefinitions AS d
        ON d.DictKey = N'PositionCategoryKey' AND d.Value = e.Department;");

            migrationBuilder.Sql(@"
UPDATE e SET e.Position = d.DisplayName
FROM Employees AS e
INNER JOIN DictValueDefinitions AS d
        ON d.DictKey = N'PositionKey' AND d.Value = e.Position;");

            // 翻译完成后删除两个岗位字典（岗位已改自由文本，字典不再有消费方）
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions WHERE DictKey IN (N'PositionKey', N'PositionCategoryKey');");

            migrationBuilder.DropColumn(
                name: "AttendanceCoefficient",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "AttendancePositions",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "DailyWage",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "HourlyWage",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "MonthlyWage",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SalaryMode",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SalaryRemark",
                table: "Employees");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AttendanceCoefficient",
                table: "Employees",
                type: "decimal(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttendancePositions",
                table: "Employees",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DailyWage",
                table: "Employees",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HourlyWage",
                table: "Employees",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MonthlyWage",
                table: "Employees",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalaryMode",
                table: "Employees",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalaryRemark",
                table: "Employees",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AttendanceRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttendDate = table.Column<DateTime>(type: "date", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WorkHours = table.Column<decimal>(type: "decimal(4,1)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollAllowanceRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    FullAttendanceBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    HighTempAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    InjurySubsidy = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    LeadBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Month = table.Column<int>(type: "int", nullable: false),
                    NightShiftAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Penalty = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    PositionAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    SeniorityBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    SocialSecurity = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollAllowanceRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollAttendanceWageRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    AttendanceCoefficient = table.Column<decimal>(type: "decimal(18,4)", nullable: true),
                    AttendanceHours = table.Column<decimal>(type: "decimal(18,1)", nullable: true),
                    AttendancePositions = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WageMonth = table.Column<int>(type: "int", nullable: false),
                    WageYear = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollAttendanceWageRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollCollectiveScores",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(3,1)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollCollectiveScores", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollCollectiveWageRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    AttendanceHours = table.Column<decimal>(type: "decimal(18,1)", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Position = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Score = table.Column<decimal>(type: "decimal(3,1)", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WageMonth = table.Column<int>(type: "int", nullable: false),
                    WageYear = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollCollectiveWageRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollDailyWageRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SalaryMode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WageDate = table.Column<DateTime>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollDailyWageRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollMiscWorkRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Hours = table.Column<decimal>(type: "decimal(18,1)", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    WorkDate = table.Column<DateTime>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollMiscWorkRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollMonthlySummaryRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AttendanceDays = table.Column<int>(type: "int", nullable: false),
                    BaseWage = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    FullAttendanceBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    HighTempAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    InjurySubsidy = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    LeadBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MiscWorkAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    NightShiftAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Penalty = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    PositionAllowance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    SeniorityBonus = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    SocialSecurity = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TotalPaid = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TotalPayable = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollMonthlySummaryRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateFinalInspectionCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BasePrice = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    ItemKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Unit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PieceRateFinalInspectionCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateProductionCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BasePrice = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SectionKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PieceRateProductionCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateFinalInspectionCategoryTiers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DimensionKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    MatchValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MaxInt = table.Column<int>(type: "int", nullable: true),
                    MaxValue = table.Column<decimal>(type: "decimal(10,2)", nullable: true),
                    MinInt = table.Column<int>(type: "int", nullable: true),
                    MinValue = table.Column<decimal>(type: "decimal(10,2)", nullable: true),
                    RangeText = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Ratio = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PieceRateFinalInspectionCategoryTiers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PieceRateFinalInspectionCategoryTiers_PieceRateFinalInspectionCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "PieceRateFinalInspectionCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateProductionCategoryKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    ConstraintType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PieceRateProductionCategoryKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PieceRateProductionCategoryKeys_PieceRateProductionCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "PieceRateProductionCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PieceRateProductionCategoryTiers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DimensionKey = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    MatchValue = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MaxInt = table.Column<int>(type: "int", nullable: true),
                    MaxValue = table.Column<decimal>(type: "decimal(10,2)", nullable: true),
                    MinInt = table.Column<int>(type: "int", nullable: true),
                    MinValue = table.Column<decimal>(type: "decimal(10,2)", nullable: true),
                    RangeText = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Ratio = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PieceRateProductionCategoryTiers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PieceRateProductionCategoryTiers_PieceRateProductionCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "PieceRateProductionCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UK_Attendance_Employee_Date",
                table: "AttendanceRecords",
                columns: new[] { "EmployeeId", "AttendDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_PayrollAllowance_Employee_Month",
                table: "PayrollAllowanceRecords",
                columns: new[] { "EmployeeId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_PayrollAttendanceWage_Employee_Month",
                table: "PayrollAttendanceWageRecords",
                columns: new[] { "EmployeeId", "WageYear", "WageMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_PayrollCollectiveScore_Employee_Month",
                table: "PayrollCollectiveScores",
                columns: new[] { "EmployeeId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_PayrollCollectiveWage_Employee_Month",
                table: "PayrollCollectiveWageRecords",
                columns: new[] { "EmployeeId", "WageYear", "WageMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_PayrollDailyWage_Employee_Date",
                table: "PayrollDailyWageRecords",
                columns: new[] { "EmployeeId", "WageDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayrollMiscWork_WorkDate",
                table: "PayrollMiscWorkRecords",
                column: "WorkDate");

            migrationBuilder.CreateIndex(
                name: "UK_PayrollMonthlySummary_Employee_Month",
                table: "PayrollMonthlySummaryRecords",
                columns: new[] { "EmployeeId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_FinalInspectionCategory_Item_Active",
                table: "PieceRateFinalInspectionCategories",
                column: "ItemKey",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_FinalInspectionTier_Category",
                table: "PieceRateFinalInspectionCategoryTiers",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Category_Section_Active",
                table: "PieceRateProductionCategories",
                columns: new[] { "SectionKey", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UK_CategoryKey_Type_Key",
                table: "PieceRateProductionCategoryKeys",
                columns: new[] { "CategoryId", "ConstraintType", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tier_Category",
                table: "PieceRateProductionCategoryTiers",
                column: "CategoryId");
        }
    }
}
