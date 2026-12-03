using Microsoft.AspNetCore.Components;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Helpers;
using MES.Blazor.Helpers;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 订单进度树：一级=订单号，二级=订单号+工单号，三级=阶段分支，四级=叶子重量(kg)，
/// 五级=叶子下的批次名单（默认折叠，点摘要行展开；批号可点击弹「批次执行进度」，见 <see cref="OpenBatchProgressAsync"/>）。
/// 三级=三大结构块（2026-12 用户拍板，**每工单恒显**）：
/// 原料锁定（头部=原锁类型/原锁缺口/总料状态/总料满足率，下方 已投 / 待投 两折叠）→
/// 产检执行（头部=生产关注/投料总批/投料总重/产检成支/产检成重/现次成支/现次成重，
/// 下方按生产模式折叠，每折「在产 N 批 · X kg」，展开显示批次名单；成检恒置末；完结工单仅出头部）→
/// 工单完成（生产投料 / 余次备产 / 订单成品入库 三子分支）。
/// 头部信息两行化：订单头=订单号/签订/业务员/客户/交期截止/延期罚款/总重/项次数；
/// 工单头行1=工单号+规格要素，行2=执行阶段/紧急性/预计完成；二级按工单号升序混排（含完结）。
/// 本组件只渲染传进来的 <see cref="Tree"/>，取数与页头（打印/返回）留在使用方。
/// ⚠️ 宿主三种（均无需各自适配）：① 首页「订单进度查询」卡、② 订单进度页 /orders/progress（均渲染于 MudPaper/MudCard 内）；
/// ③ 2026-09-16 起亦渲染于 <c>Shared/OrderProgressTreeDialog</c> 弹窗内（报表页下钻卡片「查看进度树」）——
/// 该场景下点批次号会**弹窗内再弹一层** BatchProgressDialog，MudBlazor 6.19 支持对话框按注册序叠放（后弹者在上），
/// 故无需改造；打印一律走订单进度页（弹窗宿主无打印入口，scoped CSS 不在打印窗口加载）。
/// </summary>
public partial class OrderProgressTree
{
    /// <summary>弹「批次执行进度」用（api/batch/{id}/tracking 已放宽为仅需登录，无需权限门控）</summary>
    [Inject] private IDialogService DialogService { get; set; } = null!;

    /// <summary>进度树数据（使用方查询后传入；null 时本组件不渲染任何内容）</summary>
    [Parameter] public OrderProgressTreeDto? Tree { get; set; }

    /// <summary>
    /// 紧凑态（首页「订单进度查询」卡）：**全部工单默认折叠**，只出订单头 + 工单汇总行，点工单才展开分支与重量叶。
    /// false（订单进度页 /orders/progress）＝原行为：非完结工单默认展开、完结工单默认折叠。
    /// </summary>
    [Parameter] public bool Compact { get; set; }

    /// <summary>已折叠工单集合（点击工单标题行切换）</summary>
    private readonly HashSet<string> _collapsedWorkOrders = new(StringComparer.Ordinal);

    /// <summary>
    /// 已按哪一份树初始化过默认折叠态。用引用比较挡住父组件重渲染：否则用户手动展开的工单
    /// 会在下一次 OnParametersSet 被重置回默认折叠（同一份树实例期间不重算）。
    /// </summary>
    private OrderProgressTreeDto? _collapsedInitializedFor;

    /// <summary>
    /// 已展开的名单叶子集合（空集 = 全部折叠）。用「已展开」而非「已折叠」：
    /// 默认空集即全折叠，换单/重查时清空自动回落折叠态，无需为新叶子预置 key。
    /// key = LeafKey(workOrderNo, branchKey, leafKey)。
    /// </summary>
    private readonly HashSet<string> _expandedLeaves = new(StringComparer.Ordinal);

    protected override void OnParametersSet()
    {
        if (Tree is null || ReferenceEquals(_collapsedInitializedFor, Tree))
            return;

        _collapsedInitializedFor = Tree;
        _collapsedWorkOrders.Clear();
        _expandedLeaves.Clear();
        foreach (var wo in Tree.WorkOrders)
        {
            if (Compact || wo.IsCompleted)
                _collapsedWorkOrders.Add(wo.WorkOrderNo);
        }
    }

    private bool IsCollapsed(string workOrderNo) => _collapsedWorkOrders.Contains(workOrderNo);

    private void ToggleWorkOrder(string workOrderNo)
    {
        if (!_collapsedWorkOrders.Add(workOrderNo))
            _collapsedWorkOrders.Remove(workOrderNo);
    }

    /// <summary>名单叶子唯一键（工单号 | 分支 Key | 叶子 Key；分支/叶子 Key 在其父级内唯一）</summary>
    private static string LeafKey(string workOrderNo, string branchKey, string leafKey)
        => $"{workOrderNo}|{branchKey}|{leafKey}";

