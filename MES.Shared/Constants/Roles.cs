namespace MES.Shared.Constants;

public static class Roles
{
    public const string Admin = "Admin";

    // ======================================================================
    // 角色模型：17 主菜单 × 3 档（Viewer=查 / Editor=查增改 / Full=查增改删）+ Admin（隐式全权）
    // 纯一级模型：每个主菜单一个档位，角色 = {菜单前缀}{档位}，共 52 个。
    // 2026-12-19 新增「受托加工库」主菜单（EntrustedWarehouse 三档）：原「仓库管理」下的
    //   三级分组升为一级独立菜单，角色独立不共用仓库档。
    // 2026-11-04 新增「生产参数」主菜单（ProductionParam 三档）：把「周期类」配置
    //   （工段天数 / 规格日产预估 / 默认天数）从「系统参数」拆出，交现场可配；
    //   「系统参数」保留结构/身份类（生产模式、工段、字典、枚举、全局参数等），仅管理员维护。
    // 2026-08-26 用户决策：取消全部二级菜单权限，回到纯一级。
    // 2026-11-02 删除「工资结算」主菜单（Salary 三档，工资结算上下文整体移除）。
    // 2026-09-16 新增「基础资料」主菜单（BasicData 三档）：工位/员工档案自「扫码管理」迁入；
    //   同批「参数表」更名「系统参数」（角色代码 Configuration 不改）。
    // 2026-09-16 一级菜单「扫码管理」更名「扫码操作」并下沉至「系统参数」之后
    // 2026-12-21 同组更名「扫码及看板」并上移至「计划排程」之后
    //   （仅显示名 + 菜单位置；角色代码 Scan* 不改，故存量用户无需重新登录）。
    // ======================================================================

    /// <summary>
    /// 17 主菜单 × 3 档角色名（存储于 AspNetRoles / JWT claim）
    /// </summary>
    public static class Menus
    {
        // 订单管理
        public const string OrderViewer = "OrderViewer";
        public const string OrderEditor = "OrderEditor";
        public const string OrderFull = "OrderFull";
        // 工单管理
        public const string WorkOrderViewer = "WorkOrderViewer";
        public const string WorkOrderEditor = "WorkOrderEditor";
        public const string WorkOrderFull = "WorkOrderFull";
        // 计划排程（独立三档）
        public const string SchedulingViewer = "SchedulingViewer";
        public const string SchedulingEditor = "SchedulingEditor";
        public const string SchedulingFull = "SchedulingFull";
        // 生产执行（2026-09-15 菜单更名，角色代码沿用 Batch 前缀不改 → 无需改库/重登）
        public const string BatchViewer = "BatchViewer";
        public const string BatchEditor = "BatchEditor";
        public const string BatchFull = "BatchFull";
        // 质量管理
        public const string QualityViewer = "QualityViewer";
        public const string QualityEditor = "QualityEditor";
        public const string QualityFull = "QualityFull";
        // 物料管理
        public const string MaterialViewer = "MaterialViewer";
        public const string MaterialEditor = "MaterialEditor";
        public const string MaterialFull = "MaterialFull";
        // 仓库管理
        public const string WarehouseViewer = "WarehouseViewer";
        public const string WarehouseEditor = "WarehouseEditor";
        public const string WarehouseFull = "WarehouseFull";
        // 受托加工库（2026-12-19 新增独立一级菜单：来料区/成品区）
        public const string EntrustedWarehouseViewer = "EntrustedWarehouseViewer";
        public const string EntrustedWarehouseEditor = "EntrustedWarehouseEditor";
        public const string EntrustedWarehouseFull = "EntrustedWarehouseFull";
        // 设备管理
        public const string EquipmentViewer = "EquipmentViewer";
        public const string EquipmentEditor = "EquipmentEditor";
        public const string EquipmentFull = "EquipmentFull";
        // 产品标准（2026-09-15 菜单更名，角色代码沿用 Standard 前缀不改 → 无需改库/重登）
        public const string StandardViewer = "StandardViewer";
        public const string StandardEditor = "StandardEditor";
        public const string StandardFull = "StandardFull";
        // 报表系统
        public const string ReportViewer = "ReportViewer";
        public const string ReportEditor = "ReportEditor";
        public const string ReportFull = "ReportFull";
        // 数据工具
        public const string DataToolViewer = "DataToolViewer";
        public const string DataToolEditor = "DataToolEditor";
        public const string DataToolFull = "DataToolFull";
        // 扫码及看板（独立三档；2026-09-16 原「扫码管理」更名「扫码操作」，2026-12-21 更名「扫码及看板」；角色代码前缀仍是 Scan，勿改）
        public const string ScanViewer = "ScanViewer";
        public const string ScanEditor = "ScanEditor";
        public const string ScanFull = "ScanFull";
        // 基础资料（2026-09-16 新增：工位/员工档案）
        public const string BasicDataViewer = "BasicDataViewer";
        public const string BasicDataEditor = "BasicDataEditor";
        public const string BasicDataFull = "BasicDataFull";
        // 系统参数（2026-09-16 由「参数表」更名，角色代码 Configuration 不改）
        public const string ConfigurationViewer = "ConfigurationViewer";
        public const string ConfigurationEditor = "ConfigurationEditor";
        public const string ConfigurationFull = "ConfigurationFull";
        // 生产参数（2026-11-04 新增：周期类配置，现场可配）
        public const string ProductionParamViewer = "ProductionParamViewer";
        public const string ProductionParamEditor = "ProductionParamEditor";
        public const string ProductionParamFull = "ProductionParamFull";
        // 用户管理
        public const string UserViewer = "UserViewer";
        public const string UserEditor = "UserEditor";
        public const string UserFull = "UserFull";
    }

