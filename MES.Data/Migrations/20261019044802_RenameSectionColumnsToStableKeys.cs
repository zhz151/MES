using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 工段键名统一（2026-10-19）：把工序组三表的 DB 列名对齐 2026-10-18 已落地的稳定 Key。
    /// ⚠️ EF 自动生成的配对是「按属性顺序位置匹配」，6 组里有 5 组配错（如 Cut→EndCutting、ColorMark→CutToLength），
    /// 会导致存量数据串列。本文件已人工改成语义映射，不可用 'ef migrations remove' 后重新生成覆盖。
    /// </summary>
    public partial class RenameSectionColumnsToStableKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRollDraw", table: "ProcessGroup", newName: "ColdRolling");
            migrationBuilder.RenameColumn(name: "Cut", table: "ProcessGroup", newName: "CutToLength");
            migrationBuilder.RenameColumn(name: "Cut2", table: "ProcessGroup", newName: "EndCutting");
            migrationBuilder.RenameColumn(name: "Printing", table: "ProcessGroup", newName: "InspectionSpare1");
            migrationBuilder.RenameColumn(name: "ColorMark", table: "ProcessGroup", newName: "InspectionSpare2");
            migrationBuilder.RenameColumn(name: "Dimension", table: "ProcessGroup", newName: "InterProcessInspection");

            // SemiPlanProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRollDraw", table: "SemiPlanProcessGroup", newName: "ColdRolling");
            migrationBuilder.RenameColumn(name: "Cut", table: "SemiPlanProcessGroup", newName: "CutToLength");
            migrationBuilder.RenameColumn(name: "Cut2", table: "SemiPlanProcessGroup", newName: "EndCutting");
            migrationBuilder.RenameColumn(name: "Printing", table: "SemiPlanProcessGroup", newName: "InspectionSpare1");
            migrationBuilder.RenameColumn(name: "ColorMark", table: "SemiPlanProcessGroup", newName: "InspectionSpare2");
            migrationBuilder.RenameColumn(name: "Dimension", table: "SemiPlanProcessGroup", newName: "InterProcessInspection");

            // PiercingPlanProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRollDraw", table: "PiercingPlanProcessGroup", newName: "ColdRolling");
            migrationBuilder.RenameColumn(name: "Cut", table: "PiercingPlanProcessGroup", newName: "CutToLength");
            migrationBuilder.RenameColumn(name: "Cut2", table: "PiercingPlanProcessGroup", newName: "EndCutting");
            migrationBuilder.RenameColumn(name: "Printing", table: "PiercingPlanProcessGroup", newName: "InspectionSpare1");
            migrationBuilder.RenameColumn(name: "ColorMark", table: "PiercingPlanProcessGroup", newName: "InspectionSpare2");
            migrationBuilder.RenameColumn(name: "Dimension", table: "PiercingPlanProcessGroup", newName: "InterProcessInspection");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRolling", table: "ProcessGroup", newName: "ColdRollDraw");
            migrationBuilder.RenameColumn(name: "CutToLength", table: "ProcessGroup", newName: "Cut");
            migrationBuilder.RenameColumn(name: "EndCutting", table: "ProcessGroup", newName: "Cut2");
            migrationBuilder.RenameColumn(name: "InspectionSpare1", table: "ProcessGroup", newName: "Printing");
            migrationBuilder.RenameColumn(name: "InspectionSpare2", table: "ProcessGroup", newName: "ColorMark");
            migrationBuilder.RenameColumn(name: "InterProcessInspection", table: "ProcessGroup", newName: "Dimension");

            // SemiPlanProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRolling", table: "SemiPlanProcessGroup", newName: "ColdRollDraw");
            migrationBuilder.RenameColumn(name: "CutToLength", table: "SemiPlanProcessGroup", newName: "Cut");
            migrationBuilder.RenameColumn(name: "EndCutting", table: "SemiPlanProcessGroup", newName: "Cut2");
            migrationBuilder.RenameColumn(name: "InspectionSpare1", table: "SemiPlanProcessGroup", newName: "Printing");
            migrationBuilder.RenameColumn(name: "InspectionSpare2", table: "SemiPlanProcessGroup", newName: "ColorMark");
            migrationBuilder.RenameColumn(name: "InterProcessInspection", table: "SemiPlanProcessGroup", newName: "Dimension");

            // PiercingPlanProcessGroup
            migrationBuilder.RenameColumn(name: "ColdRolling", table: "PiercingPlanProcessGroup", newName: "ColdRollDraw");
            migrationBuilder.RenameColumn(name: "CutToLength", table: "PiercingPlanProcessGroup", newName: "Cut");
            migrationBuilder.RenameColumn(name: "EndCutting", table: "PiercingPlanProcessGroup", newName: "Cut2");
            migrationBuilder.RenameColumn(name: "InspectionSpare1", table: "PiercingPlanProcessGroup", newName: "Printing");
            migrationBuilder.RenameColumn(name: "InspectionSpare2", table: "PiercingPlanProcessGroup", newName: "ColorMark");
            migrationBuilder.RenameColumn(name: "InterProcessInspection", table: "PiercingPlanProcessGroup", newName: "Dimension");
        }
    }
}
