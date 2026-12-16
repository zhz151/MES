using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNdtInspectionParamConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NdtInspectionParamConfig",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InspectionType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    InstrumentModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NdtMethod = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    StandardSampleDefect = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProbeType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Couplant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CalibrationFrequency = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionFrequency = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionSensitivity = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionPhase = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionSpeed = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NdtInspectionParamConfig", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_NdtInspectionParamConfig_InspectionType",
                table: "NdtInspectionParamConfig",
                column: "InspectionType",
                unique: true);

            // 种子：涡流 / 超声波 两行默认参数（幂等；不适用项为 NULL）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [NdtInspectionParamConfig] WHERE [InspectionType] = N'EddyCurrent')
    INSERT INTO [NdtInspectionParamConfig]
        ([InspectionType], [InstrumentModel], [NdtMethod], [StandardSampleDefect], [ProbeType], [Couplant],
         [CalibrationFrequency], [DetectionFrequency], [DetectionSensitivity], [DetectionPhase], [DetectionSpeed],
         [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES
        (N'EddyCurrent', N'钢研-7型', N'穿过式线圈-全周向', N'径向3通孔圆周120°分布', NULL, NULL,
         N'4h/次', N'9KHZ', N'21dB', N'85°', N'0.43m/s',
         SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
IF NOT EXISTS (SELECT 1 FROM [NdtInspectionParamConfig] WHERE [InspectionType] = N'Ultrasonic')
    INSERT INTO [NdtInspectionParamConfig]
        ([InspectionType], [InstrumentModel], [NdtMethod], [StandardSampleDefect], [ProbeType], [Couplant],
         [CalibrationFrequency], [DetectionFrequency], [DetectionSensitivity], [DetectionPhase], [DetectionSpeed],
         [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
    VALUES
        (N'Ultrasonic', N'CTB-106', N'6通道探头旋转-钢管穿过式', N'纵向/横向刻槽', N'水浸式聚焦探头', N'水',
         N'4h/次', N'5MHZ', NULL, NULL, N'0.29m/s',
         SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NdtInspectionParamConfig");
        }
    }
}
