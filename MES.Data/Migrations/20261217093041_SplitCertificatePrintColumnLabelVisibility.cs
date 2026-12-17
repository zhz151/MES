using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SplitCertificatePrintColumnLabelVisibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ShowLabelZh",
                table: "CertificatePrintColumnDefinitions",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowLabelEn",
                table: "CertificatePrintColumnDefinitions",
                type: "bit",
                nullable: false,
                defaultValue: true);

            // 存量映射：原 Visible=true → 中英表头均显示；Visible=false（整列隐藏）→ 两者皆关
            migrationBuilder.Sql(
                "UPDATE [CertificatePrintColumnDefinitions] SET [ShowLabelZh] = [Visible], [ShowLabelEn] = [Visible];");

            migrationBuilder.DropColumn(
                name: "Visible",
                table: "CertificatePrintColumnDefinitions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Visible",
                table: "CertificatePrintColumnDefinitions",
                type: "bit",
                nullable: false,
                defaultValue: true);

            // 反向：中英任一开启即视为整列显示，两者皆关恢复为 Visible=false
            migrationBuilder.Sql(
                "UPDATE [CertificatePrintColumnDefinitions] SET [Visible] = CASE WHEN [ShowLabelZh] = 1 OR [ShowLabelEn] = 1 THEN 1 ELSE 0 END;");

            migrationBuilder.DropColumn(
                name: "ShowLabelZh",
                table: "CertificatePrintColumnDefinitions");

            migrationBuilder.DropColumn(
                name: "ShowLabelEn",
                table: "CertificatePrintColumnDefinitions");
        }
    }
}
