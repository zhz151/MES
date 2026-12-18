// 文件路径: MES.Blazor/Helpers/OrderOverviewFormatter.cs
using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using MES.Core.DTOs.Order;
using MES.Core.Helpers;

namespace MES.Blazor.Helpers;

/// <summary>
/// 业务总况（订单接单·出库及现库存 + 当前负荷 + 订单交期预估两小表）单元格格式化。
/// 金额口径：订单项次总价折算（结算分治），元，显示换算万元。
/// 无小数整值展示：单/吨/万 全部四舍五入取整，0 值侧显示 0；三者皆 0 显示「-」。
/// 颜色区分（内联样式保证打印 getTableHtml 与屏幕一致）：单=蓝 / 吨=绿 / 万=橙。
/// 金额成分可按需整体隐藏（2026-09-16：业务总况两卡 + 三张往来数据卡各自独立开关，默认隐藏；
/// 同源的三个列表页——客户管理 / 供应商管理 / 委外单位档案——亦各带独立开关、默认隐藏，
/// 故 `RenderTradeMarkup` / `RenderTradeText` 均以 showAmount = true 为默认值，供不关心开关的调用方零改动沿用）。
/// 报表-业务总况 与 订单列表页 同款小表共用本类，防两处观感漂移。
/// </summary>
public static class OrderOverviewFormatter
{
    private const string CountColor = "#1565C0";   // 蓝：单数
    private const string WeightColor = "#2E7D32";  // 绿：重量吨
    private const string AmountColor = "#E65100";  // 橙：金额万元

    /// <summary>主表格：z单/x吨[/y万]（重量 kg → 吨取整，金额元 → 万元取整，单数为整数计数）。</summary>
    /// <param name="count">单数</param>
    /// <param name="weightKg">重量（kg）</param>
    /// <param name="amountYuan">金额（元）</param>
    /// <param name="showAmount">是否显示金额成分（false = 只显 单/吨，默认 true 保持既有调用方行为）</param>
    public static MarkupString RenderInOutCell(int count, decimal weightKg, decimal amountYuan, bool showAmount = true)
    {
        if (count <= 0 && weightKg == 0m && amountYuan == 0m)
            return new MarkupString("-");
        return showAmount
            ? Build(CountToken(count), WeightToken(weightKg / 1000m), AmountToken(amountYuan))
            : Build(CountToken(count), WeightToken(weightKg / 1000m));
    }

    /// <summary>
    /// 工单级单元格：（x工单）/y吨[/z万]（全角圆括号，便于与订单级 z单/x吨 区分；重量 kg → 吨取整，金额元 → 万元取整）。
    /// 2026-12-19：卡A「出库量」「成品库存(工单完工)」「成品库存(工单未完工)」改工单级口径后使用；全零仍显示「-」。
    /// </summary>
    /// <param name="count">工单数</param>
    /// <param name="weightKg">重量（kg）</param>
    /// <param name="amountYuan">金额（元）</param>
    /// <param name="showAmount">是否显示金额成分</param>
    public static MarkupString RenderInOutWorkOrderCell(int count, decimal weightKg, decimal amountYuan, bool showAmount = true)
    {
        if (count <= 0 && weightKg == 0m && amountYuan == 0m)
            return new MarkupString("-");
        return showAmount
            ? Build(WorkOrderCountToken(count), WeightToken(weightKg / 1000m), AmountToken(amountYuan))
            : Build(WorkOrderCountToken(count), WeightToken(weightKg / 1000m));
    }

    /// <summary>交期预估两小表格：z单/x吨[/y万]（Weight 已是吨、Amount 为元）。</summary>
    /// <param name="count">单数</param>
    /// <param name="weightTons">重量（吨）</param>
    /// <param name="amountYuan">金额（元）</param>
    /// <param name="showAmount">是否显示金额成分（false = 只显 单/吨，默认 true 保持既有调用方行为）</param>
    public static MarkupString RenderEstimateCell(int count, decimal weightTons, decimal amountYuan, bool showAmount = true)
    {
        if (count <= 0 && weightTons == 0m && amountYuan == 0m)
            return new MarkupString("-");
        return showAmount
            ? Build(CountToken(count), WeightToken(weightTons), AmountToken(amountYuan))
            : Build(CountToken(count), WeightToken(weightTons));
    }

    // ========== 往来统计格（客户/供应商/委外 列表页 ② 列 + 报表「往来数据」卡共用） ==========
    // 语义：0 成分省略；全 0 显「—」；单/吨/万 四舍五入取整（Math.Round AwayFromZero）；
    // 单=蓝 / 吨=绿 / 万=橙（与 ⑤ 色板一致，保证屏幕与 DOM 打印同观感）。
    // weightKg 为 kg、amountYuan 为元；withCount=false 时忽略 count（无单数成分列，如 到货/待收/回收）。

    /// <summary>往来统计格富文本（z单/x吨[/y万] 三色，吨/万取整，0 成分省略，全 0 显「—」）。</summary>
    /// <param name="count">单数</param>
    /// <param name="weightKg">重量（kg）</param>
    /// <param name="amountYuan">金额（元）</param>
    /// <param name="withCount">是否显示单数成分</param>
    /// <param name="showAmount">是否显示金额成分（false = 只显 单/吨；默认 true 保持源列表页既有行为）</param>
    public static MarkupString RenderTradeMarkup(int count, decimal weightKg, decimal amountYuan, bool withCount = true, bool showAmount = true)
    {
        var tokens = new List<string>();
        if (withCount && count > 0) tokens.Add(CountToken(count));
        if (weightKg > 0) tokens.Add(WeightToken(weightKg / 1000m));
        if (showAmount && amountYuan > 0) tokens.Add(AmountToken(amountYuan));
        return tokens.Count > 0 ? Build(tokens.ToArray()) : new MarkupString("—");
    }

