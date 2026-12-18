using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Core.DTOs.Order;
using MES.Core.Enums;

namespace MES.Tests.Components;

/// <summary>
/// 往来统计格（客户/供应商/委外 列表页 ② 列 + 报表「往来数据」卡）共用格式化纯函数测试：
/// z单/x吨/y万 三色取整、0 成分省略、全 0 显「—」、withCount=false 忽略单数成分。
/// ⚠️ 语义与 CustomerService/SupplierService/OutsourceVendorService 统计回填字段口径互锁。
/// </summary>
public class OrderOverviewFormatterTests
{
    // ========== 纯文本（RenderTradeText：tooltip/合计/打印同源口径） ==========

    [Fact]
    public void RenderTradeText_全成分_中文组合取整()
    {
        // count=2、weightKg=1500(1.5吨→2)、amountYuan=25000(2.5万→3)，均 AwayFromZero 取整
        OrderOverviewFormatter.RenderTradeText(2, 1500m, 25000m).Should().Be("2单/2吨/3万");
    }

    [Fact]
    public void RenderTradeText_整吨整万_直接呈现()
    {
        OrderOverviewFormatter.RenderTradeText(1, 1000m, 10000m).Should().Be("1单/1吨/1万");
    }

    [Fact]
    public void RenderTradeText_仅单数_省略吨万()
    {
        OrderOverviewFormatter.RenderTradeText(7, 0m, 0m).Should().Be("7单");
    }

    [Fact]
    public void RenderTradeText_仅重量_省略单万()
    {
        // withCount=false（无单数成分列）且金额为 0：仅保留吨
        OrderOverviewFormatter.RenderTradeText(0, 1234m, 0m, false).Should().Be("1吨");
    }

    [Fact]
    public void RenderTradeText_仅金额_省略单吨()
    {
        // withCount=false 且重量 0：仅保留万
        OrderOverviewFormatter.RenderTradeText(0, 0m, 30000m, false).Should().Be("3万");
    }

    [Fact]
    public void RenderTradeText_全零_显示破折号()
    {
        OrderOverviewFormatter.RenderTradeText(0, 0m, 0m).Should().Be("—");
        OrderOverviewFormatter.RenderTradeText(0, 0m, 0m, false).Should().Be("—");
    }

    [Fact]
    public void RenderTradeText_隐藏金额_只出单吨()
    {
        // 源列表页开关关闭时：单数/吨照出，金额成分整体消失（tooltip 与打印文本同步跟随）
        OrderOverviewFormatter.RenderTradeText(115, 606000m, 16450000m, true, false).Should().Be("115单/606吨");
    }

    [Fact]
    public void RenderTradeText_隐藏金额且仅金额列_显示破折号()
    {
        // 仅金额有值的列（如 仅万），隐藏金额后无任何成分 → 「—」
        OrderOverviewFormatter.RenderTradeText(0, 0m, 30000m, false, false).Should().Be("—");
    }

    [Fact]
    public void RenderTradeText_默认显示金额_既有调用方行为不变()
    {
        OrderOverviewFormatter.RenderTradeText(2, 1500m, 25000m).Should().Be("2单/2吨/3万");
    }

    // ========== 业务总况主表格（RenderInOutCell：z单/x吨/y万，单数=整数计数） ==========

    [Fact]
    public void RenderInOutCell_三成分_单为整数_吨万取整()
    {
        // count=3、weightKg=1500(1.5吨→2)、amountYuan=25000(2.5万→3)
        var m = OrderOverviewFormatter.RenderInOutCell(3, 1500m, 25000m).Value;
        m.Should().Contain("3单").And.Contain("2吨").And.Contain("3万");
        m.Should().Contain("#1565C0").And.Contain("#2E7D32").And.Contain("#E65100");
        m.Should().Contain("<span style=\"color:#9e9e9e;\">/</span>");
    }

    [Fact]
    public void RenderInOutCell_三成分全零_显示破折号()
    {
        OrderOverviewFormatter.RenderInOutCell(0, 0m, 0m).Value.Should().Be("-");
    }

    [Fact]
    public void RenderInOutCell_有重量无单数_仍出三成分()
    {
        // 出库批次未挂销售订单号场景：只计重量不计单 → 「0单/x吨/y万」
        var m = OrderOverviewFormatter.RenderInOutCell(0, 5000m, 0m).Value;
        m.Should().Contain("0单").And.Contain("5吨").And.Contain("0万");
    }

