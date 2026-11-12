using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProcessGroupInspectionItemSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Dimension",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EddyCurrent",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Endoscopy",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HydrostaticPressure",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PMIInspection",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PortColoring",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ultrasonic",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnderwaterPneumatic",
                table: "ProcessGroup",
                type: "int",
                nullable: true);

            // 工艺卡打印列布局：检验项从「并入检验列」改为「与生产工段并列的独立列」。
            // 「检验」(Inspection) 字段本就承载「表检」，此处只更名 + 移入检验项区第 2 位；
            // 9 个检验项恒排在全部生产工段之后（ColumnIndex = 工段末位 + 1 起）。
            // 幂等：以 PMIInspection 行是否存在为整块开关（存量库已手工排过则不重复搬移）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'PMIInspection')
                BEGIN
                    DECLARE @inspIdx int = (SELECT [ColumnIndex] FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Inspection');
                    IF @inspIdx IS NOT NULL
                    BEGIN
                        -- 生产工段整体前移 1，腾出「检验」原有槽位
                        UPDATE [ProcessCardColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] - 1
                        WHERE [BlockKey] = N'ProcessGroup' AND [ColumnIndex] > @inspIdx;

                        DECLARE @maxIdx int = (SELECT MAX([ColumnIndex]) FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup');

                        -- 「检验」更名「表检」并移入检验项区（第 2 位，顺序同 InspectionItemDefs.Ordered）
                        UPDATE [ProcessCardColumnDefinitions]
                        SET [Label] = N'表检', [ColumnIndex] = @maxIdx + 2, [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                        WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Inspection';

                        INSERT INTO [ProcessCardColumnDefinitions] ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight], [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                        VALUES
                        (N'ProcessGroup', N'PMIInspection', N'PMI检验', 1, 1, @maxIdx + 1, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'Dimension', N'尺寸', 1, 1, @maxIdx + 3, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'Endoscopy', N'内窥', 1, 1, @maxIdx + 4, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'HydrostaticPressure', N'水压', 1, 1, @maxIdx + 5, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'UnderwaterPneumatic', N'水下气压', 1, 1, @maxIdx + 6, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'EddyCurrent', N'涡流', 1, 1, @maxIdx + 7, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'Ultrasonic', N'超声波', 1, 1, @maxIdx + 8, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'),
                        (N'ProcessGroup', N'PortColoring', N'渗透', 1, 1, @maxIdx + 9, 1, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
                    END
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 撤销工艺卡列布局变更：删 8 个检验项行、「表检」还原为「检验」并回到生产工段区原槽位、其余工段后移 1
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'PMIInspection')
                BEGIN
                    DECLARE @inspIdx int = (SELECT [ColumnIndex] FROM [ProcessCardColumnDefinitions] WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Inspection');

                    DELETE FROM [ProcessCardColumnDefinitions]
                    WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] IN (N'PMIInspection', N'Dimension', N'Endoscopy', N'HydrostaticPressure', N'UnderwaterPneumatic', N'EddyCurrent', N'Ultrasonic', N'PortColoring');

                    UPDATE [ProcessCardColumnDefinitions] SET [ColumnIndex] = [ColumnIndex] + 1
                    WHERE [BlockKey] = N'ProcessGroup' AND [ColumnIndex] >= @inspIdx - 8;

                    UPDATE [ProcessCardColumnDefinitions]
                    SET [Label] = N'检验', [ColumnIndex] = @inspIdx - 8, [UpdatedTime] = SYSDATETIMEOFFSET(), [UpdatedBy] = N'System'
                    WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Inspection';
                END
                """);

            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "EddyCurrent",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "Endoscopy",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "HydrostaticPressure",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PMIInspection",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "PortColoring",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "Ultrasonic",
                table: "ProcessGroup");

            migrationBuilder.DropColumn(
                name: "UnderwaterPneumatic",
                table: "ProcessGroup");
        }
    }
}
