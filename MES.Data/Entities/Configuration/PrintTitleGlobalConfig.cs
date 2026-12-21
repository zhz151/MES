namespace MES.Data.Entities.Configuration;

/// <summary>
/// 打印标题全局配置（「系统-打印配置」单行配置）。
/// 统一前缀（如「神能-」）叠加到所有打印标题；空 = 不加前缀。
/// 另承载统一页脚（打印人/打印时间/页码）与列表打印约定（方向/最小字号/序号列），
/// 字段可空：NULL = 用 PrintLayoutDefaults 默认值（避免 EF 默认值哨兵陷阱）。
/// </summary>
public class PrintTitleGlobalConfig : BaseEntity
{
    /// <summary>统一标题前缀</summary>
    public string? TitlePrefix { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>统一页脚：显示打印人（NULL = 默认 true）</summary>
    public bool? FooterShowOperator { get; set; }

    /// <summary>统一页脚：显示打印时间（NULL = 默认 true）</summary>
    public bool? FooterShowPrintTime { get; set; }

    /// <summary>统一页脚：显示页码（NULL = 默认 true）</summary>
    public bool? FooterShowPageNumber { get; set; }

    /// <summary>列表打印：纸张方向（Landscape/Portrait，NULL = 默认横向）</summary>
    public string? ListPageOrientation { get; set; }

    /// <summary>列表打印：最小字号 pt（7~12，NULL = 默认 8）</summary>
    public int? ListMinFontSize { get; set; }

    /// <summary>列表打印：是否打印序号列（NULL = 默认 true）</summary>
    public bool? ListShowSequenceColumn { get; set; }

    /// <summary>列表打印：标题字号 pt（12~24，NULL = 默认 16）</summary>
    public int? ListTitleFontSize { get; set; }

    /// <summary>列表打印：表头字号 pt（7~14，NULL = 默认 10）</summary>
    public int? ListHeaderFontSize { get; set; }

    /// <summary>列表打印：数据字号 pt（7~14，NULL = 默认 10）</summary>
    public int? ListDataFontSize { get; set; }

    /// <summary>列表打印：表头对齐（Left/Center/Right，NULL = 默认 Center）</summary>
    public string? ListHeaderAlign { get; set; }

    /// <summary>列表打印：数据对齐（Auto/Left/Center/Right，NULL = 默认 Auto）</summary>
    public string? ListDataAlign { get; set; }

    /// <summary>列表打印：字体族（FangSong/SimSun/SimHei/Microsoft YaHei，NULL = 默认 FangSong）</summary>
    public string? ListFontFamily { get; set; }

    /// <summary>列表打印：页边距 pt（10~30，NULL = 默认 20）</summary>
    public int? ListPageMargin { get; set; }

    /// <summary>列表打印：空值占位符（空 = 显示空白，NULL = 默认空）</summary>
    public string? ListNullDisplayText { get; set; }
}
