using FluentAssertions;
using MES.Blazor.Shared;
using MES.Shared.Constants;

namespace MES.Tests.Components;

/// <summary>
/// 首页「常用入口」清单（AppShortcuts）与菜单树（AppMenu）的一致性回归测试。
///
/// 首页横条是菜单的**子集投影**：Href 必须真实存在、Label 与**有效策略**必须与所指向菜单叶子一致，
/// 否则会出现「菜单改名后首页仍显示旧名」「首页入口比侧栏菜单宽（越权暴露）或更窄（该有的看不到）」
/// 这类静默漂移。改动菜单或常用入口请同步更新这些断言。
///
/// ⚠️ 注意 AppMenu 的角色策略挂在**分组节点**上（例：/orders 叶子 Policy=null，门控在「订单管理」组），
/// 因此必须比较「叶子自身 Policy ?? 最近祖先分组 Policy」，不能直接比叶子自身 Policy。
/// </summary>
public class AppShortcutsTests
{
    private sealed record EffectiveLeaf(AppMenuNode Leaf, string? EffectivePolicy);

    /// <summary>Href → (叶子, 有效策略)。有效策略 = 自身 Policy ?? 最近祖先分组 Policy。</summary>
    private static Dictionary<string, EffectiveLeaf> EffectiveLeaves()
    {
        var result = new Dictionary<string, EffectiveLeaf>(StringComparer.OrdinalIgnoreCase);

        void Walk(IEnumerable<AppMenuNode> nodes, string? inherited)
        {
            foreach (var node in nodes)
            {
                var effective = node.Policy ?? inherited;
                if (node.IsLeaf)
                    result[node.Href!] = new EffectiveLeaf(node, effective);
                else
                    Walk(node.Children, effective);
            }
        }

        Walk(AppMenu.Root, null);
        return result;
    }

    [Fact]
    public void 每条常用入口_必须指向真实菜单叶子_且标签与有效策略一致()
    {
        var leaves = EffectiveLeaves();

        foreach (var item in AppShortcuts.Items)
        {
            item.Href.Should().NotBeNullOrWhiteSpace($"常用入口「{item.Label}」必须有跳转地址");
            leaves.Should().ContainKey(item.Href!, $"常用入口「{item.Label}」必须指向菜单树中真实存在的叶子");

            var leaf = leaves[item.Href!];
            item.Label.Should().Be(leaf.Leaf.Label, $"常用入口「{item.Label}」的名称应与菜单叶子一致");
            item.Policy.Should().Be(leaf.EffectivePolicy,
                $"常用入口「{item.Label}」的可见性应与侧栏菜单一致（有效策略 = 自身 ?? 分组门控）");
        }
    }

    [Fact]
    public void 常用入口_无重复且不做全量菜单复刻()
    {
        AppShortcuts.Items.Select(i => i.Href).Should().OnlyHaveUniqueItems();

        // 全树约 90 叶；常用入口只放高频少数，超过 20 条即失去「常用」意义（改清单前先确认这是有意为之）
        AppShortcuts.Items.Count.Should().BeLessThan(20);
    }

    [Fact]
    public void 常用入口_无策略项仅扫码与看板()
    {
        // 与扫码组一致：扫码入口仅需登录（Policy=null），其余入口必须带策略以便按角色过滤。
        // 注意：该断言是「扫码组不挂档」这一拍板的护栏 —— 若把扫码入口改挂 ScanView 档，
        // 侧栏菜单仍仅需登录，首页就会比菜单窄（该有的看不到）。
        // 2026-12-20：精简为 3 项后，两项扫码入口无策略（报表中心仍挂 ReportView）。
        // 2026-12-21：新增「急批跟踪看板」（仅需登录，与扫码组同策略）。
        // 2026-12-22：新增「产检急单看板」（仅需登录，同属「扫码及看板」分组）。
        // 2026-12-23：新增「设备轧拉看板」（仅需登录，同属「扫码及看板」分组）。
        var loginOnly = AppShortcuts.Items.Where(i => i.Policy is null).Select(i => i.Href).ToList();
        loginOnly.Should().BeEquivalentTo(new[] { "/mobile-report", "/repair-execute", "/urgent-inspection-board", "/urgent-batch-board", "/cold-roll-draw-board" });
    }

    [Fact]
    public void 常用入口_报表中心与两个扫码入口及两个看板()
    {
        // 2026-12-20 用户决策：首页常用入口只保留 3 项（报表中心 + 扫码报工 + 扫码报维修），
        // 订单/工单/排程/质量/仓库等日常业务页面统一走侧栏菜单。
        // 2026-12-21：追加「急批跟踪看板」磁贴。
        // 2026-12-22：追加「产检急单看板」磁贴，置于「急批跟踪看板」之前。
        // 2026-12-23：追加「设备轧拉看板」磁贴（位于「急批跟踪看板」之后）。
        AppShortcuts.Items.Select(i => i.Label).Should().Equal("报表中心", "扫码报工", "扫码报维修", "产检急单看板", "急批跟踪看板", "设备轧拉看板");
        AppShortcuts.Items.Select(i => i.Href).Should().Equal("/reports/overview", "/mobile-report", "/repair-execute", "/urgent-inspection-board", "/urgent-batch-board", "/cold-roll-draw-board");
        AppShortcuts.Items.Select(i => i.Policy).Should().Equal(Roles.Policies.ReportView, null, null, null, null, null);
    }

    [Fact]
    public void 常用入口_每条都带图标与强调色()
    {
        // 首页磁贴是「图标 + 名称」结构，缺图标会渲染成空白方块
        foreach (var item in AppShortcuts.Items)
        {
            // MudBlazor 6.x 的 Icons.Material.Filled.* 常量值是 SVG path 标记（非图标名串）
            item.Icon.Should().StartWith("<", $"常用入口「{item.Label}」必须配置 Icons.Material.Filled.* 图标");
            item.Accent.Should().MatchRegex("^#[0-9A-Fa-f]{6}$", $"常用入口「{item.Label}」的强调色须为 #RRGGBB");
        }
    }
}
