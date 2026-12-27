using Microsoft.AspNetCore.Components;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Blazor.Helpers;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 订单进度树：一级=订单号，二级=订单号+工单号，三级=阶段分支，四级=叶子重量(kg)，
/// 五级=叶子下的批次名单（默认折叠，点摘要行展开；批号可点击弹「批次执行进度」，见 <see cref="OpenBatchProgressAsync"/>）。
/// 三级块（2026-12 用户拍板）：原料锁定 / 产检执行 / 成品入库 **每工单恒显**；
/// 另按需各挂一块委外制成品 —— 生产侧在「产检执行」上方、检验侧在下方，**仅未完结工单**，该侧无委外单不出：
/// 原料锁定（头部=原锁类型/估算用料状态/估算投料总比，下方 已投 / 待投 / 计划料被挪用 三折叠）→
/// 委外制成品（生产侧；头部=回收状态/制成比/委外起始/要求回收/回收截止，叶=发出原料/目标成品/已回收）→
/// 产检执行（头部=有数据的工单级指标，下方按生产模式折叠，每折「在产 N 批 · X kg」，展开显示批次名单；
/// 成检恒置末；完结工单仅出头部）→
/// 委外制成品（检验侧，结构同生产侧）→
/// 成品入库（单分支 + GroupName 子分组，块 Key=Warehousing 复用绿色样式）：
/// A 临界成品（订单成品区 OrderMatch=Critical，检验入库/免检转入入库二分，叶后带「支 · kg 汇总」+ 生产批次折叠）/
/// B 订单成品（检验入库=OrderMatch=Order 且来源非免检转入，同上；免检转入入库=来源为免检转入，同上）/
/// C 备料成品 / D 余料 / E 次品·报废（8 叶：次品|报废 × 荒管|半成品|成品|余料）/
/// F 已完工未入成品（折叠：入备料区 / 失联）。
/// 头部信息两行化：订单头=订单号/签订/业务员/客户/交期截止/延期罚款/总重/项次数；
/// 工单头行1=工单号+规格要素，行2=执行阶段/紧急性/预计完成；二级按工单号升序混排（含完结）。
/// ⚠️ 2026-12 起工单节点默认全部折叠（所有宿主一致），由用户点开。
/// 本组件只渲染传进来的 <see cref="Tree"/>，取数与页头（打印/返回）留在使用方。
/// ⚠️ 宿主三种（均无需各自适配）：① 首页「订单进度查询」卡、② 订单进度页 /orders/progress（均渲染于 MudPaper/MudCard 内）；
/// ③ 2026-09-16 起亦渲染于 <c>Shared/OrderProgressTreeDialog</c> 弹窗内（报表页下钻卡片「查看进度树」）——
/// 该场景下点生产批号会**弹窗内再弹一层** BatchProgressDialog，MudBlazor 6.19 支持对话框按注册序叠放（后弹者在上），
/// 故无需改造；三处宿主均已支持所见即所得打印（2026-12-19：getElementHtml + printRawHtmlWithStyles
/// 另开窗口，会搬入含 scoped CSS 的外链样式表，故树版式不丢）。
/// </summary>
public partial class OrderProgressTree
{
    /// <summary>弹「批次执行进度」用（api/batch/{id}/tracking 已放宽为仅需登录，无需权限门控）</summary>
    [Inject] private IDialogService DialogService { get; set; } = null!;

    /// <summary>进度树数据（使用方查询后传入；null 时本组件不渲染任何内容）</summary>
    [Parameter] public OrderProgressTreeDto? Tree { get; set; }

    /// <summary>
    /// 只渲染该工单（null/空 = 整棵订单树）。用于「工单执行」页点工单号：弹窗只出「该工单的二级卡及其下方内容」
    /// 并默认展开，**不渲染订单头（一级）与其它工单卡片**，避免整单内容视觉污染；卡片内各分支/叶子仍可自由折叠展开。
    /// </summary>
    [Parameter] public string? SingleWorkOrderNo { get; set; }

    /// <summary>要渲染的工单卡片：SingleWorkOrderNo 为空时返回全部，否则只返回该工单。</summary>
    private IEnumerable<OrderWorkOrderProgressDto> VisibleWorkOrders(OrderProgressTreeDto tree)
        => string.IsNullOrEmpty(SingleWorkOrderNo)
            ? tree.WorkOrders
            : tree.WorkOrders.Where(w => string.Equals(w.WorkOrderNo, SingleWorkOrderNo, StringComparison.OrdinalIgnoreCase));

