using FluentAssertions;
using MES.Blazor.Shared;
using MES.Shared.Constants;

namespace MES.Tests.Components;

/// <summary>
/// 菜单树（AppMenu）结构回归测试。
/// 桌面 MainLayout 与手机 MobileLayout 共用此树，凡树结构被误改导致「两版漂移」
/// （历史：手机订单组残留牌号对照、缺理化检测/质量证明书/用户管理等）在此暴露。
/// 改动菜单请同步更新这些断言。
/// </summary>
public class AppMenuTests
{
    private static AppMenuNode Node(string label) =>
        AppMenu.Root.Single(n => n.Label == label);

    [Fact]
    public void 订单组_三个子项_含对外加工列表_不含订单在库成品与工厂牌号()
    {
        // 2026-11-27：新增「对外加工列表」，置于「订单列表」与「客户管理」之间。
        // 2026-12-17：「订单在库成品」页面连同「待定」临时区整链路删除。
        var order = Node("订单管理");
        order.IsLeaf.Should().BeFalse();
        order.Policy.Should().Be(Roles.Policies.OrderMenu);
        order.Children.Select(c => c.Href).Should().Equal("/orders", "/entrusted-processing", "/customers");
        order.Children.Should().NotContain(n => n.Label == "订单在库成品"
            || n.Href == "/orders/pending-delivery"
            || n.Label == "工厂牌号" || n.Href == "/grade-mappings");
        AppMenu.Find("待定").Should().BeNull();
        AppMenu.AllLeaves().Should().NotContain(n => n.Href == "/orders/pending-delivery");
    }

