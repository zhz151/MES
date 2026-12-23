using MES.Shared.Constants;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 首页「常用入口」单条。
/// 不复用 <see cref="AppMenuNode"/>：菜单节点只有 Label/Href/Policy，而首页入口要做成图标磁贴，
/// 需要额外的图标与强调色（菜单树若加图标字段会牵动侧栏/手机两套渲染）。
/// </summary>
public sealed class AppShortcut
{
    /// <summary>必须与所指向菜单叶子的 Label 完全一致（AppShortcutsTests 断言）。</summary>
    public required string Label { get; init; }

    /// <summary>必须已存在于 <see cref="AppMenu.AllLeaves()"/>。</summary>
    public required string Href { get; init; }

    /// <summary>见 <see cref="AppShortcuts"/> 注释第 2 条；null = 仅需登录。</summary>
    public string? Policy { get; init; }

    /// <summary>磁贴图标（<c>Icons.Material.Filled.*</c>）。</summary>
    public string Icon { get; init; } = "";

    /// <summary>图标强调色（Material 调色板十六进制）。</summary>
    public string Accent { get; init; } = "#1976D2";
}

/// <summary>
/// 首页「常用入口」清单（2026-09-10 首版，2026-09-10 二次收敛为 9 项，2026-09-14 补齐扫码组为 11 项，
/// 2026-12-20 精简为 3 项：报表中心 + 扫码报工 + 扫码报维修；2026-12-21 新增「急批跟踪看板」；
/// 2026-12-22 新增「产检急单看板」；2026-12-23 新增「设备轧拉看板」，共 6 项）：
/// 面向日常高频操作的少数直达入口，**不是全量菜单复刻**
/// （AppMenu 全树约 90 个叶子，平铺既过长又比侧栏难找）。
/// 2026-12-20 用户决策：原 8 项中的订单列表 / 工单用料 / 生产执行计划 / 不合格报告 / 荒管库 / 订单成品区
/// 移出首页，日常业务页面统一走侧栏菜单（AppMenu 全树不变）。
///
/// 约束：
/// 1. 每条 <see cref="AppShortcut.Href"/> 必须已存在于 <see cref="AppMenu.AllLeaves()"/>，
///    Label 与 Href 必须与所指向菜单叶子一致
///    （由 AppShortcutsTests 断言兜底，防止菜单改名/移动后此处静默漂移）；
/// 2. Policy 必须等于该项在菜单树中的**有效策略**（叶子自身 Policy，未设则继承所属分组的 Policy）。
///    例：/orders 叶子自身无 Policy，有效策略是其分组「订单管理」的 OrderMenu。
///    —— 首页入口与侧栏菜单可见性必须严格一致：既不能比菜单宽（越权暴露），也不能比菜单窄（该有的看不到）；
/// 3. Policy 为 null 表示仅需登录（当前为「扫码及看板」组的「扫码报工」「扫码报维修」「产检急单看板」「急批跟踪看板」「设备轧拉看板」，
///    与侧栏菜单一致；巡检/自检已并入「扫码报工」统一入口）；
/// 4. 渲染侧按 Policy 过滤 → 各角色只看到自己相关的入口，无需按角色维护多份清单。
/// </summary>
public static class AppShortcuts
{
    /// <summary>
    /// 顺序按业务主线排列（报表 → 扫码/看板），但每条仍必须是菜单叶子的忠实投影；
    /// 新增/删除请同步 AppShortcutsTests 断言。
    /// 注意：此处用**分组门控**（XxxMenu，不含 Report 角色），与侧栏菜单完全一致 —— 报表角色本就不该从首页直进数据域页面。
    /// </summary>
    public static readonly IReadOnlyList<AppShortcut> Items =
    [
        new() { Label = "报表中心", Href = "/reports/overview", Policy = Roles.Policies.ReportView, Icon = Icons.Material.Filled.Assessment, Accent = "#00897B" },
        new() { Label = "扫码报工", Href = "/mobile-report", Icon = Icons.Material.Filled.QrCodeScanner, Accent = "#F57C00" },
        new() { Label = "扫码报维修", Href = "/repair-execute", Icon = Icons.Material.Filled.Handyman, Accent = "#D32F2F" },
        new() { Label = "产检急单看板", Href = "/urgent-inspection-board", Icon = Icons.Material.Filled.LocalFireDepartment, Accent = "#C62828" },
        new() { Label = "急批跟踪看板", Href = "/urgent-batch-board", Icon = Icons.Material.Filled.Bolt, Accent = "#AD1457" },
        new() { Label = "设备轧拉看板", Href = "/cold-roll-draw-board", Icon = Icons.Material.Filled.PrecisionManufacturing, Accent = "#1565C0" },
    ];
}
