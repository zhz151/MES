namespace MES.Data.Entities.Configuration;

/// <summary>
/// 订单上下文打印配置表：销售订单确认单 / 技术要求确认单的标题、字体字号、档名列宽键值对（Key 唯一），
/// 数据库全局共享（仿 CertificatePrintSetting 模式）。
/// </summary>
public class OrderPrintSetting : BaseEntity
{
    /// <summary>配置键：OrderPrintStyleKeys 之一</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>配置值（标题文案/字体族名/字号数字/列宽数字）</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>显示名（可改中文）</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>说明</summary>
    public string? Remark { get; set; }
}
