using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProcessDefinitionMainSection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeformedProcessCompleted",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<string>(
                name: "MainSection",
                table: "ProcessDefinitions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            // 存量回填：按 ProcessKey 映射主工段（语义锚点与「在产节点待量」一致）。
            // 未知自定义生产模式保持空串（BuildNodeDefs 会过滤空主工段，不参与待量，安全）。
            migrationBuilder.Sql(@"
UPDATE ProcessDefinitions SET MainSection = CASE ProcessKey
    WHEN 'RoughTubeProcessing'       THEN 'OuterSpotGrinding'
    WHEN 'InProcessRepair'           THEN 'OuterSpotGrinding'
    WHEN 'ColdRoll110'               THEN 'ColdRolling'
    WHEN 'ColdRoll90'                THEN 'ColdRolling'
    WHEN 'ColdRoll60'                THEN 'ColdRolling'
    WHEN 'ColdRoll50'                THEN 'ColdRolling'
    WHEN 'ColdRoll30'                THEN 'ColdRolling'
    WHEN 'ColdRoll20'                THEN 'ColdRolling'
    WHEN 'ThreeRollColdRoll'         THEN 'ColdRolling'
    WHEN 'LD50'                      THEN 'ColdRolling'
    WHEN 'LD15'                      THEN 'ColdRolling'
    WHEN 'ColdDraw'                  THEN 'ColdDraw'
    WHEN 'AdditionalFinalInspection' THEN 'Packing'
    WHEN 'PipeBending'               THEN 'OtherDeformation'
    WHEN 'PipeCorrugating'           THEN 'OtherDeformation'
    WHEN 'PipeFinning'               THEN 'OtherDeformation'
    ELSE MainSection END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MainSection",
                table: "ProcessDefinitions");

            migrationBuilder.AddColumn<bool>(
                name: "DeformedProcessCompleted",
                table: "WorkOrderExecutionSummary",
                type: "bit",
                nullable: true);
        }
    }
}
