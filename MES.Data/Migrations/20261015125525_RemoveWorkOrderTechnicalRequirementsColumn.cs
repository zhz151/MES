using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 删除工艺卡打印「工单信息」区块的「技术要求」列配置（原 FieldKey=TechnicalRequirements）。
    /// 背景：生产批次新建/编辑页重构为 5 区块后，该字段（= 要求类型 RequirementType）已归入
    /// 「工单技术要求」区块，工艺卡「工单信息」区块不再承载该列（前端默认列同步删除）。
    /// 纯数据迁移（无 DDL），幂等可重跑。
    /// </summary>
    public partial class RemoveWorkOrderTechnicalRequirementsColumn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [ProcessCardColumnDefinitions]
                WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] = N'TechnicalRequirements';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚：恢复原列配置（默认隐藏，列序 14，对齐 20261014110143 调整后的工单信息行 1 布局）。
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM [ProcessCardColumnDefinitions]
                               WHERE [BlockKey] = N'WorkOrder' AND [FieldKey] = N'TechnicalRequirements')
                BEGIN
                    INSERT INTO [ProcessCardColumnDefinitions]
                        ([BlockKey], [FieldKey], [Label], [Visible], [RowIndex], [ColumnIndex], [ColumnWeight],
                         [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                    VALUES (N'WorkOrder', N'TechnicalRequirements', N'技术要求', 0, 1, 14, 4,
                            SYSDATETIMEOFFSET(), N'migration', SYSDATETIMEOFFSET(), N'migration');
                END
                """);
        }
    }
}
