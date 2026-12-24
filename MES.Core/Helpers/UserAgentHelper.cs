namespace MES.Core.Helpers;

/// <summary>
/// User-Agent 精简：把浏览器上报的长串解析为「浏览器 主版本 / 系统」摘要（如 Chrome 120 / Windows 10）。
/// 无法识别时回退为截断原文。
/// </summary>
public static class UserAgentHelper
{
    private const int FallbackMaxLength = 80;

    public static string? Simplify(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        var ua = userAgent.Trim();
        var browser = MatchBrowser(ua);
        var os = MatchOs(ua);
        if (browser == null && os == null)
            return ua.Length <= FallbackMaxLength ? ua : ua[..FallbackMaxLength];
        if (browser == null) return os;
        if (os == null) return browser;
        return $"{browser} / {os}";
    }

    private static string? MatchBrowser(string ua)
    {
        if (ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase) || ua.Contains("Edge/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("Edge", After(ua, "Edg/") ?? After(ua, "Edge/"));
        if (ua.Contains("OPR/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("Opera", After(ua, "OPR/"));
        if (ua.Contains("MicroMessenger/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("微信", After(ua, "MicroMessenger/"));
        if (ua.Contains("Quark/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("夸克", After(ua, "Quark/"));
        if (ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("Firefox", After(ua, "Firefox/"));
        if (ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("Chrome", After(ua, "Chrome/"));
        if (ua.Contains("MSIE ", StringComparison.OrdinalIgnoreCase) || ua.Contains("Trident/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("IE", After(ua, "MSIE ") ?? After(ua, "rv:"));
        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase) && ua.Contains("Version/", StringComparison.OrdinalIgnoreCase))
            return WithVersion("Safari", After(ua, "Version/"));
        return null;
    }

    private static string? MatchOs(string ua)
    {
        if (ua.Contains("Windows NT ", StringComparison.OrdinalIgnoreCase))
        {
            var nt = Token(After(ua, "Windows NT "));
            var name = nt switch
            {
                "10.0" => "Windows 10",
                "6.3" => "Windows 8.1",
                "6.2" => "Windows 8",
                "6.1" => "Windows 7",
                "6.0" => "Windows Vista",
                _ => null
            };
            if (name != null) return name;
        }
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase))
        {
            var ver = MajorVersion(AfterSpace(ua, "Android"));
            return ver == null ? "Android" : $"Android {ver}";
        }
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || ua.Contains("iPad", StringComparison.OrdinalIgnoreCase))
        {
            var prefix = ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "iPadOS" : "iOS";
            // 型号统一为 CPU iPhone OS 17_2 或 CPU OS 17_2，简化为取 OS 后的版本号
            var raw = After(ua, "iPhone OS ") ?? After(ua, "iPad OS ") ?? After(ua, "CPU OS ");
            var ver = Token(raw)?.Replace('_', '.');
            return ver == null ? prefix : $"{prefix} {ver}";
        }
        if (ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase))
            return "macOS";
        if (ua.Contains("CrOS", StringComparison.OrdinalIgnoreCase))
            return "ChromeOS";
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase))
            return "Linux";
        return null;
    }

    private static string? After(string text, string marker)
    {
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return index < 0 ? null : text[(index + marker.Length)..];
    }

    private static string? AfterSpace(string text, string marker)
    {
        var index = text.IndexOf(marker + " ", StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;
        return text[(index + marker.Length + 1)..];
    }

    private static string? Token(string? rest)
    {
        if (string.IsNullOrEmpty(rest)) return null;
        var end = 0;
        while (end < rest.Length && (char.IsDigit(rest[end]) || rest[end] == '.' || rest[end] == '_'))
            end++;
        return end == 0 ? null : rest[..end];
    }

    private static string? MajorVersion(string? rest)
    {
        var token = Token(rest);
        if (token == null) return null;
        var dot = token.IndexOf('.');
        return dot < 0 ? token : token[..dot];
    }

    private static string WithVersion(string name, string? rest)
    {
        var major = MajorVersion(rest);
        return major == null ? name : $"{name} {major}";
    }
}
