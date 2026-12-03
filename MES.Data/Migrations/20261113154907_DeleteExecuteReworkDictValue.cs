using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeleteExecuteReworkDictValue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 「生产返整补足」已随「返整」概念整体删除（原锁备注由四值收敛为三值），
            // 清理字典死项；幂等：行不存在时影响 0 行。
            migrationBuilder.Sql(@"
DELETE FROM DictValueDefinitions
WHERE DictKey = N'RawMaterialLockRemarkKey' AND Value = N'ExecuteRework';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM DictValueDefinitions
               WHERE DictKey = N'RawMaterialLockRemarkKey' AND Value = N'ExecuteRework')
INSERT INTO DictValueDefinitions (DictKey, Value, DisplayName, DisplayOrder, IsEnabled, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES (N'RawMaterialLockRemarkKey', N'ExecuteRework', N'生产返整补足', 2, 1, NULL, SYSDATETIMEOFFSET(), N'System', NULL, NULL);
");
        }
    }
}