    private bool IsLeafExpanded(string leafKey) => _expandedLeaves.Contains(leafKey);

    private void ToggleLeaf(string leafKey)
    {
        if (!_expandedLeaves.Add(leafKey))
            _expandedLeaves.Remove(leafKey);
    }

    /// <summary>折叠态摘要：各段「标签 N 批」以「 · 」相连（如「在产 14 批」）</summary>
    private static string LeafSummary(ProgressLeafDto leaf)
        => string.Join(" · ", leaf.BatchSegments.Select(s => $"{s.Label} {s.BatchCount} 批"));

    /// <summary>产检执行折叠行摘要：「在产 N 批 · X kg」</summary>
    private static string FoldSummary(ProgressLeafDto leaf)
        => $"在产 {leaf.BatchCount} 批 · {FmtKg(leaf.WeightKg)} kg";

    /// <summary>产检执行折叠叶下的全部批次（各段展平，按段序）</summary>
    private static IEnumerable<LeafBatchItemDto> FoldBatches(ProgressLeafDto leaf)
        => leaf.BatchSegments.SelectMany(s => s.Batches);

    /// <summary>按 GroupKey/GroupName 把叶子切成子组（原料锁定：已投 / 待投；保持原顺序）</summary>
    private static List<OpLeafGroup> GroupLeaves(ProgressBranchDto branch)
    {
        var groups = new List<OpLeafGroup>();
        foreach (var leaf in branch.Leaves)
        {
            var key = leaf.GroupKey ?? "";
            var current = groups.LastOrDefault();
            if (current is null || !string.Equals(current.Key, key, StringComparison.Ordinal))
            {
                current = new OpLeafGroup(key, leaf.GroupName ?? key, []);
                groups.Add(current);
            }
            current.Leaves.Add(leaf);
        }
        return groups;
    }

    /// <summary>原料锁定组的「总量 / 流转比」汇总叶：显示在组标签后，不再进折叠明细</summary>
    private static readonly HashSet<string> LockSummaryLeafKeys = new(StringComparer.Ordinal)
    {
        "InputTotal", "InputFlowRatio", "PendingTotal", "PendingFlowRatio"
    };

    /// <summary>是否为原料锁定的汇总叶（已投料总量/流转比、待投料总量/流转比）</summary>
    private static bool IsLockSummaryLeaf(string leafKey) => LockSummaryLeafKeys.Contains(leafKey);

    /// <summary>叶的显示值：优先 ValueText（比率/状态），否则重量（&gt;0 才带 kg）</summary>
    private static string LeafDisplay(ProgressLeafDto leaf)
        => !string.IsNullOrEmpty(leaf.ValueText)
            ? leaf.ValueText
            : leaf.WeightKg > 0m ? $"{FmtKg(leaf.WeightKg)} kg" : string.Empty;

