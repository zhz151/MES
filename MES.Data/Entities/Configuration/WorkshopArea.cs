namespace MES.Data.Entities.Configuration;

/// <summary>
/// 区域车间（本厂车间/区域）—— 基础资料主数据档案。
/// 2026-12-25 自通用字典 DictValueDefinition（DictKey=WorkshopArea）迁出为独立实体表：
/// 与工位/员工同构（实体表 + 数据工具注册），消除「系统-字典」双入口。
/// 设备台账 Location、巡检在产单位、委外本厂车间下拉候选引用其 Name（文本快照，无 FK）。
/// </summary>
public class WorkshopArea : BaseEntity
{
    /// <summary>车间/区域名称（唯一）</summary>
    public string Name { get; set; } = null!;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否启用（未启用的不进入下拉候选）</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>显示顺序（新增时自动顺延，列表默认按此升序）</summary>
    public int DisplayOrder { get; set; }
}
