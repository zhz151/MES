using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePlantGradePrefixFromStandardWorkDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) 合并同 SectionKey 的重复行（原「牌号前缀覆盖」行）：保留最小 Id 一行，其余删除。
            //    删除后 StandardWorkDay 才是「1 工段 1 行」，才能建 UNIQUE(SectionKey)。
            migrationBuilder.Sql(@"
DELETE sw FROM StandardWorkDays sw
INNER JOIN (
    SELECT SectionKey, MIN(Id) AS KeepId
    FROM StandardWorkDays
    WHERE SectionKey IS NOT NULL
    GROUP BY SectionKey
    HAVING COUNT(*) > 1
) d ON d.SectionKey = sw.SectionKey AND sw.Id <> d.KeepId;");

            // 2) 酸洗合并后标准天数取 1.0 天（304/316 主力值），清除已失效的牌号相关备注
            migrationBuilder.Sql(@"
UPDATE StandardWorkDays SET StandardDays = 1.0, Remark = NULL WHERE SectionKey = N'Pickle';");

            migrationBuilder.DropIndex(
                name: "UK_SWD_SectionName_PlantGradePrefix",
                table: "StandardWorkDays");

            migrationBuilder.DropIndex(
                name: "UK_SWDDS_DeliveryState_PlantGradePrefix",
                table: "StandardWorkDayDeliveryStates");

            migrationBuilder.DropColumn(
                name: "PlantGradePrefix",
                table: "StandardWorkDays");

            migrationBuilder.DropColumn(
                name: "PlantGradePrefix",
                table: "StandardWorkDayDeliveryStates");

            migrationBuilder.CreateIndex(
                name: "UK_SWD_SectionKey",
                table: "StandardWorkDays",
                column: "SectionKey",
                unique: true,
                filter: "[SectionKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UK_SWDDS_DeliveryState",
                table: "StandardWorkDayDeliveryStates",
                column: "DeliveryState",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_SWD_SectionKey",
                table: "StandardWorkDays");

            migrationBuilder.DropIndex(
                name: "UK_SWDDS_DeliveryState",
                table: "StandardWorkDayDeliveryStates");

            migrationBuilder.AddColumn<string>(
                name: "PlantGradePrefix",
                table: "StandardWorkDays",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlantGradePrefix",
                table: "StandardWorkDayDeliveryStates",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UK_SWD_SectionName_PlantGradePrefix",
                table: "StandardWorkDays",
                columns: new[] { "SectionName", "PlantGradePrefix" },
                unique: true,
                filter: "[PlantGradePrefix] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UK_SWDDS_DeliveryState_PlantGradePrefix",
                table: "StandardWorkDayDeliveryStates",
                columns: new[] { "DeliveryState", "PlantGradePrefix" },
                unique: true,
                filter: "[PlantGradePrefix] IS NOT NULL");
        }
    }
}
