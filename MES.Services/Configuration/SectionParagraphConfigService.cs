using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 段落日产配置服务 — 段落由 3 类配置自动生成（冷轧拔=生产模式 / 普通工段=StandardWorkDays / 检验=按 3 产类固定），
/// 仅参数可编辑。GetSettingsAsync 内部先同步期望段落集（缺失补齐、多余删除、显示名/顺序联动）再返回。
/// </summary>
public class SectionParagraphConfigService : ISectionParagraphConfigService
{
    private readonly AppDbContext _context;
    private readonly IStandardWorkDayService _standardWorkDayService;

    public SectionParagraphConfigService(AppDbContext context, IStandardWorkDayService standardWorkDayService)
    {
        _context = context;
        _standardWorkDayService = standardWorkDayService;
    }

    /// <summary>
    /// 构建期望段落集（3 类配置展开）：冷轧拔=启用生产模式（IsColdRoll||IsColdDraw，按 DisplayOrder）、
    /// 普通工段=启用工段（仅扣冷轧拔/冷拔/表检；7 个检验项与普通入库均按普通工段列出）、
    /// 固定检验=按 3 产类固定「表检-荒管」「表检-在制」「表检-成品」（Key 仍沿用稳定常量，仅显示名区分）。
    /// 返回按展示顺序排列的 (类型, 稳定Key, 显示名)。
    /// </summary>
    private async Task<List<(string CategoryType, string ParagraphKey, string DisplayName)>> BuildExpectedParagraphsAsync()
    {
        var expected = new List<(string, string, string)>();

        // 冷轧拔：按生产模式逐行（配置表 ProcessDefinitions 驱动，含 LG110/LG90/LD50/LD15 等此前被机台组静默丢弃的模式）
        var coldModes = await _context.ProcessDefinitions.AsNoTracking()
            .Where(d => d.IsEnabled && (d.IsColdRoll || d.IsColdDraw))
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.Id)
            .ToListAsync();
        foreach (var d in coldModes)
        {
            expected.Add((ParagraphCategoryTypes.Cold, d.ProcessKey,
                string.IsNullOrWhiteSpace(d.ProcessName) ? d.ProcessKey : d.ProcessName));
        }

        // 普通工段：启用工段，仅扣除冷轧拔/冷拔（已由生产模式段落承接）与表检（由 3 产类固定行承接）；
        // 其余 7 个检验项（PMI/内窥/水压/气压/涡流/超声波/渗透）与普通入库均属普通工段，照常列出
        var sections = await _standardWorkDayService.GetEnabledSectionsAsync();
        foreach (var s in sections)
        {
            if (s.SectionKey == SectionKeys.ColdRolling
                || s.SectionKey == SectionKeys.ColdDraw
                || s.SectionKey == SectionKeys.Inspection)
                continue;
            expected.Add((ParagraphCategoryTypes.Section, s.SectionKey, s.SectionName));
        }

        // 固定检验：按 3 产类（荒管 / 在制 / 成品）——Key 沿用稳定常量（数据库已存），显示名统一「表检-*」
        expected.Add((ParagraphCategoryTypes.Fixed, BatchPlanSectionTabs.RoughTubeInspection, $"{SectionDefs.Inspection}-荒管"));
        expected.Add((ParagraphCategoryTypes.Fixed, BatchPlanSectionTabs.InProcessInspection, $"{SectionDefs.Inspection}-在制"));
        expected.Add((ParagraphCategoryTypes.Fixed, BatchPlanSectionTabs.FinishedInspection, $"{SectionDefs.Inspection}-成品"));

