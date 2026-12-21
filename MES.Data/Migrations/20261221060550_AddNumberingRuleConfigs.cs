using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNumberingRuleConfigs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "NumberingRuleConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RuleKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Prefix = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DateFormat = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PrefixDateSeparator = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    SeqSeparator = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    SeqDigits = table.Column<int>(type: "int", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingRuleConfigs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_NRC_RuleKey",
                table: "NumberingRuleConfigs",
                column: "RuleKey",
                unique: true);

            // 幂等回填 16 条默认编号规则：流水位数优先沿用旧 ConfigParameters 中已配置的生效值
            // （NumberingRule 类目 11 键 + QualityThreshold 的 PackagingSeqDigits/PackagingNoPrefixAscii 2 键）
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM NumberingRuleConfigs)
BEGIN
    INSERT INTO NumberingRuleConfigs
        (RuleKey, DisplayName, Prefix, DateFormat, PrefixDateSeparator, SeqSeparator, SeqDigits, DisplayOrder, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    SELECT d.RuleKey, d.DisplayName, d.Prefix, d.DateFormat, d.PrefixDateSeparator, d.SeqSeparator,
           ISNULL(CASE WHEN old.ParamValue BETWEEN 1 AND 9 THEN CAST(old.ParamValue AS INT) END, d.SeqDigits),
           d.DisplayOrder, d.Remark, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
    FROM (VALUES
        (N'PurchaseOrder', N'采购订单', N'CG', N'yyMMdd', N'', N'', 3, 1, N'如 CG261221001', N'NumberingRule', N'PurchaseOrderSeqDigits'),
        (N'SubcontractOrder', N'委外订单', N'WW', N'yyMMdd', N'', N'', 3, 2, N'如 WW261221001', N'NumberingRule', N'SubcontractOrderSeqDigits'),
        (N'SubcontractFinished', N'委外制成品单', N'WZ', N'yyMMdd', N'', N'', 3, 3, N'如 WZ261221001', N'NumberingRule', N'SubcontractFinishedSeqDigits'),
        (N'EntrustedProcessing', N'受托加工单', N'JG', N'yyMMdd', N'', N'', 2, 4, N'如 JG26122101', N'NumberingRule', N'EntrustedProcessingSeqDigits'),
        (N'EntrustedInventory', N'受托加工库入库号', N'DW', N'yyMMdd', N'', N'', 3, 5, N'如 DW261221001', N'NumberingRule', N'EntrustedInventorySeqDigits'),
        (N'WarehouseInbound', N'仓库入库号', N'CK', N'yyMMdd', N'', N'', 3, 6, N'如 CK261221001', N'NumberingRule', N'WarehouseInboundSeqDigits'),
        (N'Equipment', N'设备编号', N'EQ', N'', N'', N'-', 3, 7, N'如 EQ-001', N'NumberingRule', N'EquipmentSeqDigits'),
        (N'EquipmentInspection', N'设备点检单号', N'DJ', N'yyyyMMdd', N'-', N'-', 3, 8, N'如 DJ-20261221-001', N'NumberingRule', N'EquipmentOrderSeqDigits'),
        (N'EquipmentMaintenance', N'设备保养单号', N'BY', N'yyyyMMdd', N'-', N'-', 3, 9, N'如 BY-20261221-001', N'NumberingRule', N'EquipmentOrderSeqDigits'),
        (N'EquipmentRepair', N'设备维修单号', N'WX', N'yyyyMMdd', N'-', N'-', 3, 10, N'如 WX-20261221-001', N'NumberingRule', N'EquipmentOrderSeqDigits'),
        (N'BatchNo', N'生产批号', N'', N'yyMM', N'', N'-', 4, 11, N'如 2612-0011', N'NumberingRule', N'BatchNoSeqDigits'),
        (N'Certificate', N'质量证明书', N'ZBS', N'yyMM', N'-', N'-', 2, 12, N'如 ZBS-2612-01', N'NumberingRule', N'CertificateSeqDigits'),
        (N'Packaging', N'成品包装编号', N'P', N'yyMMdd', N'', N'-', 3, 13, N'如 P261115-001', N'QualityThreshold', N'PackagingSeqDigits'),
        (N'Customer', N'客户编码', N'KH', N'', N'', N'', 4, 14, N'如 KH0001', N'NumberingRule', N'ArchiveSeqDigits'),
        (N'Supplier', N'供应商编码', N'SU', N'', N'', N'', 4, 15, N'如 SU0001', N'NumberingRule', N'ArchiveSeqDigits'),
        (N'OutsourceVendor', N'委外单位编码', N'WV', N'', N'', N'', 4, 16, N'如 WV0001', N'NumberingRule', N'ArchiveSeqDigits')
    ) AS d(RuleKey, DisplayName, Prefix, DateFormat, PrefixDateSeparator, SeqSeparator, SeqDigits, DisplayOrder, Remark, OldCategory, OldParamKey)
    LEFT JOIN ConfigParameters old ON old.Category = d.OldCategory AND old.ParamKey = d.OldParamKey;
END
");

            // 包装编号前缀：旧 ASCII 配置转字符（仅接受字母或数字，非法回退默认 P）
            migrationBuilder.Sql(@"
DECLARE @packagingAscii INT = NULL;
SELECT TOP 1 @packagingAscii = CAST(ParamValue AS INT)
FROM ConfigParameters
WHERE Category = N'QualityThreshold' AND ParamKey = N'PackagingNoPrefixAscii';
IF @packagingAscii IS NOT NULL
   AND ((@packagingAscii BETWEEN 48 AND 57) OR (@packagingAscii BETWEEN 65 AND 90) OR (@packagingAscii BETWEEN 97 AND 122))
BEGIN
    UPDATE NumberingRuleConfigs SET Prefix = CHAR(@packagingAscii) WHERE RuleKey = N'Packaging';
END
");

            // 清理旧配置键（编号规则已整体迁入 NumberingRuleConfigs）
            migrationBuilder.Sql(@"
DELETE FROM ConfigParameters WHERE Category = N'NumberingRule';
DELETE FROM ConfigParameters
WHERE Category = N'QualityThreshold'
  AND ParamKey IN (N'PackagingSeqDigits', N'PackagingNoPrefixAscii');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 对称回滚：把当前生效规则写回旧 ConfigParameters 键（幂等），再删表
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'NumberingRuleConfigs', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'PurchaseOrderSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'PurchaseOrderSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'PurchaseOrder'), 3),
        N'采购订单号流水号位数（CG+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'SubcontractOrderSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'SubcontractOrderSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'SubcontractOrder'), 3),
        N'委外订单号流水号位数（WW+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'SubcontractFinishedSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'SubcontractFinishedSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'SubcontractFinished'), 3),
        N'委外制成品单号流水号位数（WZ+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'EntrustedProcessingSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'EntrustedProcessingSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'EntrustedProcessing'), 2),
        N'受托加工单号流水号位数（JG+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'EntrustedInventorySeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'EntrustedInventorySeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'EntrustedInventory'), 3),
        N'受托加工台账单号流水号位数（DW+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'WarehouseInboundSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'WarehouseInboundSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'WarehouseInbound'), 3),
        N'仓库入库号流水号位数（CK+yyMMdd+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'EquipmentSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'EquipmentSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'Equipment'), 3),
        N'设备编号流水号位数（EQ-+流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'EquipmentOrderSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'EquipmentOrderSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'EquipmentInspection'), 3),
        N'设备域单据编号流水号位数（点检 DJ- / 保养 BY- / 维修 WX-）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'ArchiveSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'ArchiveSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'Customer'), 4),
        N'档案编码流水号位数（客户 CU / 供应商 SU / 委外单位 WV）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'BatchNoSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'BatchNoSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'BatchNo'), 4),
        N'生产批号流水号位数（yyMM-流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'NumberingRule' AND ParamKey = N'CertificateSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'NumberingRule', N'系统-单据编号规则', N'系统', N'CertificateSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'Certificate'), 2),
        N'质量证明书编号流水号位数（订单号-流水）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'QualityThreshold' AND ParamKey = N'PackagingSeqDigits')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'QualityThreshold', N'质量-质量阈值', N'质量', N'PackagingSeqDigits',
        ISNULL((SELECT SeqDigits FROM NumberingRuleConfigs WHERE RuleKey = N'Packaging'), 3),
        N'成品包装编号流水号位数（默认 3 位，如 P261115-001）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');

    IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = N'QualityThreshold' AND ParamKey = N'PackagingNoPrefixAscii')
    INSERT INTO ConfigParameters (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
    VALUES (N'QualityThreshold', N'质量-质量阈值', N'质量', N'PackagingNoPrefixAscii',
        ISNULL((SELECT CAST(ASCII(LEFT(Prefix, 1)) AS DECIMAL(18, 4)) FROM NumberingRuleConfigs WHERE RuleKey = N'Packaging' AND LEN(Prefix) >= 1), 80),
        N'成品包装编号前缀字符 ASCII 码（默认 80 = 字母 P）', SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System');
END
");

            migrationBuilder.DropTable(
                name: "NumberingRuleConfigs");
        }
    }
}