    [Fact]
    public void 工厂牌号_仅存在于产品标准组_且位于工厂检验项要求之前()
    {
        // 2026-09-15 用户决策：一级菜单「生产标准」更名「产品标准」（组内 9 项均为产品标准数据）；
        // 角色代码 StandardViewer/Editor/Full 未改。
        // 2026-11-04 用户决策：菜单「牌号对照」更名「工厂牌号对照」并前移至「工厂检验项要求」之前
        // 2026-12-25 用户决策：菜单「工厂牌号对照」简化「工厂牌号」、「牌号物理性能」更名「标准牌号物理性能」
        //（纯显示名 + 菜单位置；路由 /grade-mappings、/grade-physical-properties、角色代码 Standard*、表名均不动）。
        var standard = Node("产品标准");
        standard.Policy.Should().Be(Roles.Policies.StandardView);
        standard.Children.Should().ContainSingle(n => n.Label == "工厂牌号" && n.Href == "/grade-mappings");
        standard.Children.Should().ContainSingle(n => n.Label == "标准牌号物理性能" && n.Href == "/grade-physical-properties");

        // 位置：紧随「标准牌号物理性能」之后、「工厂检验项要求」之前
        var labels = standard.Children.Select(c => c.Label).ToList();
        labels.IndexOf("工厂牌号").Should().BeGreaterThan(labels.IndexOf("标准牌号物理性能"));
        labels.IndexOf("工厂牌号").Should().Be(labels.IndexOf("工厂检验项要求") - 1);

        // 全树「工厂牌号」只能出现这一次；旧名「牌号对照」「工厂牌号对照」「牌号物理性能」不得残留
        AppMenu.AllLeaves().Count(n => n.Label == "工厂牌号").Should().Be(1);
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "牌号对照");
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "工厂牌号对照");
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "牌号物理性能");

        // 旧一级菜单名「生产标准」全树（含非叶节点）不得残留；角色代码/Policy 仍 Standard*
        AppMenu.Find("生产标准").Should().BeNull();
    }

    [Fact]
    public void 质量管理_理化检测与巡检自检改为卡片首页叶子_无三级子组()
    {
        // 2026-12-31：原三级子组「理化检测」「巡检与自检」改为卡片首页叶子（仿仓库首页），
        // 子页路由嵌套于 hub 前缀下（/quality/physical-chemical-test/...、/quality/patrol-and-self-inspection/...）；
        // 全菜单至此无三级菜单项。
        var quality = Node("质量管理");
        quality.Children.Should().ContainSingle(n => n.Label == "质量证明书" && n.Href == "/quality/certificates");

        var physical = quality.Children.Single(n => n.Label == "理化检测");
        physical.IsLeaf.Should().BeTrue();
        physical.Href.Should().Be("/quality/physical-chemical-test");
        physical.Children.Should().BeEmpty();

        // 2026-12-17：原单叶组「炉号/化学」拍平，炉号登记直接为质量管理二级叶子；旧组名不得残留
        quality.Children.Should().ContainSingle(n => n.Label == "炉号登记" && n.Href == "/quality/furnace" && n.IsLeaf);
        quality.Children.Should().NotContain(n => n.Label == "炉号/化学");
        AppMenu.Find("炉号/化学").Should().BeNull();

        // 巡检与自检（2026-12-10 合并为子组；2026-12-31 改卡片首页叶子）
        var patrolAndSelf = quality.Children.Single(n => n.Label == "巡检与自检");
        patrolAndSelf.IsLeaf.Should().BeTrue();
        patrolAndSelf.Href.Should().Be("/quality/patrol-and-self-inspection");
        patrolAndSelf.Policy.Should().BeNull();   // 组级授权，叶子不再重复挂档

        // 原三级菜单路由不再作为菜单叶子出现（子页路由嵌套于 hub 前缀下）
        foreach (var old in new[]
        {
            "/quality/inspection-patrol", "/quality/cold-roll-draw-first-inspection", "/quality/nonconforming-feedback",
            "/quality/chemical-analysis", "/quality/hardness-test", "/quality/grain-size-test",
            "/quality/pitting-corrosion-test", "/quality/intergranular-corrosion-test", "/quality/tensile-test",
            "/quality/metallographic-test", "/quality/flattening-test", "/quality/flaring-test",
        })
        {
            AppMenu.AllLeaves().Should().NotContain(n => n.Href == old);
        }
        AppMenu.AllLeaves().Count(n => n.Href == "/quality/physical-chemical-test").Should().Be(1);
        AppMenu.AllLeaves().Count(n => n.Href == "/quality/patrol-and-self-inspection").Should().Be(1);

        // 不合格报告（2026-12-10）：原「不合格处置」子组取消，平铺至「质量管理」
        quality.Children.Should().ContainSingle(n => n.Label == "不合格报告" && n.Href == "/quality/ncr");
        quality.Children.Should().NotContain(n => n.Label == "不合格处置");

        // 2026-11-12：「成检追踪」菜单与页面列表整体删除（读模型一并下线）
        quality.Children.Should().NotContain(n => n.Label == "成检追踪");
        AppMenu.AllLeaves().Should().NotContain(n => n.Href == "/quality/process-tracking");

        // 顺序：检验记录 → 成品包装 → 巡检与自检 → 不合格报告
        var recordIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "检验记录").i;
        var finishedPackagingIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "成品包装").i;
        var patrolAndSelfIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "巡检与自检").i;
        var ncrIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "不合格报告").i;
        quality.Children.Should().ContainSingle(n => n.Label == "成品包装" && n.Href == "/quality/finished-packaging");
        AppMenu.AllLeaves().Count(n => n.Href == "/quality/finished-packaging").Should().Be(1);
        finishedPackagingIndex.Should().Be(recordIndex + 1);
        patrolAndSelfIndex.Should().Be(finishedPackagingIndex + 1);
        ncrIndex.Should().Be(patrolAndSelfIndex + 1);

        // 无损检验报告（2026-11-01 新增；2026-12-17 原单叶组「无损检验」拍平为二级叶子）：
        // 紧随「理化检测」之后、位于「质量证明书」之前
        var ndt = quality.Children.Single(n => n.Label == "无损检验报告");
        ndt.IsLeaf.Should().BeTrue();
        ndt.Href.Should().Be("/quality/ndt-reports");
        quality.Children.Should().NotContain(n => n.Label == "无损检验");
        AppMenu.Find("无损检验").Should().BeNull();
        AppMenu.AllLeaves().Count(n => n.Href == "/quality/ndt-reports").Should().Be(1);
        var physicalIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "理化检测").i;
        var ndtIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "无损检验报告").i;
        var certIndex = quality.Children.Select((n, i) => (n, i)).First(x => x.n.Label == "质量证明书").i;
        ndtIndex.Should().BeGreaterThan(physicalIndex);
        ndtIndex.Should().BeLessThan(certIndex);

        // 全树无三级菜单项（2026-12-31 起）
        quality.Children.Should().OnlyContain(n => n.IsLeaf);
    }

    [Fact]
    public void 物料管理_四项并列二级_圆棒穿孔拍平_子项查询不在菜单()
    {
        // 2026-12-31：原三级子组「圆棒穿孔」（圆棒穿孔 + 子项查询）拍平为二级叶子；
        // 子项查询改为圆棒穿孔页头图标按钮入口（/subcontract-return-items 路由保留）
        var material = Node("物料管理");
        material.IsLeaf.Should().BeFalse();
        material.Policy.Should().Be(Roles.Policies.MaterialMenu);
        material.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("采购订单", "/purchase-orders"),
            ("圆棒穿孔", "/subcontract-orders"),
            ("委外制成品", "/materials/finished-orders"),
            ("供应商管理", "/suppliers"));
        material.Children.Should().OnlyContain(n => n.IsLeaf);
        AppMenu.AllLeaves().Should().NotContain(n => n.Href == "/subcontract-return-items");
        AppMenu.AllLeaves().Count(n => n.Href == "/subcontract-orders").Should().Be(1);
    }

    [Fact]
    public void 工单管理_六项并列二级_无子分组()
    {
        var wo = Node("工单管理");
        wo.IsLeaf.Should().BeFalse();
        wo.Policy.Should().Be(Roles.Policies.WorkOrderMenu);

        // 2026-09-15 拍平：原「工单操作 / 工单查询」两个三级分组取消，5 项直接为二级叶子
        // 2026-11-14：删除「用投料核查」菜单项及其列表页面（核查口径迁入「工单执行现况」列）
        // 2026-12：菜单改名（需求调整→工单需求调整 / 查询工单执行→工单执行现况 / 查询定尺工单→定尺单定尺现况），
        //          且「工单需求调整」下移至「工单用料」之后（授权/路由不变）
        // 2026-12-24：两项只读页名称末尾加「※」小标记
        wo.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("工单生成", "/workorders"),
            ("工单用料", "/material-plan-overview"),
            ("工单需求调整", "/workorders-demand-adjustment"),
            ("工单执行现况※", "/workorder-execution"),
            ("定尺单定尺现况※", "/fixed-length-work-order-view"));

        wo.Children.Should().OnlyContain(n => n.IsLeaf);
        // 旧分组名全树（含非叶节点）不得残留
        AppMenu.Find("工单操作").Should().BeNull();
        AppMenu.Find("工单查询").Should().BeNull();
    }

    [Fact]
    public void 生产执行组_五项叶子()
    {
        // 2026-09-15 用户决策：原「批次管理」更名「生产执行」（组内各叶子全属生产执行动作，
        // 且与「计划排程」构成 计划→执行 关系）；角色代码 BatchViewer/Editor/Full 未改。
        // 2026-11-11：删除「生产执行核查」菜单项及其列表页面。
        // 2026-12-13：删除「工艺卡打印」菜单项（入口已在生产批次页页头按钮，页面路由保持不变）。
        var batch = Node("生产执行");
        batch.IsLeaf.Should().BeFalse();
        batch.Policy.Should().Be(Roles.Policies.BatchMenu);
        batch.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("生产批次", "/batches"),
            ("生产记录", "/production-records"),
            ("轧拉坯称重", "/batch-weighings"),
            ("工段委外", "/section-outsources"),
            ("委外单位管理", "/outsource-vendors"));

        // 旧菜单名「批次首页」全树不得残留；已删除的「生产执行核查」「工艺卡打印」不得复活
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "批次首页");
        AppMenu.AllLeaves().Count(n => n.Label == "生产批次").Should().Be(1);
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "生产执行核查");
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "工艺卡打印");
        AppMenu.AllLeaves().Count(n => n.Label == "委外单位管理").Should().Be(1);
    }

    [Fact]
    public void 计划排程_三项并列二级_产检执行计划取代批次计划()
    {
        // 2026-09-15 用户决策：计划排程下「批次计划」更名「生产计划」（避免与一级「生产执行」两处都叫「批次」；
        // 2026-12-03 成检计划并入后「生产计划」再更名「生产执行计划」并删除「成检计划」叶子；
        // 2026-12-21 更名「产检执行计划」（页面已含检验数据/产检负荷，名称更贴合）；
        // 2026-12-09 删除「订单负荷总量」菜单及其页面；
        // 页面路由 /batch-plans、接口 api/batch-plan/*、实体 BatchPlanSchedule 全部不变）
        var scheduling = Node("计划排程");
        scheduling.IsLeaf.Should().BeFalse();
        scheduling.Policy.Should().Be(Roles.Policies.SchedulingMenu);
        scheduling.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("工单排程", "/scheduling-plans"),
            ("冷轧排程", "/cold-roll-plans"),
            ("产检执行计划", "/batch-plans"));

        // 已删除的「订单负荷总量」不得复活
        AppMenu.Find("订单负荷总量").Should().BeNull();
        AppMenu.AllLeaves().Should().NotContain(n => n.Href == "/plan-overview");

        // 旧菜单名「批次计划」全树（含非叶节点）不得残留
        AppMenu.Find("批次计划").Should().BeNull();
        AppMenu.AllLeaves().Count(n => n.Href == "/batch-plans").Should().Be(1);
    }

    [Fact]
    public void 手机曾缺失的模块_均在树内()
    {
        // 首页（精确匹配 /）
        var home = Node("首页");
        home.IsLeaf.Should().BeTrue();
        home.Href.Should().Be("/");
        home.MatchAll.Should().BeTrue();
        home.Policy.Should().BeNull();

        // 基础资料整组（2026-11-02 工资结算上下文整体移除后保留的系统主数据菜单）
        var basic = Node("基础资料");
        basic.Policy.Should().Be(Roles.Policies.BasicDataView);
        basic.Children.Should().Contain(n => n.Label == "员工管理" && n.Href == "/employees");

        // 用户管理单项
        var users = Node("用户管理");
        users.IsLeaf.Should().BeTrue();
        users.Href.Should().Be("/admin/users");
        users.Policy.Should().Be(Roles.Policies.UserView);

        // 数据工具单项
        var dataTool = Node("数据工具");
        dataTool.IsLeaf.Should().BeTrue();
        dataTool.Href.Should().Be("/data-exchange");
        dataTool.Policy.Should().Be(Roles.Policies.DataToolView);
    }

    [Fact]
    public void 扫码组_整组仅登录_纯扫码作业入口()
    {
        // 2026-09-16 用户决策：组名「扫码管理」→「扫码操作」（组内 4 项全是一线操作入口、无管理功能）；
        // 2026-12-21：组内新增「急批跟踪看板」后更名「扫码及看板」并上移至「计划排程」之后。
        // ⚠️ 仅组名与位置：`Scan*` 角色代码 / 组 `Policy=null` / 3 个叶子名与路由一律不变。
        AppMenu.Find("扫码管理").Should().BeNull();   // 旧组名不得残留
        AppMenu.Find("扫码操作").Should().BeNull();   // 2026-12-21 旧组名不得残留
        var scan = Node("扫码及看板");
        scan.Policy.Should().BeNull(); // 整组仅需登录
        scan.Children.Should().Contain(n => n.Label == "扫码报工" && n.Href == "/mobile-report" && n.Policy == null);
        scan.Children.Should().Contain(n => n.Label == "扫码报维修" && n.Href == "/repair-execute" && n.Policy == null);
        scan.Children.Should().NotContain(n => n.Href == "/mobile-quality/patrol" || n.Href == "/mobile-quality/feedback");

        // 2026-12-11：巡检/自检统一并入「扫码报工」（原「巡检扫码」「自检反馈扫码」页下线）
        scan.Children.Should().NotContain(n => n.Href == "/mobile-quality/patrol" || n.Href == "/mobile-quality/feedback");

        // 2026-09-16：工位/员工管理已迁至「基础资料」组；本组回归纯扫码入口
        // 2026-12-21：追加「急批跟踪看板」（生产执行计划抢单=是且未完成，全屏自动翻页，仅需登录）
        // 2026-12-22：追加「产检急单看板」（位于「急批跟踪看板」上方）
        // 2026-12-23：追加「设备轧拉看板」（设备台账冷轧/冷拔设备 × 窗口内最新扫码首检/扫码报工记录，超窗或无异动显示设备空置，仅需登录）
        scan.Children.Should().HaveCount(5);
        scan.Children.Should().Contain(n => n.Label == "急批跟踪看板" && n.Href == "/urgent-batch-board" && n.Policy == null);
        scan.Children.Should().Contain(n => n.Label == "产检急单看板" && n.Href == "/urgent-inspection-board" && n.Policy == null);
        scan.Children.Should().Contain(n => n.Label == "设备轧拉看板" && n.Href == "/cold-roll-draw-board" && n.Policy == null);
        var labels = scan.Children.Select(n => n.Label).ToList();
        labels.IndexOf("产检急单看板").Should().Be(labels.IndexOf("急批跟踪看板") - 1);
        labels.IndexOf("设备轧拉看板").Should().Be(labels.IndexOf("急批跟踪看板") + 1);
        scan.Children.Should().OnlyContain(n => n.Policy == null && n.IsLeaf);
        scan.Children.Should().NotContain(n => n.Href == "/workstations" || n.Href == "/employees");
    }

    [Fact]
    public void 基础资料组_三项_工位员工与区域车间()
    {
        // 2026-09-16 用户决策：新建一级菜单「基础资料」，工位/员工档案自「扫码操作」（2026-12-21 更名「扫码及看板」）迁入；
        // 定位为「可持续维护的主数据」（与倾向定型后不再改动的「系统参数」分工）。
        // 2026-11-02：工资结算上下文整体移除；2026-12-10：新增「区域车间」（巡检/设备台账/委外本厂车间共用；2026-12-25 自字典迁出为独立实体表+数据工具）。
        var basic = Node("基础资料");
        basic.IsLeaf.Should().BeFalse();
        basic.Policy.Should().Be(Roles.Policies.BasicDataView);
        basic.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("工位管理", "/workstations"),
            ("员工管理", "/employees"),
            ("区域车间", "/workshop-areas"));

        // 全树唯一性：3 项不得在其它组重复出现
        foreach (var href in new[] { "/workstations", "/employees", "/workshop-areas" })
            AppMenu.AllLeaves().Count(n => n.Href == href).Should().Be(1);

        // 位置：在「系统参数」「生产参数」之前（同为配置维护类）
        // 2026-12-18：生产参数上移至系统参数上方
        AppMenu.Root.Select(n => n.Label).Should().ContainInOrder("基础资料", "生产参数", "系统参数");
    }

    [Fact]
    public void 参数表更名系统参数_旧名不留残_组内叶子去重名()
    {
        // 2026-09-16：一级菜单「参数表」更名「系统参数」；角色代码 Configuration* / 路由 / 表名全部不改。
        // 2026-11-04：组内按「结构- / 系统-」前缀重排，周期类配置拆往「生产参数」组；
        // 2026-12-17：排程类 3 项（冷轧产能档案 / 冷轧机台数 / 产能均衡）并迁往「生产参数」组。
        var config = Node("系统参数");
        config.Policy.Should().Be(Roles.Policies.ConfigurationView);
        config.Children.Should().Contain(n => n.Label == "系统-全局参数" && n.Href == "/config-parameters");

        AppMenu.Find("参数表").Should().BeNull();                          // 旧一级菜单名不得残留
        AppMenu.Find("系统参数").Should().Be(config);                       // 精确查 Label 命中组节点，非叶子
        AppMenu.AllLeaves().Should().NotContain(n => n.Label == "系统参数(全局参数)");
    }

    [Fact]
    public void 系统参数组_按授权归属重排_七项两类前缀()
    {
        // 2026-11-04：按授权归属分组 —— 结构/身份类仅管理员维护（Configuration），
        // 周期类拆往「生产参数」（现场可配）。
        // 同日晚：「系统-附件保留期」自全局参数 AttachmentRetention 类目拆为独立页。
        // 2026-12：冷轧排程重构 —— 删除「结构-冷轧机台组」页，「重点工段日产」并入段落配置。
        // 2026-12-17：排程类 3 项（冷轧产能档案 / 冷轧机台数 / 产能均衡）并迁往「生产参数」组。
        // 2026-12-20：新增「系统-打印配置」/print-config（统一标题前缀 + 细类标题覆盖）。
        // 2026-12-21：新增「系统-单据编号规则」/numbering-rules（独立配置表 NumberingRuleConfigs）。
        // 2026-12-28：新增「系统-单位授权」/unit-access（仅超级管理员可见；不进单位白名单候选）。
        // 2027-01-01：新增「系统-单位信息」/unit-profile（单位名称 + 系统标题，顶栏标题数据源）。
        var config = Node("系统参数");
        config.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("结构-生产模式", "/process-definitions"),
            ("结构-工段", "/standard-work-days"),
            ("系统-字典", "/dict-value-definitions"),
            ("系统-枚举", "/enum-display-definitions"),
            ("系统-全局参数", "/config-parameters"),
            ("系统-附件保留期", "/attachment-retention"),
            ("系统-打印配置", "/print-config"),
            ("系统-单据编号规则", "/numbering-rules"),
            ("系统-单位信息", "/unit-profile"),
            ("系统-单位授权", "/unit-access"));
        config.Children.Single(n => n.Href == "/unit-access").Policy.Should().Be(Roles.Admin);
    }

    [Fact]
    public void 生产参数组_七项周期与排程配置_现场可配()
    {
        // 2026-11-04 新增一级菜单「生产参数」：决定工单基本生产周期的周期系数类配置，
        // 从「系统参数」拆出以独立授权（ProductionParam* 三档）。
        // 2026-12 新增「周期-工作日历」(/work-calendar)。
        // 2026-12-17：排程类 3 项自「系统参数」迁入；「排程-段落日产」更名「排程-产能均衡」。
        var prod = Node("生产参数");
        prod.IsLeaf.Should().BeFalse();
        prod.Policy.Should().Be(Roles.Policies.ProductionParamView);
        prod.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("周期-工段天数", "/section-standard-days"),
            ("周期-默认天数", "/process-cycle-default"),
            ("周期-规格日产预估", "/daily-output-estimates"),
            ("周期-工作日历", "/work-calendar"),
            ("排程-冷轧产能档案", "/cold-roll-capacities"),
            ("排程-冷轧机台数", "/cold-roll-machine-configs"),
            ("排程-产能均衡", "/section-paragraph-config-settings"));
        prod.Children.Should().OnlyContain(n => n.Policy == null);         // 组级授权，叶子不再重复挂档
    }

    [Fact]
    public void 仓库组_仅仓库首页与物料进出存报表两个叶子()
    {
        // 2026-12-19：原三级分组升为一级菜单「对外加工库」（见 对外加工库_一级菜单_位于仓库管理下方）。
        // 2026-12-31：各仓库入口完全交给仓库首页卡片，「圆棒库/荒管库/半成品库/余料库/成品库」叶子菜单已删除
        var wh = Node("仓库管理");
        wh.IsLeaf.Should().BeFalse();
        wh.Policy.Should().Be(Roles.Policies.WarehouseMenu);

        wh.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("仓库首页", "/warehouse"),
            ("物料进出存报表", "/warehouse/monthly-stock"));
        wh.Children.Should().OnlyContain(n => n.Policy == null);             // 组级授权，叶子不再重复挂档
    }

    [Fact]
    public void 对外加工库_一级菜单_位于仓库管理下方()
    {
        // 2026-12-19：原「对外加工库」三级分组升为一级独立菜单，独立角色档 EntrustedWarehouse
        var entrusted = Node("对外加工库");
        entrusted.IsLeaf.Should().BeFalse();
        entrusted.Policy.Should().Be(Roles.Policies.EntrustedWarehouseView);
        entrusted.Children.Select(n => (n.Label, n.Href)).Should().Equal(
            ("来料区", "/entrusted-warehouse/raw"),
            ("成品区", "/entrusted-warehouse/finished"));
        entrusted.Children.Should().OnlyContain(n => n.Policy == null);     // 组级授权，叶子不再重复挂档

        var labels = AppMenu.Root.Select(n => n.Label).ToList();
        labels.IndexOf("对外加工库").Should().Be(labels.IndexOf("仓库管理") + 1);
    }

    [Fact]
    public void 根级顺序_与电脑版历史一致()
    {
        // 2026-12：物料管理 + 仓库管理整体上移至「计划排程」之前
        // 2026-12-18：生产参数上移至系统参数上方
        // 2026-12-19：对外加工库（原三级分组）升为一级菜单，位于仓库管理下方
        // 2026-12-21：扫码操作更名「扫码及看板」，上移至「计划排程」之后
        AppMenu.Root.Select(n => n.Label).Should().Equal(
            "首页", "报表中心", "订单管理", "工单管理", "物料管理", "仓库管理", "对外加工库", "计划排程", "扫码及看板", "生产执行", "质量管理",
            "设备管理", "产品标准",
            "基础资料", "生产参数", "系统参数", "数据工具", "用户管理");
    }

    [Fact]
    public void 树内叶子无重复目标链接()
    {
        var hrefs = AppMenu.AllLeaves().Where(n => n.Href != null).Select(n => n.Href!);
        hrefs.Should().OnlyHaveUniqueItems();
    }
}
