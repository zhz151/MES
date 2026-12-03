namespace MES.Core.Constants;

/// <summary>
/// 工段归属分类（真源 = 「结构-工段」配置表 <c>StandardWorkDays.Remark</c> 备注栏，2026-11-06）。
/// 备注首字符为该行的分类序号，共 5 类：
/// <c>1生产 / 2生产备用 / 3检验 / 4检验备用 / 5包装入库</c>。
/// <para>
/// 用途仅限「录入入口下拉归属」：生产记录只列 1、2 类，检验记录只列 3、4 类；
/// 包装入库（5 类）不属于任何生产录入入口。
/// </para>
/// <para>
/// ⚠️ 本类不可替代 <see cref="InspectionItemDefs"/>：后者是「路线检验点」的程序契约
/// （8 项，决定工艺卡列、批次格子、成检看板等）；本类只决定下拉显示归属。
/// 备注为空或无法识别时按 <see cref="SectionKeys"/> 兜底，保证任一工段都有归属。
/// </para>
/// </summary>
public static class SectionCategoryHelper
{
    public const string Production = "1生产";
    public const string ProductionSpare = "2生产备用";
    public const string Inspection = "3检验";
    public const string InspectionSpare = "4检验备用";
    public const string PackingWarehouse = "5包装入库";

    /// <summary>解析备注所属分类；无法识别时返回 null。</summary>
    public static string? GetCategory(string? remark)
    {
        if (string.IsNullOrWhiteSpace(remark)) return null;
        var text = remark.Trim();

        // 首选：首字符分类序号（配置表约定写法，如 "1生产"）
        switch (text[0])
        {
            case '1': return Production;
            case '2': return ProductionSpare;
            case '3': return Inspection;
            case '4': return InspectionSpare;
            case '5': return PackingWarehouse;
        }

        // 兜底：按关键字识别（备注被改成纯文字时仍可用）
        if (text.Contains("检验", StringComparison.Ordinal))
            return text.Contains("备用", StringComparison.Ordinal) ? InspectionSpare : Inspection;
        if (text.Contains("包装", StringComparison.Ordinal) || text.Contains("入库", StringComparison.Ordinal))
            return PackingWarehouse;
        if (text.Contains("生产", StringComparison.Ordinal))
            return text.Contains("备用", StringComparison.Ordinal) ? ProductionSpare : Production;
        return null;
    }

    /// <summary>是否属于「生产」类（1 生产 / 2 生产备用）—— 生产记录下拉的准入条件。</summary>
    public static bool IsProductionSection(string? sectionKey, string? remark)
    {
        var category = GetCategory(remark);
        if (category != null)
            return category == Production || category == ProductionSpare;
        return !IsInspectionKey(sectionKey) && !IsPackingWarehouseKey(sectionKey);
    }

    /// <summary>是否属于「检验」类（3 检验 / 4 检验备用）—— 检验记录下拉的准入条件。</summary>
    public static bool IsInspectionSection(string? sectionKey, string? remark)
    {
        var category = GetCategory(remark);
        if (category != null)
            return category == Inspection || category == InspectionSpare;
        return IsInspectionKey(sectionKey);
    }

    /// <summary>检验类 Key 兜底：8 个路线检验项 + 2 个检验备用槽位。</summary>
    private static bool IsInspectionKey(string? sectionKey)
        => InspectionItemDefs.IsInspectionItemField(sectionKey)
           || IsKey(sectionKey, SectionKeys.InspectionSpare1)
           || IsKey(sectionKey, SectionKeys.InspectionSpare2);

    /// <summary>包装入库类 Key 兜底。</summary>
    private static bool IsPackingWarehouseKey(string? sectionKey)
        => IsKey(sectionKey, SectionKeys.Packing) || IsKey(sectionKey, SectionKeys.Warehouse);

    private static bool IsKey(string? sectionKey, string expected)
        => string.Equals(sectionKey, expected, StringComparison.OrdinalIgnoreCase);
}