    /// <summary>
    /// 常用角色组合策略 — 统一管理 [Authorize(Roles = "...")] 中的字符串。
    /// 三档模型：View（查）/ Edit（查增改，含审批/刷新）/ Delete（查增改删）。
    /// Admin 隐式全权，所有策略尾部固定 ",Admin"。
    /// 6 个报表数据域（Order/WorkOrder/Batch/Quality/Material/Warehouse/Scheduling）端点读含 Report 角色，
    /// 菜单门控用 XxxMenu（不含 Report 角色），避免报表用户看到数据域菜单。
    /// </summary>
    public static class Policies
    {
        // ========== 报表数据域（端点读含 Report 角色） ==========

        public const string OrderView = "OrderViewer,OrderEditor,OrderFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string OrderEdit = "OrderEditor,OrderFull,Admin";
        public const string OrderDelete = "OrderFull,Admin";
        public const string OrderMenu = "OrderViewer,OrderEditor,OrderFull,Admin";

        public const string WorkOrderView = "WorkOrderViewer,WorkOrderEditor,WorkOrderFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string WorkOrderEdit = "WorkOrderEditor,WorkOrderFull,Admin";
        public const string WorkOrderDelete = "WorkOrderFull,Admin";
        public const string WorkOrderMenu = "WorkOrderViewer,WorkOrderEditor,WorkOrderFull,Admin";

        public const string BatchView = "BatchViewer,BatchEditor,BatchFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string BatchEdit = "BatchEditor,BatchFull,Admin";
        public const string BatchDelete = "BatchFull,Admin";
        public const string BatchMenu = "BatchViewer,BatchEditor,BatchFull,Admin";

        public const string QualityView = "QualityViewer,QualityEditor,QualityFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string QualityEdit = "QualityEditor,QualityFull,Admin";
        public const string QualityDelete = "QualityFull,Admin";
        public const string QualityMenu = "QualityViewer,QualityEditor,QualityFull,Admin";

        public const string MaterialView = "MaterialViewer,MaterialEditor,MaterialFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string MaterialEdit = "MaterialEditor,MaterialFull,Admin";
        public const string MaterialDelete = "MaterialFull,Admin";
        public const string MaterialMenu = "MaterialViewer,MaterialEditor,MaterialFull,Admin";

