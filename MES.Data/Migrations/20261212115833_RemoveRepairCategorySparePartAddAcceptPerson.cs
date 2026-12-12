using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveRepairCategorySparePartAddAcceptPerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 新增「接单人」：先加列、回填存量、再删两个废弃列
            migrationBuilder.AddColumn<string>(
                name: "AcceptPerson",
                table: "RepairOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 存量回填：已开始维修的老单，原 RepairPerson 即接单人（截断到 50 位防超长）
            migrationBuilder.Sql(
                @"UPDATE [RepairOrder]
                  SET [AcceptPerson] = LEFT([RepairPerson], 50)
                  WHERE [RepairStartTime] IS NOT NULL
                    AND [AcceptPerson] IS NULL
                    AND [RepairPerson] IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "RepairCategory",
                table: "RepairOrder");

            migrationBuilder.DropColumn(
                name: "SparePartUsed",
                table: "RepairOrder");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RepairCategory",
                table: "RepairOrder",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SparePartUsed",
                table: "RepairOrder",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // 反向回填：接单人还原为维修人（旧语义下接单即写维修人）
            migrationBuilder.Sql(
                @"UPDATE [RepairOrder]
                  SET [RepairPerson] = [AcceptPerson]
                  WHERE [RepairPerson] IS NULL
                    AND [AcceptPerson] IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "AcceptPerson",
                table: "RepairOrder");
        }
    }
}
