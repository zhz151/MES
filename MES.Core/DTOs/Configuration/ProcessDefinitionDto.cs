namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 生产模式定义 DTO（配置页内联编辑用）
/// </summary>
public class ProcessDefinitionDto
{
    public int Id { get; set; }
    public string ProcessKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsColdRoll { get; set; }
    public bool IsColdDraw { get; set; }

    /// <summary>主工段（SectionKey）：批次未到达此工段即为该生产模式待产</summary>
    public string MainSection { get; set; } = string.Empty;

    /// <summary>默认工段（SectionKey 列表，计划页新增该生产模式行自动填充；null 表示无默认）</summary>
    public List<string>? DefaultSections { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 启用生产模式信息：展示层动态化用（下拉选项/名称/顺序运行时从参数表加载）
/// </summary>
public class ProcessInfoDto
{
    /// <summary>稳定 Key（对应 ProcessKeys 常量名），程序识别/存储用</summary>
    public string ProcessKey { get; set; } = string.Empty;

    /// <summary>显示名称（管理员可改名，界面显示此值）</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>显示顺序（升序，1 排最前）</summary>
    public int DisplayOrder { get; set; }

    /// <summary>是否启用</summary>
    public bool IsEnabled { get; set; }

    /// <summary>是否冷轧系列（含三辊冷轧）</summary>
    public bool IsColdRoll { get; set; }

    /// <summary>是否冷拔生产模式</summary>
    public bool IsColdDraw { get; set; }

    /// <summary>主工段（SectionKey）：批次未到达此工段即为该生产模式待产</summary>
    public string MainSection { get; set; } = string.Empty;

    /// <summary>默认工段（SectionKey 列表，计划页新增该生产模式行自动填充；null 表示无默认）</summary>
    public List<string>? DefaultSections { get; set; }
}
