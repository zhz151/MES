using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Batch;

/// <summary>
/// 生产量汇总查询服务（批次执行上下文）。
/// 数据源仅核心表：ProductionRecord / OutsourceRecovery / QualityInspectionRecords。
/// 2026-11-04：由计划排程上下文（BatchPlanService）上收至批次执行上下文；
/// 计划排程「批次计划」页改为消费本服务，核心侧不再依赖计划薄表。
/// </summary>
public class ProductionSummaryQueryService : IProductionSummaryQueryService
{
    private readonly AppDbContext _context;

    public ProductionSummaryQueryService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// 近日生产量汇总（实时查询）：全库跨批次按工段统计前6日/前3日（均不含今日）/今日（实时）产量重量(kg，前端 /1000 显示 t)。
    /// 行 = 全部 32 个生产工段（SectionDefs，内抛+内修磨合并为一行），冷轧拔按所在生产模式分化为「冷轧拔-&lt;生产模式&gt;」行（含 90 冷轧），
    /// + 检验-荒管/检验-在制 + 合计行。
    /// 统计口径：一般工段 = 生产记录（ExecDate）+ 委外回收量（RecoveryDate）；去油/酸洗 = 出缸完工日（ProductionRecord.CompletedDate，未出缸不计）+ 委外回收量（不含入缸行）；
    /// 荒管检/在制检 = 过程检验检验重量（InspectionDate，按产类区分）；委外回收仅回收量（不含未加工量）；
    /// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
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
            .Select(r => new { r.ExecDate, r.CompletedDate, r.ProcessName, r.SectionName, r.Weight, r.ProductStatus })
            .ToListAsync();