    [Fact]
    public void RenderInOutCell_隐藏金额_只出单吨_无金额色与万()
    {
        // 业务总况两卡「显示金额」开关关闭（默认态）→ 单元格收敛为 z单/x吨
        var m = OrderOverviewFormatter.RenderInOutCell(115, 606000m, 16450000m, false).Value;
        m.Should().Contain("115单").And.Contain("606吨");
        m.Should().NotContain("万");
        m.Should().NotContain("#E65100");
    }

    [Fact]
    public void RenderInOutCell_隐藏金额且全零_仍显示破折号()
    {
        OrderOverviewFormatter.RenderInOutCell(0, 0m, 0m, false).Value.Should().Be("-");
    }

    [Fact]
    public void RenderEstimateCell_隐藏金额_只出单吨_无金额色与万()
    {
        // 交期预估两小表 Weight 已是吨、Amount 为元
        var m = OrderOverviewFormatter.RenderEstimateCell(3, 12m, 25000m, false).Value;
        m.Should().Contain("3单").And.Contain("12吨");
        m.Should().NotContain("万");
        m.Should().NotContain("#E65100");
    }

    // ========== 业务总况主表格工单级口径（RenderInOutWorkOrderCell：（x工单）/y吨[/z万]） ==========

    [Fact]
    public void RenderInOutWorkOrderCell_三成分_工单为全角括号_吨万取整()
    {
        // count=3、weightKg=1500(1.5吨→2)、amountYuan=25000(2.5万→3)
        var m = OrderOverviewFormatter.RenderInOutWorkOrderCell(3, 1500m, 25000m).Value;
        m.Should().Contain("（3工单）").And.Contain("2吨").And.Contain("3万");
        m.Should().Contain("#1565C0").And.Contain("#2E7D32").And.Contain("#E65100");
        m.Should().Contain("<span style=\"color:#9e9e9e;\">/</span>");
    }

    [Fact]
    public void RenderInOutWorkOrderCell_三成分全零_显示破折号()
    {
        OrderOverviewFormatter.RenderInOutWorkOrderCell(0, 0m, 0m).Value.Should().Be("-");
    }

    [Fact]
    public void RenderInOutWorkOrderCell_有重量无工单_仍出三成分()
    {
        // 工单数为 0 但重量有值：保留（0工单）/x吨/y万
        var m = OrderOverviewFormatter.RenderInOutWorkOrderCell(0, 5000m, 0m).Value;
        m.Should().Contain("（0工单）").And.Contain("5吨").And.Contain("0万");
    }

    [Fact]
    public void RenderInOutWorkOrderCell_隐藏金额_只出工单吨_无金额色与万()
    {
        // 业务总况两卡「显示金额」开关关闭（默认态）→ 单元格收敛为（x工单）/y吨
        var m = OrderOverviewFormatter.RenderInOutWorkOrderCell(115, 606000m, 16450000m, false).Value;
        m.Should().Contain("（115工单）").And.Contain("606吨");
        m.Should().NotContain("万");
        m.Should().NotContain("#E65100");
    }

    [Fact]
    public void RenderInOutWorkOrderCell_隐藏金额且全零_仍显示破折号()
    {
        OrderOverviewFormatter.RenderInOutWorkOrderCell(0, 0m, 0m, false).Value.Should().Be("-");
    }

    // ========== 富文本（RenderTradeMarkup：三色内联，供屏幕 + DOM 打印） ==========

    [Fact]
    public void RenderTradeMarkup_三色取整_含分隔与色码()
    {
        var m = OrderOverviewFormatter.RenderTradeMarkup(2, 1500m, 25000m).Value;
        m.Should().Contain("2单").And.Contain("2吨").And.Contain("3万");
        m.Should().Contain("#1565C0").And.Contain("#2E7D32").And.Contain("#E65100");
        m.Should().Contain("<span style=\"color:#9e9e9e;\">/</span>");   // 灰 "/" 分隔符
    }

    [Fact]
    public void RenderTradeMarkup_全零_纯破折号()
    {
        OrderOverviewFormatter.RenderTradeMarkup(0, 0m, 0m).Value.Should().Be("—");
    }

