using System.Linq;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 生产模式工段号口径统一：由「跨生产模式承接上一个最大值」改为
    /// 「每个生产模式内部均从 1 开始，按原执行顺序压缩为 1..N」。
    /// 同时按新的组内序号回填 6 张记录表上冗余的执行序号。
    /// 纯数据迁移，无 DDL。
    /// </summary>
    public partial class PerProcessGroupSectionNumbering : Migration
    {
        /// <summary>
        /// 生产模式上的 40 个工段/检验项序号列。
        /// </summary>
        private static readonly string[] SectionColumns =
        {
            "ColdRollDraw", "OilPipeCut", "Degrease", "EmulsionWash", "UltrasonicWash",
            "ClothPolish", "BrightAnnealing", "Solution", "Straighten", "Cut",
            "ThicknessMeasure", "Pickle", "OuterPolish", "InnerPolish", "InnerGrinding",
            "OuterSpotGrinding", "SandBlasting", "ShotBlasting", "Inspection", "WeldingHead",
            "Welding", "Lubrication", "Packing", "Warehouse", "Extra1", "Extra2",
            "ColdDraw", "Cut2", "Printing", "ColorMark", "Chamfering", "OtherDeformation",
            "PMIInspection", "Dimension", "Endoscopy", "HydrostaticPressure", "UnderwaterPneumatic",
            "EddyCurrent", "Ultrasonic", "PortColoring"
        };

        /// <summary>
        /// 9 个检验项列（MaterialReceiveCheck 的序号取其中最大值）。
        /// </summary>
        private static readonly string[] InspectionColumns =
        {
            "Inspection", "PMIInspection", "Dimension", "Endoscopy", "HydrostaticPressure",
            "UnderwaterPneumatic", "EddyCurrent", "Ultrasonic", "PortColoring"
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1) 生产模式：组内按原值升序压缩为 1..N（秩 = 行内值不大于当前值的个数） =====
            var valueList = string.Join(", ", SectionColumns.Select(c => $"(p.[{c}])"));
            var setClause = string.Join(",\r\n                ", SectionColumns.Select(c =>
                    $"[{c}] = CASE WHEN p.[{c}] IS NULL THEN NULL ELSE " +
                    $"(SELECT COUNT(*) FROM (VALUES {valueList}) AS t(x) " +
                    $"WHERE t.x IS NOT NULL AND t.x <= p.[{c}]) END"));

            migrationBuilder.Sql($@"
UPDATE p
SET {setClause}
FROM [ProcessGroup] AS p;");

            // ===== 2) 记录表：按生产模式的新组内序号回填冗余执行序号 =====
            var sectionCases = string.Join("\r\n                        ",
                SectionColumns.Select(c => $"WHEN '{c}' THEN COALESCE(p.[{c}], r.[SequenceNumber])"));
            var sectionInList = string.Join(", ", SectionColumns.Select(c => $"'{c}'"));

            foreach (var table in new[]
                     {
                         "ProductionRecord", "ProcessInspection", "SectionOutsource",
                         "PicklingInRecord", "InspectionPatrol"
                     })
            {
                migrationBuilder.Sql($@"
UPDATE r
SET r.[SequenceNumber] = CASE r.[SectionName]
                        {sectionCases}
                        ELSE r.[SequenceNumber] END
FROM [{table}] AS r
INNER JOIN [ProcessGroup] AS p ON p.[Id] = r.[ProcessGroupId]
WHERE r.[SectionName] IN ({sectionInList});");
            }

            // 成检到料校验：序号 = 该生产模式 9 项检验项中的最大序号
            var inspectionValueList = string.Join(", ", InspectionColumns.Select(c => $"(p.[{c}])"));
            migrationBuilder.Sql($@"
UPDATE r
SET r.[SequenceNumber] = COALESCE(
    (SELECT MAX(x) FROM (VALUES {inspectionValueList}) AS t(x)), 0)
FROM [MaterialReceiveCheck] AS r
INNER JOIN [ProcessGroup] AS p ON p.[Id] = r.[ProcessGroupId];");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据重排不可逆：原始「跨模式承接」编号没有保留，
            // 且回退会造成记录序号与新编号不一致，故不做任何操作。
        }
    }
}
