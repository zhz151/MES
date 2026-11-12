using System.Net.Http;
using System.Text.Json;
using Microsoft.JSInterop;

namespace MES.Blazor;

/// <summary>
/// 前端异常提示中文化（2026-11-06）。
/// <para>
/// 页面/服务层向用户展示异常时一律经此转换，<b>禁止直接拼接 <c>ex.Message</c></b>
/// —— .NET / SQL Server 的原始消息是英文（如 <c>An error occurred while saving the entity changes.</c>），
/// 用户看不懂，无法判断哪里出问题。
/// </para>
/// <para>
/// 规则：<b>异常链上任意一层的消息已含中文，就原样返回该层消息</b>
/// （后端 <c>BusinessException</c>、服务层业务提示本来就是中文，绝不改写、不吞掉），
/// 全是英文时再按异常类型翻译为中文；完整英文原文仍打印在浏览器控制台日志里。
/// </para>
/// </summary>
public static class ErrorMessageHelper
{
    private const string Fallback = "系统处理异常，请稍后重试。";

    /// <summary>
    /// 把异常转换为可展示的中文提示。
    /// </summary>
    public static string ToChinese(Exception? ex)
    {
        if (ex is null) return "操作失败，请稍后重试。";

        var chain = Flatten(ex).ToList();

        // 业务异常 / 服务端提示 / 前端校验提示已是中文 → 原样显示（最内层优先，避免外层包装消息噪声）
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            if (ContainsChinese(chain[i].Message))
                return chain[i].Message.Trim();
        }

        if (chain.Any(e => e is UnauthorizedAccessException))
            return "登录状态已失效，请重新登录。";

        if (chain.Any(e => e is HttpRequestException))
            return "网络连接失败，请检查网络连接后重试。";

        if (chain.Any(e => e is TimeoutException or OperationCanceledException))
            return "请求超时：服务器响应时间过长，请稍后重试。";

        if (chain.Any(e => e is JsonException))
            return "返回数据格式异常，请刷新页面后重试。";

        if (chain.Any(e => e is JSException))
            return "页面操作失败，请刷新页面后重试。";

        if (chain.Any(e => e is InvalidOperationException))
            return "当前操作状态不正确，请刷新页面后重试。";

        return Fallback;
    }

    private static IEnumerable<Exception> Flatten(Exception ex)
    {
        var current = ex;
        var guard = 0;
        while (current != null && guard++ < 16)
        {
            yield return current;
            current = current.InnerException;
        }
    }

    private static bool ContainsChinese(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        foreach (var c in message)
        {
            if (c >= '\u4e00' && c <= '\u9fff') return true;
        }
        return false;
    }
}
