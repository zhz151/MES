namespace MES.Data.Entities.Configuration;

/// <summary>
/// 工段标准天数 —— 「周期」域参数表（现场可按实际产能状况配置）。
/// 2026-11-04 自 <see cref="StandardWorkDay"/> 拆出：工段主数据（显示名/顺序/启用）属「结构」域、
/// 由管理员维护；标准天数是工量（工艺周期）累加基准，属现场可调参数。
/// 按 <see cref="SectionKey"/> 与工段一对一；工段停用后天数保留不删（槽位复用时沿用）。
/// </summary>
public class SectionStandardDay : BaseEntity
{
    /// <summary>工段稳定 Key（对应 StandardWorkDay.SectionKey，唯一）</summary>
    public string SectionKey { get; set; } = "";

    /// <summary>标准生产天数（工量/工艺周期累加基准）</summary>
    public double StandardDays { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
