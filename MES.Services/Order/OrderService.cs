// 文件路径: MES.Services/Order/OrderService.cs
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace MES.Services.Order;

public class OrderService : IOrderService
{
    private readonly AppDbContext _context;
    private readonly ILogger<OrderService> _logger;
    private readonly INotificationService _notificationService;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderService? _workOrderService;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private readonly IOperationLogService _operationLogService;
    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IOrderPrintSettingService? _orderPrintSettingService;
    private readonly IOrderPrintColumnDefinitionService? _orderPrintColumnService;

    public OrderService(AppDbContext context, ILogger<OrderService> logger, INotificationService notificationService, IConfigParameterService configService, IOperationLogService operationLogService, IMemoryCache cache, IWorkOrderService? workOrderService = null, IWorkOrderListSummaryRefreshService? listSummaryService = null, IServiceScopeFactory? scopeFactory = null, IOrderPrintSettingService? orderPrintSettingService = null, IOrderPrintColumnDefinitionService? orderPrintColumnService = null)
    {
        _context = context;
        _logger = logger;
        _notificationService = notificationService;
        _configService = configService;
        _workOrderService = workOrderService;
        _listSummaryService = listSummaryService;
        _operationLogService = operationLogService;
        _cache = cache;
        _scopeFactory = scopeFactory;
        _orderPrintSettingService = orderPrintSettingService;
        _orderPrintColumnService = orderPrintColumnService;
    }

