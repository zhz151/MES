using MES.Core.Constants;

namespace MES.Core.Helpers;

/// <summary>
/// 生产量数据全工段汇总归行共享 helper。
/// 供 BatchPlanService（近日/月度生产量汇总）与 SectionOutsourceService（月度委外数据）共用，
/// 保证「工段归行」口径完全一致：
/// - 一般工段按工段 Key 归行（内抛/内修磨合并为「内抛+内修磨」）；
/// - 冷轧拔工段按所在生产模式分化为「冷轧拔-&lt;生产模式&gt;」行（含暂未启用的 90 冷轧），非冷轧/冷拔生产模式的冷轧拔记录丢弃；
/// - 末尾追加「检验-荒管」「检验-在制」。
/// </summary>
public static class ProductionSummaryHelper
{
    // 冷轧拔分化生产模式（显示序）：90 冷轧暂未启用（ProcessKeys 未收录，按字符串 ColdRoll90/90冷轧 兜底匹配），
    // 其余对应 ProcessKeys 冷轧/冷拔类（60/50/30/20/三辊/冷拔）。
    // ⚠️ 必须声明在 SummaryAllSectionTabs 之前：静态字段初始化按文本顺序执行，BuildSummaryAllSectionTabs 依赖它。
    private static readonly string[] ColdRollingSplitProcesses = new[]
    {
        "90冷轧", "60冷轧", "50冷轧", "30冷轧", "20冷轧", "三辊冷轧", "冷拔"
    };

    /// <summary>
    /// 近日/月度生产量数据全工段汇总行集合：SectionDefs 全部 39 个工段中文（32 生产工段，内抛+内修磨合并为一行；
    /// 7 个检验项槽位中「表检」以外的项不入行、表检保留独立行，见 <see cref="BuildSummaryAllSectionTabs"/>），
    /// 其中冷轧拔工段按所在生产模式分化为多行（含暂未启用的 90 冷轧）+ 检验-荒管/检验-在制。
    /// 与批次计划工段筛选 Tab（已配置驱动，BatchPlanSectionTabs.All 已删）解耦：本汇总恒按全工段归行，
    /// 不随 Tab 选项变化；冷轧拔分化行含暂未启用生产模式，与筛选 Tab 的逐生产模式 Tab 口径不同。
    /// 行序 = SectionDefs.All 顺序（冷轧拔位置展开分化行）+ 检验-荒管/检验-在制末尾。
    /// </summary>
    public static readonly string[] SummaryAllSectionTabs = BuildSummaryAllSectionTabs();

    private static string[] BuildSummaryAllSectionTabs()
    {
        var tabs = new List<string>(SectionDefs.All.Length + 10);
        foreach (var cn in SectionDefs.All)
        {
            if (cn == SectionDefs.ColdRolling)
            {
                foreach (var p in ColdRollingSplitProcesses)
                    tabs.Add(cn + "-" + p);
                continue;
            }
            if (cn == SectionDefs.InnerGrinding) continue;   // 与内抛合并为「内抛+内修磨」
            // 其余 7 个检验项（「表检」除外，其保留独立行）不入本汇总：
            // 检验数据由末尾的「检验-荒管/检验-在制」两个专行承接
            var key = SectionKeys.ToKey(cn);
            if (key != null && key != SectionKeys.Inspection && InspectionItemDefs.IsInspectionItemField(key))
                continue;
            tabs.Add(cn == SectionDefs.InnerPolish ? "内抛+内修磨" : cn);
        }
        tabs.Add("检验-荒管");
        tabs.Add("检验-在制");
        return tabs.ToArray();
    }

