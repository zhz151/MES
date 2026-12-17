using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCertificateOrderAndWorkOrderNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrderNo",
                table: "Certificate",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "Certificate",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 存量回填：CertificateNo = 订单号 + "-01"/"-02"...，去掉尾部 "-数字" 即订单号（幂等，WorkOrderNo 无法反推留空）
            migrationBuilder.Sql("""
                UPDATE [Certificate]
                SET [OrderNo] = LEFT([CertificateNo], LEN([CertificateNo]) - PATINDEX('%[^0-9]%', REVERSE([CertificateNo])))
                WHERE [OrderNo] IS NULL
                  AND PATINDEX('%[^0-9]%', REVERSE([CertificateNo])) > 1
                  AND SUBSTRING([CertificateNo], LEN([CertificateNo]) - PATINDEX('%[^0-9]%', REVERSE([CertificateNo])) + 1, 1) = N'-';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrderNo",
                table: "Certificate");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "Certificate");
        }
    }
}