    /// <summary>加载订单打印配置（版式 + 列布局）；未注入配置服务或读取失败时返回 (null, null) 走模板内置默认值</summary>
    private async Task<(Dictionary<string, string>? StyleMap, Dictionary<string, OrderPrintColumnDefinitionDto>? ColumnMap)> LoadOrderPrintConfigAsync()
    {
        if (_orderPrintSettingService == null && _orderPrintColumnService == null)
            return (null, null);

        try
        {
            var styleMap = _orderPrintSettingService != null
                ? await _orderPrintSettingService.GetSettingMapAsync()
                : null;
            var columnMap = _orderPrintColumnService != null
                ? await _orderPrintColumnService.GetConfigMapAsync()
                : null;
            return (styleMap, columnMap);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "加载订单打印配置失败，回退内置默认版式");
            return (null, null);
        }
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        var cacheKey = $"OrderService:ConfigMap:{category}";
        var map = await _cache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            return await _configService.GetConfigMapAsync(category);
        });
        return map?.GetValueOrDefault(key, defaultValue) ?? defaultValue;
    }

    #region 订单管理

    public async Task<PagedResult<SalesOrderListDto>> GetPagedAsync(QueryParams query, string? technicalStatus = null, string? orderStatus = null, DateTime? signDateFrom = null, DateTime? signDateTo = null, DateTime? deliveryDateFrom = null, DateTime? deliveryDateTo = null)
    {
        bool? hasTechnicalRequirement = technicalStatus?.ToLower() switch
        {
            "edited" => true,
            "notedited" => false,
            _ => null
        };

        List<SalesOrderStatus>? statuses = null;
        if (!string.IsNullOrEmpty(orderStatus))
        {
            var statusStrings = orderStatus.Split(',', StringSplitOptions.RemoveEmptyEntries);
            statuses = new List<SalesOrderStatus>();
            foreach (var s in statusStrings)
            {
                if (Enum.TryParse<SalesOrderStatus>(s, true, out var status))
                    statuses.Add(status);
            }
        }

        var queryable = _context.Set<OrderListSummary>().AsQueryable();

        // 订单状态筛选
        if (statuses == null || !statuses.Any())
        {
            statuses = new List<SalesOrderStatus> { SalesOrderStatus.Pending, SalesOrderStatus.Confirmed };
        }
        queryable = queryable.Where(s => statuses.Contains(s.Status));

        // 签订日期范围筛选
        if (signDateFrom.HasValue)
            queryable = queryable.Where(s => s.SignDate >= signDateFrom.Value);
        if (signDateTo.HasValue)
            queryable = queryable.Where(s => s.SignDate < signDateTo.Value.AddDays(1));

        // 交货日期范围筛选
        if (deliveryDateFrom.HasValue)
            queryable = queryable.Where(s => s.DeliveryStart >= deliveryDateFrom.Value);
        if (deliveryDateTo.HasValue)
            queryable = queryable.Where(s => s.DeliveryStart < deliveryDateTo.Value.AddDays(1));

        // 关键字模糊搜索（多关键词AND + 状态中文映射）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                SalesOrderStatus? parsedStatus = keyword switch
                {
                    "待处理" => SalesOrderStatus.Pending,
                    "已确认" => SalesOrderStatus.Confirmed,
                    _ => null
                };
                queryable = queryable.Where(s =>
                    s.OrderNumber.Contains(keyword) ||
                    s.CustomerShortName.Contains(keyword) ||
                    s.Salesman.Contains(keyword) ||
                    (parsedStatus.HasValue && s.Status == parsedStatus.Value) ||
                    (keyword == "是" && s.HasDelayPenalty) ||
                    (keyword == "否" && !s.HasDelayPenalty));
            }
        }

        // 技术要求状态筛选
        if (hasTechnicalRequirement.HasValue)
        {
            if (hasTechnicalRequirement.Value)
            {
                // 已编辑：有项次且所有项次都有技术要求（HasTechReqCount == ItemCount）
                queryable = queryable.Where(s => s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount);
            }
            else
            {
                // 未编辑：至少有一个项次没有技术要求
                queryable = queryable.Where(s => s.HasTechReqCount < s.ItemCount);
            }
        }

        // schedulestage 含空值（未排产）逻辑，由 ApplyComputedFieldFilters 统一处理
        var noStageFilters = query.Filters?
            .Where(f => !string.Equals(f.Field, "schedulestage", StringComparison.OrdinalIgnoreCase))
            .ToList();
        queryable = queryable.ApplyFilters(noStageFilters);
        queryable = ApplyComputedFieldFilters(queryable, query.Filters);

        var totalCount = await queryable.CountAsync();

        // 排序
        if (!string.IsNullOrEmpty(query.SortBy))
        {
            switch (query.SortBy.ToLower())
            {
                case "ordernumber":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.OrderNumber) : queryable.OrderBy(s => s.OrderNumber);
                    break;
                case "signdate":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.SignDate) : queryable.OrderBy(s => s.SignDate);
                    break;
                case "status":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.Status) : queryable.OrderBy(s => s.Status);
                    break;
                case "salesman":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.Salesman) : queryable.OrderBy(s => s.Salesman);
                    break;
                case "customershortname":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.CustomerShortName) : queryable.OrderBy(s => s.CustomerShortName);
                    break;
                case "deliverystart":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.DeliveryStart) : queryable.OrderBy(s => s.DeliveryStart);
                    break;
                case "deliveryend":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.DeliveryEnd) : queryable.OrderBy(s => s.DeliveryEnd);
                    break;
                case "hasdelaypenalty":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.HasDelayPenalty) : queryable.OrderBy(s => s.HasDelayPenalty);
                    break;
                case "totalcontractweight":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.TotalContractWeight) : queryable.OrderBy(s => s.TotalContractWeight);
                    break;
                case "itemcount":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.ItemCount) : queryable.OrderBy(s => s.ItemCount);
                    break;
                case "lastchangedate":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.LastChangeDate) : queryable.OrderBy(s => s.LastChangeDate);
                    break;
                case "schedulestage":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.ScheduleStage) : queryable.OrderBy(s => s.ScheduleStage);
                    break;
                case "urgencylevel":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.UrgencyLevel ?? "") : queryable.OrderBy(s => s.UrgencyLevel ?? "");
                    break;
                case "estimatedcompletiondate":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.EstimatedCompletionDate) : queryable.OrderBy(s => s.EstimatedCompletionDate);
                    break;
                case "finishedinboundweight":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.FinishedInboundWeight) : queryable.OrderBy(s => s.FinishedInboundWeight);
                    break;
                case "finishedoutboundweight":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.FinishedOutboundWeight) : queryable.OrderBy(s => s.FinishedOutboundWeight);
                    break;
                case "finishedstockweight":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.FinishedStockWeight) : queryable.OrderBy(s => s.FinishedStockWeight);
                    break;
                case "businesscompleted":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.BusinessCompleted) : queryable.OrderBy(s => s.BusinessCompleted);
                    break;
                case "hastechnicalrequirement":
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount) : queryable.OrderBy(s => s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount);
                    break;
                default:
                    queryable = query.IsDescending ? queryable.OrderByDescending(s => s.SignDate) : queryable.OrderBy(s => s.SignDate);
                    break;
            }
        }
        else
        {
            queryable = queryable.OrderByDescending(s => s.SignDate);
        }

        var summaries = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        // 批量加载 SalesOrder 的 RowVersion + 审计字段（OrderListSummary 的 RowVersion 是读模型自身的 rowversion，与业务表不同；
        // 创建人/更新人审计字段同样须取自源头 SalesOrder，读模型的 CreatedBy 为刷新任务写入）
        var orderIds = summaries.Select(s => s.OrderId).ToList();
        var salesOrderAudits = await _context.SalesOrders
            .AsNoTracking()
            .Where(so => orderIds.Contains(so.Id))
            .ToDictionaryAsync(so => so.Id, so => new { so.RowVersion, so.CreatedBy, so.CreatedTime, so.UpdatedBy });

        var items = summaries.Select(s => new SalesOrderListDto
        {
            Id = s.OrderId,
            OrderNumber = s.OrderNumber,
            SignDate = s.SignDate,
            CustomerShortName = s.CustomerShortName,
            Salesman = s.Salesman,
            DeliveryStart = s.DeliveryStart,
            DeliveryEnd = s.DeliveryEnd,
            HasDelayPenalty = s.HasDelayPenalty,
            TotalContractWeight = s.TotalContractWeight,
            ItemCount = s.ItemCount,
            Status = s.Status,
            RowVersion = salesOrderAudits.GetValueOrDefault(s.OrderId)?.RowVersion ?? Array.Empty<byte>(),
            CreatedBy = salesOrderAudits.GetValueOrDefault(s.OrderId)?.CreatedBy ?? "",
            CreatedTime = salesOrderAudits.GetValueOrDefault(s.OrderId)?.CreatedTime,
            UpdatedBy = salesOrderAudits.GetValueOrDefault(s.OrderId)?.UpdatedBy ?? "",
            HasTechnicalRequirement = s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount,
            FirstOrderItemId = s.FirstOrderItemId,
            LastChangeDate = s.LastChangeDate,
            ScheduleStage = s.ScheduleStage,
            UrgencyLevel = s.UrgencyLevel,
            EstimatedCompletionDate = s.EstimatedCompletionDate,
            FinishedInboundWeight = s.FinishedInboundWeight,
            FinishedOutboundWeight = s.FinishedOutboundWeight,
            FinishedStockWeight = s.FinishedStockWeight,
            BusinessCompleted = s.BusinessCompleted
        }).ToList();

        // 订单工单分布（本页涉及的订单一次分组计数回填）
        var distributionMap = await OrderStageDistributionHelper.LoadDistributionMapAsync(_context, items.Select(i => i.OrderNumber));
        foreach (var item in items)
        {
            if (distributionMap.TryGetValue(item.OrderNumber, out var dist))
                item.OrderWorkOrderDistribution = dist;
        }

        return new PagedResult<SalesOrderListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 获取订单接单·出库及现库存 / 当前负荷 汇总（本年按月：接单量/出库量；当前存量：成品库存(工单完工/工单未完工)/订单负荷量(实时)）
    /// 口径（2026-12-19 起区分订单级与工单级两套）：
    /// 1. 接单量（订单级）= 本年签订、排除已取消订单的合同重量，按签订月份分布 12 列；单数 = 同源订单数（每单仅一个签订日，年度值=各月之和）
    /// 2. 出库量（工单级）= 本年销售出库的<b>订单成品</b>（成品库 FG + 成品 + 合格 + 成品归属=订单）重量，按出库月份分布 12 列；
    ///    工单数 = 该月出库涉及的工单号去重数（工单归属=出库记录工单号优先→回退批次归属工单 AttrWorkOrderNo）；
    ///    年度工单数 = 本年去重工单数（⚠️ 非各月之和，同工单跨月出库不去重相加会重复计）
    /// 3. 成品库存(工单完工/工单未完工)（工单级）= 订单成品批当前剩余重量，按归属工单的执行读模型 ScheduleStage==1（工单完成）分档，当前存量；
    ///    工单数 = 对应分档<b>且有效入库&gt;0（WarehousingTotalWeight&gt;0）</b>的工单数；
    ///    金额 = 订单级库存额（结算分治）按该订单下工单级库存重量占比分摊（两档之和与订单级库存额守恒）
    /// 4. 订单负荷量(实时)（订单级，未改）= 执行关注&lt;&gt;工单完成 的订单合同重量 − 订单级未完工成品库存（o.FinishedStockWeight），为当前存量；
    ///    单数 = 未完工订单<b>全量</b>计数（TurnoverOrderCount，不加「已入成品库」条件——尚无成品的在产订单同样占用负荷）
    /// </summary>
    public async Task<OrderInOutSummaryDto> GetOrderInOutSummaryAsync(int year)
    {
        var yearStart = new DateTime(year, 1, 1);
        var nextYearStart = new DateTime(year + 1, 1, 1);

        // 订单数据：所有年份、排除已取消（接单量仅取本年签订部分）
        var orders = await _context.Set<OrderListSummary>()
            .Where(s => s.Status != SalesOrderStatus.Cancelled)
            .Select(s => new
            {
                s.OrderId,
                s.OrderNumber,
                s.SignDate,
                s.TotalContractWeight,
                s.ScheduleStage,
                s.FinishedInboundWeight,
                s.FinishedOutboundWeight,
                s.FinishedStockWeight
            })
            .ToListAsync();

        // 项次结算池（SalesOrderId → 过磅/固定池 重量×金额；金额=项次总价，元）
        var pools = await LoadPoolsByOrderAsync();
        var orderByNo = orders.Where(o => !string.IsNullOrEmpty(o.OrderNumber))
            .ToDictionary(o => o.OrderNumber!, o => o, StringComparer.OrdinalIgnoreCase);
        var activeOrderNos = orderByNo.Keys.ToList();

        // ===== 工单级口径取数（与下钻 GetInOutCellWorkOrdersAsync 共用同一批 helper，保证同源） =====
        var woExecMap = await LoadActiveWorkOrderExecMapAsync(activeOrderNos);
        var woStateMap = await LoadActiveWorkOrderStateMapAsync(activeOrderNos);
        var finishedBatches = await LoadOrderFinishedBatchesAsync(woStateMap);

        // 工单级成品库存：按归属工单的执行读模型分档（缺执行读模型行 → 归未完工，保证两档之和 = 订单成品总存量）
        var finishedStockCompleted = 0m;
        var finishedStockUncompleted = 0m;
        var completedStockByOrderNo = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var uncompletedStockByOrderNo = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in finishedBatches)
        {
            var isCompleted = woExecMap.TryGetValue(b.AttrWorkOrderNo, out var ex) && ex.ScheduleStage == 1;
            if (isCompleted) finishedStockCompleted += b.RemainingWeight;
            else finishedStockUncompleted += b.RemainingWeight;

            if (woStateMap.TryGetValue(b.AttrWorkOrderNo, out var ws) && !string.IsNullOrEmpty(ws.SalesOrderNo))
            {
                var dict = isCompleted ? completedStockByOrderNo : uncompletedStockByOrderNo;
                dict.TryGetValue(ws.SalesOrderNo, out var cur);
                dict[ws.SalesOrderNo] = cur + b.RemainingWeight;
            }
        }

        // 工单数：有有效入库（WarehousingTotalWeight>0）的工单按 ScheduleStage 分档
        var completedWorkOrderCount = 0;
        var uncompletedWorkOrderCount = 0;
        foreach (var ex in woExecMap.Values)
        {
            if (ex.WarehousingTotalWeight <= 0m) continue;
            if (ex.ScheduleStage == 1) completedWorkOrderCount++;
            else uncompletedWorkOrderCount++;
        }

        var orderWeightByMonth = new decimal[12];
        var orderAmountByMonth = new decimal[12];
        var orderCountByMonth = new int[12];
        var finishedStockCompletedAmount = 0m;
        var finishedStockUncompletedAmount = 0m;
        var turnoverOrderCount = 0;
        var uncompletedOrderWeight = 0m;
        var uncompletedOrderAmount = 0m;
        // 订单级未完工库存（负荷量行的减数：保持本次改动之前的订单级口径不变）
        var orderLevelUncompletedStock = 0m;
        var orderLevelUncompletedStockAmount = 0m;
        foreach (var o in orders)
        {
            pools.TryGetValue(o.OrderId, out var p);
            var amount = p.MWeigh + p.MFixed;

            if (o.SignDate >= yearStart && o.SignDate < nextYearStart)
            {
                var idx = o.SignDate.Month - 1;
                orderWeightByMonth[idx] += o.TotalContractWeight;
                orderAmountByMonth[idx] += amount;
                orderCountByMonth[idx]++;
            }

            // 金额折算（结算分治：过磅实称不封顶 / 固定池发货→库存阶梯认领封顶合同）
            var (_, stockMoney, _) = SettlementMoneyCalculator.SplitOrder(
                o.FinishedInboundWeight, o.FinishedOutboundWeight, o.FinishedStockWeight,
                p.WWeigh, p.MWeigh, p.WFixed, p.MFixed);

            // 工单级库存金额：订单级 stockMoney 按该订单下工单级库存重量占比分摊（两档之和 = 订单级库存额）
            if (!string.IsNullOrEmpty(o.OrderNumber))
            {
                completedStockByOrderNo.TryGetValue(o.OrderNumber, out var compStock);
                uncompletedStockByOrderNo.TryGetValue(o.OrderNumber, out var uncompStock);
                var totalWoStock = compStock + uncompStock;
                if (totalWoStock > 0m)
                {
                    finishedStockCompletedAmount += stockMoney * compStock / totalWoStock;
                    finishedStockUncompletedAmount += stockMoney * uncompStock / totalWoStock;
                }
            }

            if (o.ScheduleStage != 1)
            {
                orderLevelUncompletedStock += o.FinishedStockWeight;
                orderLevelUncompletedStockAmount += stockMoney;
                uncompletedOrderWeight += o.TotalContractWeight;
                uncompletedOrderAmount += amount;
                // 负荷量单数 = 全部未完工订单（不含「已入成品库」条件：尚无成品的在产订单同样占用负荷）
                turnoverOrderCount++;
            }
        }

        // 出库量：本年销售出库的订单成品（工单级口径；金额按订单结算折算、本年按月分摊）
        var outboundWeightByMonth = new decimal[12];
        var outboundAmountByMonth = new decimal[12];
        var outboundRows = await LoadOrderFinishedSalesOutboundAsync(finishedBatches, woStateMap, yearStart, nextYearStart);

        var monthOutByOrderNo = new Dictionary<string, decimal[]>(StringComparer.OrdinalIgnoreCase);
        // 出库工单数：逐月去重工单号集合 + 年度去重集合（⚠️ 年度值取并集计数，不能对各月求和）；
        // 仅统计工单执行读模型存在的工单（与下钻工单清单同源）
        var monthOutWorkOrders = new HashSet<string>[12];
        for (var m = 0; m < 12; m++) monthOutWorkOrders[m] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var yearOutWorkOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in outboundRows)
        {
            var monthIdx = o.Date.Month - 1;
            outboundWeightByMonth[monthIdx] += o.Weight;

            if (woExecMap.TryGetValue(o.WorkOrderNo, out var ex))
            {
                monthOutWorkOrders[monthIdx].Add(ex.WorkOrderNo);
                yearOutWorkOrders.Add(ex.WorkOrderNo);
            }

            var no = o.OrderNumber;
            if (string.IsNullOrEmpty(no)) continue;   // 未挂销售订单号的批次：只计重量不计工单、不计金额

            if (!orderByNo.ContainsKey(no)) continue;
            if (!monthOutByOrderNo.TryGetValue(no, out var arr))
            {
                arr = new decimal[12];
                monthOutByOrderNo[no] = arr;
            }
            arr[monthIdx] += o.Weight;
        }
        var outboundWorkOrderCountByMonth = monthOutWorkOrders.Select(s => s.Count).ToArray();

        foreach (var kv in monthOutByOrderNo)
        {
            if (!orderByNo.TryGetValue(kv.Key, out var o)) continue;
            pools.TryGetValue(o.OrderId, out var p);
            if (p.WWeigh + p.WFixed <= 0m) continue;

            var (shipMoney, _, _) = SettlementMoneyCalculator.SplitOrder(
                o.FinishedInboundWeight, o.FinishedOutboundWeight, o.FinishedStockWeight,
                p.WWeigh, p.MWeigh, p.WFixed, p.MFixed);
            if (shipMoney <= 0m) continue;

            var yearOutTotal = kv.Value.Sum();
            if (yearOutTotal <= 0m) continue;
            var lifeOut = o.FinishedOutboundWeight;
            var yearShare = lifeOut > 0m ? Math.Min(yearOutTotal, lifeOut) / lifeOut : 1m;
            var yearShipMoney = shipMoney * yearShare;
            for (var m = 0; m < 12; m++)
            {
                if (kv.Value[m] > 0m)
                    outboundAmountByMonth[m] += yearShipMoney * kv.Value[m] / yearOutTotal;
            }
        }

        return new OrderInOutSummaryDto
        {
            Year = year,
            MonthLabels = Enumerable.Range(1, 12).Select(m => $"{year}年{m}月").ToArray(),
            OrderWeightByMonth = orderWeightByMonth,
            OrderAmountByMonth = orderAmountByMonth,
            OrderCountByMonth = orderCountByMonth,
            OrderCountYear = orderCountByMonth.Sum(),
            OutboundWeightByMonth = outboundWeightByMonth,
            OutboundAmountByMonth = outboundAmountByMonth,
            OutboundWorkOrderCountByMonth = outboundWorkOrderCountByMonth,
            OutboundWorkOrderCountYear = yearOutWorkOrders.Count,
            FinishedStockCompleted = finishedStockCompleted,
            FinishedStockCompletedAmount = finishedStockCompletedAmount,
            CompletedWorkOrderCount = completedWorkOrderCount,
            FinishedStockUncompleted = finishedStockUncompleted,
            FinishedStockUncompletedAmount = finishedStockUncompletedAmount,
            UncompletedWorkOrderCount = uncompletedWorkOrderCount,
            TurnoverOrderCount = turnoverOrderCount,
            TurnoverTotal = uncompletedOrderWeight - orderLevelUncompletedStock,
            TurnoverAmount = uncompletedOrderAmount - orderLevelUncompletedStockAmount
        };
    }

    /// <summary>
    /// 项次结算池聚合（SalesOrderId → 过磅/固定池 重量(kg)×金额(元)）。
    /// 过磅池 = SettlementMethod==Weighing；固定池 = 理算 Theoretical + 过磅-负 WeighingNegative。
    /// 与客户往来统计 / 业务总况金额折算共用同一池口径。
    /// </summary>
    private async Task<Dictionary<int, (decimal WWeigh, decimal MWeigh, decimal WFixed, decimal MFixed)>> LoadPoolsByOrderAsync()
    {
        var itemRows = await _context.OrderItems.AsNoTracking()
            .Select(oi => new
            {
                oi.SalesOrderId,
                IsFixed = oi.SettlementMethod != SettlementMethod.Weighing,
                oi.ContractWeight,
                Amount = oi.TotalPrice ?? 0m
            })
            .ToListAsync();

        var pools = new Dictionary<int, (decimal WWeigh, decimal MWeigh, decimal WFixed, decimal MFixed)>();
        foreach (var g in itemRows.GroupBy(x => x.SalesOrderId))
        {
            decimal ww = 0m, mw = 0m, wf = 0m, mf = 0m;
            foreach (var it in g)
            {
                if (it.IsFixed) { wf += it.ContractWeight; mf += it.Amount; }
                else { ww += it.ContractWeight; mw += it.Amount; }
            }
            pools[g.Key] = (ww, mw, wf, mf);
        }
        return pools;
    }

    /// <summary>
    /// 订单交期预估（业务总况两小表，订单级口径，2026-08-23 用户决策）
    /// 数据源：OrderListSummary（一行一订单）。单数按订单号、重量按订单总重量（合同重量 kg）。
    /// 参与范围：已排产订单（ScheduleStage≥2 且预计完成非空）；延期判定：预计完成日 > 交期截止（DeliveryEnd）。
    /// 表1「订单(整单)完成预估」＝延期订单按预计完成日归桶 + 非延期订单按交期截止归桶（对应现负荷「订单延期量[预计完结]+订单非延期」）；
    /// 表2「风险-已延期订单(整单)」＝延期订单按交期截止归桶（对应现负荷「订单延期量」）。
    /// 7 桶边界：≤今日 / +1~+7 / +8~+15 / +16~+30 / +31~+45 / +46~+60 / >+60，桶标签为绝对日期区间（yy/M/d）。
    /// 桶边界走配置表 DateBucket（Bucket1~Bucket5，与现负荷总量表同源，2026-08-23 用户决策复用）。
    /// </summary>
    public async Task<OrderDeliveryEstimateDto> GetDeliveryEstimateAsync()
    {
        var now = DateTime.Today;

        // 桶边界走配置表 DateBucket（与现负荷总量表同源）：默认 7/15/22/30/45（对齐真库配置值）
        var bucket1 = (int)await GetConfigAsync("DateBucket", "Bucket1", 7m);
        var bucket2 = (int)await GetConfigAsync("DateBucket", "Bucket2", 15m);
        var bucket3 = (int)await GetConfigAsync("DateBucket", "Bucket3", 22m);
        var bucket4 = (int)await GetConfigAsync("DateBucket", "Bucket4", 30m);
        var bucket5 = (int)await GetConfigAsync("DateBucket", "Bucket5", 45m);

        var orders = await _context.Set<OrderListSummary>()
            .AsNoTracking()
            .Where(s => s.Status != SalesOrderStatus.Cancelled
                        && s.ScheduleStage >= 2
                        && s.EstimatedCompletionDate != null
                        && s.DeliveryEnd != null)
            .Select(s => new
            {
                s.OrderId,
                s.OrderNumber,
                DeliveryEnd = s.DeliveryEnd!.Value,
                Estimated = s.EstimatedCompletionDate!.Value,
                s.TotalContractWeight
            })
            .ToListAsync();

        // 金额 = 桶内整单项次总价合计（元）；未计价订单计 0
        var pools = await LoadPoolsByOrderAsync();
        var poolsByOrder = new Dictionary<int, (decimal Weight, decimal Amount)>(orders.Count);
        foreach (var o in orders)
        {
            pools.TryGetValue(o.OrderId, out var p);
            poolsByOrder[o.OrderId] = (p.WWeigh + p.WFixed, p.MWeigh + p.MFixed);
        }

        var delayOrders = orders.Where(o => o.Estimated > o.DeliveryEnd).ToList();
        var onTimeOrders = orders.Where(o => o.Estimated <= o.DeliveryEnd).ToList();

        // 7 桶日期边界（含；与 GetDeliveryBucket 语义一致：桶0 date<=今日，桶1..5 区间，桶6 date>=尾部+1）
        // 供前端点击联动筛选原样回传，保证与列表筛选口径一致
        var bucketBounds = new (DateTime? From, DateTime? To)[7];
        bucketBounds[0] = (null, now);
        var prevEnd = 0;
        var boundsIndex = 0;
        foreach (var endOffset in new[] { bucket1, bucket2, bucket3, bucket4, bucket5 })
        {
            boundsIndex++;
            bucketBounds[boundsIndex] = (now.AddDays(prevEnd + 1), now.AddDays(endOffset));
            prevEnd = endOffset;
        }
        bucketBounds[6] = (now.AddDays(bucket5 + 1), null);

        // 表2：延期交货订单预估（延期订单按交期截止归桶）
        var delayBuckets = new List<OrderDeliveryBucketDto>();
        for (var i = 0; i < 7; i++)
        {
            var subset = delayOrders.Where(o => GetDeliveryBucket(o.DeliveryEnd, now, bucket1, bucket2, bucket3, bucket4, bucket5) == i).ToList();
            delayBuckets.Add(new OrderDeliveryBucketDto
            {
                Count = subset.Count,
                Weight = subset.Sum(o => o.TotalContractWeight) / 1000m,
                Amount = subset.Sum(o => poolsByOrder.TryGetValue(o.OrderId, out var p) ? p.Amount : 0m),
                DateFrom = bucketBounds[i].From,
                DateTo = bucketBounds[i].To
            });
        }

        // 表1：订单完成预估（延期订单按预计完成日 + 非延期订单按交期截止归桶）
        var completeBuckets = new List<OrderDeliveryBucketDto>();
        for (var i = 0; i < 7; i++)
        {
            var d = delayOrders.Where(o => GetDeliveryBucket(o.Estimated, now, bucket1, bucket2, bucket3, bucket4, bucket5) == i).ToList();
            var t = onTimeOrders.Where(o => GetDeliveryBucket(o.DeliveryEnd, now, bucket1, bucket2, bucket3, bucket4, bucket5) == i).ToList();
            var bucketOrders = d.Concat(t).ToList();
            completeBuckets.Add(new OrderDeliveryBucketDto
            {
                Count = bucketOrders.Count,
                Weight = bucketOrders.Sum(o => o.TotalContractWeight) / 1000m,
                Amount = bucketOrders.Sum(o => poolsByOrder.TryGetValue(o.OrderId, out var p) ? p.Amount : 0m),
                DateFrom = bucketBounds[i].From,
                DateTo = bucketBounds[i].To
            });
        }

        // 绝对日期桶标签（2026-08-23 用户决策，替代相对「今日+N」，边界按配置表）：≤今日 / +1~+7 / +8~+15 / +16~+30 / +31~+45 / +46~+60 / >+60
        var bucketLabels = new List<string> { $"≤{now:yy/M/d}" };
        var bucketStart = now.AddDays(1);
        foreach (var endOffset in new[] { bucket1, bucket2, bucket3, bucket4, bucket5 })
        {
            var bucketEnd = now.AddDays(endOffset);
            bucketLabels.Add($"{bucketStart:yy/M/d}-{bucketEnd:yy/M/d}");
            bucketStart = bucketEnd.AddDays(1);
        }
        bucketLabels.Add($"≥{bucketStart:yy/M/d}");

        return new OrderDeliveryEstimateDto
        {
            Tables = new List<OrderDeliveryEstimateTableDto>
            {
                new()
                {
                    Id = "complete",
                    Name = "订单(整单)完成预估",
                    BucketLabels = bucketLabels,
                    Buckets = completeBuckets
                },
                new()
                {
                    Id = "delay",
                    Name = "风险-已延期订单(整单)",
                    BucketLabels = bucketLabels,
                    Buckets = delayBuckets
                }
            },
            GeneratedTime = now
        };
    }

    /// <summary>日期 → 桶索引（边界由配置表 DateBucket 驱动，默认 ≤今日=0 / 1-7 / 8-15 / 16-22 / 23-30 / 31-45 / &gt;45=6）</summary>
    private static int GetDeliveryBucket(DateTime date, DateTime today, int bucket1, int bucket2, int bucket3, int bucket4, int bucket5)
    {
        var days = (date.Date - today).Days;
        if (days <= 0) return 0;
        if (days <= bucket1) return 1;
        if (days <= bucket2) return 2;
        if (days <= bucket3) return 3;
        if (days <= bucket4) return 4;
        if (days <= bucket5) return 5;
        return 6;
    }

    /// <summary>
    /// 订单交期预估小表点击联动筛选（订单列表按小表单元格口径精确复现）
    /// 共同前提：已排产（ScheduleStage≥2 且预计完成/交期截止非空，与 GetDeliveryEstimateAsync 参与范围一致）。
    /// 表2 delay：延期（预计完成 &gt; 交期截止）且交期截止在桶日期范围；
    /// 表1 complete：延期订单按预计完成日在桶范围 OR 非延期订单按交期截止在桶范围。
    /// 桶日期边界由前端从小表 DTO 原样回传（DateFrom/DateTo 含边界），null=开放端。
    /// </summary>
    private static IQueryable<OrderListSummary> ApplyEstimateFilter(IQueryable<OrderListSummary> q, OrderDeliveryEstimateFilterDto f)
    {
        var from = f.DateFrom?.Date;
        var to = f.DateTo?.Date;
        q = q.Where(s => s.ScheduleStage >= 2 && s.EstimatedCompletionDate != null && s.DeliveryEnd != null);

        if (f.Table == "delay")
        {
            q = q.Where(s => s.EstimatedCompletionDate!.Value > s.DeliveryEnd!.Value);
            q = q.Where(s =>
                (!from.HasValue || s.DeliveryEnd!.Value.Date >= from.Value) &&
                (!to.HasValue || s.DeliveryEnd!.Value.Date <= to.Value));
        }
        else // complete
        {
            q = q.Where(s =>
                (s.EstimatedCompletionDate!.Value > s.DeliveryEnd!.Value &&
                    (!from.HasValue || s.EstimatedCompletionDate!.Value.Date >= from.Value) &&
                    (!to.HasValue || s.EstimatedCompletionDate!.Value.Date <= to.Value))
                ||
                (s.EstimatedCompletionDate!.Value <= s.DeliveryEnd!.Value &&
                    (!from.HasValue || s.DeliveryEnd!.Value.Date >= from.Value) &&
                    (!to.HasValue || s.DeliveryEnd!.Value.Date <= to.Value)));
        }
        return q;
    }

    // ========== 订单成品工单级口径 helper（业务总况「出库量 / 成品库存(工单完工 / 工单未完工)」汇总与下钻共用，保证同源） ==========

    /// <summary>未取消订单的订单号集合（工单级取数限定范围，与业务总况订单范围一致）</summary>
    private async Task<List<string>> GetActiveOrderNumbersAsync()
        => (await _context.Set<OrderListSummary>().AsNoTracking()
            .Where(s => s.Status != SalesOrderStatus.Cancelled)
            .Select(s => s.OrderNumber)
            .ToListAsync())
            .Where(no => !string.IsNullOrWhiteSpace(no))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>未取消订单下工单的归属状态（工单号 → 订单号 / 交态 / 交态附录），用于成品归属判定</summary>
    private async Task<Dictionary<string, ActiveWorkOrderState>> LoadActiveWorkOrderStateMapAsync(List<string> activeOrderNos)
    {
        var map = new Dictionary<string, ActiveWorkOrderState>(StringComparer.OrdinalIgnoreCase);
        if (activeOrderNos.Count == 0) return map;

        var rows = await _context.WorkOrders.AsNoTracking()
            .Where(w => activeOrderNos.Contains(w.SalesOrderNo))
            .Select(w => new { w.WorkOrderNo, w.SalesOrderNo, w.DeliveryState, w.DeliveryStateAppendix })
            .ToListAsync();
        foreach (var w in rows)
        {
            if (string.IsNullOrWhiteSpace(w.WorkOrderNo)) continue;
            map[w.WorkOrderNo] = new ActiveWorkOrderState
            {
                SalesOrderNo = w.SalesOrderNo ?? "",
                DeliveryState = w.DeliveryState,
                DeliveryStateAppendix = w.DeliveryStateAppendix
            };
        }
        return map;
    }

    /// <summary>
    /// 订单成品批（成品库 FG + 成品 + 合格 + 成品归属=订单），按归属工单归集当前剩余重量。
    /// 口径与 <see cref="RefreshByOrderIdAsync"/> 严格同源（含免检转入按入库工单归集、OrderMatch 内存判定）。
    /// </summary>
    private async Task<List<OrderFinishedBatchRow>> LoadOrderFinishedBatchesAsync(Dictionary<string, ActiveWorkOrderState> woStateMap)
    {
        if (woStateMap.Count == 0) return new List<OrderFinishedBatchRow>();
        var woNos = woStateMap.Keys.ToList();

        var raw = await (
            from ib in _context.InventoryBatches.AsNoTracking()
            join pb in _context.ProductionBatches.AsNoTracking()
                on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
            from pb in pbs.DefaultIfEmpty()
            join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
            where wh.Code == WarehouseCodes.FinishedGoods
                && ib.MaterialForm == MaterialForm.Finished
                && ib.QualityStatus == QualityStatus.Qualified
                && (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                        ? ib.WorkOrderNo
                        : (pb.WorkOrderNo ?? ib.WorkOrderNo)) != null
                && woNos.Contains((ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                        ? ib.WorkOrderNo
                        : (pb.WorkOrderNo ?? ib.WorkOrderNo))!)
            select new
            {
                ib.Id,
                ib.RemainingWeight,
                AttrWorkOrderNo = (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                    ? ib.WorkOrderNo
                    : (pb.WorkOrderNo ?? ib.WorkOrderNo))!,
                ib.ManufacturingStatus,
                ib.ManufacturingStatusAppendix
            })
            .ToListAsync();

        // 成品归属必须为「订单成品」；临界成品（Critical）/ 备料（Stock）一律不计入
        return raw
            .Where(x => woStateMap.TryGetValue(x.AttrWorkOrderNo, out var w)
                && OrderMatchHelper.Resolve(
                    MaterialForm.Finished,
                    x.AttrWorkOrderNo,
                    EnumHelper.TryParse<DeliveryState>(x.ManufacturingStatus),
                    x.ManufacturingStatusAppendix,
                    w.DeliveryState,
                    w.DeliveryStateAppendix) == OrderMatch.Order)
            .Select(x => new OrderFinishedBatchRow
            {
                Id = x.Id,
                AttrWorkOrderNo = x.AttrWorkOrderNo,
                RemainingWeight = x.RemainingWeight
            })
            .ToList();
    }

    /// <summary>未取消订单下工单的执行读模型行（工单号 → ScheduleStage / 有效入库 / 所属订单）</summary>
    private async Task<Dictionary<string, ActiveWorkOrderExec>> LoadActiveWorkOrderExecMapAsync(List<string> activeOrderNos)
    {
        var map = new Dictionary<string, ActiveWorkOrderExec>(StringComparer.OrdinalIgnoreCase);
        if (activeOrderNos.Count == 0) return map;

        var rows = await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => activeOrderNos.Contains(e.SalesOrderNo))
            .Select(e => new { e.WorkOrderId, e.WorkOrderNo, e.SalesOrderNo, e.ScheduleStage, e.WarehousingTotalWeight })
            .ToListAsync();
        foreach (var e in rows)
        {
            if (string.IsNullOrWhiteSpace(e.WorkOrderNo)) continue;
            map[e.WorkOrderNo] = new ActiveWorkOrderExec
            {
                WorkOrderId = e.WorkOrderId,
                WorkOrderNo = e.WorkOrderNo,
                SalesOrderNo = e.SalesOrderNo ?? "",
                ScheduleStage = e.ScheduleStage,
                WarehousingTotalWeight = e.WarehousingTotalWeight
            };
        }
        return map;
    }

    /// <summary>
    /// 订单成品批的销售出库明细（出库类型=SalesOut），按出库日期区间 [from, to)。
    /// 工单归属 = 出库记录工单号优先（备料成品区销售出库手填工单号需计入），回退批次归属工单；
    /// 订单号按归属工单反查（无归属 → null，只计重量、不计工单不计金额）。
    /// </summary>
    private async Task<List<OrderFinishedSalesOutboundRow>> LoadOrderFinishedSalesOutboundAsync(
        List<OrderFinishedBatchRow> finishedBatches,
        Dictionary<string, ActiveWorkOrderState> woStateMap,
        DateTime rangeFrom,
        DateTime rangeTo)
    {
        var rows = new List<OrderFinishedSalesOutboundRow>();
        if (finishedBatches.Count == 0) return rows;

        var batchById = finishedBatches.ToDictionary(b => b.Id);
        foreach (var chunk in finishedBatches.Select(b => b.Id).Chunk(1000))
        {
            var chunkIds = chunk.ToList();
            var raw = await _context.OutboundRecords.AsNoTracking()
                .Where(r => r.OutboundType == OutboundType.SalesOut
                    && chunkIds.Contains(r.InventoryBatchId)
                    && r.OutboundDate >= rangeFrom && r.OutboundDate < rangeTo)
                .Select(r => new { r.InventoryBatchId, r.WorkOrderNo, r.OutboundDate, r.OutboundWeight })
                .ToListAsync();

            foreach (var r in raw)
            {
                if (!batchById.TryGetValue(r.InventoryBatchId, out var batch)) continue;
                var wo = !string.IsNullOrWhiteSpace(r.WorkOrderNo) ? r.WorkOrderNo!.Trim() : batch.AttrWorkOrderNo;
                string? orderNo = woStateMap.TryGetValue(wo, out var ws) ? ws.SalesOrderNo : null;
                if (orderNo == null && !string.Equals(wo, batch.AttrWorkOrderNo, StringComparison.OrdinalIgnoreCase))
                {
                    wo = batch.AttrWorkOrderNo;
                    orderNo = woStateMap.TryGetValue(wo, out var bws) ? bws.SalesOrderNo : null;
                }
                rows.Add(new OrderFinishedSalesOutboundRow
                {
                    WorkOrderNo = wo,
                    OrderNumber = string.IsNullOrEmpty(orderNo) ? null : orderNo,
                    Date = r.OutboundDate,
                    Weight = r.OutboundWeight
                });
            }
        }
        return rows;
    }

    /// <summary>工单归属状态（订单成品判定用）</summary>
    private sealed class ActiveWorkOrderState
    {
        public string SalesOrderNo { get; init; } = "";
        public DeliveryState DeliveryState { get; init; }
        public string? DeliveryStateAppendix { get; init; }
    }

    /// <summary>工单执行读模型精简行</summary>
    private sealed class ActiveWorkOrderExec
    {
        public int WorkOrderId { get; init; }
        public string WorkOrderNo { get; init; } = "";
        public string SalesOrderNo { get; init; } = "";
        public int ScheduleStage { get; init; }
        public decimal WarehousingTotalWeight { get; init; }
    }

    /// <summary>订单成品批行（归属工单 + 当前剩余重量）</summary>
    private sealed class OrderFinishedBatchRow
    {
        public int Id { get; init; }
        public string AttrWorkOrderNo { get; init; } = "";
        public decimal RemainingWeight { get; init; }
    }

    /// <summary>订单成品销售出库明细行</summary>
    private sealed class OrderFinishedSalesOutboundRow
    {
        public string WorkOrderNo { get; init; } = "";
        public string? OrderNumber { get; init; }
        public DateTime Date { get; init; }
        public decimal Weight { get; init; }
    }

    /// <summary>统计区间解析：month 1-12 取该月，其余（含 0）取整年</summary>
    private static (DateTime From, DateTime To) ResolveMonthRange(int year, int month)
        => month is >= 1 and <= 12
            ? (new DateTime(year, month, 1), new DateTime(year, month, 1).AddMonths(1))
            : (new DateTime(year, 1, 1), new DateTime(year + 1, 1, 1));

    /// <summary>
    /// 下钻弹窗日期的排序维度（用户 2026-09-16 指定，按卡片区分）：
    /// 卡 A（接单量/出库量/成品库存两档）= 按**签订日期**升序；卡 B（订单负荷量(实时)/两张交期预估桶表）= 按**交期截止**升序。
    /// </summary>
    private static bool SortByDeliveryEnd(string metric)
        => metric is OrderCellMetrics.Load or OrderCellMetrics.Estimate;

    /// <summary>
    /// 订单精简行投影（下钻弹窗数据源；日期升序、同日期按订单号稳定排序，空日期列末，前端分组后同序）。
    /// ⚠️ 排序维度随卡片区分，见 <see cref="SortByDeliveryEnd"/>。
    /// </summary>
    private static async Task<List<OrderCellOrderDto>> ProjectCellOrdersAsync(IQueryable<OrderListSummary> q, bool byDeliveryEnd)
        => await (byDeliveryEnd
                // 空值列末：SQL Server 的 ASC 会把 NULL 排最前，故首键用「有值 0 / 空 1」
                ? q.OrderBy(s => s.DeliveryEnd.HasValue ? 0 : 1).ThenBy(s => s.DeliveryEnd).ThenBy(s => s.OrderNumber)
                // 签订日期在读模型中非空，无需空值处理
                : q.OrderBy(s => s.SignDate).ThenBy(s => s.OrderNumber))
            .Select(s => new OrderCellOrderDto
            {
                OrderId = s.OrderId,
                OrderNumber = s.OrderNumber,
                SignDate = s.SignDate,
                Salesman = s.Salesman,
                CustomerShortName = s.CustomerShortName,
                DeliveryEnd = s.DeliveryEnd,
                TotalContractWeight = s.TotalContractWeight,
                ScheduleStage = s.ScheduleStage,
                UrgencyLevel = s.UrgencyLevel,
                EstimatedCompletionDate = s.EstimatedCompletionDate
            })
            .ToListAsync();

    /// <summary>
    /// 业务总况单元格下钻（订单级口径）：按单元格口径反查该格对应的订单清单。
    /// 2026-12-19 起「出库量 / 成品库存(工单完工) / 成品库存(工单未完工)」改工单级口径，走 <see cref="GetInOutCellWorkOrdersAsync"/>。
    /// 本方法保留的订单级口径：接单量 / 订单负荷量(实时) / 交期预估桶；
    /// ⚠️ 参与范围与 <see cref="GetOrderInOutSummaryAsync"/> 严格同源（排除已取消订单；负荷按 ScheduleStage 分档；交期桶复用 <see cref="ApplyEstimateFilter"/>）。
    /// </summary>
    public async Task<List<OrderCellOrderDto>> GetInOutCellOrdersAsync(string metric, int year, int month = 0, string? table = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var baseQuery = _context.Set<OrderListSummary>().AsNoTracking()
            .Where(s => s.Status != SalesOrderStatus.Cancelled);

        var m = (metric ?? "").Trim().ToLowerInvariant();

        // 交期预估桶：直接复用订单列表页「点击联动筛选」同款条件，零重复口径
        if (m == OrderCellMetrics.Estimate)
        {
            var filtered = ApplyEstimateFilter(baseQuery, new OrderDeliveryEstimateFilterDto
            {
                Table = string.IsNullOrWhiteSpace(table) ? "complete" : table,
                DateFrom = dateFrom,
                DateTo = dateTo
            });
            return await ProjectCellOrdersAsync(filtered, SortByDeliveryEnd(m));
        }

        IQueryable<OrderListSummary> query;
        switch (m)
        {
            case OrderCellMetrics.Sign:
                {
                    var (from, to) = ResolveMonthRange(year, month);
                    query = baseQuery.Where(s => s.SignDate >= from && s.SignDate < to);
                    break;
                }
            // 负荷量 = 全部未完工订单（不加「已入成品库」，与 TurnoverOrderCount 同口径）
            case OrderCellMetrics.Load:
                query = baseQuery.Where(s => s.ScheduleStage == null || s.ScheduleStage != 1);
                break;
            // 出库量 / 库存两档已改工单级口径，由 GetInOutCellWorkOrdersAsync 提供
            case OrderCellMetrics.Outbound:
            case OrderCellMetrics.StockCompleted:
            case OrderCellMetrics.StockUncompleted:
                throw new BusinessException($"该单元格为工单级口径，请使用工单清单接口：{metric}");
            default:
                throw new BusinessException($"未知的单元格口径：{metric}");
        }

        return await ProjectCellOrdersAsync(query, SortByDeliveryEnd(m));
    }

    /// <summary>
    /// 业务总况单元格下钻（工单级口径）：出库量 / 成品库存(工单完工) / 成品库存(工单未完工)。
    /// ⚠️ 参与范围与 <see cref="GetOrderInOutSummaryAsync"/> 严格同源：
    ///   出库量 = 本年（或本月）订单成品销售出库涉及的工单号（仅统计工单执行读模型存在的工单）；
    ///   成品库存(工单完工) = ScheduleStage==1 且有效入库&gt;0 的工单；
    ///   成品库存(工单未完工) = ScheduleStage&lt;&gt;1 且有效入库&gt;0 的工单。
    /// </summary>
    public async Task<List<OrderCellWorkOrderDto>> GetInOutCellWorkOrdersAsync(string metric, int year, int month = 0)
    {
        var m = (metric ?? "").Trim().ToLowerInvariant();
        // 口径校验前置于空库短路（无数据也应拒绝非工单级口径）
        if (m != OrderCellMetrics.Outbound && m != OrderCellMetrics.StockCompleted && m != OrderCellMetrics.StockUncompleted)
            throw new BusinessException($"该单元格非工单级口径：{metric}");

        var activeOrderNos = await GetActiveOrderNumbersAsync();
        if (activeOrderNos.Count == 0) return new List<OrderCellWorkOrderDto>();
        var woExecMap = await LoadActiveWorkOrderExecMapAsync(activeOrderNos);
        if (woExecMap.Count == 0) return new List<OrderCellWorkOrderDto>();

        var targetNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (m == OrderCellMetrics.Outbound)
        {
            var woStateMap = await LoadActiveWorkOrderStateMapAsync(activeOrderNos);
            var finishedBatches = await LoadOrderFinishedBatchesAsync(woStateMap);
            var (from, to) = ResolveMonthRange(year, month);
            var outboundRows = await LoadOrderFinishedSalesOutboundAsync(finishedBatches, woStateMap, from, to);
            foreach (var r in outboundRows)
            {
                if (woExecMap.TryGetValue(r.WorkOrderNo, out var ex))
                    targetNos.Add(ex.WorkOrderNo);
            }
        }
        else if (m == OrderCellMetrics.StockCompleted)
        {
            foreach (var ex in woExecMap.Values)
            {
                if (ex.WarehousingTotalWeight > 0m && ex.ScheduleStage == 1)
                    targetNos.Add(ex.WorkOrderNo);
            }
        }
        else
        {
            foreach (var ex in woExecMap.Values)
            {
                if (ex.WarehousingTotalWeight > 0m && ex.ScheduleStage != 1)
                    targetNos.Add(ex.WorkOrderNo);
            }
        }

        if (targetNos.Count == 0) return new List<OrderCellWorkOrderDto>();

        var targetList = targetNos.ToList();
        return await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => targetList.Contains(e.WorkOrderNo))
            .OrderBy(e => e.SignDate).ThenBy(e => e.WorkOrderNo)
            .Select(e => new OrderCellWorkOrderDto
            {
                WorkOrderId = e.WorkOrderId,
                WorkOrderNo = e.WorkOrderNo,
                SalesOrderNo = e.SalesOrderNo,
                SignDate = e.SignDate,
                Salesman = e.Salesman,
                CustomerShortName = e.CustomerShortName,
                DeliveryDate = e.DeliveryDate,
                TotalWeight = e.TotalWeight,
                ScheduleStage = e.ScheduleStage,
                UrgencyLevel = e.UrgencyLevel,
                EstimatedCompletionDate = e.ScheduleStage == 1 ? e.WarehousingEndDate : e.EstimatedProcessCompletionDate
            })
            .ToListAsync();
    }

    public async Task<SalesOrderDetailDto> GetByIdAsync(int id)
    {
        // 1. 查订单头（无 Include，避免 LEFT JOIN 数据重复）
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.Id == id);

        if (salesOrder == null)
            throw new BusinessException("订单不存在");

        // 2. 查项次（独立查询，不与订单头 JOIN）
        var orderItems = await _context.OrderItems
            .AsNoTracking()
            .Where(oi => oi.SalesOrderId == id)
            .ToListAsync();

        // 4. 加载标准号字典
        var standardNos = orderItems
            .Where(oi => !string.IsNullOrEmpty(oi.StandardNo))
            .Select(oi => oi.StandardNo)
            .Distinct()
            .ToList();
        var srDict = standardNos.Any()
            ? await _context.StandardRegisters
                .AsNoTracking()
                .Where(sr => standardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);

        // 5. 加载牌号映射
        var gradeDict = await LoadGradeMappingsDictAsync(orderItems);

        // 6. 映射 DTO
        return new SalesOrderDetailDto
        {
            Id = salesOrder.Id,
            OrderNumber = salesOrder.OrderNumber,
            SignDate = salesOrder.SignDate,
            CustomerShortName = salesOrder.CustomerShortName,
            Salesman = salesOrder.Salesman,
            Status = salesOrder.Status,
            RowVersion = salesOrder.RowVersion,
            Items = orderItems.Select(oi =>
            {
                return new OrderItemDto
                {
                    Id = oi.Id,
                    Sequence = oi.Sequence,
                    DeliveryDate = oi.DeliveryDate,
                    DelayPenalty = oi.DelayPenalty,
                    SettlementMethod = oi.SettlementMethod,
                    PipeManufacturingType = oi.PipeManufacturingType,
                    StandardNo = oi.StandardNo ?? string.Empty,
                    DeliveryState = oi.DeliveryState,
                    DeliveryStateAppendix = oi.DeliveryStateAppendix,
                    StandardGrade = oi.StandardGrade,
                    PlantGrade = gradeDict.TryGetValue(oi.StandardGrade, out var gm) ? gm.PlantGrade : oi.PlantGrade,
                    Density = gradeDict.TryGetValue(oi.StandardGrade, out var gm2) ? gm2.Density : oi.Density,
                    OuterDiameter = oi.OuterDiameter,
                    WallThickness = oi.WallThickness,
                    Specification = oi.Specification,
                    OuterDiameterNegative = oi.OuterDiameterNegative,
                    OuterDiameterPositive = oi.OuterDiameterPositive,
                    WallThicknessNegative = oi.WallThicknessNegative,
                    WallThicknessPositive = oi.WallThicknessPositive,
                    WallThicknessType = oi.WallThicknessType,
                    LengthStatus = oi.LengthStatus,
                    MinLength = oi.MinLength,
                    MaxLength = oi.MaxLength,
                    Quantity = oi.Quantity,
                    Meters = oi.Meters,
                    ContractWeight = oi.ContractWeight,
                    TheoreticalWeight = oi.TheoreticalWeight,
                    Remark = oi.Remark,
                    PricingUnit = oi.PricingUnit,
                    UnitPrice = oi.UnitPrice,
                    TotalPrice = oi.TotalPrice,
                    CreatedTime = oi.CreatedTime,
                    UpdatedTime = oi.UpdatedTime
                };
            }).ToList()
        };
    }

    public async Task<int?> GetIdByOrderNumberAsync(string orderNo)
    {
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == orderNo);
        return salesOrder?.Id;
    }

    public async Task<SalesOrderListDto> CreateAsync(CreateSalesOrderRequest request)
    {
        if (await _context.SalesOrders.AnyAsync(so => so.OrderNumber == request.OrderNumber))
            throw new BusinessException("订单号已存在");

        var customer = await _context.CustomerProfiles.FirstOrDefaultAsync(c => c.Id == request.CustomerId);
        if (customer == null)
            throw new BusinessException("客户不存在");

        var salesOrder = new SalesOrder
        {
            OrderNumber = request.OrderNumber,
            SignDate = request.SignDate,
            Status = SalesOrderStatus.Pending,
            CustomerShortName = customer.CustomerShortName,
            Salesman = customer.Salesman
        };

        var sequence = 1;
        foreach (var itemRequest in request.Items)
        {
            var orderItem = await CreateOrderItemFromCreateRequestAsync(itemRequest, salesOrder.Id, sequence, salesOrder.OrderNumber);
            salesOrder.OrderItems.Add(orderItem);
            sequence++;
        }

        _context.SalesOrders.Add(salesOrder);
        await _context.SaveChangesAsync();

        await RefreshByOrderIdAsync(salesOrder.Id);

        _logger.LogInformation("创建订单成功: {OrderNumber}", salesOrder.OrderNumber);

        await _operationLogService.AddLogAsync("Order", salesOrder.Id, "创建", $"订单号={salesOrder.OrderNumber}, 客户={salesOrder.CustomerShortName}");

        return new SalesOrderListDto
        {
            Id = salesOrder.Id,
            OrderNumber = salesOrder.OrderNumber,
            SignDate = salesOrder.SignDate,
            CustomerShortName = salesOrder.CustomerShortName,
            Salesman = salesOrder.Salesman,
            Status = salesOrder.Status,
            RowVersion = salesOrder.RowVersion
        };
    }

    /// <summary>
    /// 订单头变更（客户/业务员/终端客户/签单日期/订单号）影响工单执行状况 G1 客户快照
    /// 与用料计划总览（产能工量），在 OrderListSummary 刷新后连带刷新。
    /// </summary>
    private async Task RefreshExecutionAndListSummaryAsync(string? oldOrderNumber, string orderNumber)
    {
        try
        {
            // 工单执行状况按工单号刷新（订单号变更时新旧都刷，WorkOrders.SalesOrderNo 可能仍指向旧号）
            var woNos = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => w.SalesOrderNo == orderNumber
                    || (oldOrderNumber != null && w.SalesOrderNo == oldOrderNumber))
                .Select(w => w.WorkOrderNo)
                .ToListAsync();
            if (_scopeFactory != null)
            {
                using var scope = _scopeFactory.CreateScope();
                if (woNos.Count > 0)
                {
                    var execService = scope.ServiceProvider.GetRequiredService<IWorkOrderExecutionService>();
                    await execService.RefreshByWorkOrderNosAsync(woNos);
                }
            }

            // 用料计划总览按订单号刷新（新旧都刷）
            if (_listSummaryService != null)
            {
                if (!string.IsNullOrEmpty(orderNumber))
                    await _listSummaryService.RefreshBySalesOrderAsync(orderNumber);
                if (oldOrderNumber != null && !string.Equals(oldOrderNumber, orderNumber, StringComparison.OrdinalIgnoreCase))
                    await _listSummaryService.RefreshBySalesOrderAsync(oldOrderNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "订单头变更读模型刷新失败（不影响主流程）: OrderNumber={OrderNumber}", orderNumber);
        }
    }

    public async Task<SalesOrderListDto> UpdateAsync(int id, UpdateSalesOrderRequest request)
    {
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.Id == id);

        if (salesOrder == null)
            throw new BusinessException("订单不存在");

        var oldOrderNumber = salesOrder.OrderNumber;

        if (!string.IsNullOrEmpty(request.OrderNumber) && request.OrderNumber != salesOrder.OrderNumber)
        {
            if (await _context.SalesOrders.AnyAsync(so => so.OrderNumber == request.OrderNumber && so.Id != id))
                throw new BusinessException("订单号已存在");
            salesOrder.OrderNumber = request.OrderNumber;
        }

        if (request.SignDate.HasValue)
            salesOrder.SignDate = request.SignDate.Value;

        if (request.CustomerShortName != null)
            salesOrder.CustomerShortName = request.CustomerShortName;

        if (request.Salesman != null)
            salesOrder.Salesman = request.Salesman;

        if (request.Status.HasValue)
        {
            var newStatus = request.Status.Value;

            if (!CanTransitionTo(salesOrder.Status, newStatus))
                throw new BusinessException($"不允许从 {GetStatusText(salesOrder.Status)} 变更为 {GetStatusText(newStatus)}");

            salesOrder.Status = newStatus;
        }

        // 订单号变更 → 级联同步冗余副本（项次 + 技术要求）
        //   ⚠️ 两处冗余列都是数据工具复合键的实体侧来源，漂移会让导入匹配不到既有行 → 静默新增重复数据。
        if (oldOrderNumber != salesOrder.OrderNumber)
        {
            var items = await _context.OrderItems
                .Where(oi => oi.SalesOrderId == id)
                .ToListAsync();
            foreach (var oi in items)
                oi.OrderNumber = salesOrder.OrderNumber;

            if (items.Count > 0)
            {
                var orderItemIds = items.Select(oi => oi.Id).ToList();
                var requirements = await _context.ProductRequirements
                    .Where(pr => orderItemIds.Contains(pr.OrderItemId))
                    .ToListAsync();
                foreach (var pr in requirements)
                    pr.OrderNo = salesOrder.OrderNumber;
            }
        }

        _context.Entry(salesOrder).Property(x => x.RowVersion).OriginalValue = request.RowVersion;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("订单已被其他用户修改，请刷新后重试");
        }

        await RefreshByOrderIdAsync(salesOrder.Id);
        await RefreshExecutionAndListSummaryAsync(oldOrderNumber, salesOrder.OrderNumber);

        // 记录变更日志
        var updateChanges = new List<string>();
        if (!string.IsNullOrEmpty(request.OrderNumber) && request.OrderNumber != salesOrder.OrderNumber)
            updateChanges.Add($"订单号变更");
        if (request.Status.HasValue)
            updateChanges.Add($"状态: {GetStatusText(request.Status.Value)}");
        if (updateChanges.Count > 0)
            await _operationLogService.AddLogAsync("Order", id, "变更", string.Join("; ", updateChanges));

        return new SalesOrderListDto
        {
            Id = salesOrder.Id,
            OrderNumber = salesOrder.OrderNumber,
            SignDate = salesOrder.SignDate,
            CustomerShortName = salesOrder.CustomerShortName,
            Salesman = salesOrder.Salesman,
            Status = salesOrder.Status,
            RowVersion = salesOrder.RowVersion
        };
    }

    public async Task DeleteAsync(int id)
    {
        var salesOrder = await _context.SalesOrders
            .Include(so => so.OrderItems)
                .ThenInclude(oi => oi.ProductRequirement)
            .FirstOrDefaultAsync(so => so.Id == id);

        if (salesOrder == null)
            throw new BusinessException("订单不存在");

        // 1. 使用事务确保数据一致性（包含查询和写入）
        int workOrderCount = 0;
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 2. 物理删除订单（级联删除订单项次和产品要求）
                _context.SalesOrders.Remove(salesOrder);

                // 4. 物理删除关联工单（在事务内查询和删除，避免并发窗口）
                var workOrders = await _context.WorkOrders
                    .Where(wo => wo.SalesOrderNo == salesOrder.OrderNumber)
                    .ToListAsync();

                workOrderCount = workOrders.Count;

                if (workOrderCount > 0)
                {
                    // 先级联删除工单关联的用料计划（无FK约束，需手动清理）
                    var woIds = workOrders.Select(w => w.Id).ToList();
                    var workOrderNos = workOrders.Select(w => w.WorkOrderNo).ToHashSet();
                    var semiPlans = await _context.PurchaseSemiPlans.Where(p => woIds.Contains(p.WorkOrderId)).ToListAsync();
                    var finishPlans = await _context.PurchaseFinishedPlans.Where(p => woIds.Contains(p.WorkOrderId)).ToListAsync();
                    var piercingPlans = await _context.RoundBarPiercingPlans.Where(p => woIds.Contains(p.WorkOrderId)).ToListAsync();
                    if (semiPlans.Any()) _context.PurchaseSemiPlans.RemoveRange(semiPlans);
                    if (finishPlans.Any()) _context.PurchaseFinishedPlans.RemoveRange(finishPlans);
                    if (piercingPlans.Any()) _context.RoundBarPiercingPlans.RemoveRange(piercingPlans);

                    // 清理定尺工单行与需求调整行（无FK约束，需手动清理，与 WorkOrderService 单删口径一致）
                    var fixedLengthRows = await _context.FixedLengthWorkOrders
                        .Where(f => woIds.Contains(f.WorkOrderId)).ToListAsync();
                    if (fixedLengthRows.Any()) _context.FixedLengthWorkOrders.RemoveRange(fixedLengthRows);
                    var demandAdjRows = await _context.Set<OrderDemandAdjustment>()
                        .Where(d => woIds.Contains(d.WorkOrderId)).ToListAsync();
                    if (demandAdjRows.Any()) _context.Set<OrderDemandAdjustment>().RemoveRange(demandAdjRows);

                    // 清理读模型行（事务内执行，避免残留脏数据）
                    var delListRows = await _context.Set<WorkOrderListSummary>()
                        .Where(s => woIds.Contains(s.WorkOrderId)).ToListAsync();
                    if (delListRows.Count != 0)
                        _context.Set<WorkOrderListSummary>().RemoveRange(delListRows);
                    var delExecRows = await _context.Set<WorkOrderExecutionSummary>()
                        .Where(s => woIds.Contains(s.WorkOrderId)).ToListAsync();
                    if (delExecRows.Count != 0)
                        _context.Set<WorkOrderExecutionSummary>().RemoveRange(delExecRows);

                    _context.WorkOrders.RemoveRange(workOrders);
                }

                await _context.SaveChangesAsync();

                // 5. 生成统一通知（告知已自动清理工单）
                if (workOrderCount > 0)
                {
                    await _notificationService.CreateAsync(
                        "OrderDeleted",
                        string.Empty,
                        $"⚠️ 订单 {salesOrder.OrderNumber} 已删除，已自动清理 {workOrderCount} 个关联工单。"
                    );
                }

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // 6. 刷新读模型（事务已提交，在 using 块之外执行）
        await RefreshByOrderIdAsync(salesOrder.Id);

        await _operationLogService.AddLogAsync("Order", id, "删除", $"订单号={salesOrder.OrderNumber}");

        _logger.LogInformation("订单 {OrderNumber} 已被删除，同时自动清理了 {Count} 个关联工单",
            salesOrder.OrderNumber, workOrderCount);
    }

    #endregion

    #region 项次管理

    public async Task DeleteItemAsync(int orderId, int itemId)
    {
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.Id == orderId);

        if (salesOrder == null)
            throw new BusinessException("订单不存在");

        var orderItem = await _context.OrderItems
            .Include(oi => oi.ProductRequirement)
            .FirstOrDefaultAsync(oi => oi.Id == itemId && oi.SalesOrderId == orderId);

        if (orderItem == null)
            throw new BusinessException("订单项次不存在");

        _context.OrderItems.Remove(orderItem);

        // 更新订单的最后项次变更时间
        salesOrder.LastItemChangeTime = DateTimeOffset.Now;
        _context.Entry(salesOrder).Property(x => x.LastItemChangeTime).IsModified = true;

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            await _context.SaveChangesAsync();
            await CreateItemChangedNotificationIfNeededAsync(orderId);
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        await _operationLogService.AddLogAsync("Order", orderId, "变更", $"删除项次: {orderItem.Sequence}");

        // 项次变更后先标记工单为"待修正"，再刷新读模型
        await MarkWorkOrdersPendingAsync(salesOrder.OrderNumber);

        // 读模型刷新（由原 RefreshByOrderAsync 整单批量刷新改为按订单 RefreshByOrderIdAsync 增量刷新）
        await RefreshByOrderIdAsync(orderId);

        // 刷新用料计划总览读模型（工单状态变更后同步）
        if (_listSummaryService != null)
            await _listSummaryService.RefreshBySalesOrderAsync(salesOrder.OrderNumber);
    }

    public async Task<SaveAllOrderResponse> SaveAllAsync(int id, SaveAllOrderRequest request)
    {
        // 1. 加载订单（含全部现有项次）
        var salesOrder = await _context.SalesOrders
            .Include(so => so.OrderItems)
            .FirstOrDefaultAsync(so => so.Id == id);
        if (salesOrder == null)
            throw new BusinessException("订单不存在");
        var oldOrderNumber = salesOrder.OrderNumber;
        // 2. RowVersion 乐观并发检查
        _context.Entry(salesOrder).Property(x => x.RowVersion).OriginalValue = request.RowVersion;

        // 3. 批量加载引用数据（消除 N+1）
        var allStandardNos = request.NewItems.Concat(request.UpdatedItems)
            .Select(i => i.StandardNo).Distinct().ToList();
        var allGradeNames = request.NewItems.Concat(request.UpdatedItems)
            .Select(i => i.StandardGrade).Distinct().ToList();

        var srDict = allStandardNos.Any()
            ? await _context.StandardRegisters.Where(sr => allStandardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);
        var gradeDict = allGradeNames.Any()
            ? (await _context.StandardGradeMappings.Where(sgm => allGradeNames.Contains(sgm.StandardGrade))
                .ToListAsync())
                .GroupBy(sgm => sgm.StandardGrade, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, StandardGradeMapping>();

        var existingItems = salesOrder.OrderItems.ToDictionary(oi => oi.Id);

        // 4. 验证
        foreach (var deleteId in request.DeletedItemIds)
            if (!existingItems.ContainsKey(deleteId))
                throw new BusinessException($"要删除的项次 ID={deleteId} 不存在");

        var remainingCount = existingItems.Count - request.DeletedItemIds.Count + request.NewItems.Count;
        if (remainingCount < 1)
            throw new BusinessException("订单至少需要包含一个项次");

        foreach (var itemReq in request.NewItems.Concat(request.UpdatedItems))
        {
            if (!srDict.ContainsKey(itemReq.StandardNo))
                throw new BusinessException($"标准号 '{itemReq.StandardNo}' 不存在");
            if (!gradeDict.ContainsKey(itemReq.StandardGrade))
                throw new BusinessException($"标准牌号 '{itemReq.StandardGrade}' 不存在");
            ValidateLengthStatus(itemReq.LengthStatus, itemReq.MinLength, itemReq.MaxLength);
            // 「圆棒」无壁厚：非圆棒时壁厚必须大于0（与单条新建同一口径）
            if (!IsRoundBar(itemReq.PipeManufacturingType)
                && OrderItemDerivationHelper.NormalizeDecimal(itemReq.WallThickness) <= 0)
                throw new BusinessException("壁厚必须大于0");
        }

        // 5. 单事务处理
        var newItemIdMap = new Dictionary<int, int>();
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 5a. 删除项次
                foreach (var deleteId in request.DeletedItemIds)
                    _context.OrderItems.Remove(existingItems[deleteId]);

                // 5b. 更新现有项次
                var keptItemIds = existingItems.Keys.Where(id => !request.DeletedItemIds.Contains(id)).ToHashSet();
                var existingSequences = existingItems.Values
                    .Where(oi => keptItemIds.Contains(oi.Id))
                    .Select(oi => oi.Sequence)
                    .ToHashSet();

                foreach (var updateReq in request.UpdatedItems)
                {
                    if (!existingItems.TryGetValue(updateReq.Id, out var orderItem))
                        throw new BusinessException($"要更新的项次 ID={updateReq.Id} 不存在");

                    var gradeMapping = gradeDict[updateReq.StandardGrade];

                    // Sequence 冲突检查（排除自身）
                    if (updateReq.Sequence != orderItem.Sequence)
                    {
                        var otherOccupied = existingItems.Values
                            .Any(oi => oi.Id != updateReq.Id && keptItemIds.Contains(oi.Id) && oi.Sequence == updateReq.Sequence);
                        if (otherOccupied)
                            throw new BusinessException($"项次号 {updateReq.Sequence} 已被其他项次占用");
                        orderItem.Sequence = updateReq.Sequence;
                    }

                    // 归一化 + 计算
                    var normalizedOd = OrderItemDerivationHelper.NormalizeDecimal(updateReq.OuterDiameter);
                    var normalizedWt = OrderItemDerivationHelper.NormalizeDecimal(updateReq.WallThickness);
                    var normalizedOdNeg = OrderItemDerivationHelper.NormalizeDecimal(updateReq.OuterDiameterNegative);
                    var normalizedOdPos = OrderItemDerivationHelper.NormalizeDecimal(updateReq.OuterDiameterPositive);
                    var normalizedWtNeg = OrderItemDerivationHelper.NormalizeDecimal(updateReq.WallThicknessNegative);
                    var normalizedWtPos = OrderItemDerivationHelper.NormalizeDecimal(updateReq.WallThicknessPositive);
                    var normalizedCw = OrderItemDerivationHelper.NormalizeDecimal(updateReq.ContractWeight);

                    var meters = OrderItemDerivationHelper.ComputeMeters(updateReq.LengthStatus, updateReq.MaxLength, updateReq.Quantity, updateReq.Meters);
                    var metersValue = meters ?? 0m;
                    // 「圆棒」为实心料，不适用管材理算公式 → 理算重量恒 0，不参与重量比对
                    var theoreticalWeight = IsRoundBar(updateReq.PipeManufacturingType)
                        ? 0m
                        : OrderItemDerivationHelper.ComputeTheoreticalWeight(
                            gradeMapping.Density, normalizedOd, normalizedWt,
                            normalizedOdNeg, normalizedOdPos, normalizedWtNeg, normalizedWtPos, metersValue);

                    if (updateReq.LengthStatus == LengthStatus.Fixed && theoreticalWeight > 0)
                    {
                        var lowerBound = await GetConfigAsync("ContractWeight", "LowerBound", 0.94m);
                        var upperBound = await GetConfigAsync("ContractWeight", "UpperBound", 1.06m);
                        ValidateContractWeightAgainstTheoreticalWeight(normalizedCw, theoreticalWeight, lowerBound, upperBound);
                    }

                    SetOrderItemFields(orderItem,
                        deliveryDate: updateReq.DeliveryDate, delayPenalty: updateReq.DelayPenalty,
                        settlementMethod: updateReq.SettlementMethod, pipeManufacturingType: updateReq.PipeManufacturingType,
                        standardNo: updateReq.StandardNo, deliveryState: updateReq.DeliveryState,
                        deliveryStateAppendix: updateReq.DeliveryStateAppendix,
                        standardGrade: updateReq.StandardGrade, plantGrade: gradeMapping.PlantGrade,
                        density: gradeMapping.Density, outerDiameter: normalizedOd, wallThickness: normalizedWt,
                        specification: OrderItemDerivationHelper.ComputeSpecification(updateReq.PipeManufacturingType, normalizedOd, normalizedWt),
                        outerDiameterNegative: normalizedOdNeg, outerDiameterPositive: normalizedOdPos,
                        wallThicknessNegative: normalizedWtNeg, wallThicknessPositive: normalizedWtPos,
                        lengthStatus: updateReq.LengthStatus, minLength: updateReq.MinLength,
                        maxLength: CalculateMaxLength(updateReq.LengthStatus, updateReq.MinLength, updateReq.MaxLength),
                        quantity: updateReq.Quantity, meters: meters, contractWeight: normalizedCw,
                        theoreticalWeight: theoreticalWeight, remark: updateReq.Remark,
                        pricingUnit: updateReq.PricingUnit, unitPrice: updateReq.UnitPrice, totalPrice: updateReq.TotalPrice);
                }

                // 5c. 新增项次
                var allNewItems = new List<(int Index, OrderItem Entity)>();
                var nextSequence = existingSequences.Any() ? existingSequences.Max() + 1 : 1;
                // 考虑更新后的 Sequence 可能占用更大的值
                foreach (var u in request.UpdatedItems)
                    if (u.Sequence >= nextSequence) nextSequence = u.Sequence + 1;

                for (int i = 0; i < request.NewItems.Count; i++)
                {
                    var newReq = request.NewItems[i];
                    var gradeMapping = gradeDict[newReq.StandardGrade];
                    var sequence = nextSequence + i;

                    var orderItem = new OrderItem { SalesOrderId = salesOrder.Id, Sequence = sequence };
                    var normalizedOd = OrderItemDerivationHelper.NormalizeDecimal(newReq.OuterDiameter);
                    var normalizedWt = OrderItemDerivationHelper.NormalizeDecimal(newReq.WallThickness);
                    var normalizedOdNeg = OrderItemDerivationHelper.NormalizeDecimal(newReq.OuterDiameterNegative);
                    var normalizedOdPos = OrderItemDerivationHelper.NormalizeDecimal(newReq.OuterDiameterPositive);
                    var normalizedWtNeg = OrderItemDerivationHelper.NormalizeDecimal(newReq.WallThicknessNegative);
                    var normalizedWtPos = OrderItemDerivationHelper.NormalizeDecimal(newReq.WallThicknessPositive);
                    var normalizedCw = OrderItemDerivationHelper.NormalizeDecimal(newReq.ContractWeight);

                    var meters = OrderItemDerivationHelper.ComputeMeters(newReq.LengthStatus, newReq.MaxLength, newReq.Quantity, newReq.Meters);
                    var metersValue = meters ?? 0m;
                    // 「圆棒」为实心料，不适用管材理算公式 → 理算重量恒 0，不参与重量比对
                    var theoreticalWeight = IsRoundBar(newReq.PipeManufacturingType)
                        ? 0m
                        : OrderItemDerivationHelper.ComputeTheoreticalWeight(
                            gradeMapping.Density, normalizedOd, normalizedWt,
                            normalizedOdNeg, normalizedOdPos, normalizedWtNeg, normalizedWtPos, metersValue);

                    if (newReq.LengthStatus == LengthStatus.Fixed && theoreticalWeight > 0)
                    {
                        var lowerBound = await GetConfigAsync("ContractWeight", "LowerBound", 0.94m);
                        var upperBound = await GetConfigAsync("ContractWeight", "UpperBound", 1.06m);
                        ValidateContractWeightAgainstTheoreticalWeight(normalizedCw, theoreticalWeight, lowerBound, upperBound);
                    }

                    SetOrderItemFields(orderItem,
                        deliveryDate: newReq.DeliveryDate, delayPenalty: newReq.DelayPenalty,
                        settlementMethod: newReq.SettlementMethod, pipeManufacturingType: newReq.PipeManufacturingType,
                        standardNo: newReq.StandardNo, deliveryState: newReq.DeliveryState,
                        deliveryStateAppendix: newReq.DeliveryStateAppendix,
                        standardGrade: newReq.StandardGrade, plantGrade: gradeMapping.PlantGrade,
                        density: gradeMapping.Density, outerDiameter: normalizedOd, wallThickness: normalizedWt,
                        specification: OrderItemDerivationHelper.ComputeSpecification(newReq.PipeManufacturingType, normalizedOd, normalizedWt),
                        outerDiameterNegative: normalizedOdNeg, outerDiameterPositive: normalizedOdPos,
                        wallThicknessNegative: normalizedWtNeg, wallThicknessPositive: normalizedWtPos,
                        lengthStatus: newReq.LengthStatus, minLength: newReq.MinLength,
                        maxLength: CalculateMaxLength(newReq.LengthStatus, newReq.MinLength, newReq.MaxLength),
                        quantity: newReq.Quantity, meters: meters, contractWeight: normalizedCw,
                        theoreticalWeight: theoreticalWeight, remark: newReq.Remark,
                        pricingUnit: newReq.PricingUnit, unitPrice: newReq.UnitPrice, totalPrice: newReq.TotalPrice);

                    _context.OrderItems.Add(orderItem);
                    allNewItems.Add((i, orderItem));
                }

                // 5d. 更新订单头
                if (!string.IsNullOrEmpty(request.OrderNumber) && request.OrderNumber != salesOrder.OrderNumber)
                {
                    if (await _context.SalesOrders.AnyAsync(so => so.OrderNumber == request.OrderNumber && so.Id != id))
                        throw new BusinessException("订单号已存在");
                    salesOrder.OrderNumber = request.OrderNumber;
                }

                // 5d-1. 冗余订单号同步（项次 + 技术要求）
                //   ⚠️ OrderItem.OrderNumber / ProductRequirement.OrderNo 都是数据工具复合键的实体侧来源，
                //      必须始终等于订单头；一旦漂移，导入按「订单号|项次号」匹配不到既有行 → 静默新增重复数据。
                foreach (var oi in salesOrder.OrderItems)
                    oi.OrderNumber = salesOrder.OrderNumber;
                foreach (var (_, newItem) in allNewItems)
                    newItem.OrderNumber = salesOrder.OrderNumber;

                if (oldOrderNumber != salesOrder.OrderNumber)
                {
                    // 本方法未 Include ProductRequirement，按项次 ID 批量补正
                    var orderItemIds = salesOrder.OrderItems.Select(oi => oi.Id).ToList();
                    if (orderItemIds.Count > 0)
                    {
                        var requirements = await _context.ProductRequirements
                            .Where(pr => orderItemIds.Contains(pr.OrderItemId))
                            .ToListAsync();
                        foreach (var pr in requirements)
                            pr.OrderNo = salesOrder.OrderNumber;
                    }
                }

                if (request.SignDate.HasValue)
                    salesOrder.SignDate = request.SignDate.Value;
                if (request.CustomerShortName != null)
                    salesOrder.CustomerShortName = request.CustomerShortName;

                if (request.Salesman != null)
                    salesOrder.Salesman = request.Salesman;

                salesOrder.LastItemChangeTime = DateTimeOffset.Now;
                _context.Entry(salesOrder).Property(x => x.LastItemChangeTime).IsModified = true;

                // 5e. SaveChanges（触发 RowVersion 乐观并发检查）
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException)
                {
                    throw new BusinessException("订单已被其他用户修改，请刷新后重试");
                }

                // 5f. 构建新项次 ID 映射（SaveChanges 后 EF 自动填入 Id）
                foreach (var (index, entity) in allNewItems)
                    newItemIdMap[index] = entity.Id;

                // 5g. 统一创建通知（仅在订单状态为 Confirmed 时，同一事务内）
                await CreateItemChangedNotificationIfNeededAsync(salesOrder.Id);

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // 6. 构建响应（在事务 using 块外执行，避免已提交事务不可用）
        _logger.LogInformation("批量保存订单成功: {OrderNumber}, 新增={NewCount}, 更新={UpdateCount}, 删除={DeleteCount}",
            salesOrder.OrderNumber, request.NewItems.Count, request.UpdatedItems.Count, request.DeletedItemIds.Count);

        await _operationLogService.AddLogAsync("Order", id, "变更",
            $"批量保存: 新增{request.NewItems.Count}项, 更新{request.UpdatedItems.Count}项, 删除{request.DeletedItemIds.Count}项");

        var resultItems = salesOrder.OrderItems
            .Where(oi => !request.DeletedItemIds.Contains(oi.Id))
            .Select(oi => new OrderItemSaveResult
            {
                Id = oi.Id,
                Sequence = oi.Sequence,
                Meters = oi.Meters ?? 0m,
                TheoreticalWeight = oi.TheoreticalWeight
            })
            .OrderBy(r => r.Sequence)
            .ToList();

        // 刷新读模型
        await RefreshByOrderIdAsync(salesOrder.Id);

        // 自动触发工单状态检测
        if (_workOrderService != null)
            await _workOrderService.CheckAndUpdateWorkOrderStatusAsync(salesOrder.Id);

        return new SaveAllOrderResponse
        {
            RowVersion = salesOrder.RowVersion,
            NewItemIdMap = newItemIdMap,
            Items = resultItems
        };

    }

    #endregion

    /// <summary>
    /// 获取所有订单列表数据（无分页，供客户端筛选排序）
    /// </summary>
    public async Task<List<SalesOrderListDto>> GetAllListAsync()
    {
        var summaries = await _context.Set<OrderListSummary>()
            .AsNoTracking()
            .Where(s => s.Status == SalesOrderStatus.Pending || s.Status == SalesOrderStatus.Confirmed)
            .ToListAsync();

        var orderIds = summaries.Select(s => s.OrderId).ToList();
        var salesOrderRowVersions = await _context.SalesOrders
            .AsNoTracking()
            .Where(so => orderIds.Contains(so.Id))
            .ToDictionaryAsync(so => so.Id, so => so.RowVersion);

        return summaries.Select(s => new SalesOrderListDto
        {
            Id = s.OrderId,
            OrderNumber = s.OrderNumber,
            SignDate = s.SignDate,
            CustomerShortName = s.CustomerShortName,
            Salesman = s.Salesman,
            DeliveryStart = s.DeliveryStart,
            DeliveryEnd = s.DeliveryEnd,
            HasDelayPenalty = s.HasDelayPenalty,
            TotalContractWeight = s.TotalContractWeight,
            ItemCount = s.ItemCount,
            Status = s.Status,
            RowVersion = salesOrderRowVersions.GetValueOrDefault(s.OrderId) ?? Array.Empty<byte>(),
            HasTechnicalRequirement = s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount,
            FirstOrderItemId = s.FirstOrderItemId,
            LastChangeDate = s.LastChangeDate,
            ScheduleStage = s.ScheduleStage,
            UrgencyLevel = s.UrgencyLevel,
            EstimatedCompletionDate = s.EstimatedCompletionDate,
            FinishedInboundWeight = s.FinishedInboundWeight,
            FinishedOutboundWeight = s.FinishedOutboundWeight,
            FinishedStockWeight = s.FinishedStockWeight,
            BusinessCompleted = s.BusinessCompleted
        }).ToList();
    }

    // ========== 读模型刷新 ==========

    public async Task RefreshAllAsync()
    {
        // 全量删除后重新插入
        // 必须先落库再逐个重建：否则被跟踪为 Deleted 的实体会在 RefreshByOrderIdAsync
        // 的 existing 查询中命中，导致首个订单走入删除路径而丢失读模型行。
        _context.Set<OrderListSummary>().RemoveRange(await _context.Set<OrderListSummary>().ToListAsync());
        await _context.SaveChangesAsync();

        var orderIds = await _context.SalesOrders.Select(so => so.Id).ToListAsync();
        foreach (var orderId in orderIds)
        {
            await RefreshByOrderIdAsync(orderId);
        }
    }

    /// <summary>
    /// 标记指定订单号下所有已确定工单为"待修正"
    /// 在订单项次变更后调用，替代定时任务的检测逻辑
    /// </summary>
    private async Task MarkWorkOrdersPendingAsync(string orderNumber)
    {
        var pendingWorkOrders = await _context.WorkOrders
            .Where(wo => wo.SalesOrderNo == orderNumber
                      && wo.Status == WorkOrderStatus.Confirmed)
            .ToListAsync();
        if (pendingWorkOrders.Count > 0)
        {
            foreach (var wo in pendingWorkOrders)
                wo.Status = WorkOrderStatus.Pending;
            await _context.SaveChangesAsync();
        }
    }

    public async Task RefreshByOrderIdAsync(int orderId)
    {
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .Include(so => so.OrderItems)
                .ThenInclude(oi => oi.ProductRequirement)
            .FirstOrDefaultAsync(so => so.Id == orderId);

        if (salesOrder == null)
        {
            var existing = await _context.Set<OrderListSummary>()
                .FirstOrDefaultAsync(s => s.OrderId == orderId);
            if (existing != null)
            {
                _context.Set<OrderListSummary>().Remove(existing);
                await _context.SaveChangesAsync();
            }
            return;
        }

        var items = salesOrder.OrderItems.ToList();
        var deliveryStart = items.MinBy(oi => oi.DeliveryDate)?.DeliveryDate;
        var deliveryEnd = items.MaxBy(oi => oi.DeliveryDate)?.DeliveryDate;

        // 从 WorkOrderExecutionSummary 聚合工单执行数据
        var executionSummaries = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(e => e.SalesOrderNo == salesOrder.OrderNumber)
            .ToListAsync();

        int? scheduleStage = null;
        string? urgencyLevel = null;
        DateTime? estimatedCompletionDate = null;

        if (executionSummaries.Count > 0)
        {
            // ScheduleStage: 工单暂停(0) > 原料锁定(2) > 生产执行(3) > 成品检验(4) > 工单完成(1)
            if (executionSummaries.Any(e => e.ScheduleStage == 0))
                scheduleStage = 0;
            else if (executionSummaries.Any(e => e.ScheduleStage == 2))
                scheduleStage = 2;
            else if (executionSummaries.Any(e => e.ScheduleStage == 3))
                scheduleStage = 3;
            else if (executionSummaries.Any(e => e.ScheduleStage == 4))
                scheduleStage = 4;
            else
                scheduleStage = 1;

            // UrgencyLevel: 取最紧急（按 UrgencyLevelKeys.All 顺序 A+ > A > B > C > D > E，先归一为英文 Key 再比等级）
            var nonEmpty = executionSummaries
                .Select(e => UrgencyLevelKeys.ToKey(e.UrgencyLevel))
                .Where(k => k != null)
                .OrderBy(k => Array.IndexOf(UrgencyLevelKeys.All, k!))
                .Select(k => k!)
                .FirstOrDefault();
            urgencyLevel = nonEmpty;

            // EstimatedCompletionDate: 工单完成取成品入库截止日最大值（实际入库完成时点），其余取预计生产完成日最大值
            if (scheduleStage == 1)
            {
                estimatedCompletionDate = executionSummaries
                    .Where(e => e.WarehousingEndDate.HasValue)
                    .Select(e => e.WarehousingEndDate!.Value)
                    .DefaultIfEmpty()
                    .Max();
            }
            else
            {
                estimatedCompletionDate = executionSummaries
                    .Where(e => e.EstimatedProcessCompletionDate.HasValue)
                    .Select(e => e.EstimatedProcessCompletionDate!.Value)
                    .DefaultIfEmpty()
                    .Max();
            }
        }

        // ========== 成品数据聚合（入库/出库/库存） ==========
        // 口径与「工单执行读模型·成品入库」组统一（2026-11-26 用户拍板）：
        //   成品入库量 = 订单下各工单「有效入库」之和（订单成品检验入库 + 免检转入入库，临界不计）；
        //   成品出库量 = FG 正规销售出库；
        //   成品库存量 = FG 订单成品批当前剩余（不变）。
        // 入库量直接取工单执行读模型，避免两处口径漂移。
        var finishedInboundWeight = executionSummaries.Sum(e => e.WarehousingTotalWeight);

        // FG 订单成品批（用于 FG 正规销售出库 + FG 库存快照）；
        // 批次归属工单 = 生产批次工单 ?? 入库工单，与工单执行读模型同源（借料场景）。
        // 2026-12-06 免检转入：备料成品区（无归属工单）转出给目标工单后归目标工单，不再按源生产批工单归集。
        var orderWorkOrderMap = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => w.SalesOrderNo == salesOrder.OrderNumber)
            .Select(w => new { w.WorkOrderNo, w.DeliveryState, w.DeliveryStateAppendix })
            .ToListAsync();
        var orderWoNos = orderWorkOrderMap.Select(x => x.WorkOrderNo).ToList();
        var woStateMap = orderWorkOrderMap.ToDictionary(x => x.WorkOrderNo, v => v, StringComparer.OrdinalIgnoreCase);

        var finishedBatchRows = await (
            from ib in _context.InventoryBatches.AsNoTracking()
            join pb in _context.ProductionBatches.AsNoTracking()
                on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
            from pb in pbs.DefaultIfEmpty()
            join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
            where wh.Code == WarehouseCodes.FinishedGoods
                && ib.MaterialForm == MaterialForm.Finished
                && ib.QualityStatus == QualityStatus.Qualified
                && (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                        ? ib.WorkOrderNo
                        : (pb.WorkOrderNo ?? ib.WorkOrderNo)) != null
                && orderWoNos.Contains((ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                        ? ib.WorkOrderNo
                        : (pb.WorkOrderNo ?? ib.WorkOrderNo))!)
            select new
            {
                ib.Id,
                ib.RemainingWeight,
                AttrWorkOrderNo = (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                    ? ib.WorkOrderNo
                    : (pb.WorkOrderNo ?? ib.WorkOrderNo))!,
                ib.ManufacturingStatus,
                ib.ManufacturingStatusAppendix
            })
            .ToListAsync();

        // 成品归属必须为「订单成品」；临界成品（Critical）/ 备料（Stock）一律不计入
        var finishedBatches = finishedBatchRows
            .Where(x => woStateMap.TryGetValue(x.AttrWorkOrderNo, out var w)
                && OrderMatchHelper.Resolve(
                    MaterialForm.Finished,
                    x.AttrWorkOrderNo,
                    EnumHelper.TryParse<DeliveryState>(x.ManufacturingStatus),
                    x.ManufacturingStatusAppendix,
                    w.DeliveryState,
                    w.DeliveryStateAppendix) == OrderMatch.Order)
            .Select(x => new { x.Id, x.RemainingWeight })
            .ToList();

        var finishedStockWeight = finishedBatches.Sum(x => x.RemainingWeight);

        // 成品出库量 = FG 正规销售出库
        var finishedFgOutboundWeight = 0m;
        if (finishedBatches.Count > 0)
        {
            var finishedBatchIds = finishedBatches.Select(x => x.Id).ToList();
            finishedFgOutboundWeight = await _context.OutboundRecords
                .Where(r => r.OutboundType == OutboundType.SalesOut
                    && finishedBatchIds.Contains(r.InventoryBatchId))
                .SumAsync(r => r.OutboundWeight);
        }
        var finishedOutboundWeight = finishedFgOutboundWeight;

        // 业务完结：工单完成(1) 且 有有效入库 且 库存清零
        var businessCompleted = scheduleStage == 1 && finishedInboundWeight > 0m && finishedStockWeight == 0m;

        var existingSummary = await _context.Set<OrderListSummary>()
            .FirstOrDefaultAsync(s => s.OrderId == orderId);

        if (existingSummary != null)
        {
            existingSummary.OrderNumber = salesOrder.OrderNumber;
            existingSummary.SignDate = salesOrder.SignDate;
            existingSummary.CustomerShortName = salesOrder.CustomerShortName;
            existingSummary.Salesman = salesOrder.Salesman;
            existingSummary.DeliveryStart = deliveryStart;
            existingSummary.DeliveryEnd = deliveryEnd;
            existingSummary.HasDelayPenalty = items.Any(oi => oi.DelayPenalty);
            existingSummary.TotalContractWeight = (int)items.Sum(oi => oi.ContractWeight);
            existingSummary.ItemCount = items.Count;
            existingSummary.HasTechReqCount = items.Count(oi => oi.ProductRequirement != null);
            existingSummary.Status = salesOrder.Status;
            existingSummary.LastChangeDate = salesOrder.LastItemChangeTime?.DateTime;
            existingSummary.FirstOrderItemId = items.MinBy(oi => oi.Id)?.Id;
            existingSummary.ScheduleStage = scheduleStage;
            existingSummary.UrgencyLevel = urgencyLevel;
            existingSummary.EstimatedCompletionDate = estimatedCompletionDate;
            existingSummary.FinishedInboundWeight = finishedInboundWeight;
            existingSummary.FinishedOutboundWeight = finishedOutboundWeight;
            existingSummary.FinishedStockWeight = finishedStockWeight;
            existingSummary.BusinessCompleted = businessCompleted;
        }
        else
        {
            _context.Set<OrderListSummary>().Add(new OrderListSummary
            {
                OrderId = salesOrder.Id,
                OrderNumber = salesOrder.OrderNumber,
                SignDate = salesOrder.SignDate,
                CustomerShortName = salesOrder.CustomerShortName,
                Salesman = salesOrder.Salesman,
                DeliveryStart = deliveryStart,
                DeliveryEnd = deliveryEnd,
                HasDelayPenalty = items.Any(oi => oi.DelayPenalty),
                TotalContractWeight = (int)items.Sum(oi => oi.ContractWeight),
                ItemCount = items.Count,
                HasTechReqCount = items.Count(oi => oi.ProductRequirement != null),
                Status = salesOrder.Status,
                LastChangeDate = salesOrder.LastItemChangeTime?.DateTime,
                FirstOrderItemId = items.MinBy(oi => oi.Id)?.Id,
                ScheduleStage = scheduleStage,
                UrgencyLevel = urgencyLevel,
                EstimatedCompletionDate = estimatedCompletionDate,
                FinishedInboundWeight = finishedInboundWeight,
                FinishedOutboundWeight = finishedOutboundWeight,
                FinishedStockWeight = finishedStockWeight,
                BusinessCompleted = businessCompleted
            });
        }

        await _context.SaveChangesAsync();
    }

    #region Private Methods

    private async Task<OrderItem> CreateOrderItemFromCreateRequestAsync(CreateOrderItemRequest request, int salesOrderId, int sequence, string orderNumber)
    {
        var lowerBound = await GetConfigAsync("ContractWeight", "LowerBound", 0.94m);
        var upperBound = await GetConfigAsync("ContractWeight", "UpperBound", 1.06m);

        var gradeMapping = await _context.StandardGradeMappings
            .FirstOrDefaultAsync(sgm => sgm.StandardGrade == request.StandardGrade);
        if (gradeMapping == null)
            throw new BusinessException($"标准牌号 '{request.StandardGrade}' 不存在");

        ValidateLengthStatus(request.LengthStatus, request.MinLength, request.MaxLength);

        // 「圆棒」无壁厚：非圆棒时壁厚必须大于0（原 DTO 的 [Range] 校验已下移至此，以按物料名称分档）
        if (!IsRoundBar(request.PipeManufacturingType) && request.WallThickness <= 0)
            throw new BusinessException("壁厚必须大于0");

        var normalizedOuterDiameter = OrderItemDerivationHelper.NormalizeDecimal(request.OuterDiameter);
        var normalizedWallThickness = OrderItemDerivationHelper.NormalizeDecimal(request.WallThickness);
        var normalizedOuterDiameterNegative = OrderItemDerivationHelper.NormalizeDecimal(request.OuterDiameterNegative);
        var normalizedOuterDiameterPositive = OrderItemDerivationHelper.NormalizeDecimal(request.OuterDiameterPositive);
        var normalizedWallThicknessNegative = OrderItemDerivationHelper.NormalizeDecimal(request.WallThicknessNegative);
        var normalizedWallThicknessPositive = OrderItemDerivationHelper.NormalizeDecimal(request.WallThicknessPositive);
        var normalizedContractWeight = OrderItemDerivationHelper.NormalizeDecimal(request.ContractWeight);

        var meters = OrderItemDerivationHelper.ComputeMeters(request.LengthStatus, request.MaxLength, request.Quantity, request.Meters);
        var metersValue = meters ?? 0m;
        // 「圆棒」为实心料，不适用管材理算公式 → 理算重量恒 0，不参与重量比对
        var theoreticalWeight = IsRoundBar(request.PipeManufacturingType)
            ? 0m
            : OrderItemDerivationHelper.ComputeTheoreticalWeight(
                gradeMapping.Density,
                normalizedOuterDiameter,
                normalizedWallThickness,
                normalizedOuterDiameterNegative, normalizedOuterDiameterPositive,
                normalizedWallThicknessNegative, normalizedWallThicknessPositive,
                metersValue);

        // 验证合同重量与理算重量的关系（圆棒理算重量恒 0，本方法内已提前返回，天然不校验）
        if (request.LengthStatus == LengthStatus.Fixed && theoreticalWeight > 0)
        {
            ValidateContractWeightAgainstTheoreticalWeight(normalizedContractWeight, theoreticalWeight, lowerBound, upperBound);
        }

        // ⚠️ OrderNumber 冗余副本必须与订单头同源写入：数据工具按「订单号|项次号」复合键判断导入是覆盖还是新增，
        //    该列漏写会让界面建的项次在导入时匹配不到既有行（2026-11-04 缺陷）
        var item = new OrderItem { SalesOrderId = salesOrderId, Sequence = sequence, OrderNumber = orderNumber };
        SetOrderItemFields(item,
            deliveryDate: request.DeliveryDate,
            delayPenalty: request.DelayPenalty,
            settlementMethod: request.SettlementMethod,
            pipeManufacturingType: request.PipeManufacturingType,
            standardNo: request.StandardNo,
            deliveryState: request.DeliveryState,
            deliveryStateAppendix: request.DeliveryStateAppendix,
            standardGrade: request.StandardGrade,
            plantGrade: gradeMapping.PlantGrade,
            density: gradeMapping.Density,
            outerDiameter: normalizedOuterDiameter,
            wallThickness: normalizedWallThickness,
            specification: OrderItemDerivationHelper.ComputeSpecification(request.PipeManufacturingType, normalizedOuterDiameter, normalizedWallThickness),
            outerDiameterNegative: normalizedOuterDiameterNegative,
            outerDiameterPositive: normalizedOuterDiameterPositive,
            wallThicknessNegative: normalizedWallThicknessNegative,
            wallThicknessPositive: normalizedWallThicknessPositive,
            lengthStatus: request.LengthStatus,
            minLength: request.MinLength,
            maxLength: CalculateMaxLength(request.LengthStatus, request.MinLength, request.MaxLength),
            quantity: request.Quantity,
            meters: meters,
            contractWeight: normalizedContractWeight,
            theoreticalWeight: theoreticalWeight,
            remark: request.Remark,
            pricingUnit: request.PricingUnit, unitPrice: request.UnitPrice, totalPrice: request.TotalPrice);
        return item;
    }

    /// <summary>
    /// 验证长度状态
    /// </summary>
    private static void ValidateLengthStatus(LengthStatus lengthStatus, decimal? minLength, decimal? maxLength)
    {
        switch (lengthStatus)
        {
            case LengthStatus.Fixed:
                if (!minLength.HasValue || minLength <= 0)
                    throw new BusinessException("定尺时必须填写长度");

                // 新增：定尺模式下最小长度必须等于最大长度
                if (!maxLength.HasValue || maxLength.Value != minLength.Value)
                    throw new BusinessException("定尺模式下最小长度必须等于最大长度");
                break;

            case LengthStatus.Range:
                if (!minLength.HasValue || minLength <= 0 || !maxLength.HasValue || maxLength <= 0 || maxLength <= minLength)
                    throw new BusinessException("范围尺时必须填写最小长度和最大长度，且最大长度必须大于最小长度");
                break;
        }
    }

    /// <summary>
    /// 是否为「圆棒」（只登记不生产：外购车削后转售的实心料）。
    /// <para>圆棒无壁厚、不适用管材理算重量公式，故免「壁厚&gt;0」校验、理算重量恒 0、不做「合同重量 vs 理算重量」比对，规格只取外径。</para>
    /// </summary>
    private static bool IsRoundBar(PipeManufacturingType pipeManufacturingType)
        => pipeManufacturingType == PipeManufacturingType.RoundBar;

    /// <summary>
    /// 验证合同重量与理算重量的关系
    /// </summary>
    private static void ValidateContractWeightAgainstTheoreticalWeight(decimal contractWeight, decimal theoreticalWeight, decimal lowerBound, decimal upperBound)
    {
        if (theoreticalWeight <= 0) return;

        var ratio = contractWeight / theoreticalWeight;

        if (ratio < lowerBound)
        {
            throw new BusinessException($"合同重量 {contractWeight:G29} kg 低于理算重量 {theoreticalWeight:G29} kg 的{lowerBound * 100:F0}%，可能亏损");
        }

        if (ratio > upperBound)
        {
            throw new BusinessException($"合同重量 {contractWeight:G29} kg 高于理算重量 {theoreticalWeight:G29} kg 的{upperBound * 100:F0}%");
        }
    }

    private static decimal CalculateMaxLength(LengthStatus lengthStatus, decimal? minLength, decimal? maxLength)
    {
        switch (lengthStatus)
        {
            case LengthStatus.Fixed:
                return minLength ?? 0;
            case LengthStatus.Range:
                return maxLength ?? 0;
            default:
                return 0;
        }
    }

    private static void SetOrderItemFields(OrderItem item,
        DateTime deliveryDate, bool delayPenalty, SettlementMethod settlementMethod, PipeManufacturingType pipeManufacturingType,
        string standardNo, DeliveryState deliveryState, string? deliveryStateAppendix, string standardGrade, string plantGrade,
        decimal density, decimal outerDiameter, decimal wallThickness, string specification,
        decimal outerDiameterNegative, decimal outerDiameterPositive, decimal wallThicknessNegative,
        decimal wallThicknessPositive, LengthStatus lengthStatus, decimal? minLength, decimal? maxLength,
        int? quantity, decimal? meters, decimal contractWeight, decimal theoreticalWeight, string? remark,
        PricingUnit? pricingUnit, decimal? unitPrice, decimal? totalPrice)
    {
        item.DeliveryDate = deliveryDate;
        item.DelayPenalty = delayPenalty;
        item.SettlementMethod = settlementMethod;
        item.PipeManufacturingType = pipeManufacturingType;
        item.StandardNo = standardNo;
        item.DeliveryState = deliveryState;
        item.DeliveryStateAppendix = deliveryStateAppendix;
        item.StandardGrade = standardGrade;
        item.PlantGrade = plantGrade;
        item.Density = density;
        item.OuterDiameter = outerDiameter;
        item.WallThickness = wallThickness;
        item.Specification = specification;
        item.OuterDiameterNegative = outerDiameterNegative;
        item.OuterDiameterPositive = outerDiameterPositive;
        item.WallThicknessNegative = wallThicknessNegative;
        item.WallThicknessPositive = wallThicknessPositive;
        // 壁厚类型为派生字段：由壁厚上/下偏差自动推导（与数据工具导入路径共用同一份口径）
        item.WallThicknessType = WallThicknessTypeHelper.Compute(wallThicknessNegative, wallThicknessPositive);
        item.LengthStatus = lengthStatus;
        item.MinLength = minLength ?? item.MinLength;
        item.MaxLength = maxLength ?? item.MaxLength;
        item.Quantity = quantity ?? item.Quantity;
        // 取量口径统一收敛 1 位小数（前后端一致，保证 单价×取量=总价 无精度差异）
        var finalMeters = meters ?? item.Meters;
        item.Meters = finalMeters.HasValue ? Math.Round(finalMeters.Value, 1, MidpointRounding.AwayFromZero) : null;
        item.ContractWeight = Math.Round(contractWeight, 1, MidpointRounding.AwayFromZero);
        item.TheoreticalWeight = Math.Round(theoreticalWeight, 1, MidpointRounding.AwayFromZero);
        item.Remark = remark ?? item.Remark;
        item.PricingUnit = pricingUnit ?? item.PricingUnit;
        item.UnitPrice = unitPrice ?? item.UnitPrice;
        item.TotalPrice = totalPrice ?? item.TotalPrice;
    }

    /// <summary>
    /// 加载牌号映射表，用于从 StandardGradeMapping 取最新 PlantGrade/Density 覆盖 OrderItem 的冗余快照
    /// </summary>
    private async Task<Dictionary<string, StandardGradeMapping>> LoadGradeMappingsDictAsync(IEnumerable<OrderItem> orderItems)
    {
        var gradeNames = orderItems.Select(oi => oi.StandardGrade).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        if (gradeNames.Count == 0)
            return new Dictionary<string, StandardGradeMapping>();

        return (await _context.StandardGradeMappings
            .Where(sgm => gradeNames.Contains(sgm.StandardGrade))
            .ToListAsync())
            .GroupBy(sgm => sgm.StandardGrade, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    private static bool CanTransitionTo(SalesOrderStatus current, SalesOrderStatus target)
    {
        if (current == target) return true;
        if (current == SalesOrderStatus.Pending)
            return target == SalesOrderStatus.Confirmed;
        if (current == SalesOrderStatus.Confirmed)
            return false;
        return false;
    }

    private static string GetStatusText(SalesOrderStatus status) => EnumHelper.GetDisplayName(status);

    private async Task CreateItemChangedNotificationIfNeededAsync(int salesOrderId)
    {
        var salesOrder = await _context.SalesOrders
            .FirstOrDefaultAsync(so => so.Id == salesOrderId);
        if (salesOrder == null || salesOrder.Status != SalesOrderStatus.Confirmed)
            return;

        var dedupeMinutes = NotificationThresholdKeys.ResolveMinutes(
            await GetConfigAsync(NotificationThresholdKeys.Category, NotificationThresholdKeys.OrderChangedDedupeMinutesKey, NotificationThresholdKeys.OrderChangedDedupeMinutesDefault));
        var hasRecent = await _notificationService.HasRecentItemChangedNotificationAsync(salesOrder.OrderNumber, dedupeMinutes);
        if (hasRecent) return;

        await _notificationService.CreateAsync(
            "OrderChanged",
            string.Empty,
            $"⚠️ 订单 {salesOrder.OrderNumber} 已更新，关联工单需要同步更新。"
        );
    }

    #endregion

    #region 打印

    public async Task<SalesOrderDetailDto> GetByIdForPrintAsync(int id)
    {
        return await GetByIdAsync(id);
    }

    public async Task<List<SalesOrderDetailDto>> GetByIdsForPrintAsync(int[] ids)
    {
        return await GetByIdsAsync(ids);
    }

    public async Task<List<SalesOrderDetailDto>> GetByIdsAsync(int[] ids)
    {
        var salesOrders = await _context.SalesOrders
            .AsNoTracking()
            .Include(so => so.OrderItems)
            .Where(so => ids.Contains(so.Id))
            .ToListAsync();


        var allStandardNos = salesOrders.SelectMany(so => so.OrderItems)
            .Where(oi => !string.IsNullOrEmpty(oi.StandardNo))
            .Select(oi => oi.StandardNo)
            .Distinct()
            .ToList();
        var srDict = allStandardNos.Any()
            ? await _context.StandardRegisters
                .Where(sr => allStandardNos.Contains(sr.StandardNo))
                .ToDictionaryAsync(sr => sr.StandardNo, sr => sr, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MES.Data.Entities.StandardRegister.StandardRegister>(StringComparer.OrdinalIgnoreCase);

        // 加载牌号映射（从 StandardGradeMapping 取最新 PlantGrade/Density）
        var allOrderItems = salesOrders.SelectMany(so => so.OrderItems).ToList();
        var gradeDict = await LoadGradeMappingsDictAsync(allOrderItems);

        return salesOrders.Select(so =>
        {
            return new SalesOrderDetailDto
            {
                Id = so.Id,
                OrderNumber = so.OrderNumber,
                SignDate = so.SignDate,
                CustomerShortName = so.CustomerShortName,
                Salesman = so.Salesman,
                Status = so.Status,
                RowVersion = so.RowVersion,
                Items = so.OrderItems.Select(oi =>
                {
                    return new OrderItemDto
                    {
                        Id = oi.Id,
                        Sequence = oi.Sequence,
                        DeliveryDate = oi.DeliveryDate,
                        DelayPenalty = oi.DelayPenalty,
                        SettlementMethod = oi.SettlementMethod,
                        PipeManufacturingType = oi.PipeManufacturingType,
                        StandardNo = oi.StandardNo ?? string.Empty,
                        DeliveryState = oi.DeliveryState,
                        DeliveryStateAppendix = oi.DeliveryStateAppendix,
                        StandardGrade = oi.StandardGrade,
                        PlantGrade = gradeDict.TryGetValue(oi.StandardGrade, out var gm) ? gm.PlantGrade : oi.PlantGrade,
                        Density = gradeDict.TryGetValue(oi.StandardGrade, out var gm2) ? gm2.Density : oi.Density,
                        OuterDiameter = oi.OuterDiameter,
                        WallThickness = oi.WallThickness,
                        Specification = oi.Specification,
                        OuterDiameterNegative = oi.OuterDiameterNegative,
                        OuterDiameterPositive = oi.OuterDiameterPositive,
                        WallThicknessNegative = oi.WallThicknessNegative,
                        WallThicknessPositive = oi.WallThicknessPositive,
                        WallThicknessType = oi.WallThicknessType,
                        LengthStatus = oi.LengthStatus,
                        MinLength = oi.MinLength,
                        MaxLength = oi.MaxLength,
                        Quantity = oi.Quantity,
                        Meters = oi.Meters,
                        ContractWeight = oi.ContractWeight,
                        TheoreticalWeight = oi.TheoreticalWeight,
                        Remark = oi.Remark,
                        PricingUnit = oi.PricingUnit,
                        UnitPrice = oi.UnitPrice,
                        TotalPrice = oi.TotalPrice,
                        CreatedTime = oi.CreatedTime,
                        UpdatedTime = oi.UpdatedTime
                    };
                }).ToList()
            };
        }).ToList();
    }

    public async Task<byte[]> PrintOrderBatchAsync(int[] ids, bool includeAmounts = true)
    {
        var orders = await GetByIdsForPrintAsync(ids);
        var (styleMap, columnMap) = await LoadOrderPrintConfigAsync();
        return SalesOrderPrintHelper.GenerateBatchOrderPdf(orders, includeAmounts, styleMap, columnMap);
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    public Task<byte[]> PrintOrderListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 打印选中列表：列表显示模式（内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);
        return Task.FromResult(pdfBytes);
    }

    public async Task<byte[]> PrintOrderRequirementsAsync(int orderId)
    {
        var order = await GetByIdForPrintAsync(orderId);

        // 加载技术要求
        var reqResult = await _context.ProductRequirements
            .Where(pr => pr.OrderItem != null && pr.OrderItem.SalesOrderId == orderId)
            .Include(pr => pr.OrderItem)
            .ToListAsync();

        var requirements = reqResult.Select(pr => new ProductRequirementDto
        {
            Id = pr.Id,
            OrderItemId = pr.OrderItemId,
            RequirementType = pr.RequirementType,
            ChemicalComposition = pr.ChemicalComposition,
            PmiInspection = pr.PmiInspection,
            SurfaceInspection = pr.SurfaceInspection,
            Endoscopy = pr.Endoscopy,
            HydrostaticTest = pr.HydrostaticTest,
            UnderwaterPressure = pr.UnderwaterPressure,
            EddyCurrent = pr.EddyCurrent,
            UltrasonicTest = pr.UltrasonicTest,
            PortColoring = pr.PortColoring,
            RadiographicTest = pr.RadiographicTest,
            OuterDiameterNegative = pr.OuterDiameterNegative,
            OuterDiameterPositive = pr.OuterDiameterPositive,
            WallThicknessNegative = pr.WallThicknessNegative,
            WallThicknessPositive = pr.WallThicknessPositive,
            SurfaceQuality = pr.SurfaceQuality,
            LengthDeviation = pr.LengthDeviation,
            Straightness = pr.Straightness,
            Ovality = pr.Ovality,
            Roughness = pr.Roughness,
            PipeCap = pr.PipeCap,
            HardnessRockwell = pr.HardnessRockwell,
            HardnessBrinell = pr.HardnessBrinell,
            HardnessVickers = pr.HardnessVickers,
            TensileRoomTemp = pr.TensileRoomTemp,
            TensileHighTemp = pr.TensileHighTemp,
            WeldJointTensile = pr.WeldJointTensile,
            ImpactTest = pr.ImpactTest,
            WeldJointImpact = pr.WeldJointImpact,
            FlatteningTest = pr.FlatteningTest,
            FlaringTest = pr.FlaringTest,
            ExpandingTest = pr.ExpandingTest,
            BendTest = pr.BendTest,
            WeldJointBend = pr.WeldJointBend,
            GrainSize = pr.GrainSize,
            IntergranularCorrosion = pr.IntergranularCorrosion,
            PittingCorrosion = pr.PittingCorrosion,
            FerriteContent = pr.FerriteContent,
            Macrostructure = pr.Macrostructure,
            PrintingContent = pr.PrintingContent,
            ColorMarkRequirement = pr.ColorMarkRequirement,
            OtherRequirement = pr.OtherRequirement,
            Sequence = pr.OrderItem?.Sequence ?? 0,
            CreatedTime = pr.CreatedTime,
            UpdatedTime = pr.UpdatedTime
        }).OrderBy(r => r.Sequence).ToList();

        var (styleMap, columnMap) = await LoadOrderPrintConfigAsync();
        return SalesOrderPrintHelper.GenerateRequirementsPdf(order, requirements, styleMap, columnMap);
    }

    private static IQueryable<OrderListSummary> ApplyComputedFieldFilters(IQueryable<OrderListSummary> queryable, List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0)
            return queryable;

        foreach (var filter in filters)
        {
            if (string.IsNullOrWhiteSpace(filter.Field))
                continue;

            switch (filter.Field.ToLower())
            {
                case "deliverystart":
                    if (DateTime.TryParse(filter.From?.ToString(), out var dsFrom))
                        queryable = queryable.Where(s => s.DeliveryStart >= dsFrom);
                    if (DateTime.TryParse(filter.To?.ToString(), out var dsTo))
                        queryable = queryable.Where(s => s.DeliveryStart < dsTo.AddDays(1));
                    break;

                case "deliveryend":
                    if (DateTime.TryParse(filter.From?.ToString(), out var deFrom))
                        queryable = queryable.Where(s => s.DeliveryEnd >= deFrom);
                    if (DateTime.TryParse(filter.To?.ToString(), out var deTo))
                        queryable = queryable.Where(s => s.DeliveryEnd < deTo.AddDays(1));
                    break;

                case "hasdelaypenalty":
                    // 前端布尔筛选契约固定传 "True"/"False"，bool.TryParse 必命中
                    if (bool.TryParse(filter.Value, out var dpVal))
                        queryable = queryable.Where(s => s.HasDelayPenalty == dpVal);
                    break;

                case "totalcontractweight":
                    if (int.TryParse(filter.From?.ToString(), out var tcwMin))
                        queryable = queryable.Where(s => s.TotalContractWeight >= tcwMin);
                    if (int.TryParse(filter.To?.ToString(), out var tcwMax))
                        queryable = queryable.Where(s => s.TotalContractWeight <= tcwMax);
                    break;

                case "itemcount":
                    if (int.TryParse(filter.From?.ToString(), out var icMin))
                        queryable = queryable.Where(s => s.ItemCount >= icMin);
                    if (int.TryParse(filter.To?.ToString(), out var icMax))
                        queryable = queryable.Where(s => s.ItemCount <= icMax);
                    break;

                case "notech":
                    if (bool.TryParse(filter.Value, out var techVal))
                    {
                        if (techVal)
                            queryable = queryable.Where(s => s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount);
                        else
                            queryable = queryable.Where(s => s.HasTechReqCount < s.ItemCount);
                    }
                    else if (filter.Value == "已编辑")
                        queryable = queryable.Where(s => s.ItemCount > 0 && s.HasTechReqCount == s.ItemCount);
                    else if (filter.Value == "未编辑")
                        queryable = queryable.Where(s => s.HasTechReqCount < s.ItemCount);
                    break;

                case "schedulestage":
                    if (filter.Values != null && filter.Values.Count > 0)
                    {
                        var hasNull = filter.Values.Any(v => string.IsNullOrEmpty(v));
                        var parsedStages = filter.Values
                            .Select(v => int.TryParse(v, out var n) ? (int?)n : null)
                            .Where(v => v.HasValue)
                            .Select(v => v!.Value)
                            .ToHashSet();

                        if (hasNull && parsedStages.Count > 0)
                            queryable = queryable.Where(s => s.ScheduleStage == null || parsedStages.Contains(s.ScheduleStage.Value));
                        else if (hasNull)
                            queryable = queryable.Where(s => s.ScheduleStage == null);
                        else if (parsedStages.Count > 0)
                            queryable = queryable.Where(s => s.ScheduleStage != null && parsedStages.Contains(s.ScheduleStage.Value));
                    }
                    break;

                case "businesscompleted":
                    // 前端布尔筛选契约固定传 "True"/"False"，bool.TryParse 必命中
                    if (bool.TryParse(filter.Value, out var bcVal))
                        queryable = queryable.Where(s => s.BusinessCompleted == bcVal);
                    break;
            }
        }
        return queryable;
    }

    #endregion

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.OrderFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var query = _context.Set<OrderListSummary>().AsNoTracking();

            var all = await query
                .Select(x => new
                {
                    x.OrderNumber,
                    x.SignDate,
                    x.Salesman,
                    x.CustomerShortName,
                    x.DeliveryStart,
                    x.DeliveryEnd,
                    x.LastChangeDate,
                    x.UrgencyLevel,
                    x.EstimatedCompletionDate
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["OrderNumber"] = all.Select(x => x.OrderNumber).Distinct().OrderBy(x => x).ToList(),
                ["SignDate"] = all.Select(x => x.SignDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["Salesman"] = all.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = all.Select(x => x.CustomerShortName).Distinct().OrderBy(x => x).ToList(),
                ["DeliveryStart"] = all.Where(x => x.DeliveryStart != null).Select(x => x.DeliveryStart!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["DeliveryEnd"] = all.Where(x => x.DeliveryEnd != null).Select(x => x.DeliveryEnd!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["LastChangeDate"] = all.Where(x => x.LastChangeDate != null).Select(x => x.LastChangeDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["UrgencyLevel"] = all.Where(x => x.UrgencyLevel != null).Select(x => x.UrgencyLevel!).Distinct().OrderBy(x => x).ToList(),
                ["EstimatedCompletionDate"] = all.Where(x => x.EstimatedCompletionDate != null).Select(x => x.EstimatedCompletionDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
            };
        }) ?? new Dictionary<string, List<string>>();
    }
}