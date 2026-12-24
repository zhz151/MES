using MES.Core.Constants;
using MES.Data.Entities.Materials;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据导入导出实体注册表
/// </summary>
public static class DataExchangeRegistry
{
    /// <summary>
    /// 系统编码字段的编号规则键映射（属性名 → NumberingRuleConfigs.RuleKey；2026-12-21 起改读独立配置表）
    /// </summary>
    public static readonly Dictionary<string, string> CodeRuleKeyMap = new()
    {
        ["SupplierCode"] = NumberingRuleKeys.Supplier,
        ["CustomerCode"] = NumberingRuleKeys.Customer,
    };

    /// <summary>
    /// 实体注册表：所有支持导入导出的实体
    /// </summary>
    public static readonly Dictionary<string, EntityDef> Registry = new()
    {
        // === 第1批：独立实体（无外部FK依赖） ===
        ["Warehouse"] = new EntityDef("仓库-仓库档案", "仓库-仓库档案", typeof(MES.Data.Entities.Warehouse.Warehouse), 1, "Code", new List<ColumnDef>
        {
            new("仓库编码", "Code"),
            new("仓库名称", "Name"),
            new("显示顺序", "SortOrder", typeof(int)),
            new("是否启用", "IsActive", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["StandardGradeMapping"] = new EntityDef("产品标准-工厂牌号对照", "产品标准-工厂牌号对照", typeof(MES.Data.Entities.StandardRegister.StandardGradeMapping), 1, null, new List<ColumnDef>
        {
            new("标准牌号", "StandardGrade"),
            new("标准牌号类别", "StandardGradeCategory", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade"),
            new("密度(g/cm³)", "Density", typeof(decimal)),
            new("热处理温度", "HeatTreatment", typeof(string), isRequired: false),
            new("建议固溶温度(℃)", "SuggestedSolutionTemp", typeof(decimal), isRequired: false),
            new("特殊材料", "SpecialMaterial", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("特殊说明", "SpecialNote", typeof(string), isRequired: false),
            new("钢性", "SteelProperty", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "StandardGrade", "StandardGradeCategory" }),

        ["CustomerProfile"] = new EntityDef("订单-客户档案", "订单-客户档案", typeof(Data.Entities.Order.CustomerProfile), 1, null, new List<ColumnDef>
        {
            new("客户编码", "CustomerCode", isSystem: true),
            new("客户单位", "CustomerUnit"),
            new("业务员", "Salesman"),
            new("最终用户", "EndCustomer", typeof(string), isRequired: false),
            new("客户简称", "CustomerShortName", typeof(string), isRequired: true),
            new("业务类型", "BusinessType", typeof(Core.Enums.CustomerBusinessType), isEnum: true),
            new("联系人", "ContactPerson", typeof(string), isRequired: false),
            new("联系电话", "ContactPhone", typeof(string), isRequired: false),
            new("地址", "Address", typeof(string), isRequired: false),
            new("状态", "Status", typeof(Core.Enums.CustomerStatus), isEnum: true),
            new("备注", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "Salesman", "CustomerShortName", "BusinessType" }),

        ["SupplierProfile"] = new EntityDef("物料-供应商档案", "物料-供应商档案", typeof(Data.Entities.Materials.SupplierProfile), 1, "SupplierFullName", new List<ColumnDef>
        {
            new("供应商编码", "SupplierCode", isSystem: true),
            new("供应商简称", "SupplierName", typeof(string), isRequired: true),
            new("供应商全称", "SupplierFullName"),
            new("外购物料", "MaterialCategory", typeof(MES.Core.Enums.MaterialForm), isEnum: true, isRequired: false),
            new("圆棒穿孔", "IsOutsourcePiercing", typeof(bool), isRequired: false),
            new("委外制成品", "IsOutsourceFinished", typeof(bool), isRequired: false),
            new("联系人", "ContactPerson", typeof(string), isRequired: false),
            new("联系电话", "ContactPhone", typeof(string), isRequired: false),
            new("地址", "Address", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("是否启用", "IsActive", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
        }),

        // === 设备台账 ===
        ["Equipment"] = new EntityDef("设备-设备台账", "设备-设备台账", typeof(Data.Entities.Equipment.Equipment), 1, "EquipmentCode", new List<ColumnDef>
        {
            new("设备编号", "EquipmentCode"),
            new("设备名称", "EquipmentShortName", typeof(string), isRequired: false),
            new("设备全称", "EquipmentName"),
            new("型号规格", "ModelNumber", typeof(string), isRequired: false),
            new("技术参数", "TechnicalParams", typeof(string), isRequired: false),
            new("制造商", "Manufacturer", typeof(string), isRequired: false),
            new("安装日期", "InstallationDate", typeof(DateTime?), isRequired: false),
            new("区域车间", "Location", typeof(string), isRequired: false),
            new("关联工段", "RelatedSection", typeof(string), isRequired: false),
            new("关联生产模式", "RelatedProcessKey", typeof(string), isRequired: false),
            new("是否需点检", "NeedInspection", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("点检负责人", "InspectionPerson", typeof(string), isRequired: false),
            new("点检周期(天)", "InspectionCycleDays", typeof(int), isRequired: false),
            new("是否需保养", "NeedMaintenance", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("保养负责人", "MaintPerson", typeof(string), isRequired: false),
            new("保养周期(天)", "MaintCycleDays", typeof(int), isRequired: false),
            new("最近维修日期", "LastRepairDate", typeof(DateTime?), isRequired: false, isSystem: true),
            new("最近点检日期", "LastInspectionDate", typeof(DateTime?), isRequired: false, isSystem: true),
            new("最近保养日期", "LastMaintDate", typeof(DateTime?), isRequired: false, isSystem: true),
            new("生命周期", "LifecycleStatus", typeof(Core.Enums.LifecycleStatus), isEnum: true),
            new("作用类型", "UsageType", typeof(Core.Enums.UsageType), isEnum: true),
            new("运行状态", "RunningStatus", typeof(Core.Enums.RunningStatus), isEnum: true, isSystem: true),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 第2批：依赖客户档案 ===
        ["SalesOrder"] = new EntityDef("订单-销售订单", "订单-销售订单", typeof(Data.Entities.Order.SalesOrder), 2, "OrderNumber", new List<ColumnDef>
        {
            new("订单号", "OrderNumber"),
            new("签订日期", "SignDate", typeof(DateTime)),
            new("状态", "Status", typeof(Core.Enums.SalesOrderStatus), isEnum: true),
            new("客户简称", "CustomerShortName"),
            new("业务员", "Salesman"),
        }),

        // === 设备上下文（依赖设备台账） ===
        ["RepairOrder"] = new EntityDef("设备-维修记录", "设备-维修记录", typeof(Data.Entities.Equipment.RepairOrder), 2, "RepairOrderNo", new List<ColumnDef>
        {
            new("维修单号", "RepairOrderNo", isSystem: true),
            new("设备编号", null!) { IsFkColumn = true, FkEntityKey = "Equipment", FkLookupProperty = "EquipmentCode", FkTargetProperty = "EquipmentId" },
            new("故障描述", "FaultDescription"),
            new("优先级", "Priority", typeof(Core.Enums.RepairPriority), isEnum: true),
            new("维修状态", "RepairStatus", typeof(Core.Enums.RepairOrderStatus), isEnum: true),
            new("报修人", "ReportPerson"),
            new("报修时间", "ReportTime", typeof(DateTime)),
            new("接单人", "AcceptPerson", typeof(string), isRequired: false),
            new("维修开始时间", "RepairStartTime", typeof(DateTime?), isRequired: false),
            new("维修人", "RepairPerson", typeof(string), isRequired: false),
            new("维修结束时间", "RepairEndTime", typeof(DateTime?), isRequired: false),
            new("维修内容", "RepairContent", typeof(string), isRequired: false),
        }),

        ["MaintenanceOrder"] = new EntityDef("设备-保养记录", "设备-保养记录", typeof(Data.Entities.Equipment.MaintenanceOrder), 2, "MaintOrderNo", new List<ColumnDef>
        {
            new("保养单号", "MaintOrderNo", isSystem: true),
            new("设备编号", null!) { IsFkColumn = true, FkEntityKey = "Equipment", FkLookupProperty = "EquipmentCode", FkTargetProperty = "EquipmentId" },
            new("保养日期", "ActualDate", typeof(DateTime?), isRequired: false),
            new("执行人", "Executor", typeof(string), isRequired: false),
            new("执行简述", "ExecutionSummary", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["InspectionRecord"] = new EntityDef("设备-点检记录", "设备-点检记录", typeof(Data.Entities.Equipment.InspectionRecord), 2, "RecordNo", new List<ColumnDef>
        {
            new("点检单号", "RecordNo", isSystem: true),
            new("设备编号", null!) { IsFkColumn = true, FkEntityKey = "Equipment", FkLookupProperty = "EquipmentCode", FkTargetProperty = "EquipmentId" },
            new("点检日期", "ActualDate", typeof(DateTime?), isRequired: false),
            new("点检人", "Inspector", typeof(string), isRequired: false),
            new("执行简述", "ExecutionSummary", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 第3批：依赖销售订单、产品标准、牌号对照 ===
        ["OrderItem"] = new EntityDef("订单-订单项次", "订单-订单项次", typeof(Data.Entities.Order.OrderItem), 3, null, new List<ColumnDef>
        {
            new("订单号", "OrderNumber") { IsFkColumn = true, FkEntityKey = "SalesOrder", FkLookupProperty = "OrderNumber", FkTargetProperty = "SalesOrderId" },
            new("项次号", "Sequence", typeof(int)),
            new("交货日期", "DeliveryDate", typeof(DateTime)),
            new("延期罚款", "DelayPenalty", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("结算方式", "SettlementMethod", typeof(Core.Enums.SettlementMethod), isEnum: true),
            new("物料名称", "PipeManufacturingType", typeof(Core.Enums.PipeManufacturingType), isEnum: true),
            new("产品标准编码", "StandardNo"),
            new("交货状态", "DeliveryState", typeof(Core.Enums.DeliveryState), isEnum: true),
            new("交态附录", "DeliveryStateAppendix", typeof(string), isRequired: false),
            new("标准牌号", "StandardGrade"),
            new("外径(mm)", "OuterDiameter", typeof(decimal)),
            new("壁厚(mm)", "WallThickness", typeof(decimal)),
            new("外径下偏差(mm)", "OuterDiameterNegative", typeof(decimal)),
            new("外径上偏差(mm)", "OuterDiameterPositive", typeof(decimal)),
            new("壁厚下偏差(mm)", "WallThicknessNegative", typeof(decimal)),
            new("壁厚上偏差(mm)", "WallThicknessPositive", typeof(decimal)),
            new("长度状态", "LengthStatus", typeof(Core.Enums.LengthStatus), isEnum: true),
            new("最小长度(mm)", "MinLength", typeof(decimal?), isRequired: false),
            new("最大长度(mm)", "MaxLength", typeof(decimal?), isRequired: false),
            new("支数", "Quantity", typeof(int?), isRequired: false),
            new("米数(m)", "Meters", typeof(decimal?), isRequired: false),
            new("合同重量(kg)", "ContractWeight", typeof(decimal)),
            new("计价单位", "PricingUnit", typeof(Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("单价(元)", "UnitPrice", typeof(decimal?), isRequired: false),
            new("估算总价(元)", "TotalPrice", typeof(decimal?), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            // ↓↓↓ 系统自动计算列（固定排在列尾；**导出与模板一律不带出**——`EntityDef.ExportColumns` 剔除全部系统列，只剩基础字段 + 主键 ID；导入跳过并按同一口径重算覆盖）↓↓↓
            new("规格", "Specification", isSystem: true),
            new("工厂牌号", "PlantGrade", isSystem: true),
            new("密度(g/cm³)", "Density", typeof(decimal), isSystem: true),
            new("理算重量(kg)", "TheoreticalWeight", typeof(decimal), isSystem: true),
            new("壁厚类型", "WallThicknessType", typeof(Core.Enums.WallThicknessType), isEnum: true, isSystem: true),
        }, compositeKeyColumns: new[] { "OrderNumber", "Sequence" }),

        // === 第4批：依赖订单项次 ===
        ["ProductRequirement"] = new EntityDef("订单-技术要求", "订单-技术要求", typeof(Data.Entities.Order.ProductRequirement), 4, null, new List<ColumnDef>
        {
            new("订单号", "OrderNo") { IsFkColumn = true, FkEntityKey = "OrderItem", FkLookupProperty = "Id", FkTargetProperty = "OrderItemId", FkRequiresJoin = true },
            new("项次号", "ItemSequence") { IsFkColumn = true, FkEntityKey = "OrderItem", FkLookupProperty = "Sequence", FkTargetProperty = "OrderItemId", FkRequiresJoin = true },
            new("技术要求类型", "RequirementType", typeof(Core.Enums.RequirementType), isEnum: true),
            new("化学分析(成品)", "ChemicalComposition", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("PMI检验", "PmiInspection", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("表检", "SurfaceInspection", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("内窥", "Endoscopy", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("液压检验", "HydrostaticTest", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("水下气压", "UnderwaterPressure", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("涡流探伤", "EddyCurrent", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("超声波检验", "UltrasonicTest", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("渗透", "PortColoring", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("射线探伤", "RadiographicTest", typeof(Core.Enums.InspectionRequirementStage), isEnum: true),
            new("硬度(洛氏)", "HardnessRockwell", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("硬度(布氏)", "HardnessBrinell", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("硬度(维氏)", "HardnessVickers", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("拉伸(室温)", "TensileRoomTemp", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("拉伸(高温)", "TensileHighTemp", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("焊接接头拉伸", "WeldJointTensile", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("冲击试验", "ImpactTest", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("焊接接头冲击", "WeldJointImpact", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("压扁试验", "FlatteningTest", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("卷边试验", "FlaringTest", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("扩口试验", "ExpandingTest", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("弯曲试验", "BendTest", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("焊接接头弯曲", "WeldJointBend", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("晶粒度", "GrainSize", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("晶间腐蚀", "IntergranularCorrosion", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("点腐蚀", "PittingCorrosion", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("金相检验", "FerriteContent", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("低倍组织", "Macrostructure", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("外径下差", "OuterDiameterNegative", typeof(decimal), isRequired: false),
            new("外径上差", "OuterDiameterPositive", typeof(decimal), isRequired: false),
            new("壁厚下差", "WallThicknessNegative", typeof(decimal), isRequired: false),
            new("壁厚上差", "WallThicknessPositive", typeof(decimal), isRequired: false),
            new("表面质量", "SurfaceQuality", typeof(string), isRequired: false),
            new("长度偏差", "LengthDeviation", typeof(string), isRequired: false),
            new("直线度", "Straightness", typeof(string), isRequired: false),
            new("椭圆度", "Ovality", typeof(string), isRequired: false),
            new("粗糙度", "Roughness", typeof(string), isRequired: false),
            new("管帽", "PipeCap", typeof(string), isRequired: false),
            new("喷印内容", "PrintingContent", typeof(string), isRequired: false),
            new("色标要求", "ColorMarkRequirement", typeof(string), isRequired: false),
            new("其他要求", "OtherRequirement", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "OrderNo", "ItemSequence" }),

        // === 第5批：工单（字符串引用订单，无FK约束） ===
        ["WorkOrder"] = new EntityDef("工单-工单", "工单-工单", typeof(Data.Entities.WorkOrder.WorkOrder), 5, "WorkOrderNo", new List<ColumnDef>
        {
            new("工单号", "WorkOrderNo"),
            new("订单号", "SalesOrderNo"),
            new("状态", "Status", typeof(Core.Enums.WorkOrderStatus), isEnum: true),
            new("签订日期", "SignDate", typeof(DateTime)),
            new("业务员", "Salesman"),
            new("客户简称", "CustomerShortName", typeof(string), isRequired: false),
            new("交货日期", "DeliveryDate", typeof(DateTime)),
            new("延期罚款", "DelayPenalty", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("物料名称", "PipeManufacturingType", typeof(Core.Enums.PipeManufacturingType), isEnum: true),
            new("结算方式", "SettlementMethod", typeof(Core.Enums.SettlementMethod), isEnum: true),
            new("产品标准编码", "StandardCode"),
            new("交货状态", "DeliveryState", typeof(Core.Enums.DeliveryState), isEnum: true),
            new("交态附录", "DeliveryStateAppendix", typeof(string), isRequired: false),
            new("标准牌号", "StandardGrade", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade"),
            new("规格", "Specification"),
            new("外径下偏差(mm)", "OuterDiameterNegative", typeof(decimal)),
            new("外径上偏差(mm)", "OuterDiameterPositive", typeof(decimal)),
            new("壁厚下偏差(mm)", "WallThicknessNegative", typeof(decimal)),
            new("壁厚上偏差(mm)", "WallThicknessPositive", typeof(decimal)),
            new("壁厚类型", "WallThicknessType", typeof(Core.Enums.WallThicknessType), isEnum: true, isSystem: true),
            new("长度状态", "LengthStatus", typeof(Core.Enums.LengthStatus), isEnum: true),
            new("最小长度(mm)", "MinLength", typeof(decimal?), isRequired: false),
            new("最大长度(mm)", "MaxLength", typeof(decimal?), isRequired: false),
            new("总支数", "TotalQuantity", typeof(int)),
            new("总米数(m)", "TotalMeters", typeof(decimal)),
            new("总重量(kg)", "TotalWeight", typeof(decimal)),
            new("技术要求", "TechnicalRequirements", typeof(Core.Enums.RequirementType), isEnum: true),
            new("总项次数", "TotalItemCount", typeof(int), isSystem: true),
            new("明细", "ItemDetails", typeof(string), isRequired: false, isSystem: true),
            new("关联项次(项次号)", "OrderItemIds", typeof(string), isRequired: false),
        }),

        // === 第5批：工单-需求调整（依赖工单） ===
        ["OrderDemandAdjustment"] = new EntityDef("工单-需求调整", "工单-需求调整",
            typeof(MES.Data.Entities.WorkOrder.OrderDemandAdjustment), 5, null, new List<ColumnDef>
        {
            new("工单号", null!) { IsFkColumn = true, FkEntityKey = "WorkOrder", FkLookupProperty = "WorkOrderNo", FkTargetProperty = "WorkOrderId" },
            new("催单", "IsUrging", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("分批交货", "IsBatchDelivery", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("暂停", "IsPaused", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("调整备注", "AdjustmentRemark", typeof(string), isRequired: false),
        }),

        // === 第7批：采购订单、委外订单、生产批次（依赖供应商/工单） ===
        ["ProductionBatch"] = new EntityDef("生产执行-生产批次", "生产执行-生产批次", typeof(MES.Data.Entities.Batch.ProductionBatch), 7, "ProductionBatchNo", new List<ColumnDef>
        {
            new("生产批号", "ProductionBatchNo"),
            new("状态", "Status", typeof(MES.Core.Enums.BatchStatus), isEnum: true),
            new("挂牌号", "TagNo", typeof(string), isRequired: false),
            new("生产类型", "ProductionType", typeof(MES.Core.Enums.ProductionType), isEnum: true, isRequired: false),
            new("制造物品", "ManufacturingItem", typeof(MES.Core.Enums.OrderMatch), isEnum: true),
            new("制成倍数", "ProductionRatio", typeof(int), isRequired: false),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注2", "Remark2", typeof(string), isRequired: false),
            new("备注3", "Remark3", typeof(string), isRequired: false),
            new("截止执行日", "CurrentExecDate", typeof(DateTime?), isRequired: false),
            new("当前生产模式", "CurrentGroupName", typeof(string), isRequired: false),
            new("当前工段", "CurrentSectionName", typeof(string), isRequired: false),
            new("当前设备", "CurrentEquipmentName", typeof(string), isRequired: false),
            new("当前委外", "CurrentOutsource", typeof(string), isRequired: false),
            new("当前规格", "CurrentSpec", typeof(string), isRequired: false),
            new("下一工段", "NextSectionName", typeof(string), isRequired: false),
            new("对应规格", "CorrespondingSpec", typeof(string), isRequired: false),
            new("下一生产模式", "NextProcess", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            // 工单冗余字段
            new("工单号", "WorkOrderNo"),
            new("加工单号", "ProcessingOrderNo", typeof(string), isRequired: false),
            // 「非工单」批次无订单来源，以下订单快照字段允许为空
            new("订单号", "SalesOrderNo", typeof(string), isRequired: false),
            new("签订日期", "SignDate", typeof(DateTime)),
            new("业务员", "Salesman", typeof(string), isRequired: false),
            new("客户简称", "CustomerShortName", typeof(string), isRequired: false),
            new("交货日期", "DeliveryDate", typeof(DateTime)),
            new("延期罚款", "DelayPenalty", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("物料名称", "MaterialName", typeof(MES.Core.Enums.PipeManufacturingType), isEnum: true),
            new("结算方式", "SettlementMethod", typeof(MES.Core.Enums.SettlementMethod), isEnum: true, isRequired: false),
            new("标准编码", "StandardCode", typeof(string), isRequired: false),
            new("交货状态", "DeliveryState", typeof(MES.Core.Enums.DeliveryState), isEnum: true),
            new("交态附录", "DeliveryStateAppendix", typeof(string), isRequired: false),
            new("制造状态", "ManufacturingStatus", typeof(MES.Core.Enums.DeliveryState), isEnum: true, isRequired: false),
            new("制态附录", "ManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade"),
            new("规格", "Specification"),
            new("外径下偏差(mm)", "OuterDiameterNegative", typeof(decimal)),
            new("外径上偏差(mm)", "OuterDiameterPositive", typeof(decimal)),
            new("壁厚下偏差(mm)", "WallThicknessNegative", typeof(decimal)),
            new("壁厚上偏差(mm)", "WallThicknessPositive", typeof(decimal)),
            new("长度状态", "LengthStatus", typeof(MES.Core.Enums.LengthStatus), isEnum: true, isRequired: false),
            new("最小长度(mm)", "MinLength", typeof(decimal?), isRequired: false),
            new("最大长度(mm)", "MaxLength", typeof(decimal?), isRequired: false),
            new("总支数", "TotalQuantity", typeof(int)),
            new("总米数(m)", "TotalMeters", typeof(decimal)),
            new("总重量(kg)", "TotalWeight", typeof(decimal)),
            new("总项次数", "TotalItemCount", typeof(int)),
            new("明细", "ItemDetails", typeof(string), isRequired: false),
            new("技术要求", "TechnicalRequirements", typeof(MES.Core.Enums.RequirementType), isEnum: true, isRequired: false),
            // 技术要求快照（开卡时从订单技术要求复制）
            new("PMI检验", "PmiInspection", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("表检要求", "SurfaceInspection", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("内窥", "Endoscopy", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("液压检验", "HydrostaticTest", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("水下气压", "UnderwaterPressure", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("涡流探伤", "EddyCurrent", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("超声波检验", "UltrasonicTest", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("渗透", "PortColoring", typeof(MES.Core.Enums.InspectionRequirementStage), isEnum: true, isRequired: false),
            new("表面质量", "SurfaceQuality", typeof(string), isRequired: false),
            new("长度偏差", "LengthDeviation", typeof(string), isRequired: false),
            new("直线度", "Straightness", typeof(string), isRequired: false),
            new("椭圆度", "Ovality", typeof(string), isRequired: false),
            new("粗糙度", "Roughness", typeof(string), isRequired: false),
            new("管帽", "PipeCap", typeof(string), isRequired: false),
            new("喷印内容", "PrintingContent", typeof(string), isRequired: false),
            new("色标要求", "ColorMarkRequirement", typeof(string), isRequired: false),
            new("其他要求", "OtherRequirement", typeof(string), isRequired: false),
            // 仓库冗余字段
            new("来源入库号", "SourceInventoryBatchNo", typeof(string), isRequired: false),
            new("原料类型", "SourceMaterialType", typeof(MES.Core.Enums.MaterialForm), isEnum: true, isRequired: false),
            new("来料单位", "SourceName", typeof(string), isRequired: false),
            new("炉号", "SourceHeatNo", typeof(string), isRequired: false),
            new("来源工厂牌号", "SourcePlantGrade", typeof(string), isRequired: false),
            new("来源名义规格", "SourceSpecification", typeof(string), isRequired: false),
            new("来源长度状态", "SourceLengthStatus", typeof(MES.Core.Enums.LengthStatus), isEnum: true, isRequired: false),
            new("单支重(kg)", "SourceUnitWeight", typeof(decimal?), isRequired: false),
            new("领料支数", "InputQuantity", typeof(int?), isRequired: false),
            new("领料重量(kg)", "InputWeight", typeof(decimal?), isRequired: false),
            new("投料类型", "InputType", typeof(Core.Enums.BatchInputType), isEnum: true, isRequired: false),
            new("源生产批号", "SourceProductionNo", typeof(string), isRequired: false),
            new("投料备注", "SourceRemark", typeof(string), isRequired: false),
            // 2026-11-11：有效投料锁死等于领料量 → 系统字段，导入不可改
            new("现有效支数", "CurrentValidQty", typeof(int?), isRequired: false, isSystem: true),
            new("现有效重量(kg)", "CurrentValidWeight", typeof(int?), isRequired: false, isSystem: true),
            // 系统跟踪字段
            new("当前工段完工", "CurrentSectionCompleted", typeof(bool?), isRequired: false, isSystem: true),
            new("剩余工量(天)", "RemainingWorkDays", typeof(int), isSystem: true),
            new("全工量(天)", "TotalWorkDays", typeof(int), isSystem: true),
            // 投料理论成品（系统派生，仅导出不导入）
            new("投料理论成品支", "TheoreticalOutputQty", typeof(int?), isRequired: false, isSystem: true),
            new("投料预损成支", "PreLossOutputQty", typeof(int?), isRequired: false, isSystem: true),
            new("投料理论成品重", "TheoreticalOutputWeight", typeof(int?), isRequired: false, isSystem: true),
            new("投料理论单支重", "TheoreticalUnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            new("产品单支量(kg/支)", "ProductUnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            // 实时理论成品（系统派生，仅导出不导入）
            new("实时理论成品支", "RealtimeTheoreticalOutputQty", typeof(int?), isRequired: false, isSystem: true),
            new("实时预损成支", "RealtimePreLossOutputQty", typeof(int?), isRequired: false, isSystem: true),
            new("实时理论成品重", "RealtimeTheoreticalOutputWeight", typeof(int?), isRequired: false, isSystem: true),
            // 实时理论次成 + 支数均衡（系统派生，仅导出不导入）
            new("实时理论次成支", "RealtimeTheoreticalDefectQty", typeof(int?), isRequired: false, isSystem: true),
            new("实时理论次成重", "RealtimeTheoreticalDefectWeight", typeof(int?), isRequired: false, isSystem: true),
            new("支数均衡", "QuantityBalance", typeof(MES.Core.Enums.BatchQuantityBalanceStatus?), isEnum: true, isRequired: false, isSystem: true),
            // 定尺跟踪（系统派生，仅导出不导入）
            new("定尺需求", "CutRequirement", typeof(bool), isRequired: false, isSystem: true),
            new("定尺执行", "CutExecution", typeof(bool?), isRequired: false, isSystem: true),
            new("过程检次成支", "ProcessInspectionDefectQty", typeof(int?), isRequired: false, isSystem: true),
            new("定尺支数", "CutQuantity", typeof(int?), isRequired: false, isSystem: true),
            // 2026-11-12：余料未切量（定尺记录文本聚合，系统派生，仅导出不导入）
            new("余料未切量", "UncutRemainderRemark", typeof(string), isRequired: false, isSystem: true),
            new("定尺存疑", "CutDoubt", typeof(CutDoubtType?), isEnum: true, isRequired: false, isSystem: true),
        }),

        ["PurchaseOrder"] = new EntityDef("物料-采购订单", "物料-采购订单", typeof(MES.Data.Entities.Materials.PurchaseOrder), 7, "OrderNo", new List<ColumnDef>
        {
            new("采购单号", "OrderNo"),
            new("供应商", null!) { IsFkColumn = true, FkEntityKey = "SupplierProfile", FkLookupProperty = "MatchName", FkTargetProperty = "SupplierId" },
            new("下单日期", "OrderDate", typeof(DateTime)),
            new("状态", "Status", typeof(MES.Core.Enums.PurchaseOrderStatus), isEnum: true),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("物料分类", "MaterialCategory", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("工厂牌号", "PlantGrade"),
            new("名义规格", "Specification"),
            new("单支重量(kg)", "UnitWeight", typeof(decimal?), isRequired: false),
            new("采购支数", "Quantity", typeof(int?), isRequired: false),
            new("采购重量(kg)", "Weight", typeof(decimal)),
            new("投料制成倍", "InputMultiple", typeof(int?), isRequired: false),
            new("要求到货日期", "RequiredDate", typeof(DateTime)),
            new("计价单位", "PricingUnit", typeof(MES.Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("单价", "UnitPrice", typeof(decimal?), isRequired: false),
            new("总金额", "TotalAmount", typeof(decimal?), isRequired: false),
            new("来源工单号", "SourceWorkOrderNo", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            // Service 维护字段
            new("最后到货日期", "LastArrivalDate", typeof(DateTime?), isRequired: false, isSystem: true),
            new("已到货支数", "ReceivedQuantity", typeof(int), isSystem: true),
            new("已到货重量(kg)", "ReceivedWeight", typeof(decimal), isSystem: true),
        }),

        ["SubcontractOrder"] = new EntityDef("物料-委外订单", "物料-委外订单", typeof(MES.Data.Entities.Materials.SubcontractOrder), 7, "OrderNo", new List<ColumnDef>
        {
            new("委外单号", "OrderNo"),
            new("供应商", null!) { IsFkColumn = true, FkEntityKey = "SupplierProfile", FkLookupProperty = "MatchName", FkTargetProperty = "SupplierId" },
            new("下单日期", "OrderDate", typeof(DateTime)),
            new("加工类型", "ProcessType"),
            new("状态", "Status", typeof(MES.Core.Enums.SubcontractOrderStatus), isEnum: true),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("发出物料分类", "OutMaterialCategory", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("发出钢种", "OutPlantGrade"),
            new("发出规格", "OutSpecification"),
            new("发出支数", "OutQuantity", typeof(int)),
            new("发出重量(kg)", "OutWeight", typeof(decimal)),
            new("收回截止日期", "ReturnDeadline", typeof(DateTime?), isRequired: false),
            new("要求回收率(%)", "RequiredRecoveryRate", typeof(decimal)),
            new("备注", "Remark", typeof(string), isRequired: false),
            // Service 维护字段
            new("已收回支数", "InQuantity", typeof(int?), isRequired: false, isSystem: true),
            new("已收回重量(kg)", "InWeight", typeof(decimal?), isRequired: false, isSystem: true),
        }),

        ["SubcontractFinishedOrder"] = new EntityDef("物料-委外制成品单", "物料-委外制成品单", typeof(MES.Data.Entities.Materials.SubcontractFinishedOrder), 7, "OrderNo", new List<ColumnDef>
        {
            new("委外单号", "OrderNo"),
            new("委外单位", null!) { IsFkColumn = true, FkEntityKey = "SupplierProfile", FkLookupProperty = "MatchName", FkTargetProperty = "SupplierId" },
            new("下单日期", "OrderDate", typeof(DateTime)),
            new("关联工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("发出形态", "OutMaterialForm", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("工厂牌号", "OutPlantGrade", typeof(string), isRequired: false),
            new("发出规格", "OutSpecification"),
            new("发出制造状态", "OutManufacturingStatus", typeof(MES.Core.Enums.DeliveryState?), isEnum: true, isRequired: false),
            new("发出制态附录", "OutManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("计划发出支数", "OutQuantity", typeof(int)),
            new("计划发出重量(kg)", "OutWeight", typeof(decimal)),
            new("计价单位", "PricingUnit", typeof(MES.Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("单价", "UnitPrice", typeof(decimal?), isRequired: false),
            new("加工内容", "ProcessContent", typeof(string), isRequired: false),
            new("回收目标规格", "TargetSpecification", typeof(string), isRequired: false),
            new("回收制造状态", "TargetManufacturingStatus", typeof(MES.Core.Enums.DeliveryState?), isEnum: true, isRequired: false),
            new("回收制态附录", "TargetManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("目标成品支数", "TargetQuantity", typeof(int), isRequired: true),
            new("目标成品重(kg)", "TargetWeight", typeof(decimal), isRequired: true),
            new("要求回收率(%)", "RequiredRecoveryRate", typeof(decimal)),
            new("要求回收日期", "RequireRecoveryDate", typeof(DateTime?), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            // Service 维护字段（完成判定按净回收重量；实发/已回收均为查询期聚合，不参与导入导出）
            new("状态", "Status", typeof(MES.Core.Enums.SubcontractOrderStatus), isEnum: true, isSystem: true),
        }),

        ["SubcontractReturnItem"] = new EntityDef("物料-委外子项", "物料-委外子项", typeof(MES.Data.Entities.Materials.SubcontractReturnItem), 7, null, new List<ColumnDef>
        {
            new("委外单号", "OrderNo") { IsFkColumn = true, FkEntityKey = "SubcontractOrder", FkLookupProperty = "OrderNo", FkTargetProperty = "SubcontractOrderId" },
            new("行号", "Sequence", typeof(int)),
            new("物料分类", "MaterialCategory", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("加工规格", "ProcessSpecification"),
            new("单重(kg)", "UnitWeight", typeof(decimal?), isRequired: false),
            new("需求支数", "RequiredQuantity", typeof(int?), isRequired: false),
            new("需求重量(kg)", "RequiredWeight", typeof(decimal?), isRequired: false),
            new("投料制成倍", "InputMultiple", typeof(int?), isRequired: false),
            new("状态备注", "ProcessStatusRemark", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("计价单位", "PricingUnit", typeof(MES.Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("加工单价", "ProcessUnitPrice", typeof(decimal?), isRequired: false),
            new("估算总价", "ProcessTotalAmount", typeof(decimal?), isRequired: false),
            new("来源工单号", "SourceWorkOrderNo", typeof(string), isRequired: false),
            // 回收执行数据（系统回写）
            new("回收支数", "ReturnedQuantity", typeof(int), isSystem: true),
            new("回收重量(kg)", "ReturnedWeight", typeof(decimal), isSystem: true),
            new("加工状态", "ProcessStatus", typeof(MES.Core.Enums.SubcontractOrderStatus), isEnum: true, isSystem: true),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
        }, compositeKeyColumns: new[] { "OrderNo", "Sequence" }),

        // === 第8批：生产模式（依赖生产批次）、仓库出入库 ===
        ["ProcessGroup"] = new EntityDef("生产执行-生产模式", "生产执行-生产模式", typeof(MES.Data.Entities.Batch.ProcessGroup), 8, null, new List<ColumnDef>
        {
            new("所属生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("组内序号", "SequenceNumber", typeof(int)),
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("外径公差", "OuterDiameterTolerance", typeof(string), isRequired: false),
            new("壁厚公差", "WallThicknessTolerance", typeof(string), isRequired: false),
            new("制造长度", "ManufacturingLength", typeof(string), isRequired: false),
            new("断切倍率", "CuttingTreatment", typeof(decimal?), isRequired: false),
            new("内模规", "InnerDieSpec", typeof(string), isRequired: false),
            new("热处理温度", "HeatTreatmentTemp", typeof(string), isRequired: false),
            new("保温时长", "HeatTreatmentSoak", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new(SectionDefs.ColdRolling, "ColdRolling", typeof(int?), isRequired: false),
            new(SectionDefs.OilPipeCut, "OilPipeCut", typeof(int?), isRequired: false),
            new(SectionDefs.Degrease, "Degrease", typeof(int?), isRequired: false),
            new(SectionDefs.EmulsionWash, "EmulsionWash", typeof(int?), isRequired: false),
            new(SectionDefs.UltrasonicWash, "UltrasonicWash", typeof(int?), isRequired: false),
            new(SectionDefs.ClothPolish, "ClothPolish", typeof(int?), isRequired: false),
            new(SectionDefs.BrightAnnealing, "BrightAnnealing", typeof(int?), isRequired: false),
            new(SectionDefs.Solution, "Solution", typeof(int?), isRequired: false),
            new(SectionDefs.Straighten, "Straighten", typeof(int?), isRequired: false),
            new(SectionDefs.CutToLength, "CutToLength", typeof(int?), isRequired: false),
            new(SectionDefs.ThicknessMeasure, "ThicknessMeasure", typeof(int?), isRequired: false),
            new(SectionDefs.Pickle, "Pickle", typeof(int?), isRequired: false),
            new(SectionDefs.OuterPolish, "OuterPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerPolish, "InnerPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerGrinding, "InnerGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.OuterSpotGrinding, "OuterSpotGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.SandBlasting, "SandBlasting", typeof(int?), isRequired: false),
            new(SectionDefs.ShotBlasting, "ShotBlasting", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel(InspectionItemDefs.VisualInspectionFieldKey), "Inspection", typeof(int?), isRequired: false),
            new(SectionDefs.WeldingHead, "WeldingHead", typeof(int?), isRequired: false),
            new(SectionDefs.Welding, "Welding", typeof(int?), isRequired: false),
            new(SectionDefs.Lubrication, "Lubrication", typeof(int?), isRequired: false),
            new(SectionDefs.Packing, "Packing", typeof(int?), isRequired: false),
            new(SectionDefs.Warehouse, "Warehouse", typeof(int?), isRequired: false),
            new(SectionDefs.Extra1, "Extra1", typeof(int?), isRequired: false),
            new(SectionDefs.Extra2, "Extra2", typeof(int?), isRequired: false),
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            new(SectionDefs.ColdDraw, "ColdDraw", typeof(int?), isRequired: false),
            new(SectionDefs.EndCutting, "EndCutting", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare1, "InspectionSpare1", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare2, "InspectionSpare2", typeof(int?), isRequired: false),
            new(SectionDefs.Chamfering, "Chamfering", typeof(int?), isRequired: false),
            new(SectionDefs.OtherDeformation, "OtherDeformation", typeof(int?), isRequired: false),
            // 检验项执行顺序（与生产工段共用同一序号空间，空=本生产模式不做该项；「表检」由上方 Inspection 承载）
            new(InspectionItemDefs.GetFieldLabel("PMIInspection"), "PMIInspection", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Endoscopy"), "Endoscopy", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("HydrostaticPressure"), "HydrostaticPressure", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("UnderwaterPneumatic"), "UnderwaterPneumatic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("EddyCurrent"), "EddyCurrent", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Ultrasonic"), "Ultrasonic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("PortColoring"), "PortColoring", typeof(int?), isRequired: false),
        }, compositeKeyColumns: new[] { "ProductionBatchNo", "SequenceNumber" }),

        ["ProductionRecord"] = new EntityDef("生产执行-生产记录", "生产执行-生产记录", typeof(MES.Data.Entities.Batch.ProductionRecord), 8, null, new List<ColumnDef>
        {
            new("ID", "Id", typeof(int), isRequired: false, isSystem: true),
            // 2026-11-03：生产批号落为实体列（与 ProductionRecordCutLine / QualityInspectionRecord 对齐），
            // 列改为双列模式——既写业务值 ProductionBatchNo，也按批号反查写入外键 ProductionBatchId
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("挂牌号", "TagNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("制造规格", "ManufacturingSpec"),
            new("工段名称", "SectionName"),
            new("执行序号", "SequenceNumber", typeof(int), isRequired: false),
            new("执行日期", "ExecDate", typeof(DateTime)),
            new("设备名称", "EquipmentName", typeof(string), isRequired: false),
            new("操作人", "Operator", typeof(string), isRequired: false),
            new("班次", "Shift", typeof(MES.Core.Enums.ShiftType), isEnum: true, isRequired: false),
            new("加工支数", "Quantity", typeof(int?), isRequired: false),
            new("加工重量(kg)", "Weight", typeof(decimal?), isRequired: false),
            new("产类", "ProductStatus", typeof(string), isRequired: false),
            // 2026-11-12：余料未切量（仅定尺工段有值；纯标识文本，不参与任何判定）
            new("余料未切量", "UncutRemainderRemark", typeof(string), isRequired: false),
            // 定尺明细（成品切割长度+切后支数+预成切）已下沉子表 ProductionRecordCutLine（2026-10-19）
            // 完工（出缸）信息：去油/酸洗行 1:1 使用（2026-10-18 由原完工记录表并入）
            new("完工日期", "CompletedDate", typeof(DateTime), isRequired: false),
            new("完工操作人", "CompletedOperator", typeof(string), isRequired: false),
            new("完工班次", "CompletedShift", typeof(MES.Core.Enums.ShiftType), isEnum: true, isRequired: false),
            new("完工备注", "CompletedRemark", typeof(string), isRequired: false),
            // 2026-11-03：数据来源两环节各自独立（记录创建/入缸 vs 完工/出缸）
            new("数据来源", "DataSource", typeof(string), isRequired: false),
            new("完工来源", "CompletedDataSource", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["SectionOutsource"] = new EntityDef("生产执行-工段委外", "生产执行-工段委外", typeof(MES.Data.Entities.Batch.SectionOutsource), 8, null, new List<ColumnDef>
        {
            // 2026-11-17：生产批号落为实体列，列改为双列模式——既写业务值 ProductionBatchNo，也按批号反查写入外键 ProductionBatchId
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("挂牌号", "TagNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("起始生产模式名称", "ProcessName"),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("委外规格", "OutsourceSpec", typeof(string), isRequired: false),
            new("制造规格", "ManufacturingSpec"),
            new("起始工段", "SectionName"),
            new("起始执行序号", "SequenceNumber", typeof(int), isRequired: false),
            // 多工段区间（2026-11-20）：截止生产模式/工段/执行序号；留空按单工段处理（截止 = 起始）
            new("截止生产模式名称", "EndProcessName", typeof(string), isRequired: false),
            new("截止工段", "EndSectionName", typeof(string), isRequired: false),
            new("截止执行序号", "EndSequenceNumber", typeof(int), isRequired: false),
            new("委外单位", "OutsourceVendor"),
            new("发出日期", "SendOutDate", typeof(DateTime)),
            new("发出人", "OperatorName", typeof(string), isRequired: false),
            new("发出支数", "SendQuantity", typeof(int?), isRequired: false),
            new("发出重量(kg)", "SendWeight", typeof(decimal?)),
            new("要求收回日期", "ExpectedReturnDate", typeof(DateTime?), isRequired: false),
            new("是否紧急", "IsUrgent", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("是否厂内", "IsInternal", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("产类", "ProductStatus", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("状态", "Status", typeof(MES.Core.Enums.SectionOutsourceStatus), isEnum: true),
            // 计价信息（厂内 IsInternal=true 时无价，三字段均为 null）
            new("计价单位", "PricingUnit", typeof(MES.Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("单价", "UnitPrice", typeof(decimal?), isRequired: false),
            new("总金额", "TotalAmount", typeof(decimal?), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        ["OutsourceRecovery"] = new EntityDef("生产执行-委外回收", "生产执行-委外回收", typeof(MES.Data.Entities.Batch.OutsourceRecovery), 8, null, new List<ColumnDef>
        {
            new("生产批号", null!) { IsFkColumn = true, FkEntityKey = "SectionOutsource", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "SectionOutsourceId", FkRequiresJoin = true },
            // 2026-11-20 多工段：起止工段共同定位同批次内的委外记录（同一单位可承接多段不同区间）
            new("起始工段", null!) { IsFkColumn = true, FkEntityKey = "SectionOutsource", FkLookupProperty = "SectionName", FkTargetProperty = "SectionOutsourceId", FkRequiresJoin = true },
            new("截止工段", null!) { IsFkColumn = true, FkEntityKey = "SectionOutsource", FkLookupProperty = "EndSectionName", FkTargetProperty = "SectionOutsourceId", FkRequiresJoin = true },
            new("委外单位", null!) { IsFkColumn = true, FkEntityKey = "SectionOutsource", FkLookupProperty = "OutsourceVendor", FkTargetProperty = "SectionOutsourceId", FkRequiresJoin = true },
            new("回收日期", "RecoveryDate", typeof(DateTime)),
            new("回收支数", "RecoveryQuantity", typeof(int?), isRequired: false),
            new("回收重量(kg)", "RecoveryWeight", typeof(decimal?)),
            new("未加工支数", "UnprocessedQuantity", typeof(int?), isRequired: false),
            new("未加工重量(kg)", "UnprocessedWeight", typeof(decimal?), isRequired: false),
            new("回收人", "OperatorName", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // 2026-11-17：轧拉坯称重（生产批号落为实体列，双列模式；组内序号按「生产批号|组内序号」反查生产模式）
        ["BatchWeighing"] = new EntityDef("生产执行-轧拉坯称重", "生产执行-轧拉坯称重", typeof(MES.Data.Entities.Batch.BatchWeighing), 8, null, new List<ColumnDef>
        {
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("挂牌号", "TagNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("制造规格", "ManufacturingSpec"),
            new("称重生产模式", "WeighProcessName", typeof(string), isRequired: false),
            new("称重规格", "WeighProcessSpec", typeof(string), isRequired: false),
            new("坯料支数", "Quantity", typeof(int)),
            new("坯料重量(kg)", "Weight", typeof(decimal)),
            new("称重日期", "WeighDate", typeof(DateTime)),
            new("称重人", "WeighMan", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // 2026-11-17：定尺切割明细（跨批次平铺；生产批号/生产模式为快照列，工单号/订单号不落库、查询时实时 join 批次）
        ["ProductionRecordCutLine"] = new EntityDef("生产执行-定尺明细", "生产执行-定尺明细", typeof(MES.Data.Entities.Batch.ProductionRecordCutLine), 8, null, new List<ColumnDef>
        {
            new("生产记录ID", null!) { IsFkColumn = true, FkEntityKey = "ProductionRecord", FkLookupProperty = "Id", FkTargetProperty = "ProductionRecordId" },
            new("生产批号", "ProductionBatchNo"),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec"),
            new("切割长度(mm)", "FinishedCutLength", typeof(decimal)),
            new("切后支数", "PostCutQuantity", typeof(int?), isRequired: false),
            new("是否预成切", "IsPreCut", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("行序", "SortOrder", typeof(int), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // 2026-10-18：过程检验 + 成品检验合并为「检验记录」单表；
        // 记录类型由 SectionName 区分（过程检=表检工段键 Inspection，成检=InspectionItem 枚举名），
        // 不再有 InspectionItem 列；人员字段统一为 Inspector。
        ["QualityInspectionRecord"] = new EntityDef("质量-检验记录", "质量-检验记录", typeof(MES.Data.Entities.Quality.QualityInspectionRecord), 8, null,
            new List<ColumnDef>
        {
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("挂牌号", "TagNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("制造规格", "ManufacturingSpec"),
            new("工段名称", "SectionName"),
            new("执行序号", "SequenceNumber", typeof(int), isRequired: false),
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector", typeof(string), isRequired: false),
            new("班次", "Shift", typeof(MES.Core.Enums.ShiftType), isEnum: true, isRequired: false),
            new("产类", "ProductStatus", typeof(string), isRequired: false),
            // 2026-11-13：定尺标记（是/否）；未填默认 false，定尺长度列是否有效由它决定
            new("定尺", "IsFixedLength", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("定尺长度", "FixedLength", typeof(string), isRequired: false),
            new("检验支数", "Quantity", typeof(int?), isRequired: false),
            new("检验重量(kg)", "Weight", typeof(decimal?), isRequired: false),
            new("流转支数", "QualifiedQuantity", typeof(int?), isRequired: false),
            new("让步支数", "ConcessionQuantity", typeof(int?), isRequired: false),
            new("让步说明", "ConcessionDescription", typeof(string), isRequired: false),
            new("严重次品支", "DefectTotalQuantity", typeof(int?), isRequired: false),
            new("次品情况描述", "DefectDescription", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("来料单位", "SourceUnit", typeof(string), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
            new("外径范围", "OuterDiameterRange", typeof(string), isRequired: false),
            new("壁厚范围", "WallThicknessRange", typeof(string), isRequired: false),
            new("压力Mpa", "Pressure", typeof(decimal?), isRequired: false),
            new("保压时间s", "HoldTime", typeof(int?), isRequired: false),
            // 2026-11-01：涡流/超声波探伤 14 项技术参数已迁至「质量-无损检验报告」（NdtInspectionReport）
        }, compositeKeyColumns: new[] { "ProductionBatchNo", "ProcessName", "ManufacturingSpec", "SectionName", "InspectionDate" }),

        // 2026-11-19：成品包装（一条记录 = 一包）；制造物品/炉号/归属工单/长度状态/工厂牌号/名义规格/实际规格/制造状态/制态附录均落库快照
        ["FinishedPackagingRecord"] = new EntityDef("质量-成品包装", "质量-成品包装", typeof(MES.Data.Entities.Quality.FinishedPackagingRecord), 8, "PackagingNo", new List<ColumnDef>
        {
            new("包装编号", "PackagingNo"),
            new("包装日期", "PackagingDate", typeof(DateTime)),
            new("班次", "Shift", typeof(MES.Core.Enums.ShiftType), isEnum: true, isRequired: false),
            new("操作人", "Operator", typeof(string), isRequired: false),
            new("生产批号", "ProductionBatchNo"),
            new("附加批次", "AdditionalBatchNos", typeof(string), isRequired: false),
            new("入库向", "PackagingDestination", typeof(MES.Core.Enums.PackagingDestination), isEnum: true, isRequired: true),
            new("支数", "Quantity", typeof(int?), isRequired: false),
            new("重量(kg)", "Weight", typeof(decimal)),
            new("包装备注", "PackageRemark", typeof(string), isRequired: false),
            new("炉号", "HeatNo", typeof(string), isRequired: false),
            new("归属工单", "WorkOrderNo", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("名义规格", "Specification", typeof(string), isRequired: false),
            new("实际规格", "ActualSpecification", typeof(string), isRequired: false),
            new("制造状态", "ManufacturingStatus", typeof(MES.Core.Enums.DeliveryState), isEnum: true, isRequired: false),
            new("制态附录", "ManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("长度状态", "LengthStatus", typeof(MES.Core.Enums.LengthStatus), isEnum: true, isRequired: false),
            new("米数", "Meters", typeof(decimal?), isRequired: false),
            new("理算重量(kg)", "TheoreticalWeight", typeof(decimal?), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // 2026-11-17：成品包装定尺明细（仅定尺族有值）；包装编号为父表业务键
        ["FinishedPackagingCutLine"] = new EntityDef("质量-成品包装定尺明细", "质量-成品包装定尺明细", typeof(MES.Data.Entities.Quality.FinishedPackagingCutLine), 8, null, new List<ColumnDef>
        {
            new("包装编号", null!) { IsFkColumn = true, FkEntityKey = "FinishedPackagingRecord", FkLookupProperty = "PackagingNo", FkTargetProperty = "FinishedPackagingRecordId" },
            new("行号", "SequenceNumber", typeof(int)),
            new("长度(mm)", "Length", typeof(decimal)),
            new("支数", "Quantity", typeof(int)),
            new("重量(kg)", "Weight", typeof(decimal)),
        }),

        // 2026-11-01：新增「无损检验报告」独立表（涡流/超声波），与理化检测同范式（按生产批号松关联，无外键）
        ["NdtInspectionReport"] = new EntityDef("质量-无损检验报告", "质量-无损检验报告", typeof(MES.Data.Entities.Quality.NdtInspectionReport), 8, null, new List<ColumnDef>
        {
            new("生产批号", "ProductionBatchNo"),
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("检验项目", "InspectionType", typeof(string), isRequired: true),
            new("关联工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("炉号", "FurnaceNo", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("标准牌号", "StandardGrade", typeof(string), isRequired: false),
            new("产品标准", "ProductStandard", typeof(string), isRequired: false),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("产类", "ProductStatus", typeof(string), isRequired: false),
            new("定尺", "IsFixedLength", typeof(bool)),
            new("定尺长度", "FixedLength", typeof(string), isRequired: false),
            new("检验支数", "Quantity", typeof(int?), isRequired: false),
            new("合格支数", "QualifiedQuantity", typeof(int?), isRequired: false),
            new("次品支数", "DefectTotalQuantity", typeof(int?), isRequired: false),
            new("次品情况描述", "DefectDescription", typeof(string), isRequired: false),
            new("资格等级", "QualificationLevel", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("检验等级", "InspectionGrade", typeof(string), isRequired: false),
            new("检验仪器型号", "InstrumentModel", typeof(string), isRequired: false),
            new("检验方式", "NdtMethod", typeof(string), isRequired: false),
            new("标样尺寸", "StandardSampleSize", typeof(string), isRequired: false),
            new("标样人工缺陷", "StandardSampleDefect", typeof(string), isRequired: false),
            new("探头类型", "ProbeType", typeof(string), isRequired: false),
            new("耦合剂", "Couplant", typeof(string), isRequired: false),
            new("检测设备校准频率", "CalibrationFrequency", typeof(string), isRequired: false),
            new("检测频率", "DetectionFrequency", typeof(string), isRequired: false),
            new("检测灵敏度", "DetectionSensitivity", typeof(string), isRequired: false),
            new("检测相位", "DetectionPhase", typeof(string), isRequired: false),
            new("检测速度", "DetectionSpeed", typeof(string), isRequired: false),
        }),

        ["HardnessTest"] = new EntityDef("质量-硬度检验", "质量-硬度检验", typeof(MES.Data.Entities.Quality.HardnessTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("硬度模式", "HardnessMode", typeof(string), isRequired: false),
            new("硬度测定值", "HardnessValue", typeof(string), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["GrainSizeTest"] = new EntityDef("质量-晶粒度检验", "质量-晶粒度检验", typeof(MES.Data.Entities.Quality.GrainSizeTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("晶粒度级别", "GrainSizeGrade", typeof(string), isRequired: false),
            new("晶粒度测定方法", "GrainSizeMethod", typeof(string), isRequired: false),
            new("观察倍数", "Magnification", typeof(string), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["PittingCorrosionTest"] = new EntityDef("质量-点腐蚀检验", "质量-点腐蚀检验", typeof(MES.Data.Entities.Quality.PittingCorrosionTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸(mm)", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("试样研磨粒度", "PolishingGrade", typeof(string), isRequired: false),
            new("试样原始重量mg", "RawWeight", typeof(decimal?), isRequired: false),
            new("浸蚀溶液", "CorrosionSolution", typeof(string), isRequired: false),
            new("浸蚀温度", "CorrosionTemperature", typeof(string), isRequired: false),
            new("浸蚀时间", "CorrosionTime", typeof(string), isRequired: false),
            new("浸蚀后试样重量mg", "FinalWeight", typeof(decimal?), isRequired: false),
            new("腐蚀率g/(m2.h)", "CorrosionRate", typeof(decimal?), isRequired: false),
            new("腐蚀最大孔深mm", "MaxPitDepth", typeof(decimal?), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["IntergranularCorrosionTest"] = new EntityDef("质量-晶间腐蚀检验", "质量-晶间腐蚀检验", typeof(MES.Data.Entities.Quality.IntergranularCorrosionTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("试样敏化温度", "SensitizationTemperature", typeof(string), isRequired: false),
            new("敏化持续时间", "SensitizationDuration", typeof(string), isRequired: false),
            new("浸蚀溶液", "CorrosionSolution", typeof(string), isRequired: false),
            new("浸蚀时间", "CorrosionTime", typeof(string), isRequired: false),
            new("试样弯曲度数", "BendDegree", typeof(string), isRequired: false),
            new("观察放大倍数", "Magnification", typeof(string), isRequired: false),
            new("观察结果", "ObservationResult", typeof(string), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["TensileTest"] = new EntityDef("质量-室温拉伸检验", "质量-室温拉伸检验", typeof(MES.Data.Entities.Quality.TensileTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸(mm)", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("原始标距(mm)", "OriginalGaugeLength", typeof(decimal?), isRequired: false),
            new("断后标距(mm)", "FinalGaugeLength", typeof(decimal?), isRequired: false),
            new("抗拉强度(MPa)", "TensileStrength", typeof(decimal?), isRequired: false),
            new("屈服强度Rp0.2", "YieldStrengthRp02", typeof(decimal?), isRequired: false),
            new("屈服强度Rp1", "YieldStrengthRp1", typeof(decimal?), isRequired: false),
            new("延伸率(%)", "Elongation", typeof(decimal?), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["MetallographicTest"] = new EntityDef("质量-金相检验", "质量-金相检验", typeof(MES.Data.Entities.Quality.MetallographicTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸(mm)", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("浸蚀方式", "EtchingMethod", typeof(string), isRequired: false),
            new("电解电压", "ElectrolyticVoltage", typeof(string), isRequired: false),
            new("电解时间", "ElectrolyticTime", typeof(string), isRequired: false),
            new("检测观察倍数", "Magnification", typeof(string), isRequired: false),
            new("对照测定铁素体含量(%)", "FerriteContent", typeof(decimal?), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["FlatteningTest"] = new EntityDef("质量-压扁检验", "质量-压扁检验", typeof(MES.Data.Entities.Quality.FlatteningTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸(mm)", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("压后平板间距(mm)", "FlatteningGap", typeof(decimal?), isRequired: false),
            new("观察", "Observation", typeof(string), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["FlaringTest"] = new EntityDef("质量-扩口检验", "质量-扩口检验", typeof(MES.Data.Entities.Quality.FlaringTest), 8, null, new List<ColumnDef>
        {
            new("检验日期", "InspectionDate", typeof(DateTime)),
            new("检验员", "Inspector"),
            new("生产批号", "ProductionBatchNo"),
            new("牌号", "Grade"),
            new("规格", "Specification"),
            new("试样编号", "SampleNo", typeof(int?), isRequired: false),
            new("试样尺寸(mm)", "SampleSize", typeof(string), isRequired: false),
            new("检验标准", "InspectionStandard", typeof(string), isRequired: false),
            new("顶心锥度", "MandrelTaper", typeof(string), isRequired: false),
            new("扩后外径(mm)", "FlaredDiameter", typeof(decimal?), isRequired: false),
            new("扩口率(%)", "FlaringRate", typeof(decimal?), isRequired: false),
            new("观察", "Observation", typeof(string), isRequired: false),
            new("判定", "Judgment", typeof(string), isRequired: false),
        }),

        ["ChemicalAnalysis"] = new EntityDef("质量-化学分析", "质量-化学分析", typeof(MES.Data.Entities.Quality.ChemicalAnalysis), 8, null, new List<ColumnDef>
        {
            new("分析日期", "AnalysisDate", typeof(DateTime)),
            new("分析员", "Analyst"),
            new("炉号", "FurnaceNo"),
            new("牌号", "Grade"),
            new("分析次数", "AnalysisCount", typeof(int?), isRequired: false),
            new("分析标准", "AnalysisStandard", typeof(string), isRequired: false),
            new("C%", "C", typeof(decimal?), isRequired: false),
            new("Si%", "Si", typeof(decimal?), isRequired: false),
            new("Mn%", "Mn", typeof(decimal?), isRequired: false),
            new("P%", "P", typeof(decimal?), isRequired: false),
            new("S%", "S", typeof(decimal?), isRequired: false),
            new("Ni%", "Ni", typeof(decimal?), isRequired: false),
            new("Cr%", "Cr", typeof(decimal?), isRequired: false),
            new("Mo%", "Mo", typeof(decimal?), isRequired: false),
            new("Cu%", "Cu", typeof(decimal?), isRequired: false),
            new("N%", "N", typeof(decimal?), isRequired: false),
            new("Nb%", "Nb", typeof(decimal?), isRequired: false),
            new("Ti%", "Ti", typeof(decimal?), isRequired: false),
            new("Fe%", "Fe", typeof(decimal?), isRequired: false),
            new("Al%", "Al", typeof(decimal?), isRequired: false),
            new("W%", "W", typeof(decimal?), isRequired: false),
            new("V%", "V", typeof(decimal?), isRequired: false),
        }),

        // === 去油/酸洗：入缸-出缸 1:1 合并进 ProductionRecord（2026-10-18），原两实体注册已删除 ===

        // 用户管理日志（2026-12-25）：原「其它-操作日志」改前缀「用户管理-」并补全列（时间/业务编号/操作人），同时新增登录日志
        ["OperationLog"] = new EntityDef("用户管理-操作日志", "用户管理-操作日志", typeof(MES.Data.Entities.Infrastructure.OperationLog), 8, null, new List<ColumnDef>
        {
            new("时间", "CreatedTime", typeof(DateTimeOffset)),
            new("模块", "Module"),
            new("操作类型", "OperationType"),
            new("业务编号", "EntityNo", typeof(string), isRequired: false),
            new("操作人", "OperatorName", typeof(string), isRequired: false),
            new("业务主键", "EntityId", typeof(int)),
            new("操作详情", "Detail", typeof(string), isRequired: false),
        }),

        ["LoginLog"] = new EntityDef("用户管理-登录日志", "用户管理-登录日志", typeof(MES.Data.Entities.Auth.LoginLog), 8, null, new List<ColumnDef>
        {
            new("时间", "CreatedTime", typeof(DateTimeOffset)),
            new("登录用户名", "UserName"),
            new("姓名", "FullName", typeof(string), isRequired: false),
            new("用户ID", "UserId", typeof(string), isRequired: false),
            new("是否成功", "Success", typeof(bool)),
            new("失败原因", "FailReason", typeof(string), isRequired: false),
            new("客户端IP", "Ip", typeof(string), isRequired: false),
            new("User-Agent", "UserAgent", typeof(string), isRequired: false),
        }),

        ["InventoryBatch"] = new EntityDef("仓库-库存记录", "仓库-库存记录", typeof(MES.Data.Entities.Warehouse.InventoryBatch), 8, "InventoryBatchNo", new List<ColumnDef>
        {
            new("入库号", "InventoryBatchNo"),
            new("仓库编码", null!) { IsFkColumn = true, FkEntityKey = "Warehouse", FkLookupProperty = "Code", FkTargetProperty = "WarehouseId" },
            // 2026-11-16 阶段 6：物料类型列已删除，改「形态 + 质量等级」二维 + 入库来源字典（表单头变更 → 旧 Excel 模板须重下）
            new("物料形态", "MaterialForm", typeof(MES.Core.Enums.MaterialForm), isEnum: true, isRequired: false),
            new("质量等级", "QualityStatus", typeof(MES.Core.Enums.QualityStatus), isEnum: true, isRequired: false),
            new("工厂牌号", "PlantGrade"),
            new("名义规格", "Specification"),
            new("入库来源", "InboundSource", typeof(string)),
            new("来料单位", "SourceName"),
            new("来源备注", "SourceRemark", typeof(string), isRequired: false),
            new("生产类型", "ProductionType", typeof(string), isRequired: false),
            new("入库日期", "InboundDate", typeof(DateTime)),
            new("炉号", "HeatNo", typeof(string), isRequired: false),
            new("生产批号", "ProductionBatchNo", typeof(string), isRequired: false),
            new("附加生产批号", "AdditionalBatchEntries", typeof(string), isRequired: false),
            new("包装编号", "PackagingNo", typeof(string), isRequired: false),
            new("长度状态", "LengthStatus", typeof(MES.Core.Enums.LengthStatus), isEnum: true, isRequired: false),
            new("最小长度(mm)", "MinLength", typeof(decimal?), isRequired: false),
            new("最大长度(mm)", "MaxLength", typeof(decimal?), isRequired: false),
            new("定尺切割匹配", "CutLengthMatchType", typeof(MES.Core.Enums.CutLengthMatchType), isEnum: true, isRequired: false, isSystem: true),
            new("入库支数", "InitialQuantity", typeof(int)),
            new("入库重量(kg)", "InitialWeight", typeof(decimal)),
            new("理论单支重(kg)", "UnitWeight", typeof(decimal?), isRequired: false),
            new("米数(m)", "Meters", typeof(decimal?), isRequired: false),
            new("当前剩余支数", "RemainingQuantity", typeof(int)),
            new("当前剩余重量(kg)", "RemainingWeight", typeof(decimal)),
            new("当前剩余米数(m)", "RemainingMeters", typeof(decimal?), isRequired: false),
            new("实际规格", "ActualSpecification", typeof(string), isRequired: false),
            new("制造状态", "ManufacturingStatus", typeof(MES.Core.Enums.DeliveryState), isEnum: true, isRequired: false),
            new("制态附录", "ManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("放置区域", "LocationArea", typeof(string), isRequired: false),
            new("放置架号", "LocationRack", typeof(string), isRequired: false),
            new("工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("来源单号", "SourceOrderNo", typeof(string), isRequired: false),
            new("来源序号", "SourceOrderSequence", typeof(int?), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["OutboundRecord"] = new EntityDef("仓库-出库记录", "仓库-出库记录", typeof(MES.Data.Entities.Warehouse.OutboundRecord), 8, null, new List<ColumnDef>
        {
            new("入库号", null!) { IsFkColumn = true, FkEntityKey = "InventoryBatch", FkLookupProperty = "InventoryBatchNo", FkTargetProperty = "InventoryBatchId" },
            new("出库类型", "OutboundType", typeof(MES.Core.Enums.OutboundType), isEnum: true),
            new("入库号(冗余)", "InventoryBatchNo", typeof(string), isRequired: false),
            new("工单号(产/销)", "WorkOrderNo", typeof(string), isRequired: false),
            new("退货-原单号", "ReturnSourceInventoryBatchNo", typeof(string), isRequired: false),
            new("委外-委外单号", "SourceOrderNo", typeof(string), isRequired: false),
            new("目标单位", "TargetCompany", typeof(string), isRequired: false),
            // 免检转出目标仓库（2026-12-05）：仅 ExemptTransferOut 行有值；转入批号由确认入库回写，不参与导入导出
            new("转出-目标仓库", null!) { IsFkColumn = true, FkEntityKey = "Warehouse", FkLookupProperty = "Code", FkTargetProperty = "TargetWarehouseId" },
            new("出库支数", "OutboundQuantity", typeof(int)),
            new("出库重量(kg)", "OutboundWeight", typeof(decimal)),
            new("出库米数(m)", "OutboundMeters", typeof(decimal?), isRequired: false),
            new("出库日期", "OutboundDate", typeof(DateTime)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // 生产批次投料来源明细：无业务键（KeyColumn=null），导入按「生产批号」整批先删后插。
        // ⚠️ 出库日期列不是普通 FK：以「入库号 + 出库日期(yyyy-MM-dd) + 领料支数 + 领料重量」
        //    四元组反查 OutboundRecord.Id（同一入库号可分批多次出库，单靠入库号无法定位）；
        //    OutboundRecord.Id 是 bigint，无法走通用 FK 缓存（内部按 int 强转）。
        ["ProductionBatchInventory"] = new EntityDef("生产执行-投料来源明细", "生产执行-投料来源明细", typeof(MES.Data.Entities.Batch.ProductionBatchInventory), 8, null, new List<ColumnDef>
        {
            new("生产批号", null!) { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            // 留空按实体默认值 Warehouse（仓库投料）处理，故非必填
            new("投料类型", "SourceType", typeof(MES.Core.Enums.BatchInputType), isEnum: true, isRequired: false),
            new("入库号", null!) { IsFkColumn = true, FkEntityKey = "InventoryBatch", FkLookupProperty = "InventoryBatchNo", FkTargetProperty = "InventoryBatchId" },
            new("源生产批号", null!) { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "SourceProductionBatchId" },
            new("出库日期", null!) { IsFkColumn = true, FkEntityKey = "OutboundRecord", FkTargetProperty = "OutboundRecordId", FkRequiresJoin = true },
            new("领料支数", "InputQuantity", typeof(int)),
            new("领料重量(kg)", "InputWeight", typeof(decimal)),
        }),

        // === 第9批：各类计划 ===
        ["PurchaseSemiPlan"] = new EntityDef("工单-荒管采购计划", "工单-荒管采购计划", typeof(PurchaseSemiPlan), 9, null, new List<ColumnDef>
        {
            new("工单号", null!) { IsFkColumn = true, FkEntityKey = "WorkOrder", FkLookupProperty = "WorkOrderNo", FkTargetProperty = "WorkOrderId" },
            new("计划日期", "PlanDate", typeof(DateTime)),
            new("调整成品壁厚(mm)", "AdjustedWallThickness", typeof(decimal)),
            new("成材率(%)", "YieldRate", typeof(decimal)),
            new("投料制成倍", "InputMultiple", typeof(int)),
            new("正品率(%)", "QualifiedRate", typeof(decimal)),
            new("密度(g/cm³)", "Density", typeof(decimal?), isRequired: false, isSystem: true),
            new("成品单重(kg/支)", "UnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            new("原料单重(kg/支)", "RawUnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            new("原料类型", "RawMaterialType", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("工厂牌号", "PlantGrade"),
            new("原料规格", "RawMaterialSpec"),
            new("需求单重kg/支", "RequiredUnitWeight", typeof(decimal?), isRequired: false),
            new("需求支数", "RequiredPieces", typeof(int?), isRequired: false),
            new("需求重量(kg)", "RequiredWeight", typeof(decimal)),
            new("要求到货日期", "RequiredDate", typeof(DateTime), isRequired: true),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("工艺周期", "StandardCycle", typeof(int), isRequired: false),
        }),

        ["PurchaseFinishedPlan"] = new EntityDef("工单-成品采购计划", "工单-成品采购计划", typeof(PurchaseFinishedPlan), 9, null, new List<ColumnDef>
        {
            new("工单号", null!) { IsFkColumn = true, FkEntityKey = "WorkOrder", FkLookupProperty = "WorkOrderNo", FkTargetProperty = "WorkOrderId" },
            new("计划日期", "PlanDate", typeof(DateTime)),
            new("工厂牌号", "PlantGrade"),
            new("规格", "Specification"),
            new("外径负公差(mm)", "OuterDiameterNegative", typeof(decimal)),
            new("外径正公差(mm)", "OuterDiameterPositive", typeof(decimal)),
            new("壁厚负公差(mm)", "WallThicknessNegative", typeof(decimal)),
            new("壁厚正公差(mm)", "WallThicknessPositive", typeof(decimal)),
            new("长度状态", "LengthStatus", typeof(MES.Core.Enums.LengthStatus), isEnum: true),
            new("最小长度(mm)", "MinLength", typeof(decimal?), isRequired: false),
            new("最大长度(mm)", "MaxLength", typeof(decimal?), isRequired: false),
            new("交货状态", "DeliveryState", typeof(MES.Core.Enums.DeliveryState), isEnum: true),
            new("交态附录", "DeliveryStateAppendix", typeof(string), isRequired: false),
            new("采购支数", "RequiredPiece", typeof(int?), isRequired: false),
            new("采购重量(kg)", "RequiredWeight", typeof(decimal)),
            new("投料制成倍", "InputMultiple", typeof(int?), isRequired: false),
            new("要求到货日期", "RequiredDate", typeof(DateTime?), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("工艺周期", "StandardCycle", typeof(int), isRequired: false),
        }),

        // === 独立实体：工厂牌号化学成分 ===
        ["ChemicalComposition"] = new EntityDef("产品标准-工厂牌号化学成分", "产品标准-工厂牌号化学成分", typeof(MES.Data.Entities.StandardRegister.ChemicalComposition), 1, "PlantGrade", new List<ColumnDef>
        {
            new("工厂牌号", "PlantGrade"),
            new("C", "Carbon", typeof(string), isRequired: false),
            new("Si", "Silicon", typeof(string), isRequired: false),
            new("Mn", "Manganese", typeof(string), isRequired: false),
            new("P", "Phosphorus", typeof(string), isRequired: false),
            new("S", "Sulfur", typeof(string), isRequired: false),
            new("Ni", "Nickel", typeof(string), isRequired: false),
            new("Cr", "Chromium", typeof(string), isRequired: false),
            new("Mo", "Molybdenum", typeof(string), isRequired: false),
            new("Cu", "Copper", typeof(string), isRequired: false),
            new("N", "Nitrogen", typeof(string), isRequired: false),
            new("Nb", "Niobium", typeof(string), isRequired: false),
            new("Ti", "Titanium", typeof(string), isRequired: false),
            new("Fe", "Iron", typeof(string), isRequired: false),
            new("Al", "Aluminum", typeof(string), isRequired: false),
            new("W", "Tungsten", typeof(string), isRequired: false),
            new("V", "Vanadium", typeof(string), isRequired: false),
            new("PREN腐蚀当量", "PREN", typeof(string), isRequired: false),
        }),

        // === 独立实体：牌号验证规则 ===
        ["ChemicalValidationRule"] = new EntityDef("产品标准-工厂牌号化分验证规则", "产品标准-工厂牌号化分验证规则", typeof(MES.Data.Entities.StandardRegister.ChemicalValidationRule), 1, "PlantGrade", new List<ColumnDef>
        {
            new("工厂牌号", "PlantGrade"),
            new("C-", "CMin", typeof(string), isRequired: false),
            new("C+", "CMax", typeof(string), isRequired: false),
            new("Si-", "SiMin", typeof(string), isRequired: false),
            new("Si+", "SiMax", typeof(string), isRequired: false),
            new("Mn-", "MnMin", typeof(string), isRequired: false),
            new("Mn+", "MnMax", typeof(string), isRequired: false),
            new("P-", "PMin", typeof(string), isRequired: false),
            new("P+", "PMax", typeof(string), isRequired: false),
            new("S-", "SMin", typeof(string), isRequired: false),
            new("S+", "SMax", typeof(string), isRequired: false),
            new("Ni-", "NiMin", typeof(string), isRequired: false),
            new("Ni+", "NiMax", typeof(string), isRequired: false),
            new("Cr-", "CrMin", typeof(string), isRequired: false),
            new("Cr+", "CrMax", typeof(string), isRequired: false),
            new("Mo-", "MoMin", typeof(string), isRequired: false),
            new("Mo+", "MoMax", typeof(string), isRequired: false),
            new("Cu-", "CuMin", typeof(string), isRequired: false),
            new("Cu+", "CuMax", typeof(string), isRequired: false),
            new("N-", "NMin", typeof(string), isRequired: false),
            new("N+", "NMax", typeof(string), isRequired: false),
            new("Nb-", "NbMin", typeof(string), isRequired: false),
            new("Nb+", "NbMax", typeof(string), isRequired: false),
            new("Ti-", "TiMin", typeof(string), isRequired: false),
            new("Ti+", "TiMax", typeof(string), isRequired: false),
            new("Fe-", "FeMin", typeof(string), isRequired: false),
            new("Fe+", "FeMax", typeof(string), isRequired: false),
            new("Al-", "AlMin", typeof(string), isRequired: false),
            new("Al+", "AlMax", typeof(string), isRequired: false),
            new("W-", "WMin", typeof(string), isRequired: false),
            new("W+", "WMax", typeof(string), isRequired: false),
            new("V-", "VMin", typeof(string), isRequired: false),
            new("V+", "VMax", typeof(string), isRequired: false),
            new("PREN腐蚀当量-", "PRENMin", typeof(string), isRequired: false),
        }),

        // === 独立实体：来料炉号登记 ===
        ["FurnaceRegistration"] = new EntityDef("质量-来料炉号登记", "质量-来料炉号登记", typeof(MES.Data.Entities.Quality.FurnaceRegistration), 1, null, new List<ColumnDef>
        {
            new("来料日期", "IncomingDate", typeof(DateTime)),
            new("原料单位", "RawMaterialUnit"),
            new("原料类型", "RawMaterialType", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("登记牌号", "RegisteredGrade"),
            new("关联工厂牌号", "RelatedPlantGrade", typeof(string), isRequired: false),
            new("炉号", "FurnaceNumber"),
            new("规格", "Specification", typeof(string), isRequired: false),
            new("支数", "Quantity", typeof(int?), isRequired: false),
            new("重量", "Weight", typeof(decimal?), isRequired: false),
            new("C", "Carbon", typeof(decimal?), isRequired: false),
            new("Si", "Silicon", typeof(decimal?), isRequired: false),
            new("Mn", "Manganese", typeof(decimal?), isRequired: false),
            new("P", "Phosphorus", typeof(decimal?), isRequired: false),
            new("S", "Sulfur", typeof(decimal?), isRequired: false),
            new("Ni", "Nickel", typeof(decimal?), isRequired: false),
            new("Cr", "Chromium", typeof(decimal?), isRequired: false),
            new("Mo", "Molybdenum", typeof(decimal?), isRequired: false),
            new("Cu", "Copper", typeof(decimal?), isRequired: false),
            new("N", "Nitrogen", typeof(decimal?), isRequired: false),
            new("Nb", "Niobium", typeof(decimal?), isRequired: false),
            new("Ti", "Titanium", typeof(decimal?), isRequired: false),
            new("Fe", "Iron", typeof(decimal?), isRequired: false),
            new("Al", "Aluminum", typeof(decimal?), isRequired: false),
            new("W", "Tungsten", typeof(decimal?), isRequired: false),
            new("V", "Vanadium", typeof(decimal?), isRequired: false),
            new("PREN腐蚀当量", "PREN", typeof(decimal?), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === NCR 不合格品报告（来源自检反馈单为可空外键）===
        ["Ncr"] = new EntityDef("质量-不合格报告", "质量-不合格报告", typeof(MES.Data.Entities.Quality.Ncr), 1, null, new List<ColumnDef>
        {
            // G1: 问题反馈
            new("来源类型", "SourceType", typeof(string), isRequired: false),
            new("反馈日期", "ReportDate", typeof(DateTime)),
            new("工段", "SectionName", typeof(string), isRequired: false),
            new("反馈人", "Reporter", typeof(string), isRequired: false),
            new("生产批号", "ProductionBatchNo"),
            // 建单时固化快照（存档不随后续批次修改而变）
            new("工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("规格", "Specification", typeof(string), isRequired: false),
            new("次品支数", "DefectiveQuantity", typeof(int?), isRequired: false),
            new("次品重量", "DefectiveWeight", typeof(int?), isRequired: false),
            new("问题描述", "ProblemDescription", typeof(string), isRequired: false),
            new("现场处理", "OnSiteAction", typeof(string), isRequired: false),
            // 来源自检反馈单（闭环溯源：Ncr.NonconformingFeedbackId ↔ NonconformingFeedback.Id）
            new("来源反馈单ID", null!) { IsFkColumn = true, FkEntityKey = "NonconformingFeedback", FkLookupProperty = "Id", FkTargetProperty = "NonconformingFeedbackId" },
            new("来源待处理组键", "SourceGroupKey", typeof(string), isRequired: false),
            // G2: 不合格品处置（处置方式走字典 NcrDisposalKey，多选逗号分隔）
            new("处置方式", "DisposalMethod", typeof(string), isRequired: false),
            new("处置备注", "DisposalRemark", typeof(string), isRequired: false),
            new("处置确认人", "DisposalConfirmer", typeof(string), isRequired: false),
            new("处置完结日期", "DisposalCompleteDate", typeof(DateTime?), isRequired: false),
            // G3: 原因分析
            new("原因分析", "RootCauseAnalysis", typeof(string), isRequired: false),
            new("严重程度", "Severity", typeof(MES.Core.Enums.SeverityLevel?), isEnum: true, isRequired: false),
            new("分析人", "AnalysisConfirmer", typeof(string), isRequired: false),
            new("分析日期", "AnalysisConfirmDate", typeof(DateTime?), isRequired: false),
            // G4: 责任人及处理
            new("责任类别", "ResponsibilityCategory", typeof(string), isRequired: false),
            new("责任单位/工段", "ResponsibleDept", typeof(string), isRequired: false),
            new("责任人", "ResponsiblePerson", typeof(string), isRequired: false),
            new("处理措施", "PersonDisposition", typeof(string), isRequired: false),
            new("责任人确认人", "PersonConfirmer", typeof(string), isRequired: false),
            new("追责完结日期", "PersonCompleteDate", typeof(DateTime?), isRequired: false),
            // G5: 纠正预防措施及结果验证
            new("纠正预防措施", "CorrectiveAction", typeof(string), isRequired: false),
            new("制定人", "ActionPlanner", typeof(string), isRequired: false),
            new("制定日期", "ActionPlanDate", typeof(DateTime?), isRequired: false),
            new("验证人", "ActionVerifier", typeof(string), isRequired: false),
            new("验证日期", "ActionVerifyDate", typeof(DateTime?), isRequired: false),
            new("验证结论", "VerifyResult", typeof(MES.Core.Enums.VerifyResult?), isEnum: true, isRequired: false),
            // 状态
            new("状态", "Status", typeof(MES.Core.Enums.NcrStatus), isEnum: true),
        }),

        ["RoundBarPiercingPlan"] = new EntityDef("工单-圆棒穿孔计划", "工单-圆棒穿孔计划", typeof(MES.Data.Entities.WorkOrder.RoundBarPiercingPlan), 9, null, new List<ColumnDef>
        {
            new("工单号", null!) { IsFkColumn = true, FkEntityKey = "WorkOrder", FkLookupProperty = "WorkOrderNo", FkTargetProperty = "WorkOrderId" },
            new("计划日期", "PlanDate", typeof(DateTime)),
            new("调整成品壁厚(mm)", "AdjustedWallThickness", typeof(decimal)),
            new("成材率(%)", "YieldRate", typeof(decimal)),
            new("投料制成倍", "InputMultiple", typeof(int)),
            new("正品率(%)", "QualifiedRate", typeof(decimal)),
            new("密度(g/cm³)", "Density", typeof(decimal?), isRequired: false, isSystem: true),
            new("成品单重(kg/支)", "UnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            new("原料单重(kg/支)", "RawUnitWeight", typeof(decimal?), isRequired: false, isSystem: true),
            new("原料类型", "RawMaterialType", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("工厂牌号", "PlantGrade"),
            new("圆棒规格", "RoundBarSpec"),
            new("穿孔规格", "PiercingSpec"),
            new("需求单重kg/支", "RequiredUnitWeight", typeof(decimal?), isRequired: false),
            new("需求支数", "RequiredPieces", typeof(int?), isRequired: false),
            new("需求重量(kg)", "RequiredWeight", typeof(decimal)),
            new("要求到货日期", "RequiredDate", typeof(DateTime), isRequired: true),
            new("备注", "Remark", typeof(string), isRequired: false),
            new("工艺周期", "StandardCycle", typeof(int), isRequired: false),
        }),

        // === 用料计划生产模式子实体（依赖各自父计划）===
        ["SemiPlanProcessGroup"] = new EntityDef("工单-荒管采购生产模式", "工单-荒管采购生产模式", typeof(MES.Data.Entities.WorkOrder.SemiPlanProcessGroup), 9, null, new List<ColumnDef>
        {
            new("所属荒管计划ID", "PurchaseSemiPlanId", typeof(int)),
            new("组内序号", "SequenceNumber", typeof(int)),
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("外径公差", "OuterDiameterTolerance", typeof(string), isRequired: false),
            new("壁厚公差", "WallThicknessTolerance", typeof(string), isRequired: false),
            new("制造长度", "ManufacturingLength", typeof(string), isRequired: false),
            new("断切倍率", "CuttingTreatment", typeof(int?), isRequired: false),
            new("内模规", "InnerDieSpec", typeof(string), isRequired: false),
            new("热处理温度", "HeatTreatmentTemp", typeof(string), isRequired: false),
            new("保温时长", "HeatTreatmentSoak", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new(SectionDefs.ColdRolling, "ColdRolling", typeof(int?), isRequired: false),
            new(SectionDefs.OilPipeCut, "OilPipeCut", typeof(int?), isRequired: false),
            new(SectionDefs.Degrease, "Degrease", typeof(int?), isRequired: false),
            new(SectionDefs.EmulsionWash, "EmulsionWash", typeof(int?), isRequired: false),
            new(SectionDefs.UltrasonicWash, "UltrasonicWash", typeof(int?), isRequired: false),
            new(SectionDefs.ClothPolish, "ClothPolish", typeof(int?), isRequired: false),
            new(SectionDefs.BrightAnnealing, "BrightAnnealing", typeof(int?), isRequired: false),
            new(SectionDefs.Solution, "Solution", typeof(int?), isRequired: false),
            new(SectionDefs.Straighten, "Straighten", typeof(int?), isRequired: false),
            new(SectionDefs.CutToLength, "CutToLength", typeof(int?), isRequired: false),
            new(SectionDefs.ThicknessMeasure, "ThicknessMeasure", typeof(int?), isRequired: false),
            new(SectionDefs.Pickle, "Pickle", typeof(int?), isRequired: false),
            new(SectionDefs.OuterPolish, "OuterPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerPolish, "InnerPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerGrinding, "InnerGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.OuterSpotGrinding, "OuterSpotGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.SandBlasting, "SandBlasting", typeof(int?), isRequired: false),
            new(SectionDefs.ShotBlasting, "ShotBlasting", typeof(int?), isRequired: false),
            new(SectionDefs.Inspection, "Inspection", typeof(int?), isRequired: false),
            new(SectionDefs.WeldingHead, "WeldingHead", typeof(int?), isRequired: false),
            new(SectionDefs.Welding, "Welding", typeof(int?), isRequired: false),
            new(SectionDefs.Lubrication, "Lubrication", typeof(int?), isRequired: false),
            new(SectionDefs.Packing, "Packing", typeof(int?), isRequired: false),
            new(SectionDefs.Warehouse, "Warehouse", typeof(int?), isRequired: false),
            new(SectionDefs.Extra1, "Extra1", typeof(int?), isRequired: false),
            new(SectionDefs.Extra2, "Extra2", typeof(int?), isRequired: false),
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            new(SectionDefs.ColdDraw, "ColdDraw", typeof(int?), isRequired: false),
            new(SectionDefs.EndCutting, "EndCutting", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare1, "InspectionSpare1", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare2, "InspectionSpare2", typeof(int?), isRequired: false),
            new(SectionDefs.Chamfering, "Chamfering", typeof(int?), isRequired: false),
            new(SectionDefs.OtherDeformation, "OtherDeformation", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("PMIInspection"), "PMIInspection", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Endoscopy"), "Endoscopy", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("HydrostaticPressure"), "HydrostaticPressure", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("UnderwaterPneumatic"), "UnderwaterPneumatic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("EddyCurrent"), "EddyCurrent", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Ultrasonic"), "Ultrasonic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("PortColoring"), "PortColoring", typeof(int?), isRequired: false),
        }, compositeKeyColumns: new[] { "PurchaseSemiPlanId", "SequenceNumber" }),

        ["PiercingPlanProcessGroup"] = new EntityDef("工单-圆棒穿孔生产模式", "工单-圆棒穿孔生产模式", typeof(MES.Data.Entities.WorkOrder.PiercingPlanProcessGroup), 9, null, new List<ColumnDef>
        {
            new("所属穿孔计划ID", "RoundBarPiercingPlanId", typeof(int)),
            new("组内序号", "SequenceNumber", typeof(int)),
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("外径公差", "OuterDiameterTolerance", typeof(string), isRequired: false),
            new("壁厚公差", "WallThicknessTolerance", typeof(string), isRequired: false),
            new("制造长度", "ManufacturingLength", typeof(string), isRequired: false),
            new("断切倍率", "CuttingTreatment", typeof(int?), isRequired: false),
            new("内模规", "InnerDieSpec", typeof(string), isRequired: false),
            new("热处理温度", "HeatTreatmentTemp", typeof(string), isRequired: false),
            new("保温时长", "HeatTreatmentSoak", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
            new(SectionDefs.ColdRolling, "ColdRolling", typeof(int?), isRequired: false),
            new(SectionDefs.OilPipeCut, "OilPipeCut", typeof(int?), isRequired: false),
            new(SectionDefs.Degrease, "Degrease", typeof(int?), isRequired: false),
            new(SectionDefs.EmulsionWash, "EmulsionWash", typeof(int?), isRequired: false),
            new(SectionDefs.UltrasonicWash, "UltrasonicWash", typeof(int?), isRequired: false),
            new(SectionDefs.ClothPolish, "ClothPolish", typeof(int?), isRequired: false),
            new(SectionDefs.BrightAnnealing, "BrightAnnealing", typeof(int?), isRequired: false),
            new(SectionDefs.Solution, "Solution", typeof(int?), isRequired: false),
            new(SectionDefs.Straighten, "Straighten", typeof(int?), isRequired: false),
            new(SectionDefs.CutToLength, "CutToLength", typeof(int?), isRequired: false),
            new(SectionDefs.ThicknessMeasure, "ThicknessMeasure", typeof(int?), isRequired: false),
            new(SectionDefs.Pickle, "Pickle", typeof(int?), isRequired: false),
            new(SectionDefs.OuterPolish, "OuterPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerPolish, "InnerPolish", typeof(int?), isRequired: false),
            new(SectionDefs.InnerGrinding, "InnerGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.OuterSpotGrinding, "OuterSpotGrinding", typeof(int?), isRequired: false),
            new(SectionDefs.SandBlasting, "SandBlasting", typeof(int?), isRequired: false),
            new(SectionDefs.ShotBlasting, "ShotBlasting", typeof(int?), isRequired: false),
            new(SectionDefs.Inspection, "Inspection", typeof(int?), isRequired: false),
            new(SectionDefs.WeldingHead, "WeldingHead", typeof(int?), isRequired: false),
            new(SectionDefs.Welding, "Welding", typeof(int?), isRequired: false),
            new(SectionDefs.Lubrication, "Lubrication", typeof(int?), isRequired: false),
            new(SectionDefs.Packing, "Packing", typeof(int?), isRequired: false),
            new(SectionDefs.Warehouse, "Warehouse", typeof(int?), isRequired: false),
            new(SectionDefs.Extra1, "Extra1", typeof(int?), isRequired: false),
            new(SectionDefs.Extra2, "Extra2", typeof(int?), isRequired: false),
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            new(SectionDefs.ColdDraw, "ColdDraw", typeof(int?), isRequired: false),
            new(SectionDefs.EndCutting, "EndCutting", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare1, "InspectionSpare1", typeof(int?), isRequired: false),
            new(SectionDefs.InspectionSpare2, "InspectionSpare2", typeof(int?), isRequired: false),
            new(SectionDefs.Chamfering, "Chamfering", typeof(int?), isRequired: false),
            new(SectionDefs.OtherDeformation, "OtherDeformation", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("PMIInspection"), "PMIInspection", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Endoscopy"), "Endoscopy", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("HydrostaticPressure"), "HydrostaticPressure", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("UnderwaterPneumatic"), "UnderwaterPneumatic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("EddyCurrent"), "EddyCurrent", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("Ultrasonic"), "Ultrasonic", typeof(int?), isRequired: false),
            new(InspectionItemDefs.GetFieldLabel("PortColoring"), "PortColoring", typeof(int?), isRequired: false),
        }, compositeKeyColumns: new[] { "RoundBarPiercingPlanId", "SequenceNumber" }),

        ["Workstation"] = new EntityDef("基础资料-工位管理", "基础资料-工位管理", typeof(MES.Data.Entities.Configuration.Workstation), 1, "Code", new List<ColumnDef>
        {
            new("工位编码", "Code"),
            new("工位名称", "Name", typeof(string), isRequired: false),
            // 2026-12-11 起设备移至扫码阶段选择，工位不再存设备名称；
            // 工段/检验项仅「普通报工」「入缸出缸」必填，由 Service 按报工类型校验
            new("工段/检验项", "SectionName", typeof(string), isRequired: false),
            new("报工模板类型", "ReportType", typeof(Core.Enums.ReportTemplateType), isEnum: true, isRequired: true),
            new("是否启用", "IsActive", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
        }),

        ["Employee"] = new EntityDef("基础资料-员工管理", "基础资料-员工管理", typeof(MES.Data.Entities.Configuration.Employee), 1, "Code", new List<ColumnDef>
        {
            new("工号", "Code"),
            new("姓名", "Name"),
            new("岗位类别", "Department", typeof(string), isRequired: false),
            new("岗位", "Position", typeof(string), isRequired: false),
            new("岗位备注", "PositionRemark", typeof(string), isRequired: false),
            new("生产模式", "GroupName", typeof(string), isRequired: false),
            new("工段", "SectionName", typeof(string), isRequired: false),
            new("报工职责", "ReportDuties", typeof(string), isRequired: false),
            new("是否启用", "IsActive", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
        }),

        // === 系统参数(全局参数)（独立配置表） ===
        // ⚠️ DisplayName 原「系统-系统参数(全局参数)」→ 2026-09-16「系统-全局参数」：
        //    一级菜单「参数表」更名「系统参数」后，组内同名叶子去重名改「全局参数」，显示名同步去重名。
        ["ConfigParameter"] = new EntityDef("系统参数-全局参数", "系统参数-全局参数", typeof(MES.Data.Entities.Configuration.ConfigParameter), 1, null, new List<ColumnDef>
        {
            new("英文分类代码", "Category"),
            new("分类及用途", "CategoryDisplay", typeof(string), isRequired: false),
            new("所属上下文", "Context", typeof(string), isRequired: false),
            new("参数键", "ParamKey"),
            new("参数值", "ParamValue", typeof(decimal)),
            new("用途说明", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "Category", "ParamKey" }),

        // === 标准号（产品标准上下文，2026-09-15 原「生产标准」更名） ===
        ["StandardRegister"] = new EntityDef("产品标准-标准号", "产品标准-标准号", typeof(MES.Data.Entities.StandardRegister.StandardRegister), 1, "StandardNo", new List<ColumnDef>
        {
            new("标准号", "StandardNo"),
            new("标准名称", "StandardName"),
            new("引用规范", "RefSpecification", typeof(string), isRequired: false),
            new("标准级别", "StandardLevel", typeof(string), isRequired: false),
            new("制造方式", "ManufactureMethod", typeof(string), isRequired: false),
            new("钢类", "SteelType", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["StandardRegisterItem"] = new EntityDef("产品标准-标准号子项目", "产品标准-标准号子项目", typeof(MES.Data.Entities.StandardRegister.StandardRegisterItem), 2, null, new List<ColumnDef>
        {
            new("标准号", null!) { IsFkColumn = true, FkEntityKey = "StandardRegister", FkLookupProperty = "StandardNo", FkTargetProperty = "StandardRegisterId" },
            new("序号", "SeqNo", typeof(int)),
            new("检验项目类别", "InspectionCategory", typeof(string), isRequired: false),
            new("检验项目", "InspectionItem"),
            new("强制性", "IsMandatory", typeof(string), isRequired: false),
            new("取样要求", "SamplingRequirement", typeof(string), isRequired: false),
            new("适用范围", "ApplicableRange", typeof(string), isRequired: false),
            new("引用标准", "RefStandard", typeof(string), isRequired: false),
            new("详细要求", "DetailRequirement", typeof(string), isRequired: false),
        }),

        ["GradeChemicalComposition"] = new EntityDef("产品标准-牌号化学成分", "产品标准-牌号化学成分", typeof(MES.Data.Entities.StandardRegister.GradeChemicalComposition), 1, null, new List<ColumnDef>
        {
            new("标准牌号", "StandardGrade"),
            new("标准牌号类别", "StandardGradeCategory", typeof(string), isRequired: false),
            new("碳(C)", "Carbon", typeof(string), isRequired: false),
            new("硅(Si)", "Silicon", typeof(string), isRequired: false),
            new("锰(Mn)", "Manganese", typeof(string), isRequired: false),
            new("磷(P)", "Phosphorus", typeof(string), isRequired: false),
            new("硫(S)", "Sulfur", typeof(string), isRequired: false),
            new("镍(Ni)", "Nickel", typeof(string), isRequired: false),
            new("铬(Cr)", "Chromium", typeof(string), isRequired: false),
            new("钼(Mo)", "Molybdenum", typeof(string), isRequired: false),
            new("铜(Cu)", "Copper", typeof(string), isRequired: false),
            new("氮(N)", "Nitrogen", typeof(string), isRequired: false),
            new("铌(Nb)", "Niobium", typeof(string), isRequired: false),
            new("钛(Ti)", "Titanium", typeof(string), isRequired: false),
            new("铁(Fe)", "Iron", typeof(string), isRequired: false),
            new("铝(Al)", "Aluminum", typeof(string), isRequired: false),
            new("钨(W)", "Tungsten", typeof(string), isRequired: false),
            new("钒(V)", "Vanadium", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "StandardGrade", "StandardGradeCategory" }),

        ["GradePhysicalProperty"] = new EntityDef("产品标准-牌号物理性能", "产品标准-牌号物理性能", typeof(MES.Data.Entities.StandardRegister.GradePhysicalProperty), 1, null, new List<ColumnDef>
        {
            new("标准牌号", "StandardGrade"),
            new("标准牌号类别", "StandardGradeCategory", typeof(string), isRequired: false),
            new("密度(g/cm³)", "Density", typeof(decimal)),
            new("热处理温度", "HeatTreatmentTemp", typeof(string), isRequired: false),
            new("硬度洛氏", "HardnessRockwell", typeof(string), isRequired: false),
            new("硬度维氏", "HardnessVickers", typeof(string), isRequired: false),
            new("硬度布氏", "HardnessBrinell", typeof(string), isRequired: false),
            new("抗拉强度(MPa)", "TensileStrength", typeof(string), isRequired: false),
            new("屈服强度0.2(MPa)", "YieldStrength02", typeof(string), isRequired: false),
            new("屈服强度1.0(MPa)", "YieldStrength10", typeof(string), isRequired: false),
            new("延伸率(%)", "Elongation", typeof(string), isRequired: false),
            new("晶粒度", "GrainSize", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "StandardGrade", "StandardGradeCategory" }),

        ["SubStandardQuickView"] = new EntityDef("产品标准-子标准速览", "产品标准-子标准速览", typeof(MES.Data.Entities.StandardRegister.SubStandardQuickView), 1, "StandardNo", new List<ColumnDef>
        {
            new("标准号", "StandardNo"),
            new("化学分析(成品)", "ChemicalComposition", typeof(string), isRequired: false),
            new("液压检验", "HydrostaticTest", typeof(string), isRequired: false),
            new("涡流探伤", "EddyCurrent", typeof(string), isRequired: false),
            new("超声波检验", "UltrasonicTest", typeof(string), isRequired: false),
            new("射线探伤", "RadiographicTest", typeof(string), isRequired: false),
            new("硬度(洛氏)", "HardnessRockwell", typeof(string), isRequired: false),
            new("硬度(布氏)", "HardnessBrinell", typeof(string), isRequired: false),
            new("硬度(维氏)", "HardnessVickers", typeof(string), isRequired: false),
            new("拉伸(室温)", "TensileRoomTemp", typeof(string), isRequired: false),
            new("拉伸(高温)", "TensileHighTemp", typeof(string), isRequired: false),
            new("焊接接头拉伸", "WeldJointTensile", typeof(string), isRequired: false),
            new("冲击试验", "ImpactTest", typeof(string), isRequired: false),
            new("焊接接头冲击", "WeldJointImpact", typeof(string), isRequired: false),
            new("压扁试验", "FlatteningTest", typeof(string), isRequired: false),
            new("卷边试验", "FlaringTest", typeof(string), isRequired: false),
            new("扩口试验", "ExpandingTest", typeof(string), isRequired: false),
            new("弯曲试验", "BendTest", typeof(string), isRequired: false),
            new("焊接接头弯曲", "WeldJointBend", typeof(string), isRequired: false),
            new("晶粒度", "GrainSize", typeof(string), isRequired: false),
            new("晶间腐蚀", "IntergranularCorrosion", typeof(string), isRequired: false),
            new("点腐蚀", "PittingCorrosion", typeof(string), isRequired: false),
            new("金相检验", "FerriteContent", typeof(string), isRequired: false),
            new("低倍组织", "Macrostructure", typeof(string), isRequired: false),
        }),

        ["StandardInspectionRequirement"] = new EntityDef("产品标准-标准号检验项要求", "产品标准-标准号检验项要求", typeof(MES.Data.Entities.StandardRegister.StandardInspectionRequirement), 1, "StandardNo", new List<ColumnDef>
        {
            new("标准号", "StandardNo"),
            new("化学分析(成品)", "ChemicalComposition", typeof(string), isRequired: false),
            new("液压检验", "HydrostaticTest", typeof(string), isRequired: false),
            new("涡流探伤", "EddyCurrent", typeof(string), isRequired: false),
            new("超声波检验", "UltrasonicTest", typeof(string), isRequired: false),
            new("射线探伤", "RadiographicTest", typeof(string), isRequired: false),
            new("硬度(洛氏)", "HardnessRockwell", typeof(string), isRequired: false),
            new("硬度(布氏)", "HardnessBrinell", typeof(string), isRequired: false),
            new("硬度(维氏)", "HardnessVickers", typeof(string), isRequired: false),
            new("拉伸(室温)", "TensileRoomTemp", typeof(string), isRequired: false),
            new("拉伸(高温)", "TensileHighTemp", typeof(string), isRequired: false),
            new("焊接接头拉伸", "WeldJointTensile", typeof(string), isRequired: false),
            new("冲击试验", "ImpactTest", typeof(string), isRequired: false),
            new("焊接接头冲击", "WeldJointImpact", typeof(string), isRequired: false),
            new("压扁试验", "FlatteningTest", typeof(string), isRequired: false),
            new("卷边试验", "FlaringTest", typeof(string), isRequired: false),
            new("扩口试验", "ExpandingTest", typeof(string), isRequired: false),
            new("弯曲试验", "BendTest", typeof(string), isRequired: false),
            new("焊接接头弯曲", "WeldJointBend", typeof(string), isRequired: false),
            new("晶粒度", "GrainSize", typeof(string), isRequired: false),
            new("晶间腐蚀", "IntergranularCorrosion", typeof(string), isRequired: false),
            new("点腐蚀", "PittingCorrosion", typeof(string), isRequired: false),
            new("金相检验", "FerriteContent", typeof(string), isRequired: false),
            new("低倍组织", "Macrostructure", typeof(string), isRequired: false),
        }),

        ["FactoryInspectionRequirement"] = new EntityDef("产品标准-工厂检验项要求", "产品标准-工厂检验项要求", typeof(MES.Data.Entities.StandardRegister.FactoryInspectionRequirement), 1, "StandardNo", new List<ColumnDef>
        {
            new("标准号", "StandardNo"),
            new("化学分析(成品)", "ChemicalComposition", typeof(string), isRequired: false),
            new("PMI检验", "PmiInspection", typeof(string), isRequired: false),
            new("表检", "SurfaceInspection", typeof(string), isRequired: false),
            new("内窥", "Endoscopy", typeof(string), isRequired: false),
            new("液压检验", "HydrostaticTest", typeof(string), isRequired: false),
            new("水下气压", "UnderwaterPressure", typeof(string), isRequired: false),
            new("涡流探伤", "EddyCurrent", typeof(string), isRequired: false),
            new("超声波检验", "UltrasonicTest", typeof(string), isRequired: false),
            new("渗透", "PortColoring", typeof(string), isRequired: false),
            new("射线探伤", "RadiographicTest", typeof(string), isRequired: false),
            new("硬度(洛氏)", "HardnessRockwell", typeof(string), isRequired: false),
            new("硬度(布氏)", "HardnessBrinell", typeof(string), isRequired: false),
            new("硬度(维氏)", "HardnessVickers", typeof(string), isRequired: false),
            new("拉伸(室温)", "TensileRoomTemp", typeof(string), isRequired: false),
            new("拉伸(高温)", "TensileHighTemp", typeof(string), isRequired: false),
            new("焊接接头拉伸", "WeldJointTensile", typeof(string), isRequired: false),
            new("冲击试验", "ImpactTest", typeof(string), isRequired: false),
            new("焊接接头冲击", "WeldJointImpact", typeof(string), isRequired: false),
            new("压扁试验", "FlatteningTest", typeof(string), isRequired: false),
            new("卷边试验", "FlaringTest", typeof(string), isRequired: false),
            new("扩口试验", "ExpandingTest", typeof(string), isRequired: false),
            new("弯曲试验", "BendTest", typeof(string), isRequired: false),
            new("焊接接头弯曲", "WeldJointBend", typeof(string), isRequired: false),
            new("晶粒度", "GrainSize", typeof(string), isRequired: false),
            new("晶间腐蚀", "IntergranularCorrosion", typeof(string), isRequired: false),
            new("点腐蚀", "PittingCorrosion", typeof(string), isRequired: false),
            new("金相检验", "FerriteContent", typeof(string), isRequired: false),
            new("低倍组织", "Macrostructure", typeof(string), isRequired: false),
        }),

        // === 工段定义（独立配置表）· 2026-11-04 归类「结构-」，标准天数已拆往 SectionStandardDay ===
        ["StandardWorkDay"] = new EntityDef("系统参数-工段", "系统参数-工段", typeof(MES.Data.Entities.Configuration.StandardWorkDay), 1, null, new List<ColumnDef>
        {
            new("工段名称", "SectionName"),
            new("稳定Key", "SectionKey", typeof(string), isRequired: false),
            new("显示顺序", "DisplayOrder", typeof(int), isRequired: false),
            new("是否启用", "IsEnabled", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 工段标准天数（2026-11-04 自工段定义拆出，「周期-」域参数，现场可调；按 SectionKey 匹配） ===
        ["SectionStandardDay"] = new EntityDef("生产参数-工段天数", "生产参数-工段天数", typeof(MES.Data.Entities.Configuration.SectionStandardDay), 1, "SectionKey", new List<ColumnDef>
        {
            new("工段稳定Key", "SectionKey"),
            new("标准天数", "StandardDays", typeof(double)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 默认工艺周期（2026-11-04 自全局参数拆出，「周期-」域参数，单行） ===
        ["ProcessCycleDefault"] = new EntityDef("生产参数-默认天数", "生产参数-默认天数", typeof(MES.Data.Entities.Configuration.ProcessCycleDefault), 1, null, new List<ColumnDef>
        {
            new("库存使用(天)", "StandardCycle", typeof(int)),
            new("库料改制/无工时(天)", "DefaultProcessCycle", typeof(int)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 工作日历（2026-12-09，「周期-」域参数，逐日一行；无业务键，按 ID 精确覆盖，未带 ID 视为新增） ===
        ["WorkCalendarDay"] = new EntityDef("生产参数-工作日历", "生产参数-工作日历", typeof(MES.Data.Entities.Configuration.WorkCalendarDay), 1, null, new List<ColumnDef>
        {
            new("日期", "Date", typeof(DateTime)),
            new("是否工作日", "IsWorkday", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 附件保留期（2026-11-04 自全局参数 AttachmentRetention 类目拆出，「系统-」域参数，单行） ===
        ["AttachmentRetentionConfig"] = new EntityDef("系统参数-附件保留期", "系统参数-附件保留期", typeof(MES.Data.Entities.Configuration.AttachmentRetentionConfig), 1, null, new List<ColumnDef>
        {
            new("启用清理", "Enabled", typeof(bool)),
            new("每批删除行数", "BatchSize", typeof(int)),
            new("生产记录照片(年)", "ProductionRecordYears", typeof(int)),
            new("检验记录照片(年)", "QualityInspectionYears", typeof(int)),
            new("巡检照片(年)", "InspectionPatrolYears", typeof(int)),
            new("自检反馈照片(年)", "NonconformingFeedbackYears", typeof(int)),
            new("轧拉坯称重照片(年)", "BatchWeighingYears", typeof(int)),
            new("维修记录照片(年)", "RepairOrderYears", typeof(int)),
            new("理化检验照片(年)", "QualityTestYears", typeof(int)),
            new("轧拉首检照片(年)", "ColdRollDrawFirstInspectionYears", typeof(int)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 规格日产预估(工单执行)（独立配置表） ===
        ["DailyOutputEstimate"] = new EntityDef("生产参数-规格日产预估", "生产参数-规格日产预估", typeof(MES.Data.Entities.Configuration.DailyOutputEstimate), 1, null, new List<ColumnDef>
        {
            new("最小外径(mm)", "MinOuterDiameter", typeof(decimal)),
            new("日产能力(吨)", "DailyOutputTons", typeof(decimal)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 产能均衡配置(段落流转)（段落由 3 类配置自动生成，仅参数可编辑；标识列随导出保留供同步识别，参数批量编辑仍可用） ===
        ["SectionParagraphConfig"] = new EntityDef("生产参数-产能均衡", "生产参数-产能均衡", typeof(MES.Data.Entities.Configuration.SectionParagraphConfig), 1, "ParagraphName", new List<ColumnDef>
        {
            new("类型", "CategoryType", typeof(string), isRequired: false),
            new("段落Key", "ParagraphKey", typeof(string), isRequired: false),
            new("段落类别", "ParagraphName"),
            new("显示顺序", "DisplayOrder", typeof(int), isRequired: false),
            new("日流转设定", "DailyFlowTarget", typeof(decimal), isRequired: false),
            new("偏少天数值", "LowerLimitDays", typeof(decimal), isRequired: false),
            new("过多天数值", "UpperLimitDays", typeof(decimal), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 生产模式定义（ProcessKey 稳定键 + 可改名中文名） ===
        ["ProcessDefinition"] = new EntityDef("系统参数-生产模式", "系统参数-生产模式", typeof(MES.Data.Entities.Configuration.ProcessDefinition), 1, "ProcessKey", new List<ColumnDef>
        {
            new("稳定Key(ProcessKeys)", "ProcessKey"),
            new("生产模式显示名", "ProcessName"),
            new("显示顺序", "DisplayOrder", typeof(int), isRequired: false),
            new("是否启用", "IsEnabled", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("是否冷轧", "IsColdRoll", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("是否冷拔", "IsColdDraw", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("主工段(SectionKey)", "MainSection"),
            new("默认工段(SectionKeys JSON数组)", "DefaultSections", typeof(string), isRequired: false),
            new("说明", "Remark", typeof(string), isRequired: false),
        }),

        // === 冷轧产能档案(冷轧排程)（机台×规格 单机单日量，排程保存自动反哺；复合键 ProcessType+BilletSpec+RollingSpec+ProductStatus） ===
        ["ColdRollCapacity"] = new EntityDef("生产参数-冷轧产能档案", "生产参数-冷轧产能档案", typeof(MES.Data.Entities.Configuration.ColdRollCapacity), 1, null, new List<ColumnDef>
        {
            new("冷轧类型(ProcessKeys)", "ProcessType"),
            new("轧坯规格", "BilletSpec"),
            new("轧制规格", "RollingSpec"),
            new("产类(Finished/InProgress)", "ProductStatus", typeof(string), isRequired: false),
            new("常用机台(分号分隔)", "MachineNo", typeof(string), isRequired: false),
            new("单机单日量(kg)", "DailyOutput", typeof(decimal), isRequired: false),
            new("样本次数", "SampleCount", typeof(int), isRequired: false),
        }, compositeKeyColumns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "ProductStatus" }),

        // === 冷轧机台数配置(冷轧排程)（按机型机台数参数，排程引擎产能平衡输入） ===
        ["ColdRollMachineConfig"] = new EntityDef("生产参数-冷轧机台数", "生产参数-冷轧机台数", typeof(MES.Data.Entities.Configuration.ColdRollMachineConfig), 1, "ProcessType", new List<ColumnDef>
        {
            new("机型(ProcessKeys)", "ProcessType"),
            new("本厂机台数", "OwnedCount", typeof(int)),
            new("最小机台数", "MinMachines", typeof(int)),
            new("最大机台数", "MaxMachines", typeof(int)),
            new("估算单机日产(kg)", "EstimatedDailyOutput", typeof(decimal), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // === 枚举显示配置(全局显示)（EnumKey+Value 复合键，管理 C# 枚举中文显示） ===
        ["EnumDisplayDefinition"] = new EntityDef("系统参数-枚举", "系统参数-枚举", typeof(MES.Data.Entities.Configuration.EnumDisplayDefinition), 1, null, new List<ColumnDef>
        {
            new("枚举标识(类型名)", "EnumKey"),
            new("枚举值名(英文)", "Value"),
            new("中文显示名", "DisplayName"),
            new("显示顺序", "DisplayOrder", typeof(int), isRequired: false),
            new("说明", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "EnumKey", "Value" }),

        // === 字典显示配置(全局显示)（DictKey+Value 复合键，管理 string 字典字段中文显示/启停/加值） ===
        ["DictValueDefinition"] = new EntityDef("系统参数-字典", "系统参数-字典", typeof(MES.Data.Entities.Configuration.DictValueDefinition), 1, null, new List<ColumnDef>
        {
            new("字典标识(DictKey)", "DictKey"),
            new("英文稳定Key", "Value"),
            new("中文显示名", "DisplayName"),
            new("显示顺序", "DisplayOrder", typeof(int), isRequired: false),
            new("是否启用", "IsEnabled", typeof(bool), isRequired: false, valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("说明", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "DictKey", "Value" }),

        // === 2026-09-14 补注册：委外单位档案 + 自检反馈 / 巡检 / 巡检明细 ===

        // 批次上下文：行 = (委外单位名 × 委外工段)，仿供应商档案；编码唯一，覆盖导入按键 VendorCode 匹配
        ["OutsourceVendorProfile"] = new EntityDef("生产执行-委外单位档案", "生产执行-委外单位档案", typeof(MES.Data.Entities.Batch.OutsourceVendorProfile), 1, "VendorCode", new List<ColumnDef>
        {
            new("委外单位编码", "VendorCode"),
            new("委外单位", "VendorName"),
            new("委外单位全称", "VendorFullName", typeof(string), isRequired: false),
            new("委外工段", "SectionName"),
            new("是否本厂车间", "IsWorkshop", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("联系人", "ContactPerson", typeof(string), isRequired: false),
            new("联系电话", "ContactPhone", typeof(string), isRequired: false),
            new("是否启用", "IsActive", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // 质量上下文：自检反馈单（无自然业务键，覆盖导入按 ID 匹配）
        ["NonconformingFeedback"] = new EntityDef("质量-自检反馈", "质量-自检反馈", typeof(MES.Data.Entities.Quality.NonconformingFeedback), 9, null, new List<ColumnDef>
        {
            new("反馈日期", "ReportDate", typeof(DateTime)),
            new("反馈人", "Reporter"),
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("工段名称", "SectionName", typeof(string), isRequired: false),
            new("执行序号", "SequenceNumber", typeof(int?), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("问题描述", "ProblemDescription", typeof(string), isRequired: true),
            new("现场处理", "OnSiteAction", typeof(string), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // 质量上下文：巡检单（无自然业务键，覆盖导入按 ID 匹配）
        ["InspectionPatrol"] = new EntityDef("质量-巡检", "质量-巡检", typeof(MES.Data.Entities.Quality.InspectionPatrol), 9, null, new List<ColumnDef>
        {
            new("巡检日期", "PatrolDate", typeof(DateTime)),
            new("巡检人", "Inspector"),
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("工段名称", "SectionName"),
            new("执行序号", "SequenceNumber", typeof(int), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("在产单位车间", "ProductionUnit", typeof(string), isRequired: false),
            new("巡检内容描述", "InspectionContent"),
            new("结果判定", "ResultJudgment", typeof(MES.Core.Enums.InspectionResultJudgment), isEnum: true),
            new("现场处理", "OnSiteAction", typeof(string), isRequired: false),
            new("上报", "NeedReportToNcr", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // 质量上下文：轧拉首检（无自然业务键，覆盖导入按 ID 匹配）
        ["ColdRollDrawFirstInspection"] = new EntityDef("质量-轧拉首检", "质量-轧拉首检", typeof(MES.Data.Entities.Quality.ColdRollDrawFirstInspection), 9, null, new List<ColumnDef>
        {
            new("首检时间", "InspectionTime", typeof(DateTime)),
            new("操作人", "Operator"),
            new("设备号", "EquipmentNo", typeof(string), isRequired: false),
            new("生产批号", "ProductionBatchNo") { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "ProductionBatchId" },
            new("工单号", "WorkOrderNo", typeof(string), isRequired: false),
            new("组内序号", null!) { IsFkColumn = true, FkEntityKey = "ProcessGroup", FkLookupProperty = "SequenceNumber", FkTargetProperty = "ProcessGroupId", FkRequiresJoin = true },
            new("生产模式名称", "ProcessName"),
            new("制造规格", "ManufacturingSpec", typeof(string), isRequired: false),
            new("工段名称", "SectionName", typeof(string), isRequired: false),
            new("执行序号", "SequenceNumber", typeof(int?), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("首检支数", "InspectionQuantity", typeof(int)),
            new("检项-外表", "AppearanceResult", typeof(MES.Core.Enums.FirstInspectionItemResult), isEnum: true, isRequired: false),
            new("检项-内孔", "InnerHoleResult", typeof(MES.Core.Enums.FirstInspectionItemResult), isEnum: true, isRequired: false),
            new("检项-外径", "OuterDiameterRange", typeof(string), isRequired: false),
            new("检项-壁厚", "WallThicknessRange", typeof(string), isRequired: false),
            new("检项-长度", "LengthRange", typeof(string), isRequired: false),
            new("附加问题描述", "AdditionalProblemDescription", typeof(string), isRequired: false),
            new("符合要求", "MeetsRequirement", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("现场处理", "OnSiteAction", typeof(string), isRequired: false),
            new("数据来源", "DataSource", typeof(string), isRequired: false, isSystem: true),
        }),

        // ==================== 2026-09-15 补注册：排程计划薄表 + 质量证明书 ====================
        // 判据：实体已有 Service/Controller/前端录入页面（用户有独立维护入口）但数据工具无 import/export 端点

        // 质量上下文：质量证明书主表（业务键 CertificateNo = ZBS-yyMM-流水，如 ZBS-2612-01）
        ["Certificate"] = new EntityDef("质量-质量证明书", "质量-质量证明书", typeof(MES.Data.Entities.Quality.Certificate), 1, "CertificateNo", new List<ColumnDef>
        {
            new("证明书编号", "CertificateNo"),
            new("签发日期", "IssueDate", typeof(DateTime)),
            new("客户名称", "CustomerName", typeof(string), isRequired: false),
            new("产品标准", "ProductStandard", typeof(string), isRequired: false),
            new("产品名称", "ProductName", typeof(string), isRequired: false),
            new("交货状态", "DeliveryStatus", typeof(MES.Core.Enums.DeliveryState), isEnum: true, isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // 质量上下文：质量证明书附表（子项，按证明书编号关联主表）
        ["CertificateItem"] = new EntityDef("质量-质量证明书附表", "质量-质量证明书附表", typeof(MES.Data.Entities.Quality.CertificateItem), 2, null, new List<ColumnDef>
        {
            new("证明书编号", null!) { IsFkColumn = true, FkEntityKey = "Certificate", FkLookupProperty = "CertificateNo", FkTargetProperty = "CertificateId" },
            new("序号", "SeqNo", typeof(int)),
            // 第1类：仓库信息
            new("入库号", "InventoryBatchNo", typeof(string), isRequired: false),
            new("生产批号", "ProductionBatchNo", typeof(string), isRequired: false),
            new("炉号", "HeatNo", typeof(string), isRequired: false),
            new("钢牌号", "SteelGrade", typeof(string), isRequired: false),
            new("规格", "Specification", typeof(string), isRequired: false),
            new("长度描述", "LengthDesc", typeof(string), isRequired: false),
            new("支数", "Quantity", typeof(int?), isRequired: false),
            new("米数", "Meters", typeof(decimal?), isRequired: false),
            new("重量(kg)", "Weight", typeof(decimal?), isRequired: false),
            // 第2类：化学成分（实测值）
            new("化学C", "ChemC", typeof(decimal?), isRequired: false),
            new("化学Si", "ChemSi", typeof(decimal?), isRequired: false),
            new("化学Mn", "ChemMn", typeof(decimal?), isRequired: false),
            new("化学P", "ChemP", typeof(decimal?), isRequired: false),
            new("化学S", "ChemS", typeof(decimal?), isRequired: false),
            new("化学Ni", "ChemNi", typeof(decimal?), isRequired: false),
            new("化学Cr", "ChemCr", typeof(decimal?), isRequired: false),
            new("化学Mo", "ChemMo", typeof(decimal?), isRequired: false),
            new("化学Cu", "ChemCu", typeof(decimal?), isRequired: false),
            new("化学N", "ChemN", typeof(decimal?), isRequired: false),
            new("化学Nb", "ChemNb", typeof(decimal?), isRequired: false),
            new("化学Ti", "ChemTi", typeof(decimal?), isRequired: false),
            new("化学Fe", "ChemFe", typeof(decimal?), isRequired: false),
            new("化学Al", "ChemAl", typeof(decimal?), isRequired: false),
            new("化学W", "ChemW", typeof(decimal?), isRequired: false),
            new("化学V", "ChemV", typeof(decimal?), isRequired: false),
            new("化学PREN", "ChemPREN", typeof(decimal?), isRequired: false),
            // 第3类：成品检验结果
            new("PMI检测", "InspPMI", typeof(string), isRequired: false),
            new("表检", "InspVisual", typeof(string), isRequired: false),
            new("尺寸", "InspDimension", typeof(string), isRequired: false),
            new("内窥", "InspEndoscopy", typeof(string), isRequired: false),
            new("水压", "InspHydro", typeof(string), isRequired: false),
            new("水下气压", "InspUnderwaterPneumatic", typeof(string), isRequired: false),
            new("涡流", "InspEddyCurrent", typeof(string), isRequired: false),
            new("超声波", "InspUltrasonic", typeof(string), isRequired: false),
            new("渗透", "InspPortDye", typeof(string), isRequired: false),
            // 第4类：理化检测结果（样1/样2）
            new("抗拉强度_1", "TensileStrength_1", typeof(decimal?), isRequired: false),
            new("抗拉强度_2", "TensileStrength_2", typeof(decimal?), isRequired: false),
            new("屈服Rp0.2_1", "YieldRp02_1", typeof(decimal?), isRequired: false),
            new("屈服Rp0.2_2", "YieldRp02_2", typeof(decimal?), isRequired: false),
            new("屈服Rp1.0_1", "YieldRp10_1", typeof(decimal?), isRequired: false),
            new("屈服Rp1.0_2", "YieldRp10_2", typeof(decimal?), isRequired: false),
            new("延伸率_1", "Elongation_1", typeof(decimal?), isRequired: false),
            new("延伸率_2", "Elongation_2", typeof(decimal?), isRequired: false),
            new("硬度_1", "Hardness_1", typeof(string), isRequired: false),
            new("硬度_2", "Hardness_2", typeof(string), isRequired: false),
            new("晶粒度_1", "GrainSize_1", typeof(string), isRequired: false),
            new("晶粒度_2", "GrainSize_2", typeof(string), isRequired: false),
            new("铁素体含量_1", "FerriteContent_1", typeof(decimal?), isRequired: false),
            new("铁素体含量_2", "FerriteContent_2", typeof(decimal?), isRequired: false),
            new("扩口结果", "FlaringResult", typeof(string), isRequired: false),
            new("压扁结果", "FlatteningResult", typeof(string), isRequired: false),
            new("晶间腐蚀结果", "IntergranularResult", typeof(string), isRequired: false),
            new("点腐蚀结果", "PittingResult", typeof(string), isRequired: false),
        }),

        // === 2026-12-18 补注册：漏登记实体复查后补齐（77 → 89） ===
        // 订单上下文：受托加工登记（复合键 加工单号+项次）
        ["EntrustedProcessingOrder"] = new EntityDef("订单-受托加工登记", "订单-受托加工登记", typeof(MES.Data.Entities.Materials.EntrustedProcessingOrder), 2, null, new List<ColumnDef>
        {
            new("加工单号", "OrderNo"),
            new("项次", "Sequence", typeof(int)),
            new("委托客户", "CustomerName") { IsFkColumn = true, FkEntityKey = "CustomerProfile", FkLookupProperty = "CustomerShortName", FkTargetProperty = "CustomerId" },
            new("登记日期", "RegisterDate", typeof(DateTime)),
            new("要求交付日期", "RequireDeliveryDate", typeof(DateTime?), isRequired: false),
            new("来料形态", "IncomingMaterialForm", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("来料标准牌号", "IncomingStandardGrade", typeof(string), isRequired: false),
            new("来料工厂牌号", "IncomingPlantGrade", typeof(string), isRequired: false),
            new("来料规格", "IncomingSpecification"),
            new("单据来料支数", "IncomingQuantity", typeof(int)),
            new("单据来料重(kg)", "IncomingWeight", typeof(decimal)),
            new("来料制造状态", "IncomingManufacturingStatus", typeof(MES.Core.Enums.DeliveryState?), isEnum: true, isRequired: false),
            new("来料制态附录", "IncomingManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("加工内容", "ProcessContent", typeof(string), isRequired: false),
            new("交付物料形态", "DeliveryMaterialForm", typeof(MES.Core.Enums.MaterialForm), isEnum: true, isRequired: false),
            new("交付规格", "DeliverySpecification", typeof(string), isRequired: false),
            new("交付制造状态", "DeliveryManufacturingStatus", typeof(MES.Core.Enums.DeliveryState?), isEnum: true, isRequired: false),
            new("交付制态附录", "DeliveryManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("要求交付率(%)", "RequiredDeliveryRate", typeof(decimal)),
            new("计价单位", "PricingUnit", typeof(MES.Core.Enums.PricingUnit), isEnum: true, isRequired: false),
            new("单价", "UnitPrice", typeof(decimal?), isRequired: false),
            new("强制完成", "IsForceCompleted", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("备注", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "OrderNo", "Sequence" }),

        // 受托加工库上下文：受托加工库台账与出库记录（2026-12-19 受托加工库已自仓库管理独立为一级菜单，前缀由「仓库-」改「受托加工库-」）
        ["EntrustedInventoryBatch"] = new EntityDef("受托加工库-台账", "受托加工库-台账", typeof(MES.Data.Entities.Materials.EntrustedInventoryBatch), 2, "EntrustedBatchNo", new List<ColumnDef>
        {
            new("台账编号", "EntrustedBatchNo"),
            new("分区", "Stage", typeof(MES.Core.Enums.EntrustedInventoryStage), isEnum: true),
            new("入库类型", "InboundType", typeof(MES.Core.Enums.EntrustedInboundType), isEnum: true, isRequired: false),
            new("委托客户", "CustomerName") { IsFkColumn = true, FkEntityKey = "CustomerProfile", FkLookupProperty = "CustomerShortName", FkTargetProperty = "CustomerId" },
            new("JG加工单号", "OrderNo"),
            new("项次", "Sequence", typeof(int)),
            new("生产批号", "ProcessingBatchNo", typeof(string), isRequired: false),
            new("包装编号", "PackagingNo", typeof(string), isRequired: false),
            new("物料形态", "MaterialForm", typeof(MES.Core.Enums.MaterialForm), isEnum: true),
            new("标准牌号", "StandardGrade", typeof(string), isRequired: false),
            new("工厂牌号", "PlantGrade", typeof(string), isRequired: false),
            new("规格", "Specification"),
            new("制造状态", "ManufacturingStatus", typeof(MES.Core.Enums.DeliveryState?), isEnum: true, isRequired: false),
            new("制态附录", "ManufacturingStatusAppendix", typeof(string), isRequired: false),
            new("入库支数", "InitialQuantity", typeof(int)),
            new("入库重量(kg)", "InitialWeight", typeof(decimal)),
            new("剩余支数", "RemainingQuantity", typeof(int)),
            new("剩余重量(kg)", "RemainingWeight", typeof(decimal)),
            new("入库日期", "InboundDate", typeof(DateTime)),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        ["EntrustedOutboundRecord"] = new EntityDef("受托加工库-出库记录", "受托加工库-出库记录", typeof(MES.Data.Entities.Materials.EntrustedOutboundRecord), 3, null, new List<ColumnDef>
        {
            new("台账编号", null!) { IsFkColumn = true, FkEntityKey = "EntrustedInventoryBatch", FkLookupProperty = "EntrustedBatchNo", FkTargetProperty = "EntrustedInventoryBatchId" },
            new("出库类型", "OutboundType", typeof(MES.Core.Enums.EntrustedOutboundType), isEnum: true),
            new("JG加工单号", "OrderNo"),
            new("出库支数", "OutboundQuantity", typeof(int)),
            new("出库重量(kg)", "OutboundWeight", typeof(decimal)),
            new("出库日期", "OutboundDate", typeof(DateTime)),
            new("操作人", "OperatorName", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }),

        // 计划排程上下文：工单计划 / 批次计划 / 冷轧规格排程（2026-11-04 曾随计划排程解耦误删注册，2026-12-18 恢复）
        // ⚠️ FixedLengthWorkOrder 是读模型（随工单生成/编辑自动重建的定尺工单联通视图），不注册数据工具
        ["WorkOrderPlan"] = new EntityDef("计划排程-工单计划", "计划排程-工单计划", typeof(MES.Data.Entities.Scheduling.WorkOrderPlan), 6, null, new List<ColumnDef>
        {
            new("工单号", null!) { IsFkColumn = true, FkEntityKey = "WorkOrder", FkLookupProperty = "WorkOrderNo", FkTargetProperty = "WorkOrderId" },
            new("工单状态覆盖", "ScheduleStage", typeof(int?), isRequired: false),
            new("紧急性覆盖", "UrgencyLevel", typeof(string), isRequired: false),
            new("生产关注生产模式覆盖", "ProductionAttentionProcess", typeof(string), isRequired: false),
            new("生产流转性覆盖", "ProductionFlowProperty", typeof(string), isRequired: false),
        }),

        ["BatchPlanSchedule"] = new EntityDef("计划排程-批次计划", "计划排程-批次计划", typeof(MES.Data.Entities.Scheduling.BatchPlanSchedule), 8, null, new List<ColumnDef>
        {
            new("生产批号", null!) { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "BatchId" },
            new("暂停", "IsPaused", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("流转", "IsFlow", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("等级", "FlowLevel", typeof(int)),
            new("工段", "FlowSection", typeof(string), isRequired: false),
            new("目标生产模式", "FlowCRType", typeof(string), isRequired: false),
            new("外径跨度", "PlanOuterDiameterSpan", typeof(string), isRequired: false),
            new("执行规格", "FlowExecSpec", typeof(string), isRequired: false),
            new("目标序", "TargetSequence", typeof(decimal?), isRequired: false),
            new("执行序", "ExecutionSequence", typeof(decimal?), isRequired: false),
            new("完工目标", "CompletionGoal", typeof(bool?), isRequired: false),
            new("抢单", "IsGrabOrder", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("计划备注", "PlanRemark", typeof(string), isRequired: false),
        }),

        ["BatchColdRollPlan"] = new EntityDef("计划排程-关联冷轧排程", "计划排程-关联冷轧排程", typeof(MES.Data.Entities.Scheduling.BatchColdRollPlan), 8, null, new List<ColumnDef>
        {
            new("生产批号", null!) { IsFkColumn = true, FkEntityKey = "ProductionBatch", FkLookupProperty = "ProductionBatchNo", FkTargetProperty = "BatchId" },
            new("流转", "IsFlow", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("排程档位", "ScheduleTier", typeof(int)),
            new("目标生产模式", "TargetProcessType", typeof(string), isRequired: false),
            new("工段", "TargetSection", typeof(string), isRequired: false),
            new("执行规格", "TargetExecSpec", typeof(string), isRequired: false),
            new("目标序", "TargetSequence", typeof(decimal?), isRequired: false),
            new("完工目标", "CompletionGoal", typeof(bool?), isRequired: false),
            new("外径跨度", "OuterDiameterSpan", typeof(string), isRequired: false),
        }),

        ["ColdRollSpecSchedule"] = new EntityDef("计划排程-冷轧规格排程", "计划排程-冷轧规格排程", typeof(MES.Data.Entities.Scheduling.ColdRollSpecSchedule), 8, null, new List<ColumnDef>
        {
            new("冷轧类型(ProcessKeys)", "ProcessType"),
            new("轧坯规格", "BilletSpec"),
            new("轧制规格", "RollingSpec"),
            new("产类(Finished/InProgress)", "ProductStatus", typeof(string), isRequired: false),
            new("轧机设备号(分号分隔)", "MachineNo", typeof(string), isRequired: false),
            new("单机单日量(kg)", "DailyOutput", typeof(decimal?), isRequired: false),
            new("完工要求", "CompletionType"),
            new("排程类型", "RollType"),
            new("合并显示文本", "MergeDisplay", typeof(string), isRequired: false),
            new("备注", "Remark", typeof(string), isRequired: false),
        }, compositeKeyColumns: new[] { "ProcessType", "BilletSpec", "RollingSpec", "ProductStatus" }),

        // 质量上下文：无损检验参数配置（Key = InspectionType）
        ["NdtInspectionParamConfig"] = new EntityDef("质量-无损检验参数配置", "质量-无损检验参数配置", typeof(MES.Data.Entities.Quality.NdtInspectionParamConfig), 1, "InspectionType", new List<ColumnDef>
        {
            new("检验项目", "InspectionType"),
            new("检验仪器型号", "InstrumentModel", typeof(string), isRequired: false),
            new("检验方式", "NdtMethod", typeof(string), isRequired: false),
            new("标样人工缺陷", "StandardSampleDefect", typeof(string), isRequired: false),
            new("探头类型", "ProbeType", typeof(string), isRequired: false),
            new("耦合剂", "Couplant", typeof(string), isRequired: false),
            new("检测设备校准频率", "CalibrationFrequency", typeof(string), isRequired: false),
            new("检测频率", "DetectionFrequency", typeof(string), isRequired: false),
            new("检测灵敏度", "DetectionSensitivity", typeof(string), isRequired: false),
            new("检测相位", "DetectionPhase", typeof(string), isRequired: false),
            new("检测速度", "DetectionSpeed", typeof(string), isRequired: false),
        }),

        // 系统参数上下文：打印列/样式配置（工艺卡 + 质量证明书）
        ["ProcessCardColumnDefinition"] = new EntityDef("系统参数-工艺卡打印列配置", "系统参数-工艺卡打印列配置", typeof(MES.Data.Entities.Configuration.ProcessCardColumnDefinition), 1, null, new List<ColumnDef>
        {
            new("区块", "BlockKey"),
            new("字段Key", "FieldKey"),
            new("显示名", "Label"),
            new("是否启用", "Visible", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("所属行", "RowIndex", typeof(int)),
            new("列内顺序", "ColumnIndex", typeof(int)),
            new("列宽权重", "ColumnWeight", typeof(int)),
        }, compositeKeyColumns: new[] { "BlockKey", "FieldKey" }),

        ["ProcessCardStyleDefinition"] = new EntityDef("系统参数-工艺卡打印样式配置", "系统参数-工艺卡打印样式配置", typeof(MES.Data.Entities.Configuration.ProcessCardStyleDefinition), 1, "Key", new List<ColumnDef>
        {
            new("配置键", "Key"),
            new("配置值", "Value"),
            new("显示名", "DisplayName"),
            new("说明", "Remark", typeof(string), isRequired: false),
        }),

        ["CertificatePrintColumnDefinition"] = new EntityDef("系统参数-质量证明书打印列配置", "系统参数-质量证明书打印列配置", typeof(MES.Data.Entities.Configuration.CertificatePrintColumnDefinition), 1, null, new List<ColumnDef>
        {
            new("区块", "BlockKey"),
            new("字段Key", "FieldKey"),
            new("显示名", "Label"),
            new("英文显示名", "LabelEn", typeof(string), isRequired: false),
            new("显示中文表头", "ShowLabelZh", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("显示英文表头", "ShowLabelEn", typeof(bool), valueConverter: v => v == "是" || v == "true" || v == "True"),
            new("区块内顺序", "ColumnIndex", typeof(int)),
            new("列宽权重", "ColumnWeight", typeof(int)),
        }, compositeKeyColumns: new[] { "BlockKey", "FieldKey" }),

        ["CertificatePrintSetting"] = new EntityDef("系统参数-质量证明书打印设置", "系统参数-质量证明书打印设置", typeof(MES.Data.Entities.Configuration.CertificatePrintSetting), 1, "Key", new List<ColumnDef>
        {
            new("配置键", "Key"),
            new("配置值", "Value"),
            new("显示名", "DisplayName"),
            new("说明", "Remark", typeof(string), isRequired: false),
        }),

        // === 打印配置（2026-12-20 新增「系统-打印配置」页：全局布局/页脚单行 + 细类标题覆盖明细；2026-12-23 删统一标题前缀/备注） ===
        ["PrintTitleGlobalConfig"] = new EntityDef("系统参数-打印配置", "系统参数-打印配置", typeof(MES.Data.Entities.Configuration.PrintTitleGlobalConfig), 1, null, new List<ColumnDef>
        {
            new("页脚-显示打印人", "FooterShowOperator", typeof(bool?), isRequired: false),
            new("页脚-显示打印时间", "FooterShowPrintTime", typeof(bool?), isRequired: false),
            new("页脚-显示页码", "FooterShowPageNumber", typeof(bool?), isRequired: false),
            new("列表打印-纸张方向", "ListPageOrientation", typeof(string), isRequired: false),
            new("列表打印-最小字号", "ListMinFontSize", typeof(int?), isRequired: false),
            new("列表打印-打印序号列", "ListShowSequenceColumn", typeof(bool?), isRequired: false),
            new("列表打印-标题字号", "ListTitleFontSize", typeof(int?), isRequired: false),
            new("列表打印-表头字号", "ListHeaderFontSize", typeof(int?), isRequired: false),
            new("列表打印-数据字号", "ListDataFontSize", typeof(int?), isRequired: false),
            new("列表打印-表头对齐", "ListHeaderAlign", typeof(string), isRequired: false),
            new("列表打印-数据对齐", "ListDataAlign", typeof(string), isRequired: false),
            new("列表打印-字体族", "ListFontFamily", typeof(string), isRequired: false),
            new("列表打印-页边距", "ListPageMargin", typeof(int?), isRequired: false),
            new("列表打印-空值占位符", "ListNullDisplayText", typeof(string), isRequired: false),
        }),

        ["PrintTitleConfig"] = new EntityDef("系统参数-打印标题", "系统参数-打印标题", typeof(MES.Data.Entities.Configuration.PrintTitleConfig), 1, "PrintKey", new List<ColumnDef>
        {
            new("细类Key", "PrintKey", typeof(string)),
            new("配置标题", "Title", typeof(string), isRequired: false),
        }),

    };

    public static readonly List<string> EntityOrder = new()
    {
        "Warehouse", "StandardGradeMapping", "CustomerProfile", "SupplierProfile",
        "FurnaceRegistration", "ChemicalComposition", "ChemicalValidationRule", "Ncr",
        "NonconformingFeedback", "InspectionPatrol", "ColdRollDrawFirstInspection", "NdtInspectionParamConfig",
        "Certificate", "CertificateItem",
        "SalesOrder", "EntrustedProcessingOrder",
        "OrderItem", "ProductRequirement",
        "WorkOrder", "OrderDemandAdjustment", "WorkOrderPlan",
        "PurchaseOrder", "SubcontractOrder", "SubcontractFinishedOrder", "SubcontractReturnItem", "ProductionBatch",
        "ProcessGroup", "ProductionRecord", "ProductionRecordCutLine", "BatchWeighing", "SectionOutsource", "OutsourceRecovery", "OutsourceVendorProfile", "QualityInspectionRecord", "FinishedPackagingRecord", "FinishedPackagingCutLine", "NdtInspectionReport", "ChemicalAnalysis", "HardnessTest", "GrainSizeTest", "PittingCorrosionTest", "IntergranularCorrosionTest", "TensileTest", "MetallographicTest", "FlatteningTest", "FlaringTest", "InventoryBatch", "OutboundRecord", "ProductionBatchInventory",
        // 受托加工库（2026-12-19 自仓库管理独立为一级菜单）
        "EntrustedInventoryBatch", "EntrustedOutboundRecord",
        "Equipment", "RepairOrder", "MaintenanceOrder", "InspectionRecord",
        "PurchaseSemiPlan", "PurchaseFinishedPlan", "RoundBarPiercingPlan",
        "SemiPlanProcessGroup", "PiercingPlanProcessGroup",
        "Workstation", "Employee",
        "ConfigParameter",
        "StandardRegister", "StandardRegisterItem",
        "GradeChemicalComposition", "GradePhysicalProperty", "StandardInspectionRequirement", "FactoryInspectionRequirement", "SubStandardQuickView",
        // 结构 / 系统 / 排程 / 周期 四类配置（2026-11-04 按授权归属重命名并分组）
        "ProcessDefinition", "StandardWorkDay",
        "EnumDisplayDefinition", "DictValueDefinition",
        "ColdRollCapacity", "ColdRollMachineConfig", "SectionParagraphConfig",
        "SectionStandardDay", "ProcessCycleDefault", "WorkCalendarDay", "AttachmentRetentionConfig", "DailyOutputEstimate",
        // 计划排程 / 打印列配置（2026-12-18 补注册）
        "BatchPlanSchedule", "BatchColdRollPlan", "ColdRollSpecSchedule",
        "ProcessCardColumnDefinition", "ProcessCardStyleDefinition", "CertificatePrintColumnDefinition", "CertificatePrintSetting",
        "PrintTitleGlobalConfig", "PrintTitleConfig",
        // 用户管理日志（2026-12-25）：无依赖，排最后
        "OperationLog", "LoginLog",
    };

    /// <summary>
    /// 上下文归类顺序（数据工具「选择数据类型」下拉按此排序显示）：
    /// 订单 → 工单 → 计划排程 → 生产执行 → 质量 → 物料 → 仓库 → 受托加工库 → 设备 → 产品标准 → 基础资料 → 生产参数 → 系统参数 → 用户管理
    /// ⚠️ 2026-12-18：前缀统一按菜单上下文全名（批次→生产执行、标准→产品标准、结构/系统→系统参数、
    /// 周期/排程→生产参数）；分组顺序同步重排。
    /// ⚠️ 2026-12-19：受托加工库自仓库管理独立为一级菜单，新增「受托加工库」上下文（排在「仓库」之后）。
    /// ⚠️ 2026-12-25：操作日志/登录日志归「用户管理」上下文（原「其它-操作日志」更名「用户管理-操作日志」）；
    /// 已无实体使用的死前缀「其它」移除（GetContext 未命中前缀时仍以「其它」兜底，护栏测试会拦未声明前缀）。
    /// </summary>
    public static readonly List<string> ContextOrder = new()
    {
        "订单", "工单", "计划排程", "生产执行", "质量", "物料", "仓库", "受托加工库", "设备", "产品标准",
        "基础资料", "生产参数", "系统参数", "用户管理"
    };

    /// <summary>
    /// 从 DisplayName 前缀解析上下文归类（命名规则「上下文-实体名」），前缀不在 ContextOrder 时归为「其它」排最后
    /// </summary>
    public static string GetContext(string displayName)
    {
        var dashIdx = displayName.IndexOf('-');
        var ctx = dashIdx > 0 ? displayName[..dashIdx] : displayName;
        return ContextOrder.Contains(ctx) ? ctx : "其它";
    }

    public static List<MES.Core.Interfaces.DataExchange.EntityInfo> GetEntities()
    {
        var result = EntityOrder
            .Where(k => Registry.ContainsKey(k))
            .Select(k => new MES.Core.Interfaces.DataExchange.EntityInfo
            {
                Key = k,
                Name = Registry[k].DisplayName,
                Context = GetContext(Registry[k].DisplayName),
            })
            .OrderBy(x =>
            {
                var idx = ContextOrder.IndexOf(x.Context);
                return idx < 0 ? int.MaxValue : idx;
            })
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();
        return result;
    }

    public static string GetEntityDisplayName(string entityKey)
    {
        if (!Registry.TryGetValue(entityKey, out var def))
            throw new MES.Core.Exceptions.BusinessException($"不支持的实体类型: {entityKey}");
        return def.DisplayName;
    }
}