    /// <summary>
    /// 原料锁定子组摘要：把「已投料总量 / 已投料流转比」（或待投对应两项）显示在组标签后。
    /// ⚠️ 不再按 WeightKg 求和——组内明细叶互相包含（总量 ⊇ 各明细），求和会重复计重。
    /// </summary>
    private static string GroupSummary(OpLeafGroup group)
        => string.Join(" · ", group.Leaves
            .Where(l => IsLockSummaryLeaf(l.Key))
            .Select(l => $"{l.Text} {LeafDisplay(l)}".TrimEnd())
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>原料锁定子组（已投 / 待投）</summary>
    private sealed record OpLeafGroup(string Key, string Name, List<ProgressLeafDto> Leaves);

    /// <summary>
    /// 弹「批次执行进度」。⚠️ MudBlazor 6.19 的 MaxWidth.ExtraLarge=1920px，叠加 FullWidth 会满屏留白，
    /// 故固定 Large 且不开 FullWidth（同 <c>BatchPlans.OpenBatchProgressAsync</c>）。
    /// </summary>
    private async Task OpenBatchProgressAsync(int batchId, string? batchNo)
    {
        if (batchId <= 0)
            return;

        var parameters = new DialogParameters
        {
            { nameof(BatchProgressDialog.BatchId), batchId },
            { nameof(BatchProgressDialog.ProductionBatchNo), batchNo }
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Large, CloseOnEscapeKey = true };
        await DialogService.ShowAsync<BatchProgressDialog>("批次执行进度", parameters, options);
    }

    /// <summary>
    /// 三大结构块（用户 2026-12 拍板，固定序、**每工单恒显**）：原料锁定 → 产检执行 → 工单完成。
    /// 「生产执行」与「成品检验」已合并为「产检执行」；完结内容（生产投料 / 余次备产）并入「工单完成」块；
    /// 「订单成品入库」所有工单均挂该块（非完结可为部分入库）。
    /// </summary>
    private static IEnumerable<ProgressBlock> BlocksOf(OrderWorkOrderProgressDto workOrder)
    {
        // 1) 原料锁定（头部摘要 + 已投/待投两折叠）
        yield return new ProgressBlock("RawMaterialLock", workOrder.RawMaterialLock?.Title ?? "原料锁定",
            workOrder.RawMaterialLock is { } lockBranch ? [lockBranch] : []);

        // 2) 产检执行（头部 7 项指标 + 按生产模式折叠；完结工单仅头部）
        yield return new ProgressBlock("ProductionInspection", workOrder.ProductionInspection?.Title ?? "产检执行",
            workOrder.ProductionInspection is { } pi ? [pi] : []);

        // 3) 工单完成（生产投料 / 余次备产 / 订单成品入库 三子分支）
        var completion = new List<ProgressBranchDto>();
        if (workOrder.ProductionInput is { } input) completion.Add(input);
        if (workOrder.OtherInbound is { } other) completion.Add(other);
        if (workOrder.Warehousing is { } wh) completion.Add(wh);
        yield return new ProgressBlock("Completion", "工单完成", completion);
    }

    /// <summary>结构块（块标题 + 其下分支；单分支块直接用其叶/头部，多分支块先出子分支标题）</summary>
    private sealed record ProgressBlock(string Key, string Title, IReadOnlyList<ProgressBranchDto> Branches)
    {
        /// <summary>单分支块的头部摘要（内联渲染在块标题之后）；多分支块/无分支无头部</summary>
        public IReadOnlyList<ProgressHeaderItemDto> Header
            => Branches.Count == 1 ? Branches[0].Header : [];

        /// <summary>是否有叶子可渲染（仅头部无叶时前端不画空白子列，如完结工单的产检执行）</summary>
        public bool HasLeaves => Branches.Any(b => b.Leaves.Count > 0);

        /// <summary>无分支、或全部分支既无叶子又无头部 → 前端出「（无）」占位</summary>
        public bool IsEmpty => Branches.Count == 0
            || Branches.All(b => b.Leaves.Count == 0 && b.Header.Count == 0);
    }

    private static string StageText(int stage) => IntStatusDisplayHelper.GetScheduleStageText(stage);

    private static string? UrgencyText(string? key) => UrgencyLevelKeys.ToChinese(key);

    /// <summary>
    /// 「投料产出」汇总分段（用户 2026-09-14 拍板）。口径：
    /// ① 投料 = 投料叶 + 非批次投料叶 − 退货（退货挂余次备产非合格叶，见 DTO `ReturnWeightKg`）；
    /// ② 订单成品入库 = 订单成品 + 临界成品 + 非正规入库 三叶合计；
    /// ③ 余次备产出入库 = 合格 + 非合格 两叶合计**再减退货**；
    /// ④ 投料产出率 = (订单成品入库 + 余次备产出入库) ÷ 投料；⑤ 产出成品比 = 订单成品入库 ÷ 总产出。
    /// 三项重量全为 0 → 返回 null（不渲染该行）；分母 ≤ 0 的比率项不渲染。两项比率 Highlight=true（前端高亮）。
    /// </summary>
    private static List<OpSummarySegment>? BuildCompletionSummary(
        string inputLabel, decimal inputNet, decimal orderFinishedIn, decimal otherInbound)
    {
        if (inputNet <= 0m && orderFinishedIn <= 0m && otherInbound <= 0m)
            return null;

        var outputTotal = orderFinishedIn + otherInbound;
        var segments = new List<OpSummarySegment>
        {
            new($"{inputLabel}{FmtKg(inputNet)}kg"),
            new($"订单成品入库{FmtKg(orderFinishedIn)}kg"),
            new($"余次备产出入库{FmtKg(otherInbound)}kg"),
        };
        if (inputNet > 0m)
            segments.Add(new($"投料产出率{FormatPercent(outputTotal / inputNet)}", true));
        if (outputTotal > 0m)
            segments.Add(new($"产出成品比{FormatPercent(orderFinishedIn / outputTotal)}", true));

        return segments;
    }

    /// <summary>工单级「投料产出」汇总（投料项带生产类型后缀，如「生产投料[库料改制]」）</summary>
    private static List<OpSummarySegment>? WorkOrderCompletion(OrderWorkOrderProgressDto workOrder)
    {
        var (inputNet, orderFinishedIn, otherInbound) = Nets(workOrder);
        return BuildCompletionSummary(workOrder.ProductionInput?.Title ?? "生产投料", inputNet, orderFinishedIn, otherInbound);
    }

    /// <summary>
    /// 订单级「投料产出」汇总（用户 2026-09-14 拍板）：仅当该订单下工单非空且**全部已完结**时渲染；
    /// 各工单三项净量直接求和（跨工单聚合，故投料项不加生产类型后缀）。
    /// </summary>
    private List<OpSummarySegment>? OrderCompletion()
    {
        if (Tree?.WorkOrders is not { Count: > 0 } workOrders || !workOrders.All(w => w.IsCompleted))
            return null;

        decimal inputNet = 0m, orderFinishedIn = 0m, otherInbound = 0m;
        foreach (var workOrder in workOrders)
        {
            var (input, finished, other) = Nets(workOrder);
            inputNet += input;
            orderFinishedIn += finished;
            otherInbound += other;
        }

        return BuildCompletionSummary("生产投料", inputNet, orderFinishedIn, otherInbound);
    }

    /// <summary>
    /// 单工单三项净量：投料（投料叶+非批次投料叶−退货）/ 订单成品入库（订单成品+临界成品+非正规入库）/
    /// 余次备产出入库（合格+非合格两叶合计−退货）。退货取自余次备产非合格叶 `ReturnWeightKg`。
    /// </summary>
    private static (decimal InputNet, decimal OrderFinishedIn, decimal OtherInbound) Nets(OrderWorkOrderProgressDto workOrder)
    {
        var returnWeight = LeafReturn(workOrder.OtherInbound, "NonQualified");

        var inputNet = LeafWeight(workOrder.ProductionInput, "Input")
            + LeafWeight(workOrder.ProductionInput, "NonBatchInput") - returnWeight;
        var orderFinishedIn = LeafWeight(workOrder.Warehousing, "OrderFinished")
            + LeafWeight(workOrder.Warehousing, "CriticalFinished")
            + LeafWeight(workOrder.Warehousing, "NonFormalInbound");
        var otherInbound = LeafWeight(workOrder.OtherInbound, "Qualified")
            + LeafWeight(workOrder.OtherInbound, "NonQualified") - returnWeight;
        return (inputNet, orderFinishedIn, otherInbound);
    }

    /// <summary>投料产出汇总渲染段（Text=段文本；Highlight=true 时前端高亮，用于两项比率）</summary>
    private sealed record OpSummarySegment(string Text, bool Highlight = false);

    /// <summary>取分支指定 Key 叶的重量（分支或叶不存在按 0）</summary>
    private static decimal LeafWeight(ProgressBranchDto? branch, string key)
        => branch?.Leaves.FirstOrDefault(l => l.Key == key)?.WeightKg ?? 0m;

    /// <summary>取分支指定 Key 叶的退货出库量（分支或叶不存在按 0）</summary>
    private static decimal LeafReturn(ProgressBranchDto? branch, string key)
        => branch?.Leaves.FirstOrDefault(l => l.Key == key)?.ReturnWeightKg ?? 0m;

    /// <summary>比率 → 百分比一位小数（如 0.9 → "90.0%"），四舍五入 AwayFromZero</summary>
    private static string FormatPercent(decimal ratio)
        => Math.Round(ratio * 100m, 1, MidpointRounding.AwayFromZero).ToString("0.0") + "%";

    /// <summary>执行阶段色 class（语义沿用原 chip 配色：暂停红/原料锁橙/生产蓝/成检靛）</summary>
    private static string StageTextClass(int stage) => stage switch
    {
        0 => "op-v-pause",
        2 => "op-v-lock",
        3 => "op-v-prod",
        4 => "op-v-inspect",
        _ => "",
    };

    /// <summary>紧急性色 class（A+红/A橙/B蓝）</summary>
    private static string UrgencyClass(string? key) => key switch
    {
        UrgencyLevelKeys.APlusUrgent => "op-v-u-aplus",
        UrgencyLevelKeys.AUrgent => "op-v-u-a",
        UrgencyLevelKeys.BOrder => "op-v-u-b",
        _ => "",
    };

    /// <summary>长度状态中文（存枚举名字符串）</summary>
    private static string LengthText(string? lengthStatus) => DisplayHelper.GetLengthStatusText(lengthStatus);

    /// <summary>交货状态中文（存枚举名字符串）</summary>
    private static string DeliveryStateText(string? deliveryState) => DisplayHelper.GetDeliveryStateText(deliveryState);

    /// <summary>日期 yyyy-MM-dd</summary>
    private static string FmtDate(DateTime? value) => DisplayHelper.FormatNullableDate(value);

    /// <summary>延期罚款 有/无</summary>
    private static string PenaltyText(bool value) => value ? "有" : "无";

    /// <summary>重量整数化显示（去小数位，列表页 §10.7 同款截断口径）</summary>
    private static string FmtKg(decimal kg) => DisplayHelper.FormatDecimalAsInt(kg);
}