    /// <summary>往来统计格纯文本（同 RenderTradeMarkup 数值口径，供 tooltip/合计/打印文本）。</summary>
    /// <param name="count">单数</param>
    /// <param name="weightKg">重量（kg）</param>
    /// <param name="amountYuan">金额（元）</param>
    /// <param name="withCount">是否显示单数成分</param>
    /// <param name="showAmount">是否显示金额成分（false = 只显 单/吨；默认 true 保持既有调用方行为）</param>
    public static string RenderTradeText(int count, decimal weightKg, decimal amountYuan, bool withCount = true, bool showAmount = true)
    {
        var parts = new List<string>();
        if (withCount && count > 0) parts.Add($"{count}单");
        if (weightKg > 0) parts.Add($"{Whole(weightKg / 1000m)}吨");
        if (showAmount && amountYuan > 0) parts.Add($"{Whole(amountYuan / 10000m)}万");
        return parts.Count > 0 ? string.Join("/", parts) : "—";
    }

    /// <summary>
    /// 往来统计列表「页脚合计」纯文本：口径 = 当前页每行「屏幕上显示的数值」逐行相加。
    /// 吨/万先按单行取整再求和（与单元格 <see cref="RenderTradeText"/> 的 Whole 口径一致），
    /// 避免「先求和再取整」与逐行取整的差异。
    /// </summary>
    /// <param name="items">当前页数据行</param>
    /// <param name="countProp">单数属性（可为空，表示该列无单数成分）</param>
    /// <param name="weightProp">重量(kg)属性（可为空）</param>
    /// <param name="amountProp">金额(元)属性（可为空）</param>
    /// <param name="withCount">是否显示单数成分</param>
    /// <param name="showAmount">是否显示金额成分</param>
    public static string RenderTradeSumText(
        IEnumerable items,
        PropertyInfo? countProp,
        PropertyInfo? weightProp,
        PropertyInfo? amountProp,
        bool withCount = true,
        bool showAmount = true)
    {
        int count = 0;
        decimal tons = 0m, wan = 0m;
        bool hasWeight = false, hasAmount = false;
        foreach (var item in items)
        {
            if (withCount && countProp != null)
            {
                var cv = countProp.GetValue(item);
                if (cv != null) count += Convert.ToInt32(cv);
            }
            if (weightProp != null)
            {
                var wv = weightProp.GetValue(item);
                var w = wv == null ? 0m : Convert.ToDecimal(wv);
                if (w > 0) { hasWeight = true; tons += Math.Round(w / 1000m, 0, MidpointRounding.AwayFromZero); }
            }
            if (showAmount && amountProp != null)
            {
                var av = amountProp.GetValue(item);
                var a = av == null ? 0m : Convert.ToDecimal(av);
                if (a > 0) { hasAmount = true; wan += Math.Round(a / 10000m, 0, MidpointRounding.AwayFromZero); }
            }
        }

        var parts = new List<string>();
        if (withCount && count > 0) parts.Add($"{count}单");
        if (hasWeight) parts.Add($"{tons}吨");
        if (showAmount && hasAmount) parts.Add($"{wan}万");
        return parts.Count > 0 ? string.Join("/", parts) : "—";
    }

    /// <summary>
    /// 报表「客户往来数据」卡关键字匹配：按空白（含全角空格/制表符）拆多关键词 AND，
    /// 每个关键词须命中 业务员 / 业务类型显示名（销售/加工）/ 客户简称 任一字段（忽略大小写）。
    /// 关键字为空/全空白时恒 true（不过滤）。
    /// </summary>
    public static bool MatchesCustomerTradeKeyword(CustomerProfileDto row, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var kws = keyword.Split([' ', '\u3000', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (kws.Length == 0) return true;
        var businessTypeText = EnumHelper.GetDisplayName(row.BusinessType);
        return kws.All(kw =>
            row.Salesman.Contains(kw, StringComparison.OrdinalIgnoreCase)
            || businessTypeText.Contains(kw, StringComparison.OrdinalIgnoreCase)
            || row.CustomerShortName.Contains(kw, StringComparison.OrdinalIgnoreCase));
    }

    private static MarkupString Build(params string[] tokens)
    {
        var html = string.Join("<span style=\"color:#9e9e9e;\">/</span>", tokens.Where(t => !string.IsNullOrEmpty(t)));
        return new MarkupString(html);
    }

    private static string CountToken(int count)
        => Span($"{count}单", CountColor);

    private static string WorkOrderCountToken(int count)
        => Span($"（{count}工单）", CountColor);

    private static string WeightToken(decimal tons)
        => Span($"{Whole(tons)}吨", WeightColor);

    private static string AmountToken(decimal yuan)
        => Span($"{Whole(yuan / 10000m)}万", AmountColor);

    private static string Whole(decimal value)
        => Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString();

    private static string Span(string text, string color)
        => $"<span style=\"color:{color};font-weight:600;\">{text}</span>";
}
