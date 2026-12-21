namespace MES.Core.Constants;

/// <summary>
/// 订单上下文打印配置键（OrderPrintSetting 配置表 Key），
/// 默认值与 SalesOrderPrintHelper 打印模板内置默认值保持一致。
/// 覆盖：销售订单确认单 + 技术要求确认单两模板的标题/字号/页面字体/档名列宽。
/// </summary>
public static class OrderPrintStyleKeys
{
    // ========== 页面 / 标题 ==========

    /// <summary>页面默认字体族（默认 SimSun）</summary>
    public const string PageFontFamily = "PageFontFamily";

    /// <summary>销售订单确认单页眉标题（默认「销售订单」）</summary>
    public const string OrderTitle = "OrderTitle";

    /// <summary>技术要求确认单页眉标题（默认「技术要求」）</summary>
    public const string RequirementTitle = "RequirementTitle";

    /// <summary>页眉标题字号（默认 18）</summary>
    public const string TitleFontSize = "TitleFontSize";

    // ========== 销售订单确认单 ==========

    /// <summary>订单概要行字号（订单编号/签订日期/业务员/客户简称，默认 10，销售订单/技术要求两模板共用）</summary>
    public const string DocumentHeaderFontSize = "DocumentHeaderFontSize";

    /// <summary>项次明细表表头字号（默认 10）</summary>
    public const string OrderTableHeaderFontSize = "OrderTableHeaderFontSize";

    /// <summary>项次明细表内容字号（默认 10）</summary>
    public const string OrderTableCellFontSize = "OrderTableCellFontSize";

    /// <summary>订单合计行字号（默认 9）</summary>
    public const string OrderSummaryFontSize = "OrderSummaryFontSize";

    /// <summary>页脚字号（默认 9）</summary>
    public const string FooterFontSize = "FooterFontSize";

    // ========== 技术要求确认单 ==========

    /// <summary>技术要求组标题字号（项次 N：牌号 规格，默认 10）</summary>
    public const string ReqGroupTitleFontSize = "ReqGroupTitleFontSize";

    /// <summary>技术要求档名字号（成检项目/表检明细/…，默认 10）</summary>
    public const string ReqSectionNameFontSize = "ReqSectionNameFontSize";

    /// <summary>技术要求字段名字号（默认 10）</summary>
    public const string ReqFieldNameFontSize = "ReqFieldNameFontSize";

    /// <summary>技术要求字段值字号（默认 10）</summary>
    public const string ReqFieldValueFontSize = "ReqFieldValueFontSize";

    /// <summary>技术要求档名列宽（固定列，pt，默认 46）</summary>
    public const string ReqSectionNameWidth = "ReqSectionNameWidth";
}
