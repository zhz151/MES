using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class CleanupDisabledSectionProcessCardColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-23：工艺卡格式设置只列「结构-工段」启用工段，清理已停用工段/检验项的存量配置行。
            // 判据：BlockKey = 'ProcessGroup' 且 FieldKey 命中 StandardWorkDays 中 IsEnabled = 0 的工段键
            // （基础字段如 Remark 不属工段键空间，不受影响）。可重复执行。
            migrationBuilder.Sql(@"
DELETE cd
FROM ProcessCardColumnDefinitions cd
INNER JOIN StandardWorkDays s ON s.SectionKey = cd.FieldKey
WHERE cd.BlockKey = N'ProcessGroup' AND s.IsEnabled = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据清理，不可逆：停用工段被重新启用后，其格式列由前端默认列/重新保存恢复。
        }
    }
}
