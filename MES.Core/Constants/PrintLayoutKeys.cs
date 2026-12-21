namespace MES.Core.Constants;

/// <summary>
/// 列表打印纸张方向（「系统-打印配置」→ 列表打印约定）。
/// 2026-12-20 新增：与统一页脚、列表最小字号/序号列一起构成打印布局配置。
/// </summary>
public static class PrintLayoutOrientations
{
    public const string Landscape = "Landscape";
    public const string Portrait = "Portrait";

    public static readonly IReadOnlyList<(string Key, string DisplayName)> All = new[]
    {
        (Landscape, "横向"),
        (Portrait, "纵向"),
    };

    public static string GetDisplayName(string? key) =>
        All.FirstOrDefault(o => string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase)).DisplayName
        ?? "横向";

    /// <summary>仅 Portrait 为纵向，其余（含空白/非法）一律横向。</summary>
    public static bool IsPortrait(string? key) =>
        string.Equals(key, Portrait, StringComparison.OrdinalIgnoreCase);

    public static bool IsValid(string? key) =>
        All.Any(o => string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>空白/非法 → Landscape，Portrait → Portrait，其余大小写归一为 Landscape。</summary>
    public static string Normalize(string? key) => IsPortrait(key) ? Portrait : Landscape;
}

/// <summary>列表打印表头字段对齐（Left / Center / Right；默认 Center）。</summary>
public static class PrintHeaderAligns
{
    public const string Left = "Left";
    public const string Center = "Center";
    public const string Right = "Right";

    public static readonly IReadOnlyList<(string Key, string DisplayName)> All = new[]
    {
        (Left, "左对齐"),
        (Center, "居中"),
        (Right, "右对齐"),
    };

    public static string GetDisplayName(string? key) =>
        All.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase)).DisplayName
        ?? "居中";

    public static bool IsValid(string? key) =>
        All.Any(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>空白/非法 → Center。</summary>
    public static string Normalize(string? key)
    {
        var match = All.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        return match.Key ?? Center;
    }
}

/// <summary>列表打印数据值对齐（Auto=数值列居中、文本列左对齐 / Left / Center / Right；默认 Auto）。</summary>
public static class PrintDataAligns
{
    public const string Auto = "Auto";
    public const string Left = "Left";
    public const string Center = "Center";
    public const string Right = "Right";

    public static readonly IReadOnlyList<(string Key, string DisplayName)> All = new[]
    {
        (Auto, "自动（数值居中、文本左对齐）"),
        (Left, "左对齐"),
        (Center, "居中"),
        (Right, "右对齐"),
    };

    public static string GetDisplayName(string? key) =>
        All.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase)).DisplayName
        ?? "自动（数值居中、文本左对齐）";

    public static bool IsValid(string? key) =>
        All.Any(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>空白/非法 → Auto。</summary>
    public static string Normalize(string? key)
    {
        var match = All.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        return match.Key ?? Auto;
    }
}

/// <summary>列表打印字体族白名单（QuestPDF 服务端字体名；默认仿宋）。</summary>
public static class PrintLayoutFonts
{
    public const string FangSong = "FangSong";
    public const string SimSun = "SimSun";
    public const string SimHei = "SimHei";
    public const string MicrosoftYaHei = "Microsoft YaHei";

    public static readonly IReadOnlyList<(string Key, string DisplayName)> All = new[]
    {
        (FangSong, "仿宋"),
        (SimSun, "宋体"),
        (SimHei, "黑体"),
        (MicrosoftYaHei, "微软雅黑"),
    };

    public static string GetDisplayName(string? key) =>
        All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase)).DisplayName
        ?? "仿宋";

    public static bool IsValid(string? key) =>
        All.Any(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>空白/非法 → FangSong。</summary>
    public static string Normalize(string? key)
    {
        var match = All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
        return match.Key ?? FangSong;
    }
}

/// <summary>打印布局默认值（DB 空值/无行时生效，与既有硬编码行为一致）。</summary>
public static class PrintLayoutDefaults
{
    public const bool FooterShowOperator = true;
    public const bool FooterShowPrintTime = true;
    public const bool FooterShowPageNumber = true;
    public const string ListPageOrientation = PrintLayoutOrientations.Landscape;
    public const int ListMinFontSize = 8;
    public const int ListMinFontSizeMin = 7;
    public const int ListMinFontSizeMax = 12;
    public const bool ListShowSequenceColumn = true;

    // 列表打印字体与样式（2026-12-20 追加，默认 = 既有硬编码）
    public const int ListTitleFontSize = 16;
    public const int ListTitleFontSizeMin = 12;
    public const int ListTitleFontSizeMax = 24;
    public const int ListHeaderFontSize = 10;
    public const int ListHeaderFontSizeMin = 7;
    public const int ListHeaderFontSizeMax = 14;
    public const int ListDataFontSize = 10;
    public const int ListDataFontSizeMin = 7;
    public const int ListDataFontSizeMax = 14;
    public const string ListHeaderAlign = PrintHeaderAligns.Center;
    public const string ListDataAlign = PrintDataAligns.Auto;
    public const string ListFontFamily = PrintLayoutFonts.FangSong;
    public const int ListPageMargin = 20;
    public const int ListPageMarginMin = 10;
    public const int ListPageMarginMax = 30;
    public const string ListNullDisplayText = "";
    public const int ListNullDisplayTextMaxLength = 10;
}
