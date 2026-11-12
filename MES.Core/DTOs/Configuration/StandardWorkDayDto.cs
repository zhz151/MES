namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 工段定义 DTO（「结构-工段」，1 工段 1 行）。
/// ⚠️ 2026-11-04 标准天数已拆至「周期-工段天数」（<see cref="SectionStandardDayDto"/>）。
/// </summary>
public class StandardWorkDayDto
{
    public int Id { get; set; }
    public string SectionName { get; set; } = string.Empty;
    public string? SectionKey { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string? Remark { get; set; }
}

/// <summary>
/// 启用工段信息：展示层动态化用（列显隐/名称/顺序运行时从参数表加载）
/// </summary>
public class SectionInfoDto
{
    /// <summary>稳定 Key（对应 SectionDefs 常量名 / ProcessGroup 属性名），程序识别用</summary>
    public string SectionKey { get; set; } = string.Empty;

    /// <summary>显示名称（管理员可改名，界面显示此值）</summary>
    public string SectionName { get; set; } = string.Empty;

    /// <summary>显示顺序（升序，1 排最前）</summary>
    public int DisplayOrder { get; set; }

    /// <summary>是否启用</summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// 备注（「结构-工段」备注栏）：首字符为归属分类序号
    /// 1生产 / 2生产备用 / 3检验 / 4检验备用 / 5包装入库。
    /// 录入入口据此决定下拉归属（生产记录只列 1/2，检验记录只列 3/4）。
    /// </summary>
    public string? Remark { get; set; }
}
