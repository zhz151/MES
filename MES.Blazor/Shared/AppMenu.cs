using MES.Shared.Constants;

namespace MES.Blazor.Shared;

/// <summary>
/// 权威菜单树（单一数据源）。结构与顺序以电脑版 MainLayout 菜单为准（2026-09-05 对齐），
/// 桌面与手机共用，杜绝手写双份漂移（历史：手机订单组残留「牌号对照」、缺理化检测/
/// 用户管理等）。
///
/// 改动菜单只许改这里；新增/删除项请同步补 AppMenuTests 断言，防止回归。
/// 约定：Policy 用于组级或叶子级角色过滤；扫码组整组无 Policy（仅需登录）。
/// 2026-09-16：工位/员工管理自扫码组迁出，合入新建的「基础资料」组；
/// 同批「参数表」更名「系统参数」，组内叶子「系统参数(全局参数)」同步去重名改「全局参数」。
/// 2026-11-02：删除「工资结算」整组（工资结算上下文整体移除），「基础资料」仅保留工位/员工管理。
/// </summary>
public static class AppMenu
{
    public static readonly IReadOnlyList<AppMenuNode> Root =
    [
        // ─── 首页（仅需登录即可见，精确匹配 /）───
        new() { Label = "首页", Href = "/", MatchAll = true, Accent = "#7b1fa2" },

        // ─── 报表中心（2026-12-20 由「报表总览」改名，管理层看板，紧跟首页置顶；2026-09-10 用户决策：单叶组「报表系统」拍平为一级单项，门控 ReportView 移至叶子）───
        new() { Label = "报表中心", Href = "/reports/overview", Policy = Roles.Policies.ReportView, Accent = "#7b1fa2" },

        // ─── 订单管理 ───
        new() { Label = "订单管理", Policy = Roles.Policies.OrderMenu, Accent = "#1565c0", Children =
        [
            new() { Label = "订单列表", Href = "/orders" },
            // 2026-11-27：对外加工列表（客户委托我方加工，扁平单号+项次，JG 单号；不走工单，直接生产）
            new() { Label = "对外加工列表", Href = "/orders/entrusted-processing" },
            new() { Label = "客户管理", Href = "/customers" },
        ] },

        // ─── 工单管理（2026-09-15 拍平：原「工单操作 / 工单查询」两个二级分组取消，5 项并列二级）───
        // 2026-12：菜单改名（需求调整→工单需求调整，查询工单执行→工单执行现况、查询定尺工单→定尺单定尺现况），
        //          并「工单需求调整」下移至「工单用料」之后（授权/路由均不变）。
        // 2026-12-24：两项为纯只读页，名称末尾加「※」小标记与其它菜单区分（仅显示名，路由/权限不动）。
        new() { Label = "工单管理", Policy = Roles.Policies.WorkOrderMenu, Accent = "#1565c0", Children =
        [
            new() { Label = "工单生成", Href = "/workorders" },
            new() { Label = "工单用料", Href = "/material-plan-overview" },
            new() { Label = "工单需求调整", Href = "/workorders-demand-adjustment" },
            new() { Label = "工单执行现况※", Href = "/workorder-execution", Accent = "#2e7d32" },
            new() { Label = "定尺单定尺现况※", Href = "/fixed-length-work-order-view", Accent = "#2e7d32" },
        ] },

        // ─── 物料管理（含嵌套子组：圆棒穿孔；2026-12 用户决策：物料管理 + 仓库管理整体上移至「计划排程」之前）───
        new() { Label = "物料管理", Policy = Roles.Policies.MaterialMenu, Accent = "#1565c0", Children =
        [
            new() { Label = "采购订单", Href = "/purchase-orders" },
            new() { Label = "圆棒穿孔", Children =
            [
                new() { Label = "圆棒穿孔", Href = "/subcontract-orders" },
                new() { Label = "子项查询", Href = "/subcontract-return-items" },
            ] },
            // 2026-11-23：委外制成品（扁平单行，WZ 单号关联出库/回收）
            new() { Label = "委外制成品", Href = "/materials/finished-orders" },
            new() { Label = "供应商管理", Href = "/suppliers" },
        ] },

        // ─── 仓库管理（成品库为三级分组：外来成品待检区 / 订单成品区 / 备料成品区 / 成品不合格区）───
        new() { Label = "仓库管理", Policy = Roles.Policies.WarehouseMenu, Accent = "#1565c0", Children =
        [
            new() { Label = "物料进出存报表", Href = "/warehouse/monthly-stock" },
            new() { Label = "圆棒库", Href = "/warehouse/roundbar" },
            new() { Label = "荒管库", Href = "/warehouse/raw" },
            new() { Label = "半成品库", Href = "/warehouse/semi" },
            new() { Label = "余料库", Href = "/warehouse/wip" },
            new() { Label = "成品库", Children =
            [
                new() { Label = "外来成品待检区", Href = "/warehouse/external_fg" },
                new() { Label = "订单成品区", Href = "/warehouse/fg" },
                new() { Label = "备料成品区", Href = "/warehouse/fg_stock" },
                new() { Label = "成品不合格区", Href = "/warehouse/defect" },
            ] },
        ] },

        // ─── 对外加工库（2026-12-19 用户决策：原「仓库管理」下的三级分组升为一级独立菜单，
        //     独立角色档 EntrustedWarehouse；客户来料 + 本厂加工成品，与自有库存隔离；两区共用一张台账表按 Stage 过滤）───
        new() { Label = "对外加工库", Policy = Roles.Policies.EntrustedWarehouseView, Accent = "#1565c0", Children =
        [
            new() { Label = "来料区", Href = "/entrusted-warehouse/raw" },
            new() { Label = "成品区", Href = "/entrusted-warehouse/finished" },
        ] },

        // ─── 计划排程 ───
        new() { Label = "计划排程", Policy = Roles.Policies.SchedulingMenu, Accent = "#ef6c00", Children =
        [
            new() { Label = "工单排程", Href = "/scheduling-plans" },
            new() { Label = "冷轧排程", Href = "/cold-roll-plans" },
            new() { Label = "产检执行计划", Href = "/batch-plans" },
        ] },

        // ─── 扫码及看板（2026-09-16 由「扫码管理」更名「扫码操作」；2026-12-21 因组内新增
        //     「急批跟踪看板」更名为「扫码及看板」，并上移至「计划排程」之后（一线现场高频入口，
        //     与计划排程/生产执行构成现场动线）；整组仅需登录，角色代码 Scan* 不变）───
        new() { Label = "扫码及看板", Accent = "#ef6c00", Children =
        [
            // 2026-12-20 改名：报工扫码→扫码报工、设备扫码报维修→扫码报维修（仅显示名，路由/权限不动）
            new() { Label = "扫码报工", Href = "/mobile-report" },
            new() { Label = "扫码报维修", Href = "/repair-execute" },
            // 2026-12-22：产检急单看板（执行阶段=生产执行/成品检验 且 紧急性 A+急/A急 或 催单，全屏自动翻页看板，仅需登录）
            new() { Label = "产检急单看板", Href = "/urgent-inspection-board" },
            // 2026-12-21：急批跟踪看板（产检执行计划中抢单=是且未完成的批次，全屏自动翻页看板，仅需登录）
            new() { Label = "急批跟踪看板", Href = "/urgent-batch-board" },
            // 2026-12-23：设备轧拉看板（设备台账冷轧/冷拔设备 × 窗口内最新扫码首检/扫码报工记录，超窗或无异动 → 设备空置；窗口取配置 EquipmentThreshold/ScanActiveWindowHours；全屏自动翻页看板，仅需登录）
            new() { Label = "设备轧拉看板", Href = "/cold-roll-draw-board" },
        ] },

        // ─── 生产执行（2026-09-15 用户决策：原「批次管理」更名，组内各叶子全属生产执行动作，
        //     且与「计划排程」构成 计划→执行 关系；角色代码 BatchViewer/Editor/Full 保持不改）───
        new() { Label = "生产执行", Policy = Roles.Policies.BatchMenu, Accent = "#ef6c00", Children =
        [
            new() { Label = "生产批次", Href = "/batches" },
            new() { Label = "生产记录", Href = "/production-records" },
            new() { Label = "轧拉坯称重", Href = "/batch-weighings" },
            new() { Label = "工段委外", Href = "/section-outsources" },
            new() { Label = "委外单位管理", Href = "/outsource-vendors" },
            // 2026-12-13：删除「工艺卡打印」菜单项（入口已在生产批次页页头按钮，避免重复）
        ] },

        // ─── 质量管理（含三级子组：巡检与自检、理化检测；2026-12-17 单叶组「炉号/化学」「无损检验」共 2 项拍平为二级叶子）───
        new() { Label = "质量管理", Policy = Roles.Policies.QualityMenu, Accent = "#ef6c00", Children =
        [
            new() { Label = "检验记录", Href = "/quality/inspection-records" },
            // 2026-11-15：成品包装记录（一条记录 = 一包）
            new() { Label = "成品包装", Href = "/quality/finished-packaging" },
            // 2026-12-10：巡检与自检合并为一级子组（「自检反馈」由此前模块更名）
            new() { Label = "巡检与自检", Children =
            [
                new() { Label = "巡检", Href = "/quality/inspection-patrol" },
                // 2026-12-23：轧拉首检（冷轧/冷拔开工时的自检记录，仿自检但不联动 NCR）
                new() { Label = "轧拉首检", Href = "/quality/cold-roll-draw-first-inspection" },
                new() { Label = "自检反馈", Href = "/quality/nonconforming-feedback" },
            ] },
            // 2026-12-10：不合格报告平铺至质量管理（原「不合格处置」分组取消）
            new() { Label = "不合格报告", Href = "/quality/ncr" },
            // 2026-12-17：原单叶组「炉号/化学」拍平（仅「炉号登记」一项；化学检验在「理化检测」下）
            new() { Label = "炉号登记", Href = "/quality/furnace" },
            new() { Label = "理化检测", Children =
            [
                new() { Label = "化学检验", Href = "/quality/chemical-analysis" },
                new() { Label = "硬度检验", Href = "/quality/hardness-test" },
                new() { Label = "晶粒度检验", Href = "/quality/grain-size-test" },
                new() { Label = "点腐蚀检验", Href = "/quality/pitting-corrosion-test" },
                new() { Label = "晶间腐蚀检验", Href = "/quality/intergranular-corrosion-test" },
                new() { Label = "室温拉伸检验", Href = "/quality/tensile-test" },
                new() { Label = "金相检验", Href = "/quality/metallographic-test" },
                new() { Label = "压扁检验", Href = "/quality/flattening-test" },
                new() { Label = "扩口检验", Href = "/quality/flaring-test" },
            ] },
            // 2026-11-01：无损检验（涡流/超声波）单独成表 —— 检验记录记流水、无损报告记 14 项技术参数；
            // 2026-12-17：原单叶组「无损检验」拍平为二级叶子「无损检验报告」
            new() { Label = "无损检验报告", Href = "/quality/ndt-reports" },
            new() { Label = "质量证明书", Href = "/quality/certificates" },
        ] },

        // ─── 设备管理 ───
        new() { Label = "设备管理", Policy = Roles.Policies.EquipmentView, Accent = "#455a64", Children =
        [
            new() { Label = "设备台账", Href = "/equipment" },
            new() { Label = "维修记录", Href = "/repair-orders" },
            new() { Label = "保养记录", Href = "/maintenance-orders" },
            new() { Label = "点检记录", Href = "/inspection-records" },
        ] },

        // ─── 产品标准（2026-09-15 用户决策：原「生产标准」更名；角色代码 StandardViewer/Editor/Full 保持不改）───
        new() { Label = "产品标准", Policy = Roles.Policies.StandardView, Accent = "#455a64", Children =
        [
            new() { Label = "标准号列表", Href = "/standard-registers" },
            new() { Label = "标准号检验项要求", Href = "/standard-inspection-requirements" },
            new() { Label = "子标准速览", Href = "/sub-standard-quick-views" },
            new() { Label = "标准牌号化学成分", Href = "/grade-chemical-compositions" },
            new() { Label = "标准牌号物理性能", Href = "/grade-physical-properties" },
            new() { Label = "工厂牌号", Href = "/grade-mappings" },
            new() { Label = "工厂检验项要求", Href = "/factory-inspection-requirements" },
        ] },

        // ─── 基础资料（2026-09-16 新增：日常可维护的主数据档案；
        //     与「系统参数」的分工：系统参数倾向定型后不再改动，本组为可持续维护的数据）───
        new() { Label = "基础资料", Policy = Roles.Policies.BasicDataView, Accent = "#455a64", Children =
        [
            new() { Label = "工位管理", Href = "/workstations" },
            new() { Label = "员工管理", Href = "/employees" },
            new() { Label = "区域车间", Href = "/workshop-areas" },
        ] },

        // ─── 生产参数（2026-11-04 新增：决定工单基本生产周期的周期系数类配置，
        //     可由现场按实际产能调整；与「系统参数」的分工＝本组改动直接影响工量/工艺周期计算结果）
        //     2026-12-17：排程类 3 项（冷轧产能档案 / 冷轧机台数 / 产能均衡）自「系统参数」迁入
        //     2026-12-18：一级菜单上移至「系统参数」上方（本组现场高频调整，排在行政定型参数之前）───
        new() { Label = "生产参数", Policy = Roles.Policies.ProductionParamView, Accent = "#455a64", Children =
        [
            new() { Label = "周期-工段天数", Href = "/section-standard-days" },
            new() { Label = "周期-默认天数", Href = "/process-cycle-default" },
            new() { Label = "周期-规格日产预估", Href = "/daily-output-estimates" },
            new() { Label = "周期-工作日历", Href = "/work-calendar" },
            new() { Label = "排程-冷轧产能档案", Href = "/cold-roll-capacities" },
            new() { Label = "排程-冷轧机台数", Href = "/cold-roll-machine-configs" },
            // 2026-12-17：原「排程-段落日产」更名「排程-产能均衡」（本表用于段落产能均衡判断）
            new() { Label = "排程-产能均衡", Href = "/section-paragraph-config-settings" },
        ] },

        // ─── 系统参数（2026-09-16 由「参数表」更名；角色代码 Configuration* 不改）
        //     2026-11-04：组内按「结构- / 系统- / 排程-」三类前缀重排，周期类配置拆往「生产参数」组
        //     2026-12-17：排程类 3 项（冷轧产能档案 / 冷轧机台数 / 产能均衡）并迁往「生产参数」组
        //     2026-12-18：位于「生产参数」之后 ───
        new() { Label = "系统参数", Policy = Roles.Policies.ConfigurationView, Accent = "#455a64", Children =
        [
            new() { Label = "结构-生产模式", Href = "/process-definitions" },
            new() { Label = "结构-工段", Href = "/standard-work-days" },
            new() { Label = "系统-字典", Href = "/dict-value-definitions" },
            new() { Label = "系统-枚举", Href = "/enum-display-definitions" },
            new() { Label = "系统-全局参数", Href = "/config-parameters" },
            new() { Label = "系统-附件保留期", Href = "/attachment-retention" },
            new() { Label = "系统-打印配置", Href = "/print-config" },
            new() { Label = "系统-单据编号规则", Href = "/numbering-rules" },
            // 2026-12-28：单位授权配置页（仅超级管理员可见；不进单位白名单候选，见 UnitAccessCatalog.AdminOnlyRoute）
            new() { Label = "系统-单位授权", Href = "/unit-access", Policy = Roles.Admin },
        ] },

        // ─── 数据工具（单项，非分组；2026-09-10 用户决策移至参数表之后）───
        new() { Label = "数据工具", Href = "/data-exchange", Policy = Roles.Policies.DataToolView, Accent = "#455a64" },

        // ─── 用户管理（单项，非分组）───
        new() { Label = "用户管理", Href = "/admin/users", Policy = Roles.Policies.UserView, Accent = "#7b1fa2" },
    ];

    /// <summary>深度优先收集所有叶子节点（供测试与通用逻辑使用）。</summary>
    public static IEnumerable<AppMenuNode> AllLeaves()
        => AllLeaves(Root);

    private static IEnumerable<AppMenuNode> AllLeaves(IEnumerable<AppMenuNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.IsLeaf)
                yield return node;
            else
            {
                foreach (var leaf in AllLeaves(node.Children))
                    yield return leaf;
            }
        }
    }

    /// <summary>按 Label 精确查一组/叶子（供测试断言漂移防护）。</summary>
    public static AppMenuNode? Find(string label)
    {
        foreach (var node in Root)
        {
            if (node.Label == label)
                return node;
            if (!node.IsLeaf)
            {
                var hit = Find(node.Children, label);
                if (hit is not null)
                    return hit;
            }
        }
        return null;
    }

    private static AppMenuNode? Find(IEnumerable<AppMenuNode> nodes, string label)
    {
        foreach (var node in nodes)
        {
            if (node.Label == label)
                return node;
            if (!node.IsLeaf)
            {
                var hit = Find(node.Children, label);
                if (hit is not null)
                    return hit;
            }
        }
        return null;
    }
}
