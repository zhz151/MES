using System.Collections;
using System.Globalization;
using System.Reflection;

namespace MES.Blazor.Helpers;

/// <summary>
/// 列表页「分页汇总行」求和助手。
/// <para>
/// 口径：页脚合计 = 当前页每行「屏幕上显示的数值」逐行相加，
/// 与单元格渲染保持一致。原写法「先求和再格式化/截断」与「逐行格式化后再求和」
/// 因截断、取整的非线性会产生差异（如两行 1.9 各显示 1，页脚应 2 而非 3）。
/// </para>
/// </summary>
public static class PageSumHelper
{
    /// <summary>逐行取 (int) 向零截断值相加（与单元格 <c>((int)value)</c> 显示一致）。</summary>
    public static string SumTruncatedInt(IEnumerable items, PropertyInfo prop)
    {
        decimal sum = 0m;
        foreach (var item in items)
        {
            var val = prop.GetValue(item);
            if (val is null) continue;
            sum += (int)Convert.ToDecimal(val);
        }
        return sum.ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>逐行取 1 位小数（AwayFromZero，与 <see cref="DisplayHelper.FormatWeight1"/> 显示一致）相加。</summary>
    public static string SumRounded1(IEnumerable items, PropertyInfo prop)
    {
        decimal sum = 0m;
        foreach (var item in items)
        {
            var val = prop.GetValue(item);
            if (val is null) continue;
            sum += Math.Round(Convert.ToDecimal(val), 1, MidpointRounding.AwayFromZero);
        }
        return sum.ToString("G29", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 逐行原值精确相加（单元格本就以 G29 全精度显示时使用），
    /// 返回 decimal 供调用方用同一格式输出。
    /// </summary>
    public static decimal SumRaw(IEnumerable items, PropertyInfo prop)
    {
        decimal sum = 0m;
        foreach (var item in items)
        {
            var val = prop.GetValue(item);
            if (val is null) continue;
            sum += Convert.ToDecimal(val);
        }
        return sum;
    }
}
