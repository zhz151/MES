using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIsFixedLengthToQualityInspectionRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsFixedLength",
                table: "QualityInspectionRecord",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // 存量回填（2026-11-13）：已填定尺长度的记录（含过程检）一律置「是」。
            migrationBuilder.Sql(
                "UPDATE QualityInspectionRecord SET IsFixedLength = 1 " +
                "WHERE FixedLength IS NOT NULL AND LTRIM(RTRIM(FixedLength)) <> '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsFixedLength",
                table: "QualityInspectionRecord");
        }
    }
}
