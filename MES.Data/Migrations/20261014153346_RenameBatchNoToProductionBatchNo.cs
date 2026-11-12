using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameBatchNoToProductionBatchNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "TensileTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_TensileTest_BatchNo",
                table: "TensileTest",
                newName: "IX_TensileTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "QualityProcessTracking",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_QPT_BatchNo",
                table: "QualityProcessTracking",
                newName: "IX_QPT_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "ProductionBatch",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "UK_ProductionBatch_BatchNo",
                table: "ProductionBatch",
                newName: "UK_ProductionBatch_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "ProcessInspection",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_ProcessInspection_BatchNo",
                table: "ProcessInspection",
                newName: "IX_ProcessInspection_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "ProcessGroup",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "PittingCorrosionTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_PittingCorrosionTest_BatchNo",
                table: "PittingCorrosionTest",
                newName: "IX_PittingCorrosionTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "PicklingOutRecord",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "NonconformingFeedback",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_NonconformingFeedback_BatchNo",
                table: "NonconformingFeedback",
                newName: "IX_NonconformingFeedback_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "Ncr",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_Ncr_BatchNo",
                table: "Ncr",
                newName: "IX_Ncr_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "MetallographicTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_MetallographicTest_BatchNo",
                table: "MetallographicTest",
                newName: "IX_MetallographicTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "MaterialReceiveCheck",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_MaterialReceiveCheck_BatchNo",
                table: "MaterialReceiveCheck",
                newName: "IX_MaterialReceiveCheck_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "IntergranularCorrosionTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_IntergranularCorrosionTest_BatchNo",
                table: "IntergranularCorrosionTest",
                newName: "IX_IntergranularCorrosionTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "InspectionPatrol",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_InspectionPatrol_BatchNo",
                table: "InspectionPatrol",
                newName: "IX_InspectionPatrol_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "InProcessReworkPlan",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "InMainWorkOrderPlan",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "HardnessTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_HardnessTest_BatchNo",
                table: "HardnessTest",
                newName: "IX_HardnessTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "GrainSizeTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_GrainSizeTest_BatchNo",
                table: "GrainSizeTest",
                newName: "IX_GrainSizeTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "FlatteningTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FlatteningTest_BatchNo",
                table: "FlatteningTest",
                newName: "IX_FlatteningTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "FlaringTest",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FlaringTest_BatchNo",
                table: "FlaringTest",
                newName: "IX_FlaringTest_ProductionBatchNo");

            migrationBuilder.RenameColumn(
                name: "BatchNo",
                table: "FinalInspection",
                newName: "ProductionBatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FinalInspection_BatchNo",
                table: "FinalInspection",
                newName: "IX_FinalInspection_ProductionBatchNo");

            // 工艺卡打印列布局配置以「属性名」为锚点（BlockKey|FieldKey），属性改名后须同步，
            // 否则该列在配置表失配：Label/显隐退回前端默认值，配置界面还会残留一条永不命中的旧行。
            // 纯数据·幂等；Label 同步改为生产侧新中文名「生产批号」。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [FieldKey] = N'ProductionBatchNo', [Label] = N'生产批号'
                WHERE [BlockKey] = N'BatchInfo' AND [FieldKey] = N'BatchNo';

                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'源生产批号'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'SourceProductionNo';
                """);

            // 工艺卡样式的显示名/备注为纯展示用中文，随生产侧改名同步。
            migrationBuilder.Sql("""
                UPDATE [ProcessCardStyleDefinitions]
                SET [DisplayName] = N'生产批号字号', [Remark] = N'页眉生产批号'
                WHERE [Key] = N'BatchNoFontSize';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [ProcessCardColumnDefinitions]
                SET [FieldKey] = N'BatchNo', [Label] = N'生产编号'
                WHERE [BlockKey] = N'BatchInfo' AND [FieldKey] = N'ProductionBatchNo';

                UPDATE [ProcessCardColumnDefinitions]
                SET [Label] = N'源生产编号'
                WHERE [BlockKey] = N'Warehouse' AND [FieldKey] = N'SourceProductionNo';
                """);

            migrationBuilder.Sql("""
                UPDATE [ProcessCardStyleDefinitions]
                SET [DisplayName] = N'生产编号字号', [Remark] = N'页眉生产编号'
                WHERE [Key] = N'BatchNoFontSize';
                """);

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "TensileTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_TensileTest_ProductionBatchNo",
                table: "TensileTest",
                newName: "IX_TensileTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "QualityProcessTracking",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_QPT_ProductionBatchNo",
                table: "QualityProcessTracking",
                newName: "IX_QPT_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "ProductionBatch",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "UK_ProductionBatch_ProductionBatchNo",
                table: "ProductionBatch",
                newName: "UK_ProductionBatch_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "ProcessInspection",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_ProcessInspection_ProductionBatchNo",
                table: "ProcessInspection",
                newName: "IX_ProcessInspection_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "ProcessGroup",
                newName: "BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "PittingCorrosionTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_PittingCorrosionTest_ProductionBatchNo",
                table: "PittingCorrosionTest",
                newName: "IX_PittingCorrosionTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "PicklingOutRecord",
                newName: "BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "NonconformingFeedback",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_NonconformingFeedback_ProductionBatchNo",
                table: "NonconformingFeedback",
                newName: "IX_NonconformingFeedback_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "Ncr",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_Ncr_ProductionBatchNo",
                table: "Ncr",
                newName: "IX_Ncr_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "MetallographicTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_MetallographicTest_ProductionBatchNo",
                table: "MetallographicTest",
                newName: "IX_MetallographicTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "MaterialReceiveCheck",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_MaterialReceiveCheck_ProductionBatchNo",
                table: "MaterialReceiveCheck",
                newName: "IX_MaterialReceiveCheck_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "IntergranularCorrosionTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_IntergranularCorrosionTest_ProductionBatchNo",
                table: "IntergranularCorrosionTest",
                newName: "IX_IntergranularCorrosionTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "InspectionPatrol",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_InspectionPatrol_ProductionBatchNo",
                table: "InspectionPatrol",
                newName: "IX_InspectionPatrol_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "InProcessReworkPlan",
                newName: "BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "InMainWorkOrderPlan",
                newName: "BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "HardnessTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_HardnessTest_ProductionBatchNo",
                table: "HardnessTest",
                newName: "IX_HardnessTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "GrainSizeTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_GrainSizeTest_ProductionBatchNo",
                table: "GrainSizeTest",
                newName: "IX_GrainSizeTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "FlatteningTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FlatteningTest_ProductionBatchNo",
                table: "FlatteningTest",
                newName: "IX_FlatteningTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "FlaringTest",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FlaringTest_ProductionBatchNo",
                table: "FlaringTest",
                newName: "IX_FlaringTest_BatchNo");

            migrationBuilder.RenameColumn(
                name: "ProductionBatchNo",
                table: "FinalInspection",
                newName: "BatchNo");

            migrationBuilder.RenameIndex(
                name: "IX_FinalInspection_ProductionBatchNo",
                table: "FinalInspection",
                newName: "IX_FinalInspection_BatchNo");
        }
    }
}
