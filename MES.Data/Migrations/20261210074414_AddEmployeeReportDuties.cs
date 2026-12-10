using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeReportDuties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReportDuties",
                table: "Employees",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            // ===== 报工职责字典种子（幂等：按 DictKey+Value 判存在，兼容存量库与空库）=====
            // 设备域/化验域三键当前仅预留字典行，暂不接入页面候选过滤。
            migrationBuilder.Sql(@"
INSERT INTO [DictValueDefinitions]
    ([DictKey], [Value], [DisplayName], [DisplayOrder], [IsEnabled], [Remark], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
SELECT v.[DictKey], v.[Value], v.[DisplayName], v.[DisplayOrder], 1, N'员工报工职责',
       SYSDATETIMEOFFSET(), N'system', SYSDATETIMEOFFSET(), N'system'
FROM (VALUES
    (N'ReportDutyKey', N'Weighing',             N'称重',     1),
    (N'ReportDutyKey', N'OutsourceHandling',    N'委外经办', 2),
    (N'ReportDutyKey', N'Patrol',               N'巡检',     3),
    (N'ReportDutyKey', N'EquipmentInspection',  N'设备点检', 4),
    (N'ReportDutyKey', N'EquipmentRepair',      N'设备维修', 5),
    (N'ReportDutyKey', N'EquipmentMaintenance', N'设备保养', 6),
    (N'ReportDutyKey', N'LabInspection',        N'理化检验', 7),
    (N'ReportDutyKey', N'NdtInspection',        N'无损检验', 8)
) AS v([DictKey], [Value], [DisplayName], [DisplayOrder])
WHERE NOT EXISTS (
    SELECT 1 FROM [DictValueDefinitions] d
    WHERE d.[DictKey] = v.[DictKey] AND d.[Value] = v.[Value]);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReportDuties",
                table: "Employees");

            migrationBuilder.Sql("DELETE FROM [DictValueDefinitions] WHERE [DictKey] = N'ReportDutyKey';");
        }
    }
}
