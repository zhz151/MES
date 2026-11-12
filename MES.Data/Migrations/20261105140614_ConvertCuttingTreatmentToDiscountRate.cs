using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConvertCuttingTreatmentToDiscountRate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 断切处理（自由文本）→ 断切倍率（int?，空 = 1）
            // 存量映射：纯数字/「一切三」「一切四」可提取为倍率，其余中文描述（平端1口/断9.2米/两端平切…）一律置 NULL
            migrationBuilder.Sql(@"
UPDATE [SemiPlanProcessGroup] SET [CuttingTreatment] = CASE
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切三' THEN N'3'
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切四' THEN N'4'
    WHEN TRY_CONVERT(int, LTRIM(RTRIM([CuttingTreatment]))) >= 1 THEN LTRIM(RTRIM([CuttingTreatment]))
    ELSE NULL END;");

            migrationBuilder.AlterColumn<int>(
                name: "CuttingTreatment",
                table: "SemiPlanProcessGroup",
                type: "int",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.Sql(@"
UPDATE [ProcessGroup] SET [CuttingTreatment] = CASE
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切三' THEN N'3'
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切四' THEN N'4'
    WHEN TRY_CONVERT(int, LTRIM(RTRIM([CuttingTreatment]))) >= 1 THEN LTRIM(RTRIM([CuttingTreatment]))
    ELSE NULL END;");

            migrationBuilder.AlterColumn<int>(
                name: "CuttingTreatment",
                table: "ProcessGroup",
                type: "int",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.Sql(@"
UPDATE [PiercingPlanProcessGroup] SET [CuttingTreatment] = CASE
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切三' THEN N'3'
    WHEN LTRIM(RTRIM([CuttingTreatment])) = N'一切四' THEN N'4'
    WHEN TRY_CONVERT(int, LTRIM(RTRIM([CuttingTreatment]))) >= 1 THEN LTRIM(RTRIM([CuttingTreatment]))
    ELSE NULL END;");

            migrationBuilder.AlterColumn<int>(
                name: "CuttingTreatment",
                table: "PiercingPlanProcessGroup",
                type: "int",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            // 工艺卡列配置显示名同步（以 BlockKey|FieldKey 为锚点，避免静默失配）
            migrationBuilder.Sql(@"
UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'断切倍率', [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'CuttingTreatment';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CuttingTreatment",
                table: "SemiPlanProcessGroup",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CuttingTreatment",
                table: "ProcessGroup",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CuttingTreatment",
                table: "PiercingPlanProcessGroup",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
