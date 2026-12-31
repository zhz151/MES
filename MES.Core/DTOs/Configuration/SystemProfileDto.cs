namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 单位信息（「系统-单位信息」页，单行配置）。
/// 顶栏标题数据源：单位名称 + 系统标题。
/// </summary>
public class SystemProfileDto
{
    /// <summary>系统标题缺省值（未配置/留空时回落）</summary>
    public const string DefaultTitle = "MES 制造系统";

    public int Id { get; set; }

    /// <summary>单位名称（如「常州市神能金属制品有限公司」）</summary>
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>系统标题（如「MES 制造系统」）</summary>
    public string SystemTitle { get; set; } = DefaultTitle;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    public DateTime? UpdatedTime { get; set; }
}
