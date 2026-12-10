using MES.Core.DTOs.Equipment;

namespace MES.Blazor.Helpers;

/// <summary>
/// 生产设备候选（生产记录 / 检验记录）
/// <para>
/// 数据源 = 设备台账（<c>GET api/equipment/options</c>，仅需登录）。
/// 过滤规则（2026-12 用户拍板）：
/// ① 设备「关联工段」必须包含当前工段（严格匹配，空关联工段 = 不关联任何工段）；
/// ② 当前生产模式为空 → 不限生产模式；设备「关联生产模式」为空 → 适用于全部生产模式；
///    否则设备「关联生产模式」必须包含当前生产模式。
/// </para>
/// <para>无命中时不限制手填（调用方保留 MudAutocomplete 自由输入）。</para>
/// </summary>
public static class EquipmentCandidateHelper
{
    /// <summary>下拉显示名称：设备简写优先，空则回退设备名称</summary>
    public static string GetDisplayName(EquipmentOptionDto e)
        => string.IsNullOrWhiteSpace(e.EquipmentShortName) ? e.EquipmentName : e.EquipmentShortName!;

    /// <summary>按「关联工段 + 关联生产模式」筛选可选设备</summary>
    public static List<EquipmentOptionDto> Filter(
        IEnumerable<EquipmentOptionDto> options, string? sectionName, string? processName)
    {
        if (string.IsNullOrWhiteSpace(sectionName)) return new List<EquipmentOptionDto>();

        return options.Where(e =>
            CsvContains(e.RelatedSection, sectionName) &&
            (string.IsNullOrWhiteSpace(processName) ||
             string.IsNullOrWhiteSpace(e.RelatedProcessKey) ||
             CsvContains(e.RelatedProcessKey, processName)))
            .ToList();
    }

    /// <summary>按「关联工段 + 关联生产模式」取去重后的设备显示名候选（下拉选项）</summary>
    public static List<string> ResolveNames(
        IEnumerable<EquipmentOptionDto> options, string? sectionName, string? processName)
        => Filter(options, sectionName, processName)
            .Select(GetDisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>逗号分隔串是否包含指定 Key（忽略大小写 + 首尾空格）</summary>
    public static bool CsvContains(string? csv, string? key)
    {
        if (string.IsNullOrWhiteSpace(csv) || string.IsNullOrWhiteSpace(key)) return false;
        var target = key.Trim();
        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                  .Any(v => string.Equals(v, target, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>MudAutocomplete SearchFunc 用：名称模糊过滤（空关键字返回全部候选）</summary>
    public static IEnumerable<string> Search(IReadOnlyList<string> names, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return names;
        var kw = filter.Trim();
        return names.Where(n => n.Contains(kw, StringComparison.OrdinalIgnoreCase));
    }
}
