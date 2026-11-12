using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 客户字段合并：删除「客户名称 CustomerName」+「最终客户 EndCustomer」两列，统一为新列「客户简称 CustomerShortName」。
    /// 三明治结构：先建可空新列 → SQL 回填（订单按客户单位匹配客户档案简称，其余各表沿订单/工单链回填，
    /// 均以原 CustomerName/EndCustomer 截断 50 兜底）→ 收敛 NOT NULL → 删旧列 → 重建索引。
    /// </summary>
    public partial class MergeCustomerNameToCustomerShortName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ===== 1. 先建可空新列（7 张表） =====
            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "SalesOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "OrderListSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "WorkOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "WorkOrderListSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "ProductionBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerShortName",
                table: "QualityProcessTracking",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // ===== 2. 回填（顺序：源订单 → 读模型/工单 → 批次/过程检验） =====

            // 2.1 销售订单：按「客户单位」匹配客户档案取简称；匹配不到退原 CustomerName，再退 EndCustomer
            migrationBuilder.Sql(@"
UPDATE so
SET so.CustomerShortName = LEFT(
        COALESCE(NULLIF(cp.CustomerShortName, N''),
                 NULLIF(LEFT(so.CustomerName, 50), N''),
                 NULLIF(LEFT(so.EndCustomer, 50), N''),
                 N'未知客户'), 50)
FROM SalesOrder so
LEFT JOIN CustomerProfile cp ON cp.CustomerUnit = so.CustomerName;");

            // 2.2 订单列表读模型：沿 OrderId 回填；兜底用自身 CustomerName / EndCustomer
            migrationBuilder.Sql(@"
UPDATE ols
SET ols.CustomerShortName = LEFT(
        COALESCE(NULLIF(so.CustomerShortName, N''),
                 NULLIF(LEFT(ols.CustomerName, 50), N''),
                 NULLIF(LEFT(ols.EndCustomer, 50), N''),
                 N'未知客户'), 50)
FROM OrderListSummary ols
LEFT JOIN SalesOrder so ON so.Id = ols.OrderId;");

            // 2.3 工单：按订单号回填；兜底用原 EndCustomer（可空）
            migrationBuilder.Sql(@"
UPDATE wo
SET wo.CustomerShortName = LEFT(
        COALESCE(NULLIF(so.CustomerShortName, N''),
                 NULLIF(LEFT(wo.EndCustomer, 50), N'')), 50)
FROM [WorkOrder] wo
LEFT JOIN SalesOrder so ON so.OrderNumber = wo.SalesOrderNo;");

            // 2.4 工单列表读模型：沿 WorkOrderId 回填；兜底用自身 EndCustomer
            migrationBuilder.Sql(@"
UPDATE wls
SET wls.CustomerShortName = LEFT(
        COALESCE(NULLIF(wo.CustomerShortName, N''),
                 NULLIF(LEFT(wls.EndCustomer, 50), N'')), 50)
FROM WorkOrderListSummary wls
LEFT JOIN [WorkOrder] wo ON wo.Id = wls.WorkOrderId;");

            // 2.5 工单执行读模型（NOT NULL）：沿 WorkOrderId 回填；兜底自身 CustomerName / EndCustomer，最后空串
            migrationBuilder.Sql(@"
UPDATE wes
SET wes.CustomerShortName = LEFT(
        COALESCE(NULLIF(wo.CustomerShortName, N''),
                 NULLIF(LEFT(wes.CustomerName, 50), N''),
                 NULLIF(LEFT(wes.EndCustomer, 50), N''),
                 N''), 50)
FROM WorkOrderExecutionSummary wes
LEFT JOIN [WorkOrder] wo ON wo.Id = wes.WorkOrderId;");

            // 2.6 生产批次：按工单号回填；兜底用原 EndCustomer
            migrationBuilder.Sql(@"
UPDATE pb
SET pb.CustomerShortName = LEFT(
        COALESCE(NULLIF(wo.CustomerShortName, N''),
                 NULLIF(LEFT(pb.EndCustomer, 50), N'')), 50)
FROM ProductionBatch pb
LEFT JOIN [WorkOrder] wo ON wo.WorkOrderNo = pb.WorkOrderNo;");

            // 2.7 质量过程跟踪：按订单号回填；兜底用原 EndCustomer
            migrationBuilder.Sql(@"
UPDATE qpt
SET qpt.CustomerShortName = LEFT(
        COALESCE(NULLIF(so.CustomerShortName, N''),
                 NULLIF(LEFT(qpt.EndCustomer, 50), N'')), 50)
FROM QualityProcessTracking qpt
LEFT JOIN SalesOrder so ON so.OrderNumber = qpt.SalesOrderNo;");

            // ===== 3. 收敛 NOT NULL（销售订单 / 订单列表读模型 / 工单执行读模型） =====
            migrationBuilder.AlterColumn<string>(
                name: "CustomerShortName",
                table: "SalesOrder",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerShortName",
                table: "OrderListSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerShortName",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);

            // ===== 4. 删旧索引与旧列 =====
            migrationBuilder.DropIndex(
                name: "IX_OLS_CustomerName",
                table: "OrderListSummary");

            migrationBuilder.DropColumn(name: "CustomerName", table: "SalesOrder");
            migrationBuilder.DropColumn(name: "EndCustomer", table: "SalesOrder");

            migrationBuilder.DropColumn(name: "CustomerName", table: "OrderListSummary");
            migrationBuilder.DropColumn(name: "EndCustomer", table: "OrderListSummary");

            migrationBuilder.DropColumn(name: "EndCustomer", table: "WorkOrder");

            migrationBuilder.DropColumn(name: "EndCustomer", table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(name: "CustomerName", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "EndCustomer", table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(name: "EndCustomer", table: "ProductionBatch");

            migrationBuilder.DropColumn(name: "EndCustomer", table: "QualityProcessTracking");

            // ===== 5. 重建索引 =====
            migrationBuilder.CreateIndex(
                name: "IX_OLS_CustomerShortName",
                table: "OrderListSummary",
                column: "CustomerShortName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 1. 删新索引
            migrationBuilder.DropIndex(
                name: "IX_OLS_CustomerShortName",
                table: "OrderListSummary");

            // 2. 先加回旧列（可空）
            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                table: "SalesOrder",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "SalesOrder",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                table: "OrderListSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "OrderListSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "WorkOrder",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "WorkOrderListSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerName",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "ProductionBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndCustomer",
                table: "QualityProcessTracking",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            // 3. 回填（简称写回两个旧列）
            migrationBuilder.Sql(@"
UPDATE SalesOrder SET CustomerName = CustomerShortName, EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE OrderListSummary SET CustomerName = CustomerShortName, EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE [WorkOrder] SET EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE WorkOrderListSummary SET EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE WorkOrderExecutionSummary SET CustomerName = CustomerShortName, EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE ProductionBatch SET EndCustomer = CustomerShortName;");
            migrationBuilder.Sql(@"
UPDATE QualityProcessTracking SET EndCustomer = CustomerShortName;");

            // 4. 还原原 NOT NULL 约束
            migrationBuilder.AlterColumn<string>(
                name: "CustomerName",
                table: "SalesOrder",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerName",
                table: "OrderListSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CustomerName",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            // 5. 删新列
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "SalesOrder");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "OrderListSummary");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "WorkOrder");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "WorkOrderListSummary");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "ProductionBatch");
            migrationBuilder.DropColumn(name: "CustomerShortName", table: "QualityProcessTracking");

            // 6. 重建旧索引
            migrationBuilder.CreateIndex(
                name: "IX_OLS_CustomerName",
                table: "OrderListSummary",
                column: "CustomerName");
        }
    }
}
