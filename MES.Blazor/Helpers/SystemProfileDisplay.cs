using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「系统-单位信息」前端显示辅助：桌面/手机顶栏标题（单位名称 · 系统标题）。
/// 由 <see cref="DisplayMapPreloader"/> 登录后预加载填充；「系统-单位信息」页保存成功后再次 ApplyConfig 并触发 <see cref="Changed"/>，
/// 供 MainLayout/MobileLayout 订阅后重新渲染。
/// </summary>
public static class SystemProfileDisplay
{
    public static string CompanyName { get; private set; } = string.Empty;
    public static string SystemTitle { get; private set; } = SystemProfileDto.DefaultTitle;

    /// <summary>配置变更通知（顶栏订阅后 StateHasChanged）</summary>
    public static event Action? Changed;

    public static void ApplyConfig(SystemProfileDto? dto)
    {
        CompanyName = dto?.CompanyName?.Trim() ?? string.Empty;
        var title = dto?.SystemTitle?.Trim();
        SystemTitle = string.IsNullOrWhiteSpace(title) ? SystemProfileDto.DefaultTitle : title!;
        Changed?.Invoke();
    }

    /// <summary>顶栏标题文本：单位名称 · 系统标题（单位名称未配置时只显示系统标题）</summary>
    public static string HeaderText =>
        string.IsNullOrWhiteSpace(CompanyName) ? SystemTitle : $"{CompanyName} · {SystemTitle}";
}
