using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 清理历史遗留的未映射列：WorkOrderExecutionSummary.MainNoValidInputOutputRatio / MainNoValidInputStatus。
    /// 这两列在实体、EF 模型、ModelSnapshot、全部历史迁移中均无引用（EF 只对「模型 vs 快照」做差，
    /// 看不见 DB 多出的列，故一直未被发现），属纯死列；真库存量 427 行均有值（NOT NULL + 默认值）。
    /// 本迁移不在模型上产生任何变更，仅发原生 SQL 删除物理列。
    /// ⚠️ 默认约束名由 SQL Server 自动生成（DF__WorkOrder__MainN__…），各库/各环境不同，
    /// 故一律「运行时按列名查约束名再删」，不硬编码约束名。
    /// </summary>
    public partial class DropOrphanMainNoValidInputColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[WorkOrderExecutionSummary]', N'U') IS NOT NULL
BEGIN
    DECLARE @df sysname;

    SELECT @df = dc.name
    FROM sys.default_constraints dc
    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'[WorkOrderExecutionSummary]')
      AND c.name = N'MainNoValidInputOutputRatio';
    IF @df IS NOT NULL
        EXEC(N'ALTER TABLE [WorkOrderExecutionSummary] DROP CONSTRAINT [' + @df + N']');
    IF COL_LENGTH(N'[WorkOrderExecutionSummary]', N'MainNoValidInputOutputRatio') IS NOT NULL
        ALTER TABLE [WorkOrderExecutionSummary] DROP COLUMN [MainNoValidInputOutputRatio];

    SET @df = NULL;
    SELECT @df = dc.name
    FROM sys.default_constraints dc
    JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'[WorkOrderExecutionSummary]')
      AND c.name = N'MainNoValidInputStatus';
    IF @df IS NOT NULL
        EXEC(N'ALTER TABLE [WorkOrderExecutionSummary] DROP CONSTRAINT [' + @df + N']');
    IF COL_LENGTH(N'[WorkOrderExecutionSummary]', N'MainNoValidInputStatus') IS NOT NULL
        ALTER TABLE [WorkOrderExecutionSummary] DROP COLUMN [MainNoValidInputStatus];
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚：按原物理形态（NOT NULL + 默认值）重建两列（仅结构，不还原数据）。
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[WorkOrderExecutionSummary]', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'[WorkOrderExecutionSummary]', N'MainNoValidInputOutputRatio') IS NULL
        ALTER TABLE [WorkOrderExecutionSummary] ADD [MainNoValidInputOutputRatio] decimal(8,2) NOT NULL CONSTRAINT [DF_WorkOrderExecutionSummary_MainNoValidInputOutputRatio] DEFAULT (0.0);

    IF COL_LENGTH(N'[WorkOrderExecutionSummary]', N'MainNoValidInputStatus') IS NULL
        ALTER TABLE [WorkOrderExecutionSummary] ADD [MainNoValidInputStatus] int NOT NULL CONSTRAINT [DF_WorkOrderExecutionSummary_MainNoValidInputStatus] DEFAULT (0);
END");
        }
    }
}
