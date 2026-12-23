using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePrintTitlePrefixAndOrderPrintSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderPrintColumnDefinitions");

            migrationBuilder.DropTable(
                name: "OrderPrintSettings");

            migrationBuilder.DropColumn(
                name: "Remark",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "TitlePrefix",
                table: "PrintTitleGlobalConfigs");

            // 2026-12-23：取消「统一标题前缀」，将原 103 项生效标题（神能-<默认标题>）全量写入配置标题；
            // 新增细类 list.certificate（质量证明书，无前缀）、doc.sales-order / doc.requirement（神能- + 默认标题）。
            // 幂等：已存在的 PrintKey 跳过，不覆盖人工已改值。
            migrationBuilder.Sql(@"
INSERT INTO PrintTitleConfigs (PrintKey, Title, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
SELECT v.PrintKey, v.Title, SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
FROM (VALUES
        (N'list.production-batch', N'神能-生产批次'),
        (N'list.production-record', N'神能-生产记录'),
        (N'list.quality-inspection-record', N'神能-检验记录'),
        (N'list.work-order', N'神能-工单'),
        (N'list.material-plan', N'神能-用料计划-工单'),
        (N'list.order', N'神能-订单'),
        (N'list.subcontract-piercing', N'神能-圆棒穿孔'),
        (N'list.customer', N'神能-客户'),
        (N'list.customer-profile', N'神能-客户档案'),
        (N'list.ncr', N'神能-不合格报告'),
        (N'list.supplier', N'神能-供应商'),
        (N'list.supplier-profile', N'神能-供应商档案'),
        (N'list.outsource-vendor', N'神能-委外单位'),
        (N'list.section-outsource', N'神能-工段委外'),
        (N'list.outsource-recovery', N'神能-委外回收'),
        (N'list.batch-weighing', N'神能-轧拉坯称重'),
        (N'list.purchase-order', N'神能-采购订单'),
        (N'list.inspection-patrol', N'神能-巡检单'),
        (N'list.nonconforming-feedback', N'神能-自检反馈单'),
        (N'list.equipment', N'神能-设备台账'),
        (N'list.employee', N'神能-员工信息'),
        (N'list.workstation', N'神能-工位信息'),
        (N'list.workshop-area', N'神能-区域车间'),
        (N'list.inventory-stock', N'神能-物料仓库-在库'),
        (N'list.inventory-inbound', N'神能-物料仓库-入库'),
        (N'list.inventory-outbound', N'神能-物料仓库-出库'),
        (N'list.entrusted-inventory-stock', N'神能-受托加工库-库存'),
        (N'list.entrusted-inventory-inbound', N'神能-受托加工库-入库'),
        (N'list.entrusted-inventory-outbound', N'神能-受托加工库-出库'),
        (N'list.flattening-test', N'神能-压扁检验'),
        (N'list.flaring-test', N'神能-扩口检验'),
        (N'list.chemical-composition', N'神能-工厂牌号化学成分'),
        (N'list.chemical-analysis', N'神能-化学检验'),
        (N'list.finished-packaging', N'神能-成品包装记录'),
        (N'list.ndt-inspection-report', N'神能-无损检验报告'),
        (N'list.furnace-registration', N'神能-来料炉号登记'),
        (N'list.hardness-test', N'神能-硬度检验'),
        (N'list.metallographic-test', N'神能-金相检验'),
        (N'list.grain-size-test', N'神能-晶粒度检验'),
        (N'list.intergranular-corrosion-test', N'神能-晶间腐蚀检验'),
        (N'list.pitting-corrosion-test', N'神能-点腐蚀检验'),
        (N'list.tensile-test', N'神能-室温拉伸检验'),
        (N'list.grade-physical-property', N'神能-牌号物理性能'),
        (N'list.grade-chemical-composition', N'神能-标准牌号化学成分'),
        (N'list.chemical-validation-rule', N'神能-牌号验证规则'),
        (N'list.factory-inspection-requirement', N'神能-工厂检验项要求'),
        (N'list.standard-inspection-requirement', N'神能-标准号检验项要求'),
        (N'list.standard-register', N'神能-标准号'),
        (N'list.grade-mapping', N'神能-工厂牌号对照'),
        (N'list.sub-standard-quick-view', N'神能-子标准速览'),
        (N'list.pickling-in', N'神能-去油/酸洗入缸记录'),
        (N'list.pickling-complete', N'神能-去油/酸洗完工记录'),
        (N'list.entrusted-processing', N'神能-受托加工登记'),
        (N'list.repair-order', N'神能-维修记录'),
        (N'list.maintenance-order', N'神能-保养记录'),
        (N'list.inspection-record', N'神能-点检记录'),
        (N'list.subcontract-finished-order', N'神能-委外制成品'),
        (N'list.subcontract-item-query', N'神能-子项查询'),
        (N'list.material-plan-semi-purchase', N'神能-荒管/半成品采购计划'),
        (N'list.material-plan-finished-purchase', N'神能-成品采购计划'),
        (N'list.material-plan-piercing', N'神能-圆棒穿孔计划'),
        (N'list.work-order-execution', N'神能-工单执行状况'),
        (N'list.order-demand-adjustment', N'神能-工单需求调整'),
        (N'list.batch-plan', N'神能-产检执行计划'),
        (N'list.cold-roll-plan', N'神能-冷轧排程计划'),
        (N'list.work-order-schedule', N'神能-工单计划'),
        (N'list.fixed-length-record', N'神能-定尺数据'),
        (N'list.fixed-length-work-order', N'神能-定尺工单定尺'),
        (N'list.certificate', N'质量证明书'),
        (N'doc.inspection-patrol', N'神能-巡检单'),
        (N'doc.ncr', N'神能-不合格报告'),
        (N'doc.nonconforming-feedback', N'神能-自检反馈单'),
        (N'doc.quality-inspection-record', N'神能-检验记录'),
        (N'doc.subcontract-piercing-order', N'神能-委外穿孔单'),
        (N'doc.work-order-card', N'神能-工单详情卡'),
        (N'doc.ndt-eddy', N'神能-无损检验报告-涡流探伤'),
        (N'doc.ndt-ultrasonic', N'神能-无损检验报告-超声波探伤'),
        (N'doc.sales-order', N'神能-销售订单'),
        (N'doc.requirement', N'神能-技术要求'),
        (N'html.cold-roll-summary', N'神能-冷轧排程汇总'),
        (N'html.order-progress-tree', N'神能-订单进度树'),
        (N'html.rework-inventory-check', N'神能-库料改制核料单'),
        (N'html.inventory-use-check', N'神能-库存使用核料单'),
        (N'html.cold-roll-machine-estimate', N'神能-冷轧排程排机估算'),
        (N'html.capacity-inspection-load', N'神能-产检负荷总览'),
        (N'html.recent-production', N'神能-近日生产数据'),
        (N'html.recent-inspection', N'神能-近日检验数据'),
        (N'html.live-outsource', N'神能-实时委外在产'),
        (N'html.paragraph-flow', N'神能-段落流转分析'),
        (N'html.monthly-production', N'神能-月度生产数据'),
        (N'html.monthly-inspection', N'神能-月度检验数据'),
        (N'html.monthly-outsource', N'神能-月度委外数据'),
        (N'html.material-plan-pending-summary', N'神能-用料计划-待投料量汇总'),
        (N'html.raw-material-pending-summary', N'神能-原料需求-待投料量汇总'),
        (N'html.ncr-monthly-summary', N'神能-不合格品月度汇总'),
        (N'html.semi-purchase-pending', N'神能-荒管待购实时数据'),
        (N'html.finished-purchase-pending', N'神能-成品待购实时数据'),
        (N'html.semi-purchase-in-progress', N'神能-荒管在购实时数据'),
        (N'html.finished-purchase-in-progress', N'神能-成品在购实时数据'),
        (N'html.semi-purchase-monthly', N'神能-荒管月度采购数据'),
        (N'html.finished-purchase-monthly', N'神能-成品月度采购数据'),
        (N'html.piercing-pending', N'神能-圆钢待穿孔'),
        (N'html.piercing-in-progress', N'神能-圆钢在穿孔'),
        (N'html.piercing-monthly', N'神能-圆钢月度委外穿孔'),
        (N'html.subcontract-finished-in-progress', N'神能-委外制成品未完成'),
        (N'html.subcontract-finished-monthly', N'神能-月度委外制成品')
) AS v(PrintKey, Title)
WHERE NOT EXISTS (
    SELECT 1 FROM PrintTitleConfigs c WHERE c.PrintKey = v.PrintKey
);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Remark",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TitlePrefix",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderPrintColumnDefinitions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BlockKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ColumnIndex = table.Column<int>(type: "int", nullable: false),
                    ColumnWeight = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FieldKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Visible = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderPrintColumnDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrderPrintSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Key = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Remark = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderPrintSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UK_OPCD_BlockKey_FieldKey",
                table: "OrderPrintColumnDefinitions",
                columns: new[] { "BlockKey", "FieldKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UK_OPST_Key",
                table: "OrderPrintSettings",
                column: "Key",
                unique: true);
        }
    }
}
