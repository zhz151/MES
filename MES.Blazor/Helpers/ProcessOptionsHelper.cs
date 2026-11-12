using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Helpers;

/// <summary>
/// 生产模式下拉选项辅助：配置表驱动（ProcessDefinitionService.GetEnabledProcessesAsync），
/// 失败/空时兜底预置 9 生产模式。选项 Value=英文 Key，Text=中文（ProcessName）。
/// </summary>
public static class ProcessOptionsHelper
{
    /// <summary>
    /// 加载启用生产模式选项（IsEnabled=true，按 DisplayOrder 排序）。
    /// 配置表失败或空时降级为预置 9 生产模式（ProcessKeys + ProcessNames）。
    /// </summary>
    public static async Task<List<ProcessInfoDto>> LoadAsync(ProcessDefinitionService svc)
    {
        var r = await svc.GetEnabledProcessesAsync();
        if (r.Success && r.Data is { Count: > 0 })
        {
            MergeProcessNameMap(r.Data);
            return r.Data;
        }
        return GetFallbackOptions();
    }

    /// <summary>
    /// 把配置表「Key → ProcessName」合并进全局 <see cref="ProcessDisplayHelper.OverrideMap"/>。
    /// 兜底首屏时序：布局的显示映射预加载与页面数据加载并行，页面可能先渲染完，此时
    /// OverrideMap 尚未就绪会让 ToStringFunc/表格列回退硬编码中文（如 ColdRoll50 → 50冷轧）；
    /// 本页既然已拿到配置表选项，就把它们补进映射，保证显示配置表名称（LG50）。只增不删。
    /// </summary>
    public static void MergeProcessNameMap(List<ProcessInfoDto> options)
    {
        var map = ProcessDisplayHelper.OverrideMap
            ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // 已有映射可能是其它来源构建的字典，直接改写其内容（保持原比较器）
        foreach (var opt in options)
        {
            if (!string.IsNullOrWhiteSpace(opt.ProcessKey) && !string.IsNullOrWhiteSpace(opt.ProcessName))
                map[opt.ProcessKey] = opt.ProcessName;
        }
        ProcessDisplayHelper.OverrideMap = map;
    }

    /// <summary>预置 9 生产模式兜底选项（顺序同 ProcessKeys.All）</summary>
    public static List<ProcessInfoDto> GetFallbackOptions()
    {
        var list = new List<ProcessInfoDto>(ProcessKeys.All.Length);
        for (int i = 0; i < ProcessKeys.All.Length; i++)
        {
            var key = ProcessKeys.All[i];
            list.Add(new ProcessInfoDto
            {
                ProcessKey = key,
                ProcessName = ProcessKeys.ToChinese(key) ?? key,
                DisplayOrder = i + 1,
                IsEnabled = true,
                IsColdRoll = ProcessKeys.IsColdRoll(key),
                IsColdDraw = key == ProcessKeys.ColdDraw,
                DefaultSections = _defaultSectionsByKey.TryGetValue(key, out var secs) ? secs.ToList() : null
            });
        }
        return list;
    }

    /// <summary>
    /// 预置生产模式默认工段（SectionKey 列表，与 DbInitializer 种子一致，供配置表加载失败时兜底驱动计划页默认工段）。
    /// AdditionalFinalInspection 无默认工段。
    /// </summary>
    private static readonly Dictionary<string, string[]> _defaultSectionsByKey = new(StringComparer.OrdinalIgnoreCase)
    {
        [ProcessKeys.RoughTubeProcessing] = ["Straighten", "CutToLength", "Pickle", "OuterPolish", "OuterSpotGrinding", "Inspection"],
        [ProcessKeys.InProcessRepair] = ["Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        [ProcessKeys.ColdRoll60] = ["ColdRolling", "OilPipeCut", "Degrease", "Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        [ProcessKeys.ColdRoll50] = ["ColdRolling", "OilPipeCut", "Degrease", "Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        [ProcessKeys.ColdRoll30] = ["ColdRolling", "OilPipeCut", "Degrease", "Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        [ProcessKeys.ColdRoll20] = ["ColdRolling", "OilPipeCut", "Degrease", "Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        [ProcessKeys.ThreeRollColdRoll] = ["ColdRolling", "OilPipeCut", "Degrease", "Solution", "Straighten", "CutToLength", "Pickle", "Inspection"],
        // 拉机（IsColdDraw=1）首工段是「冷拔」不是「冷轧」，与 ProcessDefinitions.DefaultSections 保持一致
        [ProcessKeys.ColdDraw] = ["ColdDraw", "Solution", "Straighten", "CutToLength", "Pickle"],
    };
}