        return expected;
    }

    /// <summary>
    /// 同步段落集与期望集：缺失补齐（参数默认空）、多余删除（含 CategoryType=null 的存量旧段落）、
    /// 已存在则更新显示名与展示顺序（生产模式/工段改名或调整顺序联动）。段落随配置增减。
    /// </summary>
    private async Task EnsureSyncedAsync()
    {
        var expected = await BuildExpectedParagraphsAsync();
        var existing = await _context.SectionParagraphConfigs.AsNoTracking().ToListAsync();
        var expectedKeys = new HashSet<(string? CategoryType, string? ParagraphKey)>(
            expected.Select(e => ((string?)e.CategoryType, (string?)e.ParagraphKey)));

        var changed = false;
        foreach (var e in existing)
        {
            if (!expectedKeys.Contains((e.CategoryType, e.ParagraphKey)))
            {
                var del = await _context.SectionParagraphConfigs.FirstOrDefaultAsync(x => x.Id == e.Id);
                if (del != null)
                {
                    _context.SectionParagraphConfigs.Remove(del);
                    changed = true;
                }
            }
        }

        var order = 1;
        foreach (var e in expected)
        {
            var found = existing.FirstOrDefault(x => x.CategoryType == e.CategoryType && x.ParagraphKey == e.ParagraphKey);
            if (found == null)
            {
                _context.SectionParagraphConfigs.Add(new SectionParagraphConfig
                {
                    ParagraphKey = e.ParagraphKey,
                    CategoryType = e.CategoryType,
                    ParagraphName = e.DisplayName,
                    DisplayOrder = order,
                });
                changed = true;
            }
            else if (found.ParagraphName != e.DisplayName || found.DisplayOrder != order)
            {
                var upd = await _context.SectionParagraphConfigs.FirstOrDefaultAsync(x => x.Id == found.Id);
                if (upd != null)
                {
                    upd.ParagraphName = e.DisplayName;
                    upd.DisplayOrder = order;
                    changed = true;
                }
            }
            order++;
        }

        if (changed)
            await _context.SaveChangesAsync();
    }

    public async Task<List<SectionParagraphConfigDto>> GetSettingsAsync()
    {
        await EnsureSyncedAsync();

        var settings = await _context.SectionParagraphConfigs
            .AsNoTracking()
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.Id)
            .ToListAsync();

        return settings.Select(s => new SectionParagraphConfigDto
        {
            Id = s.Id,
            ParagraphName = s.ParagraphName,
            ParagraphKey = s.ParagraphKey,
            CategoryType = s.CategoryType,
            DisplayOrder = s.DisplayOrder,
            DailyFlowTarget = s.DailyFlowTarget,
            LowerLimitDays = s.LowerLimitDays,
            UpperLimitDays = s.UpperLimitDays,
            SubstituteByMode = s.SubstituteByMode,
            KeySectionOrder = s.KeySectionOrder,
            Remark = s.Remark,
        }).ToList();
    }

    public async Task<bool> SaveSettingAsync(SectionParagraphConfigDto dto)
    {
        var entity = await _context.SectionParagraphConfigs
            .FirstOrDefaultAsync(s => s.Id == dto.Id);
        if (entity == null) return false;

        // 冷轧日产范围校验：必须在「冷轧机台数」配置的 [最小机台数×单机日产, 最大机台数×单机日产]（吨/天）之间
        if (entity.CategoryType == ParagraphCategoryTypes.Cold
            && dto.DailyFlowTarget.HasValue
            && entity.ParagraphKey != null)
        {
            var machineConfig = await _context.ColdRollMachineConfigs.AsNoTracking()
                .FirstOrDefaultAsync(c => c.ProcessType == entity.ParagraphKey);
            if (machineConfig != null && machineConfig.EstimatedDailyOutput is > 0)
            {
                var perMachineTon = machineConfig.EstimatedDailyOutput!.Value / 1000m;
                var minTon = machineConfig.MinMachines * perMachineTon;
                var maxTon = machineConfig.MaxMachines * perMachineTon;
                if (dto.DailyFlowTarget < minTon || dto.DailyFlowTarget > maxTon)
                {
                    throw new BusinessException(
                        $"「{entity.ParagraphName}」日产 {dto.DailyFlowTarget:0.##} 吨/天超出范围：应介于 {minTon:0.##} ~ {maxTon:0.##} 吨/天（最小/最大机台数 × 单机日产）");
                }
            }
        }

        // 仅允许更新参数（段落名/顺序/类型由配置同步驱动，不允许手改）
        entity.DailyFlowTarget = dto.DailyFlowTarget;
        entity.LowerLimitDays = dto.LowerLimitDays;
        entity.UpperLimitDays = dto.UpperLimitDays;
        entity.SubstituteByMode = string.IsNullOrWhiteSpace(dto.SubstituteByMode) ? null : dto.SubstituteByMode.Trim();
        entity.KeySectionOrder = dto.KeySectionOrder;
        entity.Remark = dto.Remark;

        await _context.SaveChangesAsync();
        return true;
    }
}
