using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameBatchRemarksToRemark2And3 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SolutionParams",
                table: "ProductionBatch",
                newName: "Remark2");

            migrationBuilder.RenameColumn(
                name: "QualityRemark",
                table: "ProductionBatch",
                newName: "Remark3");

            // 工艺卡打印列配置表：字段 Key / 显示名同步（原「固溶参数」→「备注2」、「质量备注」→「备注3」）
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
   SET FieldKey = 'Remark2', Label = N'备注2'
 WHERE BlockKey = 'Quality' AND FieldKey = 'SolutionParams';");

            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
   SET FieldKey = 'Remark3', Label = N'备注3'
 WHERE BlockKey = 'Quality' AND FieldKey = 'QualityRemark';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
   SET FieldKey = 'QualityRemark', Label = N'质量备注'
 WHERE BlockKey = 'Quality' AND FieldKey = 'Remark3';");

            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
   SET FieldKey = 'SolutionParams', Label = N'固溶参数'
 WHERE BlockKey = 'Quality' AND FieldKey = 'Remark2';");

            migrationBuilder.RenameColumn(
                name: "Remark2",
                table: "ProductionBatch",
                newName: "SolutionParams");

            migrationBuilder.RenameColumn(
                name: "Remark3",
                table: "ProductionBatch",
                newName: "QualityRemark");
        }
    }
}
