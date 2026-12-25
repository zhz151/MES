namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 区域车间（本厂车间/区域）条目。
/// 2026-12-25 起底层为实体表 WorkshopArea（原字典 DictKey=WorkshopArea 已迁出并删除）。
/// </summary>
public class WorkshopAreaDto
{
    public int Id { get; set; }

    /// <summary>车间/区域名称（唯一）</summary>
    public string Name { get; set; } = null!;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否启用（未启用的不进入下拉候选）</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>显示顺序（新增时自动顺延，列表默认按此升序）</summary>
    public int DisplayOrder { get; set; }
}
