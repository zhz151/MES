using MES.Core.Constants;

namespace MES.Services.Printing;

/// <summary>
/// 打印布局静态快照（「系统-打印配置」）：
/// 统一页脚（打印人/打印时间/页码开关）+ 列表打印约定（方向/最小字号/序号列/字体/字号/对齐/页边距/空值占位）。
/// 与 PrintTitleResolver 同款模式：默认快照 = PrintLayoutDefaults（行为与既有硬编码一致）。
/// </summary>
public static class PrintLayoutResolver
{
    private sealed record Snapshot(
        bool ShowOperator,
        bool ShowPrintTime,
        bool ShowPageNumber,
        bool IsPortrait,
        int MinFontSize,
        bool ShowSequenceColumn,
        int TitleFontSize,
        int HeaderFontSize,
        int DataFontSize,
        string HeaderAlign,
        string DataAlign,
        string FontFamily,
        int PageMargin,
        string NullDisplayText);

    private static volatile Snapshot _snapshot = Default();

    private static Snapshot Default() => new(
        PrintLayoutDefaults.FooterShowOperator,
        PrintLayoutDefaults.FooterShowPrintTime,
        PrintLayoutDefaults.FooterShowPageNumber,
        PrintLayoutOrientations.IsPortrait(PrintLayoutDefaults.ListPageOrientation),
        PrintLayoutDefaults.ListMinFontSize,
        PrintLayoutDefaults.ListShowSequenceColumn,
        PrintLayoutDefaults.ListTitleFontSize,
        PrintLayoutDefaults.ListHeaderFontSize,
        PrintLayoutDefaults.ListDataFontSize,
        PrintHeaderAligns.Normalize(PrintLayoutDefaults.ListHeaderAlign),
        PrintDataAligns.Normalize(PrintLayoutDefaults.ListDataAlign),
        PrintLayoutFonts.Normalize(PrintLayoutDefaults.ListFontFamily),
        PrintLayoutDefaults.ListPageMargin,
        PrintLayoutDefaults.ListNullDisplayText);

    public static bool FooterShowOperator => _snapshot.ShowOperator;
    public static bool FooterShowPrintTime => _snapshot.ShowPrintTime;
    public static bool FooterShowPageNumber => _snapshot.ShowPageNumber;
    public static bool IsPortrait => _snapshot.IsPortrait;
    public static int ListMinFontSize => _snapshot.MinFontSize;
    public static bool ListShowSequenceColumn => _snapshot.ShowSequenceColumn;
    public static int ListTitleFontSize => _snapshot.TitleFontSize;
    public static int ListHeaderFontSize => _snapshot.HeaderFontSize;
    public static int ListDataFontSize => _snapshot.DataFontSize;
    public static string ListHeaderAlign => _snapshot.HeaderAlign;
    public static string ListDataAlign => _snapshot.DataAlign;
    public static string ListFontFamily => _snapshot.FontFamily;
    public static int ListPageMargin => _snapshot.PageMargin;
    public static string ListNullDisplayText => _snapshot.NullDisplayText;

    public static void Update(
        bool showOperator,
        bool showPrintTime,
        bool showPageNumber,
        string? listPageOrientation,
        int listMinFontSize,
        bool showSequenceColumn,
        int listTitleFontSize = PrintLayoutDefaults.ListTitleFontSize,
        int listHeaderFontSize = PrintLayoutDefaults.ListHeaderFontSize,
        int listDataFontSize = PrintLayoutDefaults.ListDataFontSize,
        string? listHeaderAlign = PrintLayoutDefaults.ListHeaderAlign,
        string? listDataAlign = PrintLayoutDefaults.ListDataAlign,
        string? listFontFamily = PrintLayoutDefaults.ListFontFamily,
        int listPageMargin = PrintLayoutDefaults.ListPageMargin,
        string? listNullDisplayText = PrintLayoutDefaults.ListNullDisplayText)
    {
        _snapshot = new Snapshot(
            showOperator,
            showPrintTime,
            showPageNumber,
            PrintLayoutOrientations.IsPortrait(listPageOrientation),
            Math.Clamp(listMinFontSize, PrintLayoutDefaults.ListMinFontSizeMin, PrintLayoutDefaults.ListMinFontSizeMax),
            showSequenceColumn,
            Math.Clamp(listTitleFontSize, PrintLayoutDefaults.ListTitleFontSizeMin, PrintLayoutDefaults.ListTitleFontSizeMax),
            Math.Clamp(listHeaderFontSize, PrintLayoutDefaults.ListHeaderFontSizeMin, PrintLayoutDefaults.ListHeaderFontSizeMax),
            Math.Clamp(listDataFontSize, PrintLayoutDefaults.ListDataFontSizeMin, PrintLayoutDefaults.ListDataFontSizeMax),
            PrintHeaderAligns.Normalize(listHeaderAlign),
            PrintDataAligns.Normalize(listDataAlign),
            PrintLayoutFonts.Normalize(listFontFamily),
            Math.Clamp(listPageMargin, PrintLayoutDefaults.ListPageMarginMin, PrintLayoutDefaults.ListPageMarginMax),
            listNullDisplayText ?? PrintLayoutDefaults.ListNullDisplayText);
    }

    public static void Reset() => _snapshot = Default();
}
