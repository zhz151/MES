using MES.Core.DTOs.Order;

namespace MES.Core.Interfaces.Order;

/// <summary>
/// 生产投料产出查询服务（只读）：按「订单完成月」聚合各完成订单的投料与产出（2026-12 改版：对齐订单进度树简化口径）。
/// 口径：仅三类生产批次（荒管生产 + 半成品生产 + 库料改制）；投料 = 批次侧领料重 InputWeight（不扣退货）；
/// 产出按库存批主批号/附加批号归属工单：产出成品 = 订单成品区合格成品（订+临合计）、备料 = 备料成品区合格成品、
/// 余料 = 余料库合格、次品/废品 = 相关库房 Defect / Scrap 合计；四比率分母均为投料量。
/// </summary>
public interface IOrderThroughputQueryService
{
    /// <summary>
    /// 获取生产投料产出月度行（仅返回有工单的月，按月升序）。
    /// 日期区间与默认窗口二选一：<paramref name="dateFrom"/> / <paramref name="dateTo"/> 任一端有值即按
    /// 「订单真实完成日落入 [起, 止] 闭区间」取数（可查近 12 个月之外的历史区间），且**整个区间聚合为 1 行**
    /// （该行 <c>Month</c> 为所选范围文本）；两端皆空则沿用默认「最近 12 个月（含当月）」窗口、按完成月分行。
    /// 注：各列数值为命中订单的**全生命周期合计**（与完成日不相关），区间外的投料/产出量也会计入该行。
    /// </summary>
    /// <param name="dateFrom">完成日期区间-起（yyyy-MM-dd，含当天；为空表示不限起点）</param>
    /// <param name="dateTo">完成日期区间-止（yyyy-MM-dd，含当天；为空表示不限终点）</param>
    Task<OrderThroughputSummaryDto> GetMonthlySummaryAsync(DateTime? dateFrom = null, DateTime? dateTo = null);

    /// <summary>
    /// 获取「工单数」单元格下钻明细：某月度行（或日期区间行）口径内的订单清单，各自带订单头信息、
    /// 投料产出六项量与四比率、以及工单级明细。与月度行**同口径同过滤**（卡片合计恒等于报表行对应列）。
    /// </summary>
    /// <param name="month">月度行的完成月（yyyy-MM）；日期区间模式下忽略（改由 dateFrom/dateTo 界定）</param>
    /// <param name="dateFrom">完成日期区间-起（任一端有值即区间模式，返回区间内全部订单）</param>
    /// <param name="dateTo">完成日期区间-止</param>
    Task<List<OrderThroughputOrderDto>> GetOrderDetailsAsync(
        string? month = null, DateTime? dateFrom = null, DateTime? dateTo = null);
}