    [Fact]
    public void RenderTradeMarkup_仅重量_不出单万()
    {
        // 委外本年退回列：仅吨成分
        var m = OrderOverviewFormatter.RenderTradeMarkup(0, 5000m, 0m, false).Value;
        m.Should().Contain("5吨");
        m.Should().NotContain("单").And.NotContain("万");
    }

    [Fact]
    public void RenderTradeMarkup_仅金额_不出单吨()
    {
        // 供应商本年到货/待收货、委外回收/未回收：x吨/y万
        var m = OrderOverviewFormatter.RenderTradeMarkup(0, 0m, 30000m, false).Value;
        m.Should().Contain("3万");
        m.Should().NotContain("单").And.NotContain("吨");
    }

    [Fact]
    public void RenderTradeMarkup_隐藏金额_只出单吨_无金额色与万()
    {
        // 报表页三张往来卡「显示金额」开关关闭（默认态）→ 单元格收敛为 z单/x吨
        var m = OrderOverviewFormatter.RenderTradeMarkup(115, 606000m, 16450000m, true, false).Value;
        m.Should().Contain("115单").And.Contain("606吨");
        m.Should().NotContain("万").And.NotContain("#E65100");
    }

    [Fact]
    public void RenderTradeMarkup_隐藏金额且仅金额列_显破折号()
    {
        // 隐藏金额后「到货/待收/回收」这类只有吨+万的列若吨也为 0 → 无成分 → 「—」
        OrderOverviewFormatter.RenderTradeMarkup(0, 0m, 30000m, false, false).Value.Should().Be("—");
    }

    [Fact]
    public void RenderTradeMarkup_默认显示金额_源列表页行为不变()
    {
        // 不传 showAmount（源列表页 客户管理/供应商管理/委外单位档案 三处调用）→ 恒出金额成分
        var m = OrderOverviewFormatter.RenderTradeMarkup(1, 1000m, 10000m).Value;
        m.Should().Contain("1单").And.Contain("1吨").And.Contain("1万");
    }

    // ========== 客户往来数据卡关键字匹配（业务员 / 业务类型显示名 / 客户简称，空格拆多关键词 AND） ==========

    private static CustomerProfileDto MakeTradeRow(string salesman, CustomerBusinessType type, string shortName)
        => new() { Salesman = salesman, BusinessType = type, CustomerShortName = shortName };

    [Fact]
    public void MatchesCustomerTradeKeyword_空关键字_恒匹配()
    {
        var r = MakeTradeRow("张三", CustomerBusinessType.Sales, "A客户");
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "   ").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, null).Should().BeTrue();
    }

    [Fact]
    public void MatchesCustomerTradeKeyword_命中业务员_忽略大小写()
    {
        var r = MakeTradeRow("ZhangSan", CustomerBusinessType.Sales, "A客户");
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "zhang").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "san").Should().BeTrue();
    }

    [Fact]
    public void MatchesCustomerTradeKeyword_命中客户简称()
    {
        var r = MakeTradeRow("张三", CustomerBusinessType.Sales, "无锡宏达");
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "宏达").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "苏州").Should().BeFalse();
    }

    [Fact]
    public void MatchesCustomerTradeKeyword_命中业务类型中文显示名()
    {
        var sales = MakeTradeRow("张三", CustomerBusinessType.Sales, "A客户");
        var processing = MakeTradeRow("李四", CustomerBusinessType.Processing, "B单位");
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(sales, "销售").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(processing, "加工").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(sales, "加工").Should().BeFalse();
    }

    [Fact]
    public void MatchesCustomerTradeKeyword_多关键词空格AND_须全部命中()
    {
        var r = MakeTradeRow("张三", CustomerBusinessType.Sales, "无锡宏达");
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "张 宏达").Should().BeTrue();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "张　宏达").Should().BeTrue();   // 全角空格
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "张 苏州").Should().BeFalse();
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "销售 宏达").Should().BeTrue();
    }

    [Fact]
    public void MatchesCustomerTradeKeyword_不再匹配最终用户()
    {
        var r = MakeTradeRow("张三", CustomerBusinessType.Sales, "A客户");
        r.EndCustomer = "某个最终用户";
        OrderOverviewFormatter.MatchesCustomerTradeKeyword(r, "最终用户").Should().BeFalse();
    }
}
