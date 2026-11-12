using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 把 9 个「检验项」正式并入「生产工段」配置表（StandardWorkDays）：
    /// ① 原「检验」行（SectionKey=Inspection）改名「表检」、标准天数 1.5 → 0.5；
    /// ② 新增 8 行检验项（DisplayOrder 27~34、IsEnabled=1、StandardDays=0.5）。
    /// 纯数据迁移（无 DDL），全幂等，可重复 apply。
    /// 注：DbInitializer 的 8b 回填段只处理 SectionKey 为 null 的存量行，
    /// 真库存量行 SectionKey 已有值 ⇒ 改名必须由本迁移完成。
    /// </summary>
    public partial class MergeInspectionItemsIntoStandardWorkDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- ① 原「检验」行 → 「表检」，标准天数统一 0.5（用户 2026-09-26 拍板：新增 8 行 0.5，现有行 1.5 一并改 0.5）
                UPDATE [StandardWorkDays]
                SET [SectionName] = N'表检',
                    [StandardDays] = 0.5,
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [SectionKey] = N'Inspection'
                  AND ([SectionName] <> N'表检' OR [StandardDays] <> 0.5);

                -- ② 新增 8 行检验项：DisplayOrder 27~34（紧接 Extra2=26），与 SectionDefs.All 顺序逐位对齐
                --    唯一键 (SectionName, PlantGradePrefix)，当前无这些行名 ⇒ 不会撞
                INSERT INTO [StandardWorkDays]
                    ([SectionName], [SectionKey], [DisplayOrder], [IsEnabled], [PlantGradePrefix], [StandardDays], [Remark],
                     [CreatedTime], [CreatedBy], [UpdatedTime], [UpdatedBy])
                SELECT v.SectionName, v.SectionKey, v.DisplayOrder, 1, NULL, 0.5, N'检验项',
                       SYSDATETIMEOFFSET(), N'System', SYSDATETIMEOFFSET(), N'System'
                FROM (VALUES
                    (N'PMI检验',   N'PMIInspection',       27),
                    (N'尺寸',      N'Dimension',           28),
                    (N'内窥',      N'Endoscopy',           29),
                    (N'水压',      N'HydrostaticPressure', 30),
                    (N'水下气压',  N'UnderwaterPneumatic', 31),
                    (N'涡流',      N'EddyCurrent',         32),
                    (N'超声波',    N'Ultrasonic',          33),
                    (N'渗透',      N'PortColoring',        34)
                ) AS v(SectionName, SectionKey, DisplayOrder)
                WHERE NOT EXISTS (
                    SELECT 1 FROM [StandardWorkDays] w WHERE w.[SectionKey] = v.SectionKey
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [StandardWorkDays]
                WHERE [SectionKey] IN (N'PMIInspection', N'Dimension', N'Endoscopy', N'HydrostaticPressure',
                                       N'UnderwaterPneumatic', N'EddyCurrent', N'Ultrasonic', N'PortColoring');

                UPDATE [StandardWorkDays]
                SET [SectionName] = N'检验',
                    [StandardDays] = 1.5,
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [SectionKey] = N'Inspection';
                """);
        }
    }
}