    /// <summary>已折叠工单集合（点击工单标题行切换）</summary>
    private readonly HashSet<string> _collapsedWorkOrders = new(StringComparer.Ordinal);

    /// <summary>
    /// 已按哪一份树初始化过默认折叠态。用引用比较挡住父组件重渲染：否则用户手动展开的工单
    /// 会在下一次 OnParametersSet 被重置回默认折叠（同一份树实例期间不重算）。
    /// </summary>
    private OrderProgressTreeDto? _collapsedInitializedFor;

    /// <summary>已按哪个 SingleWorkOrderNo 初始化过折叠态（同一 Tree 实例切换目标工单时需重算展开态）。</summary>
    private string? _collapsedInitializedSingle;

    /// <summary>
    /// 已展开的名单叶子集合（空集 = 全部折叠）。用「已展开」而非「已折叠」：
    /// 默认空集即全折叠，换单/重查时清空自动回落折叠态，无需为新叶子预置 key。
    /// key = LeafKey(workOrderNo, branchKey, leafKey)。
    /// </summary>
    private readonly HashSet<string> _expandedLeaves = new(StringComparer.Ordinal);

    protected override void OnParametersSet()
    {
        if (Tree is null)
            return;
        if (ReferenceEquals(_collapsedInitializedFor, Tree) && _collapsedInitializedSingle == SingleWorkOrderNo)
            return;

        _collapsedInitializedFor = Tree;
        _collapsedInitializedSingle = SingleWorkOrderNo;
        _collapsedWorkOrders.Clear();
        _expandedLeaves.Clear();
        // 2026-12 用户拍板：工单节点一律默认折叠，由用户点开；
        // 例外：仅渲染指定工单（「工单执行」页点工单号）时该卡默认展开，故不进折叠集合。
        foreach (var wo in Tree.WorkOrders)
        {
            var expandThis = !string.IsNullOrEmpty(SingleWorkOrderNo)
                && string.Equals(wo.WorkOrderNo, SingleWorkOrderNo, StringComparison.OrdinalIgnoreCase);
            if (!expandThis)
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

    /// <summary>折叠态摘要：各段「标签 N 批」以「 · 」相连（如「在产 14 批」「入备料区 2 批 · 失联 1 批」）</summary>
    private static string LeafSummary(ProgressLeafDto leaf)
        => string.Join(" · ", leaf.BatchSegments.Select(s =>
            string.IsNullOrEmpty(s.Label) ? $"{s.BatchCount} 批" : $"{s.Label} {s.BatchCount} 批"));

    /// <summary>批次胶囊 tooltip：有重量时「批号 · X kg」，否则仅批号（成品入库明细只列批号）</summary>
    private static string BatchTooltip(LeafBatchItemDto batch)
        => batch.WeightKg > 0m ? $"{batch.ProductionBatchNo} · {FmtKg(batch.WeightKg)} kg" : batch.ProductionBatchNo;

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
    /// 「计划料被挪用」组无总量叶，改以明细叶（未开卡 + 已开卡，二者互斥不重叠）重量之和
    /// 内联为「重量 X kg」，无需展开即可看到被挪用总量（页面该值标红区分）。
    /// ⚠️ 其余组不再按 WeightKg 求和——组内明细叶互相包含（总量 ⊇ 各明细），求和会重复计重。
    /// </summary>
    private static string GroupSummary(OpLeafGroup group)
    {
        if (string.Equals(group.Key, "Diverted", StringComparison.Ordinal))
        {
            var weight = group.Leaves.Sum(l => l.WeightKg);
            return weight > 0m ? $"重量 {FmtKg(weight)} kg" : string.Empty;
        }

        return string.Join(" · ", group.Leaves
            .Where(l => IsLockSummaryLeaf(l.Key))
            .Select(l => $"{l.Text} {LeafDisplay(l)}".TrimEnd())
            .Where(s => !string.IsNullOrWhiteSpace(s)));
    }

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
    /// 结构块（用户 2026-12 拍板，固定序）：原料锁定 → [委外制成品-生产侧] → 产检执行 →
    /// [委外制成品-检验侧] → 成品入库。三主块**每工单恒显**；两块委外制成品**仅未完结工单**、
    /// 且该侧有委外单才出（Dto 为 null 即跳过）。
    /// 「生产执行」与「成品检验」已合并为「产检执行」；「成品入库」块（原「工单完成」）所有工单均挂、
    /// 非完结工单可为部分入库。
    /// </summary>
    private static IEnumerable<ProgressBlock> BlocksOf(OrderWorkOrderProgressDto workOrder)
    {
        // 1) 原料锁定（头部摘要 + 已投/待投两折叠）
        yield return new ProgressBlock("RawMaterialLock", workOrder.RawMaterialLock?.Title ?? "原料锁定",
            workOrder.RawMaterialLock is { } lockBranch ? [lockBranch] : []);

        // 2) 委外制成品-生产侧（仅未完结；位于产检执行上方）
        if (!workOrder.IsCompleted && workOrder.SubcontractProduction is { } prodSub)
            yield return new ProgressBlock("SubcontractProduction", prodSub.Title, [prodSub]);

        // 3) 产检执行（头部有值指标 + 按生产模式折叠；完结工单仅头部）
        yield return new ProgressBlock("ProductionInspection", workOrder.ProductionInspection?.Title ?? "产检执行",
            workOrder.ProductionInspection is { } pi ? [pi] : []);

        // 4) 委外制成品-检验侧（仅未完结；位于产检执行下方）
        if (!workOrder.IsCompleted && workOrder.SubcontractInspection is { } inspSub)
            yield return new ProgressBlock("SubcontractInspection", inspSub.Title, [inspSub]);

        // 5) 成品入库（A 临界成品 / B 订单成品检验入库+免检转入入库 / C 备料成品 / D 余料 /
        //    E 次品·报废 8 叶 / F 已完工未入成品）；单分支 + GroupName 子分组，块 Key=Warehousing 复用绿色样式
        yield return new ProgressBlock("Warehousing", "成品入库",
            workOrder.FinishedGoods is { } fg ? [fg] : []);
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

    /// <summary>
    /// 执行阶段文本：原料锁定档（ScheduleStage=2）且原锁类型为 Improvement/Execute/QualityReplenish 之一时，
    /// 追加括注「（执行用料）」等（用户 2026-12 需求）。
    /// </summary>
    private static string StageTextWithLock(OrderWorkOrderProgressDto wo)
    {
        var stageText = StageText(wo.ScheduleStage);
        if (wo.ScheduleStage == 2 && RawMaterialLockRemarkKeys.IsKey(wo.RawMaterialLockRemark))
            return $"{stageText}（{RawMaterialLockRemarkKeys.ToChinese(wo.RawMaterialLockRemark)}）";
        return stageText;
    }

    /// <summary>
    /// 长度数值（用户 2026-12 需求）：定尺取最大长度（缺则最小），多种定尺/范围尺「最小-最大」；其余返回 null。
    /// 范围尺要求 Min/Max 均存在才显示（半个区间无意义）。
    /// </summary>
    private static string? LengthValueText(OrderWorkOrderProgressDto wo)
    {
        if (string.IsNullOrEmpty(wo.LengthStatus) || !Enum.TryParse<LengthStatus>(wo.LengthStatus, true, out var status))
            return null;

        switch (status)
        {
            case LengthStatus.Fixed:
                var fixedLen = wo.MaxLength ?? wo.MinLength;
                return fixedLen.HasValue ? $"{fixedLen.Value.ToString("G29")} mm" : null;
            case LengthStatus.MultiFixed:
                if (wo.MinLength.HasValue && wo.MaxLength.HasValue)
                    return $"{wo.MinLength.Value.ToString("G29")}-{wo.MaxLength.Value.ToString("G29")} mm";
                var single = wo.MaxLength ?? wo.MinLength;
                return single.HasValue ? $"{single.Value.ToString("G29")} mm" : null;
            case LengthStatus.Range:
                if (wo.MinLength.HasValue && wo.MaxLength.HasValue)
                    return $"{wo.MinLength.Value.ToString("G29")}-{wo.MaxLength.Value.ToString("G29")} mm";
                return null;
            default:
                return null;
        }
    }

    /// <summary>壁厚类型中文（存枚举名字符串；空返回空串，前端按空判断不渲染）</summary>
    private static string WallThicknessText(string? wallThicknessType)
        => DisplayHelper.GetWallThicknessTypeText(wallThicknessType);

    private static string? UrgencyText(string? key) => UrgencyLevelKeys.ToChinese(key);

    /// <summary>
    /// 「生产投料产出」汇总分段（用户 2026-12 简化口径：仅统计荒管生产/半成品生产/库料改制三类纯生产）：
    /// ① 投料量xKg-[荒a,半b,改c]（非零类才列，全 0 无明细）；② 产出成品xKg-[订a,临b]（非零类才列）；
    /// ③ 备料xKg；④ 余料yKg；⑤ 次品yKg-[荒a,半b,余c,成d]；⑥ 废品zKg-[荒e,半f,余g,成h]（非零叶才列，总量为 0 整段省略）；
    /// ⑦~⑩ 四项比率（分母=投料量，全部高亮并以颜色区分）：总产出率 =（成品+备料+余料+次品+报废）÷ 投料量、
    /// 正品率 = 成品 ÷ 投料量、余备率 =（余料+备料）÷ 投料量、次废率 =（次品+报废）÷ 投料量。
    /// 全部标的为 0 → 返回 null（不渲染该行）。
    /// </summary>
    private static List<OpSummarySegment>? BuildCompletionSummary(CompletionFigures f)
    {
        if (f.InputTotal <= 0m && f.Finished <= 0m && f.Stock <= 0m
            && f.Surplus <= 0m && f.Defect <= 0m && f.Scrap <= 0m)
            return null;

        var segments = new List<OpSummarySegment>();

        // 投料量xKg-[荒a,半b,改c]
        var inputParts = new List<string>(3);
        if (f.InputRoughTube > 0m) inputParts.Add($"荒{FmtKg(f.InputRoughTube)}");
        if (f.InputSemiFinished > 0m) inputParts.Add($"半{FmtKg(f.InputSemiFinished)}");
        if (f.InputInProcess > 0m) inputParts.Add($"改{FmtKg(f.InputInProcess)}");
        segments.Add(new(inputParts.Count > 0
            ? $"投料量{FmtKg(f.InputTotal)}Kg-[{string.Join(",", inputParts)}]"
            : $"投料量{FmtKg(f.InputTotal)}Kg"));

        // 产出成品xKg-[订a,临b]
        var finishedParts = new List<string>(2);
        if (f.FinishedOrder > 0m) finishedParts.Add($"订{FmtKg(f.FinishedOrder)}");
        if (f.FinishedCritical > 0m) finishedParts.Add($"临{FmtKg(f.FinishedCritical)}");
        segments.Add(new(finishedParts.Count > 0
            ? $"产出成品{FmtKg(f.Finished)}Kg-[{string.Join(",", finishedParts)}]"
            : $"产出成品{FmtKg(f.Finished)}Kg"));

        if (f.Stock > 0m)
            segments.Add(new($"备料{FmtKg(f.Stock)}Kg"));
        if (f.Surplus > 0m)
            segments.Add(new($"余料{FmtKg(f.Surplus)}Kg"));

        if (BuildQualitySegment("次品", f.Defect,
                f.DefectRaw, f.DefectSemiFinished, f.DefectWip, f.DefectFinished) is { } defectSeg)
            segments.Add(defectSeg);
        if (BuildQualitySegment("废品", f.Scrap,
                f.ScrapRaw, f.ScrapSemiFinished, f.ScrapWip, f.ScrapFinished) is { } scrapSeg)
            segments.Add(scrapSeg);

        if (f.InputTotal > 0m)
        {
            var outputAll = f.Finished + f.Stock + f.Surplus + f.Defect + f.Scrap;
            segments.Add(new($"总产出率{FormatPercent(outputAll / f.InputTotal)}", "op-sum-rate-1"));
            segments.Add(new($"正品率{FormatPercent(f.Finished / f.InputTotal)}", "op-sum-rate-2"));
            segments.Add(new($"余备率{FormatPercent((f.Surplus + f.Stock) / f.InputTotal)}", "op-sum-rate-3"));
            segments.Add(new($"次废率{FormatPercent((f.Defect + f.Scrap) / f.InputTotal)}", "op-sum-rate-4"));
        }

        return segments;
    }

    /// <summary>次品/废品段：总量为 0 省略整段；只列非零叶（荒/半/余/成），格式「标签xKg-[荒a,半b]」</summary>
    private static OpSummarySegment? BuildQualitySegment(
        string label, decimal total, decimal raw, decimal semiFinished, decimal wip, decimal finished)
    {
        if (total <= 0m)
            return null;

        var parts = new List<string>(4);
        if (raw > 0m) parts.Add($"荒{FmtKg(raw)}");
        if (semiFinished > 0m) parts.Add($"半{FmtKg(semiFinished)}");
        if (wip > 0m) parts.Add($"余{FmtKg(wip)}");
        if (finished > 0m) parts.Add($"成{FmtKg(finished)}");
        var leaf = parts.Count > 0 ? $"-[{string.Join(",", parts)}]" : string.Empty;
        return new OpSummarySegment($"{label}{FmtKg(total)}Kg{leaf}");
    }

    /// <summary>
    /// 「批次开卡投料」行内容（工单级 / 订单级共用）：
    /// 共xKg--【荒产aKg；半产bKg；改产cKg；库检dKg；购检eKg；委检fKg；其它gKg】。
    /// 无任何投料（total ≤ 0）返回 null（整行不显示）；分类为 0 的不显示。
    /// </summary>
    private static string? FormatOpenBatchInput(
        decimal total, decimal rough, decimal semiFinished, decimal inProcess,
        decimal inventory, decimal outsourcedPurchased, decimal subcontract, decimal other)
    {
        if (total <= 0m)
            return null;

        var parts = new List<string>(7);
        if (rough > 0m) parts.Add($"荒产{FmtKg(rough)}Kg");
        if (semiFinished > 0m) parts.Add($"半产{FmtKg(semiFinished)}Kg");
        if (inProcess > 0m) parts.Add($"改产{FmtKg(inProcess)}Kg");
        if (inventory > 0m) parts.Add($"库检{FmtKg(inventory)}Kg");
        if (outsourcedPurchased > 0m) parts.Add($"购检{FmtKg(outsourcedPurchased)}Kg");
        if (subcontract > 0m) parts.Add($"委检{FmtKg(subcontract)}Kg");
        if (other > 0m) parts.Add($"其它{FmtKg(other)}Kg");
        if (parts.Count == 0)
            return null;

        return $"共{FmtKg(total)}Kg--【{string.Join("；", parts)}】";
    }

    /// <summary>工单级「批次开卡投料」（所有工单均算，不等完结；无投料返回 null 不显示）</summary>
    private static string? WorkOrderOpenBatchInput(OrderWorkOrderProgressDto wo)
        => FormatOpenBatchInput(
            wo.BatchOpenInputWeightKg, wo.BatchOpenInputRoughWeightKg, wo.BatchOpenInputSemiFinishedWeightKg,
            wo.BatchOpenInputInProcessWeightKg, wo.BatchOpenInputInventoryWeightKg,
            wo.BatchOpenInputOutsourcedPurchasedWeightKg, wo.BatchOpenInputSubcontractWeightKg,
            wo.BatchOpenInputOtherWeightKg);

    /// <summary>订单级「批次开卡投料」（各工单汇总，不等完结；无投料返回 null 不显示）</summary>
    private string? OrderOpenBatchInput()
    {
        var wos = Tree?.WorkOrders ?? [];
        return FormatOpenBatchInput(
            wos.Sum(w => w.BatchOpenInputWeightKg),
            wos.Sum(w => w.BatchOpenInputRoughWeightKg),
            wos.Sum(w => w.BatchOpenInputSemiFinishedWeightKg),
            wos.Sum(w => w.BatchOpenInputInProcessWeightKg),
            wos.Sum(w => w.BatchOpenInputInventoryWeightKg),
            wos.Sum(w => w.BatchOpenInputOutsourcedPurchasedWeightKg),
            wos.Sum(w => w.BatchOpenInputSubcontractWeightKg),
            wos.Sum(w => w.BatchOpenInputOtherWeightKg));
    }

    /// <summary>工单级「生产投料产出」汇总</summary>
    private static List<OpSummarySegment>? WorkOrderCompletion(OrderWorkOrderProgressDto workOrder)
        => BuildCompletionSummary(FiguresOf(workOrder));

    /// <summary>
    /// 订单级「生产投料产出」汇总：仅当该订单下工单非空且**全部已完结**时渲染；
    /// 各工单标量逐项求和后同格式拼装。
    /// </summary>
    private List<OpSummarySegment>? OrderCompletion()
    {
        if (Tree?.WorkOrders is not { Count: > 0 } workOrders || !workOrders.All(w => w.IsCompleted))
            return null;

        var total = new CompletionFigures();
        foreach (var workOrder in workOrders)
            total.Add(FiguresOf(workOrder));
        return BuildCompletionSummary(total);
    }

    /// <summary>生产投料产出汇总标量（工单级 16 项 / 订单级逐项求和）</summary>
    private sealed class CompletionFigures
    {
        public decimal InputTotal { get; set; }
        public decimal InputRoughTube { get; set; }
        public decimal InputSemiFinished { get; set; }
        public decimal InputInProcess { get; set; }
        public decimal FinishedOrder { get; set; }
        public decimal FinishedCritical { get; set; }
        public decimal Stock { get; set; }
        public decimal Surplus { get; set; }
        public decimal DefectRaw { get; set; }
        public decimal DefectSemiFinished { get; set; }
        public decimal DefectWip { get; set; }
        public decimal DefectFinished { get; set; }
        public decimal ScrapRaw { get; set; }
        public decimal ScrapSemiFinished { get; set; }
        public decimal ScrapWip { get; set; }
        public decimal ScrapFinished { get; set; }

        public decimal Finished => FinishedOrder + FinishedCritical;
        public decimal Defect => DefectRaw + DefectSemiFinished + DefectWip + DefectFinished;
        public decimal Scrap => ScrapRaw + ScrapSemiFinished + ScrapWip + ScrapFinished;

        public void Add(CompletionFigures other)
        {
            InputTotal += other.InputTotal;
            InputRoughTube += other.InputRoughTube;
            InputSemiFinished += other.InputSemiFinished;
            InputInProcess += other.InputInProcess;
            FinishedOrder += other.FinishedOrder;
            FinishedCritical += other.FinishedCritical;
            Stock += other.Stock;
            Surplus += other.Surplus;
            DefectRaw += other.DefectRaw;
            DefectSemiFinished += other.DefectSemiFinished;
            DefectWip += other.DefectWip;
            DefectFinished += other.DefectFinished;
            ScrapRaw += other.ScrapRaw;
            ScrapSemiFinished += other.ScrapSemiFinished;
            ScrapWip += other.ScrapWip;
            ScrapFinished += other.ScrapFinished;
        }
    }

    private static CompletionFigures FiguresOf(OrderWorkOrderProgressDto wo) => new()
    {
        InputTotal = wo.InputWeightKg,
        InputRoughTube = wo.InputRoughTubeWeightKg,
        InputSemiFinished = wo.InputSemiFinishedWeightKg,
        InputInProcess = wo.InputInProcessWeightKg,
        FinishedOrder = wo.FinishedOrderWeightKg,
        FinishedCritical = wo.FinishedCriticalWeightKg,
        Stock = wo.StockWeightKg,
        Surplus = wo.SurplusWeightKg,
        DefectRaw = wo.DefectRawWeightKg,
        DefectSemiFinished = wo.DefectSemiFinishedWeightKg,
        DefectWip = wo.DefectWipWeightKg,
        DefectFinished = wo.DefectFinishedWeightKg,
        ScrapRaw = wo.ScrapRawWeightKg,
        ScrapSemiFinished = wo.ScrapSemiFinishedWeightKg,
        ScrapWip = wo.ScrapWipWeightKg,
        ScrapFinished = wo.ScrapFinishedWeightKg,
    };

    /// <summary>生产投料产出汇总渲染段（Text=段文本；CssClass 非空时前端着色高亮，用于四项比率）</summary>
    private sealed record OpSummarySegment(string Text, string? CssClass = null);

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

    /// <summary>
    /// 订单成品收发存日期区间文本：两端皆有且不同日 → 【首次;截止】；仅一端有值或同日 → 【日期】；
    /// 两端皆空 → 空串（不显示括号）。
    /// </summary>
    private static string FinDateRange(DateTime? first, DateTime? last)
    {
        if (!first.HasValue && !last.HasValue)
            return string.Empty;
        if (!first.HasValue)
            return $"【{FmtDate(last)}】";
        if (!last.HasValue || first.Value.Date == last.Value.Date)
            return $"【{FmtDate(first)}】";
        return $"【{FmtDate(first)};{FmtDate(last)}】";
    }

    /// <summary>延期罚款 有/无</summary>
    private static string PenaltyText(bool value) => value ? "有" : "无";

    /// <summary>重量整数化显示（去小数位，列表页 §10.7 同款截断口径）</summary>
    private static string FmtKg(decimal kg) => DisplayHelper.FormatDecimalAsInt(kg);
}
