namespace MES.Core.Constants;

/// <summary>
/// 委外单位档案「委外工段」的哨兵取值。
/// <para>
/// 正常行 = 一个具体工段（SectionKeys 英文 key）；全工段行 = <see cref="All"/>。
/// 用单一列承载「全工段」而不是新增 bool 列，避免两列不一致，
/// 且既有 <c>(VendorName, SectionName)</c> 唯一约束天然保证「一单位最多一条全工段」。
/// 全工段单位只允许外协（不得同时是本厂车间）。
/// </para>
/// </summary>
public static class OutsourceVendorSections
{
    /// <summary>全工段哨兵值（覆盖所有工段）</summary>
    public const string All = "*";

    /// <summary>是否为全工段哨兵</summary>
    public static bool IsAll(string? sectionName)
        => string.Equals(sectionName?.Trim(), All, StringComparison.Ordinal);
}