        public const string WarehouseView = "WarehouseViewer,WarehouseEditor,WarehouseFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string WarehouseEdit = "WarehouseEditor,WarehouseFull,Admin";
        public const string WarehouseDelete = "WarehouseFull,Admin";
        public const string WarehouseMenu = "WarehouseViewer,WarehouseEditor,WarehouseFull,Admin";

        /// <summary>受托加工库（2026-12-19 新增独立一级菜单，非报表域）</summary>
        public const string EntrustedWarehouseView = "EntrustedWarehouseViewer,EntrustedWarehouseEditor,EntrustedWarehouseFull,Admin";
        public const string EntrustedWarehouseEdit = "EntrustedWarehouseEditor,EntrustedWarehouseFull,Admin";
        public const string EntrustedWarehouseDelete = "EntrustedWarehouseFull,Admin";

        public const string SchedulingView = "SchedulingViewer,SchedulingEditor,SchedulingFull,ReportViewer,ReportEditor,ReportFull,Admin";
        public const string SchedulingEdit = "SchedulingEditor,SchedulingFull,Admin";
        public const string SchedulingDelete = "SchedulingFull,Admin";
        public const string SchedulingMenu = "SchedulingViewer,SchedulingEditor,SchedulingFull,Admin";

        // ========== 非报表数据域（端点读不含 Report 角色） ==========

        public const string EquipmentView = "EquipmentViewer,EquipmentEditor,EquipmentFull,Admin";
        public const string EquipmentEdit = "EquipmentEditor,EquipmentFull,Admin";
        public const string EquipmentDelete = "EquipmentFull,Admin";

        public const string StandardView = "StandardViewer,StandardEditor,StandardFull,Admin";
        public const string StandardEdit = "StandardEditor,StandardFull,Admin";
        public const string StandardDelete = "StandardFull,Admin";

        // 系统参数（2026-12-22 改为超级管理员专属：整组 8 页仅 Admin 可访问，对甲方完全隐藏/不可见；
        //   Configuration* 三档角色保留在 AspNetRoles 中兼容存量数据，但不再授予任何权限、不可再分配）
        public const string ConfigurationView = "Admin";
        public const string ConfigurationEdit = "Admin";
        public const string ConfigurationDelete = "Admin";

        /// <summary>生产参数（周期类配置：工段天数 / 规格日产预估 / 默认天数；非报表域）</summary>
        public const string ProductionParamView = "ProductionParamViewer,ProductionParamEditor,ProductionParamFull,Admin";
        public const string ProductionParamEdit = "ProductionParamEditor,ProductionParamFull,Admin";
        public const string ProductionParamDelete = "ProductionParamFull,Admin";

        /// <summary>基础资料（工位/员工档案；2026-09-16 新增独立主菜单，非报表域）</summary>
        public const string BasicDataView = "BasicDataViewer,BasicDataEditor,BasicDataFull,Admin";
        public const string BasicDataEdit = "BasicDataEditor,BasicDataFull,Admin";
        public const string BasicDataDelete = "BasicDataFull,Admin";

        // ========== 独立菜单 ==========
        public const string ReportView = "ReportViewer,ReportEditor,ReportFull,Admin";
        public const string ReportEdit = "ReportEditor,ReportFull,Admin";
        public const string ReportDelete = "ReportFull,Admin";

        public const string DataToolView = "DataToolViewer,DataToolEditor,DataToolFull,Admin";
        public const string DataToolEdit = "DataToolEditor,DataToolFull,Admin";
        public const string DataToolDelete = "DataToolFull,Admin";

        public const string ScanView = "ScanViewer,ScanEditor,ScanFull,Admin";
        public const string ScanEdit = "ScanEditor,ScanFull,Admin";
        public const string ScanDelete = "ScanFull,Admin";

