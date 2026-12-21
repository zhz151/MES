namespace MES.Data.Entities.Configuration;

/// <summary>
/// 打印标题细类覆盖（「系统-打印配置」明细表）。
/// 只存被覆盖的细类行：PrintKey 对应 PrintTitleKeys 注册表，Title 留空时保存即删行。
/// </summary>
public class PrintTitleConfig : BaseEntity
{
    /// <summary>打印细类 Key（对应 PrintTitleKeys 注册表）</summary>
    public string PrintKey { get; set; } = string.Empty;

    /// <summary>配置标题（覆盖默认标题）</summary>
    public string? Title { get; set; }
}
