using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AlignProcessCardProcessGroupLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 工艺卡打印「生产模式」块表头对齐页面字段名：基础列「生产模式名称」→「生产模式」，
            // 11 个工段列对齐 StandardWorkDays.SectionName（PMI检验→PMI、油管断→断切…等存量旧名）。
            // 纯数据、幂等：按 BlockKey|FieldKey 精确定位且仅在 Label 仍为旧名时更新，重复执行无副作用；
            // 不触碰用户已自定义的 Label，不改任何模型/列。

            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'生产模式'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'ProcessName' AND [Label] = N'生产模式名称';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'其他变形'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OtherDeformation' AND [Label] = N'其它变形';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'断切'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OilPipeCut' AND [Label] = N'油管断';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'清洁'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'ClothPolish' AND [Label] = N'打布';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'定尺'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'CutToLength' AND [Label] = N'断切';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'外抛'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OuterPolish' AND [Label] = N'外抛光';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'内修'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'InnerGrinding' AND [Label] = N'内修磨';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'修磨'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OuterSpotGrinding' AND [Label] = N'外点磨';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'PMI'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'PMIInspection' AND [Label] = N'PMI检验';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'气压'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'UnderwaterPneumatic' AND [Label] = N'水下气压';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'包装入库'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Packing' AND [Label] = N'包装';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'普通入库'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Warehouse' AND [Label] = N'入库';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'生产模式名称'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'ProcessName' AND [Label] = N'生产模式';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'其它变形'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OtherDeformation' AND [Label] = N'其他变形';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'油管断'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OilPipeCut' AND [Label] = N'断切';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'打布'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'ClothPolish' AND [Label] = N'清洁';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'断切'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'CutToLength' AND [Label] = N'定尺';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'外抛光'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OuterPolish' AND [Label] = N'外抛';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'内修磨'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'InnerGrinding' AND [Label] = N'内修';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'外点磨'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'OuterSpotGrinding' AND [Label] = N'修磨';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'PMI检验'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'PMIInspection' AND [Label] = N'PMI';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'水下气压'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'UnderwaterPneumatic' AND [Label] = N'气压';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'包装'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Packing' AND [Label] = N'包装入库';

                UPDATE [ProcessCardColumnDefinitions] SET [Label] = N'入库'
                WHERE [BlockKey] = N'ProcessGroup' AND [FieldKey] = N'Warehouse' AND [Label] = N'普通入库';
                """);
        }
    }
}