        public const string UserView = "UserViewer,UserEditor,UserFull,Admin";
        public const string UserEdit = "UserEditor,UserFull,Admin";
        public const string UserDelete = "UserFull,Admin";

        // ========== 跨域组合 ==========
        /// <summary>冷轧机台数配置（参数表 Configuration 域 + 计划排程 Scheduling 域 + 生产参数 ProductionParam 域 并集：冷轧排程页内嵌维护，排程人员可随时改机台数/估算日产；2026-12-17 菜单归入「生产参数」）</summary>
        public const string ColdRollMachineConfigView = "ConfigurationViewer,ConfigurationEditor,ConfigurationFull,ProductionParamViewer,ProductionParamEditor,ProductionParamFull,SchedulingViewer,SchedulingEditor,SchedulingFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>冷轧机台数配置新增/更新（ConfigurationEditor/Full + ProductionParamEditor/Full + SchedulingEditor/Full）</summary>
        public const string ColdRollMachineConfigEdit = "ConfigurationEditor,ConfigurationFull,ProductionParamEditor,ProductionParamFull,SchedulingEditor,SchedulingFull,Admin";
        /// <summary>冷轧机台数配置删除（ConfigurationFull + ProductionParamFull + SchedulingFull）</summary>
        public const string ColdRollMachineConfigDelete = "ConfigurationFull,ProductionParamFull,SchedulingFull,Admin";
        /// <summary>批次计划汇总/月度/委外在产（批次域生产记录+工段委外页 + 排程批次计划页 + 报表总览）</summary>
        public const string BatchPlanSummaryView = "BatchViewer,BatchEditor,BatchFull,SchedulingViewer,SchedulingEditor,SchedulingFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>检验项目汇总（质量域 + 计划排程域 + 报表域并集：批次计划页「近日检验数据」卡与报表总览同源调用）</summary>
        public const string InspectionSummaryView = "QualityViewer,QualityEditor,QualityFull,SchedulingViewer,SchedulingEditor,SchedulingFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>受托加工库可领用「对外料投产」出库记录（受托加工库域 + 生产执行域并集：建批页选择对外加工来料时调用）</summary>
        public const string EntrustedRawIssueAvailableView = "EntrustedWarehouseViewer,EntrustedWarehouseEditor,EntrustedWarehouseFull,BatchViewer,BatchEditor,BatchFull,Admin";
        /// <summary>工单只读查询（工单域 + 物料域 + 生产执行域 + 报表域并集：采购/委外新建页「工单信息」卡与建批/编辑批次页工单字段回填）</summary>
        public const string WorkOrderLookupView = "WorkOrderViewer,WorkOrderEditor,WorkOrderFull,MaterialViewer,MaterialEditor,MaterialFull,BatchViewer,BatchEditor,BatchFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>包装入库选项（仓库域 + 受托加工库域 + 报表域并集：仓库入库页与受托加工库入/出库页共用包装记录下拉）</summary>
        public const string PackagingOptionsView = "WarehouseViewer,WarehouseEditor,WarehouseFull,EntrustedWarehouseViewer,EntrustedWarehouseEditor,EntrustedWarehouseFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>订单技术要求只读（订单域 + 生产执行域 + 报表域并集：建批/编辑批次页开卡预填「工单技术要求」卡与备注3）</summary>
        public const string OrderRequirementReadView = "OrderViewer,OrderEditor,OrderFull,BatchViewer,BatchEditor,BatchFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>受托加工库订单行查询（受托加工库域 + 生产执行域 + 报表域并集：建批页按订单号带出来料区订单行信息）</summary>
        public const string EntrustedOrderLineView = "EntrustedWarehouseViewer,EntrustedWarehouseEditor,EntrustedWarehouseFull,BatchViewer,BatchEditor,BatchFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>站内通知（工单域 + 生产执行域 + 仓库域 + 报表域并集：仓库库存页/生产批次页/工单页读「工单变更」等通知并标已读）</summary>
        public const string NotificationView = "WorkOrderViewer,WorkOrderEditor,WorkOrderFull,BatchViewer,BatchEditor,BatchFull,WarehouseViewer,WarehouseEditor,WarehouseFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>仓库与库存只读查询（仓库域 + 物料域 + 报表域并集：物料管理「委外制成品」新建页选择出库仓库与库存批次）</summary>
        public const string InventoryLookupView = "WarehouseViewer,WarehouseEditor,WarehouseFull,MaterialViewer,MaterialEditor,MaterialFull,ReportViewer,ReportEditor,ReportFull,Admin";
        /// <summary>NCR 字典维护（质量管理域编辑档 + Admin：NCR 页面内处置方式/责任类别字典维护；端点仅放行 NcrDisposalKey / NcrResponsibilityKey 两个字典键，控制器按 DictKey 白名单二次校验）</summary>
        public const string NcrDictionaryEdit = "QualityEditor,QualityFull,Admin";
    }

