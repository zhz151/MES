using MES.Core.Models;

using MES.Core.DTOs.Order;
using MES.Core.DTOs.Shared;
namespace MES.Core.Interfaces.Order;

/// <summary>
/// 订单服务接口
/// </summary>
public interface IOrderService
{
    // ========== 订单管理 ==========

    /// <summary>
    /// 分页查询订单列表（支持技术要求状态和订单状态筛选）
    /// </summary>
    Task<PagedResult<SalesOrderListDto>> GetPagedAsync(QueryParams query, string? technicalStatus = null, string? orderStatus = null, DateTime? signDateFrom = null, DateTime? signDateTo = null, DateTime? deliveryDateFrom = null, DateTime? deliveryDateTo = null);

    /// <summary>
    /// 根据ID获取订单详情
    /// </summary>
    Task<SalesOrderDetailDto> GetByIdAsync(int id);

    /// <summary>
    /// 根据订单号获取订单ID（用于跳转详情页）
    /// </summary>
    Task<int?> GetIdByOrderNumberAsync(string orderNo);

    /// <summary>
    /// 按编号规则（NumberingRuleConfigs 的 SalesOrder 规则）生成下一个订单号（仅预览，不占号）
    /// </summary>
    Task<string> GetNextOrderNumberAsync();

    /// <summary>
    /// 创建订单（订单号由后端按编号规则自动生成）
    /// </summary>
    Task<SalesOrderListDto> CreateAsync(CreateSalesOrderRequest request);

    /// <summary>
    /// 更新订单
    /// </summary>
    Task<SalesOrderListDto> UpdateAsync(int id, UpdateSalesOrderRequest request);

    /// <summary>
    /// 删除订单
    /// </summary>
    Task DeleteAsync(int id);

    // ========== 项次管理 ==========

    /// <summary>
    /// 删除订单项次
    /// </summary>
    Task DeleteItemAsync(int orderId, int itemId);

    /// <summary>
    /// 批量保存订单（头更新 + 全部项次增删改，单事务）
    /// </summary>
    Task<SaveAllOrderResponse> SaveAllAsync(int id, SaveAllOrderRequest request);

    // ========== 打印 ==========

    /// <summary>
    /// 获取订单详情（用于打印）
    /// </summary>
    Task<SalesOrderDetailDto> GetByIdForPrintAsync(int id);

    /// <summary>
    /// 批量获取订单详情列表（用于打印）
    /// </summary>
    Task<List<SalesOrderDetailDto>> GetByIdsForPrintAsync(int[] ids);

    /// <summary>
    /// 获取所有订单列表数据（无分页，供客户端筛选排序）
    /// </summary>
    Task<List<SalesOrderListDto>> GetAllListAsync();

    /// <summary>
    /// 打印选中批次订单PDF（includeAmounts=false 时不显示计价单位/单价/总价）
    /// </summary>
    Task<byte[]> PrintOrderBatchAsync(int[] ids, bool includeAmounts = true);

    /// <summary>
    /// 打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）
    /// </summary>
    Task<byte[]> PrintOrderListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns);

    /// <summary>
    /// 打印订单技术要求PDF
    /// </summary>
    Task<byte[]> PrintOrderRequirementsAsync(int orderId);

    /// <summary>
    /// 获取筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>
    /// 刷新全部订单读模型（从源表重新聚合 OrderListSummary）
    /// </summary>
    /// <summary>
    /// 获取订单接单·出库及现负荷汇总（本年按月：接单量/出库量/库存完工/库存未完工）
    /// </summary>
    Task<OrderInOutSummaryDto> GetOrderInOutSummaryAsync(int year);

    /// <summary>
    /// 获取订单交期预估（业务总况两小表：订单完成预估 / 延期交货订单预估，单数按订单号、重量按订单总重，7 桶归集）
    /// </summary>
    Task<OrderDeliveryEstimateDto> GetDeliveryEstimateAsync();

    /// <summary>
    /// 业务总况单元格下钻（订单级口径）：按单元格口径反查该格对应的订单清单（与汇总统计同源同口径）。
    /// 仅接单量 / 订单负荷量(实时) / 交期预估桶；出库量与成品库存两档为工单级口径，见 <see cref="GetInOutCellWorkOrdersAsync"/>。
    /// </summary>
    /// <param name="metric">口径标识，见 <see cref="MES.Core.Constants.OrderCellMetrics"/></param>
    /// <param name="year">年份（sign 用）</param>
    /// <param name="month">月份 1-12；0 = 年度合计（sign 用）</param>
    /// <param name="table">交期预估表标识 complete/delay（estimate 用）</param>
    /// <param name="dateFrom">桶日期起始（含；estimate 用）</param>
    /// <param name="dateTo">桶日期结束（含；estimate 用）</param>
    Task<List<OrderCellOrderDto>> GetInOutCellOrdersAsync(string metric, int year, int month = 0, string? table = null, DateTime? dateFrom = null, DateTime? dateTo = null);

    /// <summary>
    /// 业务总况单元格下钻（工单级口径）：出库量 / 成品库存(工单完工) / 成品库存(工单未完工)，与汇总工单级口径同源。
    /// </summary>
    /// <param name="metric">口径标识，见 <see cref="MES.Core.Constants.OrderCellMetrics"/></param>
    /// <param name="year">年份（outbound 用）</param>
    /// <param name="month">月份 1-12；0 = 年度合计（outbound 用）</param>
    Task<List<OrderCellWorkOrderDto>> GetInOutCellWorkOrdersAsync(string metric, int year, int month = 0);

    /// <summary>
    /// 刷新全部订单读模型（从源表重新聚合 OrderListSummary）
    /// </summary>
    Task RefreshAllAsync();

    /// <summary>
    /// 刷新指定订单的读模型
    /// </summary>
    Task RefreshByOrderIdAsync(int orderId);
}
