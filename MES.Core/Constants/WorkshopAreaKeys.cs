namespace MES.Core.Constants;

/// <summary>
/// 区域车间（本厂车间/区域）字典键。
/// 存储复用通用字典表 DictValueDefinition：Value = 内部英文键（新建时自动生成 WAxxx），
/// DisplayName = 车间/区域名称（中文，业务唯一），Remark = 备注。
/// ⚠️ 有意不加入 <see cref="DictValueDefaults.DictKeys"/> / <see cref="DictValueDefaults.All"/>：
/// 该配置由「基础资料 → 区域车间」专用页维护，避免系统-字典页出现第二个入口，
/// 也避免删除后经内置兜底映射复活。
/// </summary>
public static class WorkshopAreaKeys
{
    /// <summary>字典键</summary>
    public const string DictKey = "WorkshopArea";

    /// <summary>
    /// 初始种子（与委外单位档案中的本厂车间同名 + 3 个存量巡检/设备台账车间值）。
    /// 仅作为迁移与排查参照，运行期一律以数据库行为准。
    /// </summary>
    public static readonly IReadOnlyList<string> SeedNames = new[]
    {
        "一厂", "三厂", "四厂", "五厂",
        "12#车间", "2号车间", "3#车间"
    };
}
