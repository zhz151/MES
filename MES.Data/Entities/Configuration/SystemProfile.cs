namespace MES.Data.Entities.Configuration;

/// <summary>
/// 单位信息 —— 「系统-单位信息」单表单行配置（2027-01-01 新增）。
/// 桌面/手机顶栏标题数据源：单位名称 + 系统标题（多单位复用时各单位在「系统-单位信息」页自行配置）。
/// </summary>
public class SystemProfile : BaseEntity
{
    /// <summary>单位名称（如「常州市神能金属制品有限公司」）</summary>
    public string CompanyName { get; set; } = string.Empty;

    /// <summary>系统标题（如「MES 制造系统」）</summary>
    public string SystemTitle { get; set; } = "MES 制造系统";

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