    /// <summary>
    /// 全工段汇总归行：一般工段按工段 Key 归行（内抛/内修磨合并为「内抛+内修磨」）；
    /// 冷轧拔工段按所在生产模式分化为「冷轧拔-&lt;生产模式&gt;」行（含暂未启用的 90 冷轧），非冷轧/冷拔生产模式的冷轧拔记录丢弃。
    /// 供近日/月度生产量汇总（GetSummaryAsync/GetMonthlySummaryAsync）与月度委外汇总（GetMonthlyOutsourceAsync）使用；
    /// 无对应行返回 null。
    /// 注意：实时委外在产（GetOutsourcePendingAsync）仍用 BatchPlanService.ResolveSummaryTabName（按生产模式分化列序），勿改。
    /// </summary>
    public static string? ResolveAllSectionTabName(string? processName, string? sectionName)
    {
        var sKey = SectionKeys.ToKey(sectionName);
        if (sKey == null) return null;
        if (sKey == SectionKeys.ColdRolling)
        {
            // 冷轧拔 → 按生产模式分化；90 冷轧暂未收录 ProcessKeys，ColdRoll90/90冷轧 均归一为「90冷轧」
            var display = ProcessKeys.ToChinese(processName);
            if (processName == "ColdRoll90") display = "90冷轧";
            return display != null && ColdRollingSplitProcesses.Contains(display, StringComparer.Ordinal)
                ? SectionDefs.ColdRolling + "-" + display
                : null;
        }
        return sKey is SectionKeys.InnerPolish or SectionKeys.InnerGrinding
            ? "内抛+内修磨"
            : SectionKeys.ToChinese(sKey) ?? sKey;
    }

    /// <summary>
    /// 多工段区间行标签（供前端翻译为显示样式）：
    /// <c>起始工段@起始生产模式 → 截止工段@截止生产模式</c>
    /// （如 <c>固溶@InProcessRepair → 表检@AdditionalFinalInspection</c>）。
    /// 生产模式以 <c>@</c> 附于工段后并归一为英文 Key，由前端
    /// <c>SectionDisplayHelper.GetSummarySectionText</c> 解析后经 <c>ProcessDisplayHelper</c>
    /// 翻译为配置表显示名（LG60/成检…），最终呈现 <c>固溶(在制检) → 表检(成检)</c>；无生产模式时只显示工段名。
    /// </summary>
    public static string BuildRangeTabName(
        string? startProcessName, string? startSection,
        string? endProcessName, string? endSection)
        => RangePart(startProcessName, startSection) + " → " + RangePart(endProcessName, endSection);

    private static string RangePart(string? processName, string? section)
    {
        var sectionKey = SectionKeys.ToKey(section);
        var sectionCn = SectionKeys.ToChinese(sectionKey) ?? section ?? string.Empty;
        var processTag = NormalizeRangeProcessTag(processName);
        return string.IsNullOrEmpty(processTag) ? sectionCn : sectionCn + "@" + processTag;
    }

    /// <summary>
    /// 区间标签生产模式归一：已知 Key/中文 → 英文 Key；未收录 Key 的「90冷轧」归一 ColdRoll90；其余原样（前端宽松兜底）。
    /// </summary>
    private static string? NormalizeRangeProcessTag(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        var trimmed = processName.Trim();
        if (trimmed == "90冷轧") return "ColdRoll90";
        return ProcessKeys.ToKey(trimmed) ?? trimmed;
    }

    /// <summary>
    /// 全工段汇总行索引（列排序用：月度委外数据工段列按 SummaryAllSectionTabs 规范序展示，未知 Tab 放末尾）。
    /// </summary>
    public static int SectionTabIndex(string tab)
    {
        for (var i = 0; i < SummaryAllSectionTabs.Length; i++)
            if (string.Equals(SummaryAllSectionTabs[i], tab, StringComparison.Ordinal))
                return i;
        return SummaryAllSectionTabs.Length;
    }

