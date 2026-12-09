using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Data;

namespace MES.Services.Batch;

/// <summary>
/// 实时委外在产汇总查询服务（批次执行上下文）。
/// 2026-12-09 改版：对齐「月度委外数据」表的「现在产」口径，输出扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序。
/// 口径 = 当前未回收的委外发出记录发出重量（正常回收 + 非正常回收未达发出 × 单工段 95% / 多工段 90% 阈值），
/// 与发出年度无关的实时存量；<b>含厂内车间</b>（SectionOutsource.IsInternal=true，各车间单独成行）。
/// 工段归行按生产记录「月度生产量数据」表全工段样式（<see cref="ProductionSummaryHelper.ResolveAllSectionTabName"/>），
/// 多工段按「起始工段@起始生产模式 → 截止工段@截止生产模式」区间文本单独成行；末行「合计」。
/// 注：本服务「现在产」与 <c>SectionOutsourceService.GetMonthlyOutsourceAsync</c> 的「现在产」列同源同口径，
/// 唯一差异为本服务包含厂内（月度表按需求排除厂内）；两处阈值与归行逻辑须保持一致，改动时同步。
/// </summary>
public class SectionOutsourcePendingQueryService : ISectionOutsourcePendingQueryService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;

    public SectionOutsourcePendingQueryService(
        AppDbContext context,
        IConfigParameterService configService)
    {
        _context = context;
        _configService = configService;
    }

    public async Task<SectionOutsourcePendingDto> GetPendingSummaryAsync()
    {
        // ===== 1. 有发出重量的委外记录（含厂内），用于「现在产」判定 =====
        var outsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(s => s.SendWeight.HasValue && s.SendWeight.Value > 0)
            .Select(s => new
            {
                s.Id, s.OutsourceVendor, s.SendWeight,
                s.ProcessGroupId, s.ProcessName, s.SectionName,
                s.EndProcessGroupId, s.EndProcessName, s.EndSectionName
            })
            .ToListAsync();

        // ===== 2. 回收合计（正常 + 非正常）按委外记录归集 =====
        var recoveryTotals = (await _context.OutsourceRecoveries
            .AsNoTracking()
            .GroupBy(r => r.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                Total = g.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0))
            })
            .ToListAsync())
            .ToDictionary(x => x.SectionOutsourceId, x => x.Total);

        var singleRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.95m);
        var multiRatio = await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m);

        // ===== 3. 按（委外单位, 工段Tab）聚合「现在产」=====
        var rows = new Dictionary<string, SectionOutsourcePendingRowDto>(StringComparer.OrdinalIgnoreCase);
        var sortIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var o in outsources)
        {
            var isMulti = o.ProcessGroupId != o.EndProcessGroupId
                || !string.Equals(SectionKeys.ToKey(o.SectionName), SectionKeys.ToKey(o.EndSectionName), StringComparison.OrdinalIgnoreCase);
            var ratio = isMulti ? multiRatio : singleRatio;
            var recovered = recoveryTotals.GetValueOrDefault(o.Id, 0m);
            var sendWeight = o.SendWeight ?? 0m;
            if (sendWeight > 0 && recovered >= sendWeight * ratio) continue;   // 已回收完不计入

            var (tab, sortIndex) = ResolveTab(o.ProcessGroupId, o.ProcessName, o.SectionName,
                                              o.EndProcessGroupId, o.EndProcessName, o.EndSectionName);
            if (tab == null) continue;

            var key = o.OutsourceVendor + "|" + tab;
            if (!rows.TryGetValue(key, out var row))
            {
                row = new SectionOutsourcePendingRowDto
                {
                    OutsourceUnit = o.OutsourceVendor,
                    SectionName = tab,
                };
                rows[key] = row;
                sortIndexes[key] = sortIndex;
            }
            row.NowInProduction += sendWeight;
        }

        // ===== 4. 排序：按工段规范序（同工段相邻），组内按委外单位 =====
        var ordered = rows
            .OrderBy(kv => sortIndexes[kv.Key])
            .ThenBy(kv => kv.Value.SectionName, StringComparer.Ordinal)
            .ThenBy(kv => kv.Value.OutsourceUnit, StringComparer.OrdinalIgnoreCase)
            .Select(kv => kv.Value)
            .ToList();

        // ===== 5. 末尾「合计」行 =====
        ordered.Add(new SectionOutsourcePendingRowDto
        {
            OutsourceUnit = "合计",
            SectionName = "合计",
            NowInProduction = ordered.Sum(r => r.NowInProduction),
        });

        return new SectionOutsourcePendingDto { Rows = ordered };
    }

    /// <summary>
    /// 工段归行（与月度委外数据完全一致）：单工段 = 按工段（全工段汇总样式）；多工段 = 「起始工段 → 截止工段」区间文本单独成行。
    /// 排序键：单工段取该工段规范序，多工段取「起始工段」规范序。无对应归行返回 null。
    /// </summary>
    private static (string? Tab, int SortIndex) ResolveTab(
        int startPgId, string? startProcessName, string? startSection,
        int endPgId, string? endProcessName, string? endSection)
    {
        var startKey = SectionKeys.ToKey(startSection);
        var endKey = SectionKeys.ToKey(endSection);
        var isMulti = startPgId != endPgId
            || !string.Equals(startKey, endKey, StringComparison.OrdinalIgnoreCase);
        if (isMulti)
        {
            // 多工段标签携带起止生产模式 Key（前端翻译为「工段(生产模式) → 工段(生产模式)」）
            var text = ProductionSummaryHelper.BuildRangeTabName(
                startProcessName, startSection, endProcessName, endSection);
            var startTab = ProductionSummaryHelper.ResolveAllSectionTabName(startProcessName, startSection);
            return (text, ProductionSummaryHelper.SectionTabIndex(startTab ?? text));
        }
        var tab = ProductionSummaryHelper.ResolveAllSectionTabName(endProcessName, endSection);
        return (tab, tab == null ? int.MaxValue : ProductionSummaryHelper.SectionTabIndex(tab));
    }

    /// <summary>读取配置值（找不到回落默认值；本方法每次独立查库，无实例缓存）。</summary>
    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        var map = await _configService.GetConfigMapAsync(category);
        return map.TryGetValue(key, out var value) ? value : defaultValue;
    }
}
