using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Services.Batch;

/// <summary>
/// 生产量汇总查询服务（批次执行上下文）。
/// 数据源仅核心表：ProductionRecord / OutsourceRecovery。
/// 2026-11-04：由计划排程上下文（BatchPlanService）上收至批次执行上下文；
/// 计划排程「批次计划」页改为消费本服务，核心侧不再依赖计划薄表。
/// 2026-12：行改为按「工段 + 生产模式」组合动态聚合（与「检验记录」卡口径一致），
/// 仅输出有产量的组合 + 合计行；检验项/过程检验/成检数据交由检验记录上下文卡片承接，不再进入本汇总。
/// </summary>
public class ProductionSummaryQueryService : IProductionSummaryQueryService
{
    private readonly AppDbContext _context;

    public ProductionSummaryQueryService(AppDbContext context)
    {
        _context = context;
    }

    // 冷轧工段按生产模式分化时允许保留的生产模式（含 ProcessKeys.All 未收录的 90 冷轧）；
    // 其余生产模式的冷轧工段记录视为脏数据丢弃（与旧「冷轧拔分化行」口径一致）。
    private static readonly HashSet<string> ColdRollingSectionProcesses = new(StringComparer.Ordinal)
    {
        ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50, ProcessKeys.ColdRoll30,
        ProcessKeys.ColdRoll20, ProcessKeys.ThreeRollColdRoll, ProcessKeys.ColdDraw,
        ProcessKeys.ColdRoll90
    };

    // 90 冷轧历史数据可能以中文「90冷轧」存储（ProcessKeys 未收录其中文名），归一为稳定 Key ProcessKeys.ColdRoll90。
    private const string ColdRoll90LegacyName = "90冷轧";

    // 90 冷轧排同工段最前（与旧分化行序一致）。
    private const int ColdRoll90SortIndex = -1;

    // 工段规范中文 → SectionDefs.All 序号（行排序用）
    private static readonly Dictionary<string, int> SectionOrderIndex = BuildSectionOrderIndex();

