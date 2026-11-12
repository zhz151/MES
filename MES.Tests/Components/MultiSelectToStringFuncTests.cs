using System.Runtime.CompilerServices;
using FluentAssertions;

namespace MES.Tests;

/// <summary>
/// 防回归：MudBlazor 6.19 多选下拉（<c>MultiSelection="true"</c>）的**闭合框文字**取自
/// <c>string.Join(", ", SelectedValues.Select(Converter.Set))</c>，而 <c>Converter</c> 由
/// <c>ToStringFunc</c> 决定（未设时回落到 <c>T.ToString()</c> → 直接输出英文 Key/枚举名）；
/// 展开的选项列表用的却是 <c>MudSelectItem</c> 的子内容（中文）。
/// 于是「选项列表中文、选完闭合框英文」静默出现 —— 且**单选框不受影响**（它显示选中项的子内容），
/// 所以只对照单选补 ToStringFunc 是看不出差别的，极易漏改。
///
/// 2026-09-27 事故即此：生产模式定义「默认工段（多选）」、员工管理 4 个多选、冷轧机台组「组内生产模式」
/// 共 6 处缺 ToStringFunc → 闭合框显示 <c>Straighten, EndCutting, Pickle...</c>
/// （真库 ProcessDefinitions.DefaultSections 存的就是英文 Key）。
/// 更早的同类修复：选项值本身即中文文本时无需 ToStringFunc，故本例只覆盖存英文 Key 的多选。
/// </summary>
public class MultiSelectToStringFuncTests
{
    /// <summary>仓库根目录：由本测试源文件位置（MES.Tests/Components/）上溯两级得到，与运行目录无关。</summary>
    private static string RepoRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    [Fact]
    public void 所有多选下拉必须显式设置中文出口()
    {
        var root = Path.Combine(RepoRoot(), "MES.Blazor");
        Directory.Exists(root).Should().BeTrue($"找不到 MES.Blazor 目录：{root}");

        var offenses = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.razor", SearchOption.AllDirectories)
                     .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                              && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            foreach (var (start, tag) in OpeningTags(text, "<MudSelect"))
            {
                if (!tag.Contains("MultiSelection=\"true\"", StringComparison.Ordinal)) continue;
                if (tag.Contains("ToStringFunc", StringComparison.Ordinal)) continue;
                if (tag.Contains("MultiSelectionTextFunc", StringComparison.Ordinal)) continue;

                var line = text[..start].Count(c => c == '\n') + 1;
                offenses.Add($"{Path.GetRelativePath(root, file)}:{line}");
            }
        }

        offenses.Should().BeEmpty(
            "以下多选下拉缺 ToStringFunc/MultiSelectionTextFunc：闭合框会显示英文 Key/枚举名（选项列表却是中文）。"
            + "按字段类型补出口即可 —— 工段 SectionDisplayHelper.GetSectionNameText / "
            + "生产模式 ProcessDisplayHelper.GetProcessNameText / 字典与枚举 DisplayHelper.GetXxxText / "
            + "选项列表自建时复用同一映射方法：\n" + string.Join("\n", offenses));
    }

    /// <summary>
    /// 提取全部以 <paramref name="prefix"/> 开头的标签文本（自 '&lt;' 起至配对的 '&gt;' 止）；
    /// '&gt;' 落在属性值内部（如 <c>ToStringFunc="@((string v) =&gt; ...)"</c>）时不计入结束符。
    /// </summary>
    private static IEnumerable<(int Start, string Tag)> OpeningTags(string text, string prefix)
    {
        var i = 0;
        while ((i = text.IndexOf(prefix, i, StringComparison.Ordinal)) >= 0)
        {
            var after = i + prefix.Length;
            // 排除 <MudSelectItem ...> 这类同前缀标签
            if (after < text.Length && text[after] is not (' ' or '\t' or '\r' or '\n' or '>'))
            {
                i = after;
                continue;
            }

            var inQuote = false;
            var j = after;
            for (; j < text.Length; j++)
            {
                var c = text[j];
                if (c == '"') inQuote = !inQuote;
                else if (c == '>' && !inQuote) break;
            }

            yield return (i, text[i..Math.Min(j + 1, text.Length)]);
            i = j + 1;
        }
    }
}
