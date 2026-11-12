using System.ComponentModel.DataAnnotations;

namespace MES.Data.Entities.Configuration;

/// <summary>
/// 工段定义（「结构」域，仅管理员维护）：工段主数据（显示名/顺序/启用），
/// 替代 SectionDefs 的硬编码工段集合，支持管理员页面动态配置。
/// ⚠️ 一个工段恰一行（UNIQUE(SectionKey)），无牌号前缀维度（2026-10-14 删除 PlantGradePrefix）。
/// ⚠️ 2026-11-04 标准生产天数已拆至 <see cref="SectionStandardDay"/>（「周期」域，现场可配）。
/// </summary>
public class StandardWorkDay : BaseEntity
{
    /// <summary>工段名称，对应 SectionDefs 常量</summary>
    [Required]
    [MaxLength(50)]
    public string SectionName { get; set; } = string.Empty;

    /// <summary>
    /// 稳定 Key（对应 SectionDefs 常量名，如 ColdRolling），程序识别工段用，不受改名影响。
    /// null 表示历史数据尚未回填。
    /// </summary>
    [MaxLength(50)]
    public string? SectionKey { get; set; }

    /// <summary>显示顺序（升序排列，1 排最前）</summary>
    public int DisplayOrder { get; set; }

    /// <summary>是否启用（false 表示隐藏，界面不显示该工段）</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>说明</summary>
    [MaxLength(200)]
    public string? Remark { get; set; }
}