        var recoveries = await _context.Set<OutsourceRecovery>()
            .Where(o => o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.RecoveryDate,
                o.RecoveryWeight,
                // 委外回收按「截止加工工段」归行
                SectionName = o.SectionOutsource.EndSectionName,
                ProcessName = o.SectionOutsource.EndProcessName,
            })
            .ToListAsync();

        var inspections = await _context.QualityInspectionRecords
            .Where(InspectionRecordFilters.Process)
            .Where(p => p.InspectionDate >= start && p.InspectionDate < end)
            .Select(p => new { p.InspectionDate, p.Weight, p.ProductStatus })
            .ToListAsync();

        // ===== 2. 初始化行（全工段 32 生产工段 + 荒管检/在制检 + 合计） =====
        var rows = ProductionSummaryHelper.SummaryAllSectionTabs
            .Select(t => new BatchPlanSummaryRowDto { SectionName = t })
            .ToList();
        var rowByTab = rows.ToDictionary(r => r.SectionName, StringComparer.OrdinalIgnoreCase);
        var totalRow = new BatchPlanSummaryRowDto { SectionName = "合计" };
        rows.Add(totalRow);

        // 按日期窗口累加：今日=实时（date>=today）；前3日=[今天−3,今天)、前6日=[今天−6,今天)（均不含今日）
        void Accumulate(BatchPlanSummaryRowDto row, DateTime date, decimal weight)
        {
            if (date >= today) row.TodayWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last3DaysStartOffset) && date < today) row.Last3DaysWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last7DaysStartOffset) && date < today) row.Last7DaysWeight += weight;
        }

        // 归行：按工段 Key 归行（冷轧拔按生产模式分化，ResolveAllSectionTabName）；不在行集合中的工段丢弃
        BatchPlanSummaryRowDto? ResolveRow(string? processName, string? sectionName)
        {
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(processName, sectionName);
            return tab != null && rowByTab.TryGetValue(tab, out var r) ? r : null;
        }

        void Add(BatchPlanSummaryRowDto row, DateTime date, decimal weight)
        {
            if (weight <= 0) return;
            Accumulate(row, date, weight);
            Accumulate(totalRow, date, weight);
        }

        // ===== 3. 生产记录（去油/酸洗走完工记录；检验项按产类归「检验-荒管/检验-在制」，
        //          与过程检验同一出口 —— 检验项自 2026-11-02 起可在报工中登记） =====
        foreach (var r in records)
        {
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey == SectionKeys.Degrease || sKey == SectionKeys.Pickle) continue;
            if (ProcessGroupExtensions.IsInspectionItem(sKey))
            {
                var inspectionTab = ResolveInspectionSummaryTab(r.ProductStatus);
                if (inspectionTab != null && rowByTab.TryGetValue(inspectionTab, out var inspectionRow))
                    Add(inspectionRow, r.ExecDate, r.Weight ?? 0m);
                continue;
            }
            var row = ResolveRow(r.ProcessName, r.SectionName);
            if (row != null) Add(row, r.ExecDate, r.Weight ?? 0m);
        }

        // ===== 4. 委外回收（仅回收量；按工段归行，冷轧委外归冷轧拔行） =====
        foreach (var o in recoveries)
        {
            var row = ResolveRow(o.ProcessName, o.SectionName);
            if (row != null) Add(row, o.RecoveryDate, o.RecoveryWeight ?? 0m);
        }

        // ===== 5. 去油/酸洗（入缸行已并入生产记录，按出缸完工日归行；未出缸不计） =====
        foreach (var r in records)
        {
            if (r.CompletedDate is not { } completeDate) continue;
            var sKey = SectionKeys.ToKey(r.SectionName);
            var tab = sKey == SectionKeys.Degrease ? "去油" : sKey == SectionKeys.Pickle ? "酸洗" : null;
            if (tab != null && rowByTab.TryGetValue(tab, out var row)) Add(row, completeDate, r.Weight ?? 0m);
        }

        // ===== 6. 过程检验（荒管检/在制检按产类区分） =====
        foreach (var i in inspections)
        {
            var tab = ResolveInspectionSummaryTab(i.ProductStatus);
            if (tab != null && rowByTab.TryGetValue(tab, out var row)) Add(row, i.InspectionDate, i.Weight ?? 0m);
        }

        // 整行全 0 的工段行默认隐藏（防视觉污染），合计行始终保留
        rows.RemoveAll(r => r.SectionName != "合计"
            && r.Last7DaysWeight <= 0 && r.Last3DaysWeight <= 0 && r.TodayWeight <= 0);

        return rows;
    }

    /// <summary>
    /// 月度生产量汇总（实时查询）：全库跨批次按工段统计本年 1月~12月各月产量重量(kg，前端 /1000 显示 t)。
    /// 行 = 全部 32 个生产工段（SectionDefs，内抛+内修磨合并为一行），冷轧拔按所在生产模式分化为「冷轧拔-&lt;生产模式&gt;」行（含 90 冷轧），
    /// + 检验-荒管/检验-在制 + 合计行，列 = MonthlyWeights 索引 0=1月…11=12月。
    /// 统计口径与 GetRecentSummaryAsync 一致（一般工段 = 生产记录 + 委外回收量；去油/酸洗 = 出缸完工日 + 委外回收量；
    /// 荒管检/在制检 = 过程检验），仅日期窗口改为 [本年1月1日, 次年1月1日)。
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
            .Select(r => new { r.ExecDate, r.CompletedDate, r.ProcessName, r.SectionName, r.Weight, r.ProductStatus })
            .ToListAsync();

        var recoveries = await _context.Set<OutsourceRecovery>()
            .Where(o => o.RecoveryDate >= start && o.RecoveryDate < end)
            .Select(o => new
            {
                o.RecoveryDate,
                o.RecoveryWeight,
                // 委外回收按「截止加工工段」归行
                SectionName = o.SectionOutsource.EndSectionName,
                ProcessName = o.SectionOutsource.EndProcessName,
            })
            .ToListAsync();

        var inspections = await _context.QualityInspectionRecords
            .Where(InspectionRecordFilters.Process)
            .Where(p => p.InspectionDate >= start && p.InspectionDate < end)
            .Select(p => new { p.InspectionDate, p.Weight, p.ProductStatus })
            .ToListAsync();

        // ===== 2. 初始化行（全工段 32 生产工段 + 荒管检/在制检 + 合计），各月索引 0=1月…11=12月 =====
        var rows = ProductionSummaryHelper.SummaryAllSectionTabs
            .Select(t => new BatchPlanMonthlySummaryRowDto { SectionName = t, MonthlyWeights = Enumerable.Repeat(0m, 12).ToList() })
            .ToList();
        var rowByTab = rows.ToDictionary(r => r.SectionName, StringComparer.OrdinalIgnoreCase);
        var totalRow = new BatchPlanMonthlySummaryRowDto { SectionName = "合计", MonthlyWeights = Enumerable.Repeat(0m, 12).ToList() };
        rows.Add(totalRow);

        // 按月份索引累加（index = date.Month - 1）
        void Accumulate(BatchPlanMonthlySummaryRowDto row, DateTime date, decimal weight)
            => row.MonthlyWeights[date.Month - 1] += weight;

        // 归行：按工段 Key 归行（冷轧拔按生产模式分化，ResolveAllSectionTabName）；不在行集合中的工段丢弃
        BatchPlanMonthlySummaryRowDto? ResolveRow(string? processName, string? sectionName)
        {
            var tab = ProductionSummaryHelper.ResolveAllSectionTabName(processName, sectionName);
            return tab != null && rowByTab.TryGetValue(tab, out var r) ? r : null;
        }

        void Add(BatchPlanMonthlySummaryRowDto row, DateTime date, decimal weight)
        {
            if (weight <= 0) return;
            Accumulate(row, date, weight);
            Accumulate(totalRow, date, weight);
        }

        // ===== 3. 生产记录（去油/酸洗走完工记录；检验项按产类归「检验-荒管/检验-在制」，
        //          与过程检验同一出口 —— 检验项自 2026-11-02 起可在报工中登记） =====
        foreach (var r in records)
        {
            var sKey = SectionKeys.ToKey(r.SectionName);
            if (sKey == SectionKeys.Degrease || sKey == SectionKeys.Pickle) continue;
            if (ProcessGroupExtensions.IsInspectionItem(sKey))
            {
                var inspectionTab = ResolveInspectionSummaryTab(r.ProductStatus);
                if (inspectionTab != null && rowByTab.TryGetValue(inspectionTab, out var inspectionRow))
                    Add(inspectionRow, r.ExecDate, r.Weight ?? 0m);
                continue;
            }
            var row = ResolveRow(r.ProcessName, r.SectionName);
            if (row != null) Add(row, r.ExecDate, r.Weight ?? 0m);
        }

        // ===== 4. 委外回收（仅回收量；按工段归行，冷轧委外归冷轧拔行） =====
        foreach (var o in recoveries)
        {
            var row = ResolveRow(o.ProcessName, o.SectionName);
            if (row != null) Add(row, o.RecoveryDate, o.RecoveryWeight ?? 0m);
        }

        // ===== 5. 去油/酸洗（入缸行已并入生产记录，按出缸完工日归行；未出缸不计） =====
        foreach (var r in records)
        {
            if (r.CompletedDate is not { } completeDate) continue;
            var sKey = SectionKeys.ToKey(r.SectionName);
            var tab = sKey == SectionKeys.Degrease ? "去油" : sKey == SectionKeys.Pickle ? "酸洗" : null;
            if (tab != null && rowByTab.TryGetValue(tab, out var row)) Add(row, completeDate, r.Weight ?? 0m);
        }

        // ===== 6. 过程检验（荒管检/在制检按产类区分） =====
        foreach (var i in inspections)
        {
            var tab = ResolveInspectionSummaryTab(i.ProductStatus);
            if (tab != null && rowByTab.TryGetValue(tab, out var row)) Add(row, i.InspectionDate, i.Weight ?? 0m);
        }

        // 整行全 0 的工段行默认隐藏（防视觉污染），合计行始终保留
        rows.RemoveAll(r => r.SectionName != "合计" && r.MonthlyWeights.All(m => m <= 0));

        return rows;
    }

    /// <summary>
    /// 检验项按产类归「检验-荒管/检验-在制」行；其它产类返回 null（不入检验汇总行）。
    /// </summary>
    private static string? ResolveInspectionSummaryTab(string? productStatus)
    {
        var status = ProductStatuses.ToKey(productStatus);
        return status == ProductStatuses.RoughTube ? "检验-荒管"
            : status == ProductStatuses.InProgress ? "检验-在制"
            : null;
    }
}
