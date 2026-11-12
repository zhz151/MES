namespace MES.Core.Constants;

/// <summary>
/// 记录「数据来源」取值常量（扫码登记 / 手工登记）。
/// <para>
/// 数据库中存英文 Key，界面通过 <c>StringEnumDisplayHelper.GetDataSourceText</c> 显示中文。
/// </para>
/// </summary>
public static class DataSourceKeys
{
    /// <summary>扫码登记</summary>
    public const string Scan = "SCAN";

    /// <summary>手工登记</summary>
    public const string Manual = "MANUAL";

    /// <summary>来源归一化：空值按手工登记处理，其余去首尾空格并转大写。</summary>
    public static string Normalize(string? value)
        => string.IsNullOrWhiteSpace(value) ? Manual : value.Trim().ToUpperInvariant();
}
