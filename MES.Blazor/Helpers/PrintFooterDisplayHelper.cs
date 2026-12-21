using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「系统-打印配置」前端页脚辅助：统一页脚文案（打印人 + 打印时间，不做页码）。
/// 与后端 <c>MES.Services.Printing.PrintFooterHelper.BuildLeftText</c> 同口径：
/// 按开关拼「打印人：…」「打印时间：yyyy-MM-dd HH:mm」，全角空格「　」连接。
/// 由 <see cref="DisplayMapPreloader"/> 启动时填充、打印配置页保存后刷新；
/// 前端 HTML 打印页脚在渲染时调用 <see cref="BuildText"/> 输出。
/// </summary>
public static class PrintFooterDisplayHelper
{
    private static bool _showOperator = true;
    private static bool _showPrintTime = true;
    private static string _operatorName = "system";

    /// <summary>当前登录人（JWT 解析）</summary>
    public static string OperatorName => _operatorName;

    /// <summary>是否显示打印人</summary>
    public static bool ShowOperator => _showOperator;

    /// <summary>是否显示打印时间</summary>
    public static bool ShowPrintTime => _showPrintTime;

    /// <summary>从配置 DTO 填充（dto 为 null 时回落默认：两个开关均开）；operatorName 非空才覆盖当前登录人</summary>
    public static void ApplyConfig(PrintTitleConfigDto? dto, string? operatorName = null)
    {
        if (dto == null)
        {
            _showOperator = true;
            _showPrintTime = true;
        }
        else
        {
            _showOperator = dto.FooterShowOperator;
            _showPrintTime = dto.FooterShowPrintTime;
        }
        if (!string.IsNullOrWhiteSpace(operatorName))
            _operatorName = operatorName.Trim();
    }

    /// <summary>设置当前登录人（DisplayMapPreloader 用）</summary>
    public static void SetOperator(string? operatorName)
    {
        if (!string.IsNullOrWhiteSpace(operatorName))
            _operatorName = operatorName.Trim();
    }

    /// <summary>按开关拼页脚文案（两个开关均关时返回空串）</summary>
    public static string BuildText(DateTime printTime)
    {
        var parts = new List<string>();
        if (_showOperator) parts.Add($"打印人：{_operatorName}");
        if (_showPrintTime) parts.Add($"打印时间：{printTime:yyyy-MM-dd HH:mm}");
        return string.Join("　", parts);
    }

    public static void Reset()
    {
        _showOperator = true;
        _showPrintTime = true;
        _operatorName = "system";
    }
}
