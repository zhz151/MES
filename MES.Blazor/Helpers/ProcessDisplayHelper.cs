using MES.Core.Constants;
using MES.Core.Helpers;

namespace MES.Blazor.Helpers;

/// <summary>
/// 生产模式显示辅助：把存储层英文 Key 归一为中文显示。
/// 优先使用配置表加载的 OverrideMap（ProcessDefinition.ProcessName，可随配置改名），
/// 否则回退 ProcessNames 规范中文；未知/空值原样返回（不崩）。
/// MainLayout 启动时经 ProcessDefinitionService.GetProcessNameMapAsync() 填充 OverrideMap。
/// </summary>
public static class ProcessDisplayHelper
{
    /// <summary>Key → 显示中文（由配置表加载，全局共享）</summary>
    public static Dictionary<string, string>? OverrideMap { get; set; }

    /// <summary>生产模式 Key/中文 → 显示中文</summary>
    public static string GetProcessNameText(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        if (OverrideMap != null && OverrideMap.TryGetValue(value, out var cn))
            return cn;
        return ProcessKeys.ToChinese(value) ?? value;
    }

    /// <summary>
    /// 生产模式 Key → 显示中文；未知 Key（既不在配置表 OverrideMap、也非内置规范 Key、也不是中文文本）返回「-」。
    /// 专供「关注生产模式」列/筛选的显示使用，不改变 <see cref="GetProcessNameText"/> 的全局宽松兜底（未知原样返回）语义。
    /// </summary>
    public static string GetProcessNameTextOrDash(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "-";
        if (OverrideMap != null && OverrideMap.TryGetValue(value, out var cn) && !string.IsNullOrEmpty(cn))
            return cn;
        // 内置规范 Key / 中文（迁移前存量）正常显示；其余（未知英文 Key，如已删除的历史值）一律置「-」
        if (ProcessKeys.IsKey(value) || IsChineseText(value))
            return ProcessKeys.ToChinese(value) ?? value;
        return "-";
    }

    /// <summary>是否含中日韩统一表意文字（用于区分「已是中文显示文本」与「未知英文 Key」）</summary>
    private static bool IsChineseText(string value)
        => value.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF);

    /// <summary>生产模式中文/别名 → 稳定 Key（提交层用）；未知返回 null</summary>
    public static string? GetProcessKey(string? nameOrKey) => ProcessKeys.ToKey(nameOrKey);
}
