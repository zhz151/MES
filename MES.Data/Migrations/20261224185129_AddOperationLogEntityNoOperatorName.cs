using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOperationLogEntityNoOperatorName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EntityNo",
                table: "OperationLog",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OperatorName",
                table: "OperationLog",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullName",
                table: "LoginLogs",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OperationLog_CreatedTime",
                table: "OperationLog",
                column: "CreatedTime");

            // 存量 OperationLog：按 CreatedBy（旧数据为用户邮箱/用户名）回填操作人显示名「用户名（姓名）」
            migrationBuilder.Sql(@"
UPDATE ol
SET ol.OperatorName = u.UserName + CASE
        WHEN u.FullName IS NOT NULL AND LTRIM(RTRIM(u.FullName)) <> N'' THEN N'（' + u.FullName + N'）'
        ELSE N''
    END
FROM OperationLog ol
INNER JOIN AspNetUsers u ON (u.UserName = ol.CreatedBy OR u.Email = ol.CreatedBy)
WHERE ol.OperatorName IS NULL;");

            // 存量 OperationLog：按模块回填业务编号
            migrationBuilder.Sql(@"
UPDATE ol SET ol.EntityNo = b.ProductionBatchNo
FROM OperationLog ol INNER JOIN ProductionBatch b ON b.Id = ol.EntityId
WHERE ol.Module = N'Batch' AND ol.EntityNo IS NULL;");

            migrationBuilder.Sql(@"
UPDATE ol SET ol.EntityNo = o.OrderNumber
FROM OperationLog ol INNER JOIN SalesOrder o ON o.Id = ol.EntityId
WHERE ol.Module = N'Order' AND ol.EntityNo IS NULL;");

            migrationBuilder.Sql(@"
UPDATE ol SET ol.EntityNo = w.WorkOrderNo
FROM OperationLog ol INNER JOIN WorkOrder w ON w.Id = ol.EntityId
WHERE ol.Module = N'WorkOrder' AND ol.EntityNo IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OperationLog_CreatedTime",
                table: "OperationLog");

            migrationBuilder.DropColumn(
                name: "EntityNo",
                table: "OperationLog");

            migrationBuilder.DropColumn(
                name: "OperatorName",
                table: "OperationLog");

            migrationBuilder.DropColumn(
                name: "FullName",
                table: "LoginLogs");
        }
    }
}
