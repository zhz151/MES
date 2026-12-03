using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinishedPackagingPackageNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrderItemSequence",
                table: "FinishedPackagingCutLine");

            // 1) 主表包装编号：先加可空列，回填存量，再收紧为 NOT NULL，最后建唯一索引
            migrationBuilder.AddColumn<string>(
                name: "PackagingNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            // 存量回填：P + 包装日期(yyMMdd) + "-" + 当日 3 位流水号（按 Id 升序）
            migrationBuilder.Sql(@"
UPDATE r
SET PackagingNo = x.NewNo
FROM FinishedPackagingRecord r
INNER JOIN (
    SELECT Id,
           'P' + CONVERT(varchar(6), PackagingDate, 12) + '-' +
           RIGHT('000' + CAST(ROW_NUMBER() OVER (
               PARTITION BY CONVERT(date, PackagingDate) ORDER BY Id) AS varchar(3)), 3) AS NewNo
    FROM FinishedPackagingRecord
) x ON x.Id = r.Id;");

            migrationBuilder.AlterColumn<string>(
                name: "PackagingNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_FinishedPackagingRecord_PackagingNo",
                table: "FinishedPackagingRecord",
                column: "PackagingNo",
                unique: true);

            // 2) 子表包装编号：冗余归属关系，按主表回填
            migrationBuilder.AddColumn<string>(
                name: "PackagingNo",
                table: "FinishedPackagingCutLine",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE c
SET PackagingNo = r.PackagingNo
FROM FinishedPackagingCutLine c
INNER JOIN FinishedPackagingRecord r ON r.Id = c.FinishedPackagingRecordId;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_FinishedPackagingRecord_PackagingNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "PackagingNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "PackagingNo",
                table: "FinishedPackagingCutLine");

            migrationBuilder.AddColumn<int>(
                name: "OrderItemSequence",
                table: "FinishedPackagingCutLine",
                type: "int",
                nullable: true);
        }
    }
}