    private static Dictionary<string, int> BuildSectionOrderIndex()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < SectionDefs.All.Length; i++) map[SectionDefs.All[i]] = i;
        return map;
    }

    /// <summary>
    /// 近日生产量汇总（实时查询）：全库跨批次按「工段 + 生产模式」组合统计前6日/前3日（均不含今日）/今日（实时）产量重量(kg，前端 /1000 显示 t)。
    /// 行 = 有产量的 (工段中文, 生产模式 Key) 组合（内抛+内修磨合并为一行，冷轧按生产模式分化）+ 合计行；
    /// 统计口径：一般工段 = 生产记录（ExecDate）+ 委外回收量（RecoveryDate）；去油/酸洗 = 出缸完工日（ProductionRecord.CompletedDate，未出缸不计）+ 委外回收量（不含入缸行）；
    /// 检验项（表检等）与过程检验/成检数据不入本汇总（由「检验记录」上下文卡片承接）；委外回收仅回收量（不含未加工量）；
    /// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
    /// 另输出各窗口「其中委外回收」分量（TodayOutsourceWeight/Last3DaysOutsourceWeight/Last7DaysOutsourceWeight，均为对应总量的子集），供前端显示「总量(其中委外)」。
    /// </summary>
    public async Task<List<BatchPlanSummaryRowDto>> GetRecentSummaryAsync()
    {
        var today = DateTime.Today;
        var start = today.AddDays(SummaryWindows.Last7DaysStartOffset);
        var end = today.AddDays(SummaryWindows.EndExclusiveOffset);

        // ===== 1. 加载 [今天−6, 今天+1) 窗口内的产量数据（生产记录含去油/酸洗出缸行） =====
        var records = await _context.Set<ProductionRecord>()
            .Where(r => (r.ExecDate >= start && r.ExecDate < end)
                     || (r.CompletedDate != null && r.CompletedDate >= start && r.CompletedDate < end))
            .Select(r => new { r.ExecDate, r.CompletedDate, r.ProcessName, r.SectionName, r.Weight })
            .ToListAsync();

        var recoveries = await _context.Set<OutsourceRecovery>()
            .Where(o => o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.RecoveryDate,
                o.RecoveryWeight,
                // 委外回收按「截止加工工段 + 生产模式」归行
                SectionName = o.SectionOutsource.EndSectionName,
                ProcessName = o.SectionOutsource.EndProcessName,
            })
            .ToListAsync();

        // ===== 2. 动态行集合：(工段中文, 生产模式 Key) → 行 =====
        var dataRows = new List<BatchPlanSummaryRowDto>();
        var rowMap = new Dictionary<(string Section, string? Process), BatchPlanSummaryRowDto>();
        var totalRow = new BatchPlanSummaryRowDto { SectionName = "合计" };

        BatchPlanSummaryRowDto GetRow(string section, string? process)
        {
            var key = (section, process);
            if (!rowMap.TryGetValue(key, out var row))
            {
                row = new BatchPlanSummaryRowDto { SectionName = section, ProcessName = process };
                rowMap[key] = row;
                dataRows.Add(row);
            }
            return row;
        }

        // 按日期窗口累加：今日=实时（date>=today）；前3日=[今天−3,今天)、前6日=[今天−6,今天)（均不含今日）
        void Accumulate(BatchPlanSummaryRowDto row, DateTime date, decimal weight)
        {
            if (date >= today) row.TodayWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last3DaysStartOffset) && date < today) row.Last3DaysWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last7DaysStartOffset) && date < today) row.Last7DaysWeight += weight;
        }

        // 其中委外回收部分（各窗口同口径，仅委外回收记录累加）
        void AccumulateOutsource(BatchPlanSummaryRowDto row, DateTime date, decimal weight)
        {
            if (date >= today) row.TodayOutsourceWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last3DaysStartOffset) && date < today) row.Last3DaysOutsourceWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last7DaysStartOffset) && date < today) row.Last7DaysOutsourceWeight += weight;
        }

        void Add(BatchPlanSummaryRowDto row, DateTime date, decimal weight, bool isOutsource = false)
        {
            if (weight <= 0) return;
            Accumulate(row, date, weight);
            Accumulate(totalRow, date, weight);
            if (isOutsource)
            {
                AccumulateOutsource(row, date, weight);
                AccumulateOutsource(totalRow, date, weight);
            }
        }

        // ===== 3. 生产记录（去油/酸洗走完工记录；检验项不入本汇总） =====
        foreach (var r in records)
        {
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey == SectionKeys.Degrease || sKey == SectionKeys.Pickle) continue;
            if (ProcessGroupExtensions.IsInspectionItem(sKey)) continue;
            if (TryResolveTab(sKey, r.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), r.ExecDate, r.Weight ?? 0m);
        }

        // ===== 4. 委外回收（仅回收量；按工段+生产模式归行；同时计入「其中委外」分量） =====
        foreach (var o in recoveries)
        {
            var sKey = SectionKeys.ToKey(o.SectionName);
            if (TryResolveTab(sKey, o.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), o.RecoveryDate, o.RecoveryWeight ?? 0m, isOutsource: true);
        }

        // ===== 5. 去油/酸洗（入缸行已并入生产记录，按出缸完工日归行；未出缸不计） =====
        foreach (var r in records)
        {
            if (r.CompletedDate is not { } completeDate) continue;
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey != SectionKeys.Degrease && sKey != SectionKeys.Pickle) continue;
            if (TryResolveTab(sKey, r.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), completeDate, r.Weight ?? 0m);
        }

        // 整行全 0 的组合行剔除（防御），合计行始终保留
        dataRows.RemoveAll(r => r.Last7DaysWeight <= 0 && r.Last3DaysWeight <= 0 && r.TodayWeight <= 0);
        dataRows.Sort(CompareRows);
        dataRows.Add(totalRow);

        return dataRows;
    }

    /// <summary>
    /// 月度生产量汇总（实时查询）：全库跨批次按「工段 + 生产模式」组合统计本年 1月~12月各月产量重量(kg，前端 /1000 显示 t)。
    /// 行 = 有产量的 (工段中文, 生产模式 Key) 组合（内抛+内修磨合并为一行，冷轧按生产模式分化）+ 合计行，
    /// 列 = MonthlyWeights 索引 0=1月…11=12月。
    /// 统计口径与 GetRecentSummaryAsync 一致（一般工段 = 生产记录 + 委外回收量；去油/酸洗 = 出缸完工日 + 委外回收量），
    /// 检验项/过程检验/成检数据不入本汇总；仅日期窗口改为 [本年1月1日, 次年1月1日)。
    /// 另输出各月「其中委外回收」分量（MonthlyOutsourceWeights，是 MonthlyWeights 的子集），供前端显示「总量(其中委外)」。
    /// </summary>
    public async Task<List<BatchPlanMonthlySummaryRowDto>> GetMonthlySummaryAsync()
    {
        var year = DateTime.Today.Year;
        var start = new DateTime(year, 1, 1);
        var end = start.AddYears(1);

        // ===== 1. 加载 [本年1月1日, 次年1月1日) 窗口内的产量数据（生产记录含去油/酸洗出缸行） =====
        var records = await _context.Set<ProductionRecord>()
            .Where(r => (r.ExecDate >= start && r.ExecDate < end)
                     || (r.CompletedDate != null && r.CompletedDate >= start && r.CompletedDate < end))
            .Select(r => new { r.ExecDate, r.CompletedDate, r.ProcessName, r.SectionName, r.Weight })
            .ToListAsync();

        var recoveries = await _context.Set<OutsourceRecovery>()
            .Where(o => o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.RecoveryDate,
                o.RecoveryWeight,
                // 委外回收按「截止加工工段 + 生产模式」归行
                SectionName = o.SectionOutsource.EndSectionName,
                ProcessName = o.SectionOutsource.EndProcessName,
            })
            .ToListAsync();

        // ===== 2. 动态行集合：(工段中文, 生产模式 Key) → 行，各月索引 0=1月…11=12月 =====
        var dataRows = new List<BatchPlanMonthlySummaryRowDto>();
        var rowMap = new Dictionary<(string Section, string? Process), BatchPlanMonthlySummaryRowDto>();
        var totalRow = new BatchPlanMonthlySummaryRowDto
        {
            SectionName = "合计",
            MonthlyWeights = Enumerable.Repeat(0m, 12).ToList(),
            MonthlyOutsourceWeights = Enumerable.Repeat(0m, 12).ToList(),
        };

        BatchPlanMonthlySummaryRowDto GetRow(string section, string? process)
        {
            var key = (section, process);
            if (!rowMap.TryGetValue(key, out var row))
            {
                row = new BatchPlanMonthlySummaryRowDto
                {
                    SectionName = section,
                    ProcessName = process,
                    MonthlyWeights = Enumerable.Repeat(0m, 12).ToList(),
                    MonthlyOutsourceWeights = Enumerable.Repeat(0m, 12).ToList(),
                };
                rowMap[key] = row;
                dataRows.Add(row);
            }
            return row;
        }

        // 按月份索引累加（index = date.Month - 1）
        static void Accumulate(BatchPlanMonthlySummaryRowDto row, DateTime date, decimal weight)
            => row.MonthlyWeights[date.Month - 1] += weight;

        // 其中委外回收部分（仅委外回收记录累加）
        static void AccumulateOutsource(BatchPlanMonthlySummaryRowDto row, DateTime date, decimal weight)
            => row.MonthlyOutsourceWeights[date.Month - 1] += weight;

        void Add(BatchPlanMonthlySummaryRowDto row, DateTime date, decimal weight, bool isOutsource = false)
        {
            if (weight <= 0) return;
            Accumulate(row, date, weight);
            Accumulate(totalRow, date, weight);
            if (isOutsource)
            {
                AccumulateOutsource(row, date, weight);
                AccumulateOutsource(totalRow, date, weight);
            }
        }

        // ===== 3. 生产记录（去油/酸洗走完工记录；检验项不入本汇总） =====
        foreach (var r in records)
        {
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey == SectionKeys.Degrease || sKey == SectionKeys.Pickle) continue;
            if (ProcessGroupExtensions.IsInspectionItem(sKey)) continue;
            if (TryResolveTab(sKey, r.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), r.ExecDate, r.Weight ?? 0m);
        }

        // ===== 4. 委外回收（仅回收量；按工段+生产模式归行；同时计入「其中委外」分量） =====
        foreach (var o in recoveries)
        {
            var sKey = SectionKeys.ToKey(o.SectionName);
            if (TryResolveTab(sKey, o.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), o.RecoveryDate, o.RecoveryWeight ?? 0m, isOutsource: true);
        }

        // ===== 5. 去油/酸洗（入缸行已并入生产记录，按出缸完工日归行；未出缸不计） =====
        foreach (var r in records)
        {
            if (r.CompletedDate is not { } completeDate) continue;
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey != SectionKeys.Degrease && sKey != SectionKeys.Pickle) continue;
            if (TryResolveTab(sKey, r.ProcessName, out var tab, out var processKey))
                Add(GetRow(tab!, processKey), completeDate, r.Weight ?? 0m);
        }

        // 整行全 0 的组合行剔除（防御），合计行始终保留
        dataRows.RemoveAll(r => r.MonthlyWeights.All(m => m <= 0));
        dataRows.Sort(CompareMonthlyRows);
        dataRows.Add(totalRow);

        return dataRows;
    }

    /// <summary>
    /// 工段 + 生产模式 → 归行：工段中文（内抛/内修磨合并「内抛+内修磨」）+ 归一后生产模式 Key。
    /// 检验项返回 false（不入本汇总）；冷轧工段非冷轧/冷拔生产模式返回 false（脏数据丢弃）。
    /// </summary>
    private static bool TryResolveTab(string? sectionKey, string? rawProcessName, out string? tab, out string? processKey)
    {
        tab = null;
        processKey = null;
        if (sectionKey == null) return false;
        if (ProcessGroupExtensions.IsInspectionItem(sectionKey)) return false;

        var resolvedTab = ResolveSectionTab(sectionKey);
        if (resolvedTab == null) return false;

        var proc = NormalizeProcessKey(rawProcessName);
        if (sectionKey == SectionKeys.ColdRolling
            && (proc == null || !ColdRollingSectionProcesses.Contains(proc)))
            return false;

        tab = resolvedTab;
        processKey = proc;
        return true;
    }

    /// <summary>工段 Key → 中文行标签（内抛/内修磨合并为「内抛+内修磨」）。</summary>
    private static string? ResolveSectionTab(string sectionKey)
        => sectionKey is SectionKeys.InnerPolish or SectionKeys.InnerGrinding
            ? "内抛+内修磨"
            : SectionKeys.ToChinese(sectionKey) ?? sectionKey;

    /// <summary>生产模式归一为 Key（中文/别名 → Key；90 冷轧统一 ColdRoll90；空 → null）。</summary>
    private static string? NormalizeProcessKey(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        var trimmed = processName.Trim();
        if (trimmed == ProcessKeys.ColdRoll90 || trimmed == ColdRoll90LegacyName) return ProcessKeys.ColdRoll90;
        return ProcessKeys.ToKey(trimmed) ?? trimmed;
    }

    /// <summary>行排序：工段序（SectionDefs.All）→ 同工段内生产模式序。</summary>
    private static int CompareRows(BatchPlanSummaryRowDto a, BatchPlanSummaryRowDto b)
    {
        var s = SectionIndex(a.SectionName).CompareTo(SectionIndex(b.SectionName));
        return s != 0 ? s : ProcessIndex(a.ProcessName).CompareTo(ProcessIndex(b.ProcessName));
    }

    private static int CompareMonthlyRows(BatchPlanMonthlySummaryRowDto a, BatchPlanMonthlySummaryRowDto b)
    {
        var s = SectionIndex(a.SectionName).CompareTo(SectionIndex(b.SectionName));
        return s != 0 ? s : ProcessIndex(a.ProcessName).CompareTo(ProcessIndex(b.ProcessName));
    }

    private static int SectionIndex(string section)
    {
        if (section == "内抛+内修磨")
            return SectionOrderIndex.TryGetValue(SectionDefs.InnerPolish, out var combo) ? combo : int.MaxValue;
        return SectionOrderIndex.TryGetValue(section, out var idx) ? idx : int.MaxValue;
    }

    private static int ProcessIndex(string? process)
    {
        if (process == null) return int.MaxValue;
        if (process == ProcessKeys.ColdRoll90) return ColdRoll90SortIndex;
        var idx = Array.IndexOf(ProcessKeys.All, process);
        return idx >= 0 ? idx : ProcessKeys.All.Length;
    }
}
