namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 订单上下文打印配置 DTO（销售订单/技术要求「打印设置」对话框批量保存/加载用）。
/// Key 为唯一锚点（OrderPrintStyleKeys 之一），Value 为配置值字符串。
/// </summary>
public class OrderPrintSettingDto
{
    public int Id { get; set; }

    /// <summary>配置键：OrderPrintStyleKeys 之一</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>配置值（标题文案/字体族名/字号数字/列宽数字）</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>显示名（可改中文）</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>说明</summary>
    public string? Remark { get; set; }
}
