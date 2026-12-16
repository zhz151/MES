using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameHeatTreatmentSoakLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
SET Label = N'保温时长'
WHERE BlockKey = N'ProcessGroup' AND FieldKey = N'HeatTreatmentSoak' AND Label = N'热处理保温';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
UPDATE ProcessCardColumnDefinitions
SET Label = N'热处理保温'
WHERE BlockKey = N'ProcessGroup' AND FieldKey = N'HeatTreatmentSoak' AND Label = N'保温时长';");
        }
    }
}