    /// <summary>
    /// 交期/投料截止负荷量 7 桶（绝对日期样式，2026-08-23 用户决策统一）：
    /// ≤今日 / 今日+1~今日+桶1 / … / 今日+桶4+1~今日+桶5 / ≥今日+桶5+1。
    /// 桶边界从 DateBucket 配置表读取（默认 7/15/30/45/60），改配置即各页面同步生效。
    /// </summary>
    public static List<(DateTime Start, DateTime End, string Label)> GenerateDateBuckets(
        DateTime today, int bucket1, int bucket2, int bucket3, int bucket4, int bucket5)
    {
        var tailStart = today.AddDays(bucket5 + 1);
        return new List<(DateTime, DateTime, string)>
        {
            (DateTime.MinValue, today, $"≤{today:yy/M/d}"),
            (today.AddDays(1), today.AddDays(bucket1), $"{today.AddDays(1):yy/M/d}-{today.AddDays(bucket1):yy/M/d}"),
            (today.AddDays(bucket1 + 1), today.AddDays(bucket2), $"{today.AddDays(bucket1 + 1):yy/M/d}-{today.AddDays(bucket2):yy/M/d}"),
            (today.AddDays(bucket2 + 1), today.AddDays(bucket3), $"{today.AddDays(bucket2 + 1):yy/M/d}-{today.AddDays(bucket3):yy/M/d}"),
            (today.AddDays(bucket3 + 1), today.AddDays(bucket4), $"{today.AddDays(bucket3 + 1):yy/M/d}-{today.AddDays(bucket4):yy/M/d}"),
            (today.AddDays(bucket4 + 1), today.AddDays(bucket5), $"{today.AddDays(bucket4 + 1):yy/M/d}-{today.AddDays(bucket5):yy/M/d}"),
            (tailStart, DateTime.MaxValue, $"≥{tailStart:yy/M/d}"),
        };
    }

    /// <summary>
    /// 单工单待投料计算（与原锁计划 RecalculateSummary.pendingCalc 口径一致）：
    /// 成购缺口 = Max(0, 成品计划量 − 已到货量)；质量补料按流转比缺口折算不减已投料，其余减已投料；逐工单 Max(0)。
    /// 配置倍率 rawRatio 由调用方传入（订单负荷/原锁走 ProcessingDiscount/RawMaterialRatio 配置，默认 1.1）。
    /// </summary>
    public static decimal CalcPending(
        decimal totalWeight, decimal finishPlanWeight, decimal finishInWeight,
        decimal inputWeight, decimal flowOutputRatio, string? rawMaterialLockRemark, decimal rawRatio)
    {
        var purchase = Math.Max(0m, finishPlanWeight - finishInWeight);
        var baseVal = (totalWeight - purchase) * rawRatio;
        return RawMaterialLockRemarkKeys.ToKey(rawMaterialLockRemark) == RawMaterialLockRemarkKeys.QualityReplenish
            ? Math.Max(0m, baseVal * (1m - flowOutputRatio / 100m))
            : Math.Max(0m, baseVal - inputWeight);
    }

    /// <summary>
    /// 单工单「粗略补料量」(kg) —— 「完善用料」与「质量补料」统一口径（2026-12 用户决策）：
    /// = 工单总重 × 投料倍率(rawRatio) × Max(0, <see cref="MaterialPlanEstimateHelper.EstimatedInputUpperFactor"/>(1.05) − 估算投料总比/100)。
    /// 估算投料总比在调用方按实体现算后传入（EF 路径走 <c>MaterialPlanExecutionExpressions.EstimatedInputRatio</c>，
    /// 内存路径走 <c>EstimatedInputRatioFunc</c>）；不门控、不做 3%/200kg 判定。
    /// </summary>
    public static decimal CalcRoughPending(decimal totalWeight, decimal rawRatio, decimal estimatedInputRatio)
    {
        var gap = MaterialPlanEstimateHelper.EstimatedInputUpperFactor - estimatedInputRatio / 100m;
        return gap > 0m ? totalWeight * rawRatio * gap : 0m;
    }
}