    /// <summary>
    /// 超管专属角色（系统参数整组 Configuration* 三档）：仅超级管理员可访问系统参数页面与接口，
    /// 非 Admin 不可授予/持有。
    /// </summary>
    public static bool IsAdminOnlyRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return false;
        return string.Equals(role, Menus.ConfigurationViewer, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, Menus.ConfigurationEditor, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, Menus.ConfigurationFull, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 非超级管理员不可授予/持有的受限角色：系统参数三档 + 数据工具写档（DataToolEditor/DataToolFull）。
    /// 数据工具只读档 DataToolViewer 不受限。
    /// </summary>
    public static bool IsRestrictedRole(string? role)
    {
        if (IsAdminOnlyRole(role)) return true;
        return string.Equals(role, Menus.DataToolEditor, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, Menus.DataToolFull, StringComparison.OrdinalIgnoreCase);
    }

    public static string[] GetAllRoles()
    {
        return new[]
        {
            Admin,
            // 订单管理
            Menus.OrderViewer, Menus.OrderEditor, Menus.OrderFull,
            // 工单管理
            Menus.WorkOrderViewer, Menus.WorkOrderEditor, Menus.WorkOrderFull,
            // 计划排程
            Menus.SchedulingViewer, Menus.SchedulingEditor, Menus.SchedulingFull,
            // 生产执行
            Menus.BatchViewer, Menus.BatchEditor, Menus.BatchFull,
            // 质量管理
            Menus.QualityViewer, Menus.QualityEditor, Menus.QualityFull,
            // 物料管理
            Menus.MaterialViewer, Menus.MaterialEditor, Menus.MaterialFull,
            // 仓库管理
            Menus.WarehouseViewer, Menus.WarehouseEditor, Menus.WarehouseFull,
            // 受托加工库
            Menus.EntrustedWarehouseViewer, Menus.EntrustedWarehouseEditor, Menus.EntrustedWarehouseFull,
            // 设备管理
            Menus.EquipmentViewer, Menus.EquipmentEditor, Menus.EquipmentFull,
            // 产品标准
            Menus.StandardViewer, Menus.StandardEditor, Menus.StandardFull,
            // 报表系统
            Menus.ReportViewer, Menus.ReportEditor, Menus.ReportFull,
            // 数据工具
            Menus.DataToolViewer, Menus.DataToolEditor, Menus.DataToolFull,
            // 扫码及看板
            Menus.ScanViewer, Menus.ScanEditor, Menus.ScanFull,
            // 基础资料
            Menus.BasicDataViewer, Menus.BasicDataEditor, Menus.BasicDataFull,
            // 系统参数
            Menus.ConfigurationViewer, Menus.ConfigurationEditor, Menus.ConfigurationFull,
            // 生产参数
            Menus.ProductionParamViewer, Menus.ProductionParamEditor, Menus.ProductionParamFull,
            // 用户管理
            Menus.UserViewer, Menus.UserEditor, Menus.UserFull,
        };
    }
}
