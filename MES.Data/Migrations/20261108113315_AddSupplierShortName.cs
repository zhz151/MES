using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierShortName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ShortName",
                table: "SupplierProfile",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // ========== 存量简称回填（只填空值，可重复执行） ==========
            migrationBuilder.Sql(@"
UPDATE SupplierProfile SET ShortName = N'浙江骏达'     WHERE SupplierCode = 'SU0006' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'湖州明利'     WHERE SupplierCode = 'SU0028' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'浙江永成创岳' WHERE SupplierCode = 'SU0036' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'浙江骏达'     WHERE SupplierCode = 'SU0044' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'江苏正驰'     WHERE SupplierCode = 'SU0061' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'江苏远晟'     WHERE SupplierCode = 'SU0062' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'江苏银拓'     WHERE SupplierCode = 'SU0063' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'湖州永峰'     WHERE SupplierCode = 'SU0079' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'湖州荣恒'     WHERE SupplierCode = 'SU0080' AND (ShortName IS NULL OR ShortName = N'');
UPDATE SupplierProfile SET ShortName = N'湖州明利'     WHERE SupplierCode = 'SU0081' AND (ShortName IS NULL OR ShortName = N'');
");

            // ========== 测试占位档案正名为真实供应商 ==========
            migrationBuilder.Sql(@"
UPDATE SupplierProfile
SET SupplierName = N'湖州六安有限公司', ShortName = N'湖州六安', UpdatedTime = SYSDATETIMEOFFSET()
WHERE SupplierCode = 'SU0082' AND SupplierName = N'AAAAAA';
");

            // ========== 补齐真库来料单位中缺失的 5 家供应商（幂等） ==========
            // 依据 InventoryBatch.SourceName 实测高频来料单位：德龙(1136)/永兴(478)/华新(98)/青拓(48)/江阴华昌(1)
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierCode = 'SU0083')
    INSERT INTO SupplierProfile (SupplierCode, SupplierName, ShortName, MaterialCategory, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES ('SU0083', N'江苏德龙金属有限公司', N'江苏德龙', 'RoundBar', 1, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');

IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierCode = 'SU0084')
    INSERT INTO SupplierProfile (SupplierCode, SupplierName, ShortName, MaterialCategory, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES ('SU0084', N'湖州永兴不锈钢股份有限公司', N'湖州永兴', 'RoundBar', 1, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');

IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierCode = 'SU0085')
    INSERT INTO SupplierProfile (SupplierCode, SupplierName, ShortName, MaterialCategory, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES ('SU0085', N'常熟华新不锈钢有限公司', N'常熟华新', 'RoundBar', 1, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');

IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierCode = 'SU0086')
    INSERT INTO SupplierProfile (SupplierCode, SupplierName, ShortName, MaterialCategory, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES ('SU0086', N'福建青拓不锈钢管有限公司', N'福建青拓', 'RoundBar', 1, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');

IF NOT EXISTS (SELECT 1 FROM SupplierProfile WHERE SupplierCode = 'SU0087')
    INSERT INTO SupplierProfile (SupplierCode, SupplierName, ShortName, MaterialCategory, IsActive, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES ('SU0087', N'江阴华昌不锈钢管有限公司', N'江阴华昌', 'Finished', 1, SYSDATETIMEOFFSET(), N'', SYSDATETIMEOFFSET(), N'');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 本迁移新增的 5 家供应商随之撤回；简称回填与 SU0082 更名属数据纠正，不反向（避免覆盖用户后续编辑）
            migrationBuilder.Sql(@"
DELETE FROM SupplierProfile WHERE SupplierCode IN ('SU0083','SU0084','SU0085','SU0086','SU0087');
");

            migrationBuilder.DropColumn(
                name: "ShortName",
                table: "SupplierProfile");
        }
    }
}
