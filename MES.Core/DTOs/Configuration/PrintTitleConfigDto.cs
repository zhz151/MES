using MES.Core.Constants;

namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 打印配置（「系统-打印配置」页）：统一标题前缀 + 各细类标题覆盖。
/// 2026-12-20 新增。
/// </summary>
public class PrintTitleConfigDto
{
    /// <summary>统一标题前缀（如「神能-」，所有打印标题自动带此前缀；空 = 不加前缀）</summary>
    public string? TitlePrefix { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    // 统一页脚（标准 PDF：列表打印 + 7 个标准单据；质量证明书/销售订单/工艺流转卡页脚不动）
    /// <summary>统一页脚：显示打印人</summary>
    public bool FooterShowOperator { get; set; } = PrintLayoutDefaults.FooterShowOperator;

    /// <summary>统一页脚：显示打印时间</summary>
    public bool FooterShowPrintTime { get; set; } = PrintLayoutDefaults.FooterShowPrintTime;

    /// <summary>统一页脚：显示页码（PDF 每页「第 X 页 / 共 Y 页」；HTML 打印不做）</summary>
    public bool FooterShowPageNumber { get; set; } = PrintLayoutDefaults.FooterShowPageNumber;

    // 列表打印全局约定（仅 TablePrintHelper 的列表 PDF）
    /// <summary>列表打印纸张方向（Landscape / Portrait）</summary>
    public string ListPageOrientation { get; set; } = PrintLayoutDefaults.ListPageOrientation;

    /// <summary>列表打印最小字号（7~12 pt，自动缩字到此为止）</summary>
    public int ListMinFontSize { get; set; } = PrintLayoutDefaults.ListMinFontSize;

    /// <summary>列表打印是否打印序号列</summary>
    public bool ListShowSequenceColumn { get; set; } = PrintLayoutDefaults.ListShowSequenceColumn;

    /// <summary>列表打印标题字号（12~24 pt）</summary>
    public int ListTitleFontSize { get; set; } = PrintLayoutDefaults.ListTitleFontSize;

    /// <summary>列表打印表头字号（7~14 pt）</summary>
    public int ListHeaderFontSize { get; set; } = PrintLayoutDefaults.ListHeaderFontSize;

    /// <summary>列表打印数据字号（7~14 pt）</summary>
    public int ListDataFontSize { get; set; } = PrintLayoutDefaults.ListDataFontSize;

    /// <summary>列表打印表头对齐（Left / Center / Right）</summary>
    public string ListHeaderAlign { get; set; } = PrintLayoutDefaults.ListHeaderAlign;

    /// <summary>列表打印数据对齐（Auto / Left / Center / Right）</summary>
    public string ListDataAlign { get; set; } = PrintLayoutDefaults.ListDataAlign;

    /// <summary>列表打印字体族（FangSong / SimSun / SimHei / Microsoft YaHei）</summary>
    public string ListFontFamily { get; set; } = PrintLayoutDefaults.ListFontFamily;

    /// <summary>列表打印页边距（10~30 pt）</summary>
    public int ListPageMargin { get; set; } = PrintLayoutDefaults.ListPageMargin;

    /// <summary>列表打印空值占位符（空 = 显示空白）</summary>
    public string? ListNullDisplayText { get; set; } = PrintLayoutDefaults.ListNullDisplayText;

    /// <summary>最后更新时间</summary>
    public DateTime? UpdatedTime { get; set; }

    /// <summary>打印细类清单（注册表全量 + DB 覆盖值合并）</summary>
    public List<PrintTitleItemDto> Items { get; set; } = new();
}

/// <summary>打印标题细类项</summary>
public class PrintTitleItemDto
{
    /// <summary>细类 Key（对应 PrintTitleItems 注册表）</summary>
    public string PrintKey { get; set; } = string.Empty;

    /// <summary>打印模式大类 Key（ListPdf / DocumentPdf / ReportHtml）</summary>
    public string PrintMode { get; set; } = string.Empty;

    /// <summary>打印模式大类中文名</summary>
    public string PrintModeDisplayName { get; set; } = string.Empty;

    /// <summary>细类显示名</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>默认标题（未覆盖时生效）</summary>
    public string DefaultTitle { get; set; } = string.Empty;

    /// <summary>配置标题（留空 = 用默认标题）</summary>
    public string? Title { get; set; }
}
