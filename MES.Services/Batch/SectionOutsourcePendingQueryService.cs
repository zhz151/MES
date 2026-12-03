using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Services.Extensions;

namespace MES.Services.Batch;

/// <summary>
/// 实时委外在产汇总查询服务（批次执行上下文）。
/// 2026-11-04 由计划排程上下文（原 <c>BatchPlanService.GetOutsourcePendingAsync</c>）整体上收：
/// 数据源 100% 生产批次表，不含任何计划属性（原「流转 / 特急」两值已删除）。
/// 口径：状态在产(BatchStatus.InProgress)/未产(BatchStatus.None) 且有当前委外单位（CurrentOutsource 非空）的批次，
/// 取有效投料重量（CurrentValidWeight），按（CurrentOutsource 在产单位, 当前生产模式/当前工段显示名归列）聚合。
/// 不依赖委外发出/回收（SectionOutsource/OutsourceRecovery），不依赖计划薄表。
/// </summary>
public class SectionOutsourcePendingQueryService : ISectionOutsourcePendingQueryService
{
    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IStandardWorkDayService _standardWorkDayService;

    public SectionOutsourcePendingQueryService(
        AppDbContext context,
        IProcessDefinitionService processDefService,
        IStandardWorkDayService standardWorkDayService)
    {
        _context = context;
        _processDefService = processDefService;
        _standardWorkDayService = standardWorkDayService;
    }

    public async Task<SectionOutsourcePendingDto> GetPendingSummaryAsync()
    {
        // ===== 0. 列序配置（与生产量汇总/批次计划同源：冷轧冷拔按生产模式，普通按启用工段）=====
        var (sectionIndex, sectionDisplay, processDisplay, coldRollKeys) = await BuildSectionOrderAsync();

        // ===== 1. 在产/未产 + 有当前委外单位的批次 =====
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => (b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress)
                        && b.CurrentOutsource != null && b.CurrentOutsource != "")
            .Select(b => new
            {
                b.CurrentOutsource,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentValidWeight
            })
            .ToListAsync();

        // ===== 2. 按（在产单位, 工段列）聚合总量 =====
        var cells = new Dictionary<(string Unit, string Section), decimal>();
        foreach (var b in batches)
        {
            var tab = ResolveSummaryTabName(b.CurrentGroupName, b.CurrentSectionName, coldRollKeys, processDisplay, sectionDisplay);
            if (tab == null || !sectionIndex.ContainsKey(tab)) continue; // 无对应工段列（如检验工段无委外）→ 丢弃
            var weight = (decimal)(b.CurrentValidWeight ?? 0);
            if (weight <= 0) continue;
            var key = (b.CurrentOutsource!, tab);
            cells[key] = cells.TryGetValue(key, out var v) ? v + weight : weight;
        }

        // ===== 3. 列 = 有数据的工段（配置规范序，未知列放末尾）=====
        var sections = cells.Keys.Select(c => c.Section)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => sectionIndex.TryGetValue(s, out var idx) ? idx : int.MaxValue)
            .ThenBy(s => s, StringComparer.Ordinal)
            .ToList();

        // ===== 4. 行 = 在产单位（合计降序），每行 TotalCell = 该行总量 =====
        var rows = cells
            .GroupBy(c => c.Key.Unit, StringComparer.Ordinal)
            .Select(g =>
            {
                var row = new SectionOutsourcePendingRowDto { OutsourceUnit = g.Key };
                foreach (var kv in g)
                    row.Cells[kv.Key.Section] = new SectionOutsourcePendingCellDto { Total = kv.Value };
                row.TotalCell = new SectionOutsourcePendingCellDto { Total = g.Sum(kv => kv.Value) };
                return row;
            })
            .OrderByDescending(r => r.TotalCell.Total)
            .ThenBy(r => r.OutsourceUnit, StringComparer.Ordinal)
            .ToList();

        // ===== 5. 「合计」行：每列合计 + 行合计 =====
        var totalRow = new SectionOutsourcePendingRowDto { OutsourceUnit = "合计" };
        foreach (var s in sections)
        {
            var cell = new SectionOutsourcePendingCellDto
            {
                Total = rows.Sum(r => r.Cells.TryGetValue(s, out var c) ? c.Total : 0m)
            };
            totalRow.Cells[s] = cell;
            totalRow.TotalCell.Total += cell.Total;
        }
        rows.Add(totalRow);

        return new SectionOutsourcePendingDto { Sections = sections, Rows = rows };
    }

    /// <summary>
    /// 配置驱动组装列序映射（配置变更 5 分钟缓存由配置服务内部承担，本方法每次独立构建无实例状态）。
    /// 冷轧冷拔类 = ProcessDefinitions 启用生产模式；普通工段 = StandardWorkDays 启用工段（扣除冷轧拔/检验项/入库）。
    /// </summary>
    private async Task<(Dictionary<string, int> Index,
        IReadOnlyDictionary<string, string> SectionDisplay,
        IReadOnlyDictionary<string, string> ProcessDisplay,
        HashSet<string> ColdRollKeys)> BuildSectionOrderAsync()
    {
        var coldRollOptions = await _processDefService.GetColdRollOrDrawOptionsAsync();
        var enabledSections = await _standardWorkDayService.GetEnabledSectionsAsync();

        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var processDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sectionDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var coldRollKeys = new HashSet<string>(StringComparer.Ordinal);

        var seq = 0;
        foreach (var o in coldRollOptions)
        {
            coldRollKeys.Add(o.ProcessKey);
            processDisplay[o.ProcessKey] = o.ProcessName;
            index[o.ProcessName] = seq++;
        }

        foreach (var s in enabledSections)
        {
            if (s.SectionKey == SectionKeys.ColdRolling
                || s.SectionKey == SectionKeys.ColdDraw
                || ProcessGroupExtensions.IsInspectionItem(s.SectionKey)
                || s.SectionKey == SectionKeys.Warehouse
                || s.SectionKey == SectionKeys.Packing
                || string.Equals(SectionCategoryHelper.GetCategory(s.Remark), SectionCategoryHelper.PackingWarehouse, StringComparison.Ordinal))
                continue;
            sectionDisplay[s.SectionKey] = s.SectionName;
            index[s.SectionName] = seq++;
        }

        return (index, sectionDisplay, processDisplay, coldRollKeys);
    }

    /// <summary>
    /// 批次 (生产模式, 工段) → 委外在产数据列名：
    /// 冷轧类按生产模式显示名（配置 ProcessName 优先，兜底规范中文）、普通按工段显示名（配置 SectionName 优先，兜底规范中文）。
    /// 无对应对照返回 null。
    /// </summary>
    private static string? ResolveSummaryTabName(string? processName, string? sectionName,
        HashSet<string> coldRollKeys,
        IReadOnlyDictionary<string, string> processDisplay,
        IReadOnlyDictionary<string, string> sectionDisplay)
    {
        var pKey = ProcessKeys.ToKey(processName);
        if (pKey != null && coldRollKeys.Contains(pKey))
            return processDisplay.TryGetValue(pKey, out var pcn) ? pcn : ProcessKeys.ToChinese(pKey);
        var sKey = SectionKeys.ToKey(sectionName);
        if (sKey == null) return null;
        return sectionDisplay.TryGetValue(sKey, out var scn) ? scn : SectionKeys.ToChinese(sKey) ?? sKey;
    }
}
