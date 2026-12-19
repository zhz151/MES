// 文件路径: MES.Services/CustomerService.cs
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Order;

/// <summary>
/// Customer profile service implementation
/// </summary>
public class CustomerService : ICustomerService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IConfigParameterService? _configService;

    public CustomerService(AppDbContext context, IMemoryCache cache, IConfigParameterService? configService = null)
    {
        _context = context;
        _cache = cache;
        _configService = configService;
    }

    private async Task<int> ResolveArchiveSeqDigitsAsync()
    {
        decimal? configured = null;
        if (_configService != null)
        {
            var map = await _configService.GetConfigMapAsync(NumberingRuleKeys.Category);
            if (map.TryGetValue(NumberingRuleKeys.ArchiveSeqDigitsKey, out var v)) configured = v;
        }
        return DocumentNumberHelper.ResolveDigits(configured, NumberingRuleKeys.ArchiveSeqDigitsDefault);
    }

    /// <summary>
    /// Get paged customer list
    /// </summary>
    public async Task<PagedResult<CustomerProfileDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.CustomerProfiles
            .AsNoTracking()
            .AsQueryable();

        // Keyword search（多关键词AND + 状态中文映射）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                CustomerStatus? parsedStatus = keyword switch
                {
                    "启用" => CustomerStatus.Active,
                    "停用" => CustomerStatus.Inactive,
                    _ => null
                };
                CustomerBusinessType? parsedBusinessType = keyword switch
                {
                    "销售" => CustomerBusinessType.Sales,
                    "加工" => CustomerBusinessType.Processing,
                    _ => null
                };
                queryable = queryable.Where(c =>
                    c.CustomerCode.Contains(keyword) ||
                    c.CustomerUnit.Contains(keyword) ||
                    c.Salesman.Contains(keyword) ||
                    (c.EndCustomer != null && c.EndCustomer.Contains(keyword)) ||
                    c.CustomerShortName.Contains(keyword) ||
                    (parsedBusinessType.HasValue && c.BusinessType == parsedBusinessType.Value) ||
                    (parsedStatus.HasValue && c.Status == parsedStatus.Value) ||
                    (c.ContactPerson != null && c.ContactPerson.Contains(keyword)) ||
                    (c.ContactPhone != null && c.ContactPhone.Contains(keyword)) ||
                    (c.Address != null && c.Address.Contains(keyword)) ||
                    (c.Remark != null && c.Remark.Contains(keyword)));
            }
        }

        // 通用筛选（仅实体列筛选；客户统计 8 列为派生列不参与筛选）
        queryable = queryable.ApplyFilters(query.Filters);

        // Sorting
        queryable = queryable.ApplySort(query.SortBy, query.IsDescending);

        // 区间模式（接单区间 / 发货区间任一有值）：按「激活列有数据」过滤客户行后再分页（见下）
        var signRangeMode = query.SignDateFrom.HasValue || query.SignDateTo.HasValue;
        var shipRangeMode = query.ShipDateFrom.HasValue || query.ShipDateTo.HasValue;
        if (signRangeMode || shipRangeMode)
            return await GetPagedInRangeModeAsync(query, queryable, signRangeMode, shipRangeMode);

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(c => new CustomerProfileDto
            {
                Id = c.Id,
                CustomerCode = c.CustomerCode,
                Salesman = c.Salesman,
                CustomerUnit = c.CustomerUnit,
                EndCustomer = c.EndCustomer,
                CustomerShortName = c.CustomerShortName,
                ContactPerson = c.ContactPerson,
                ContactPhone = c.ContactPhone,
                Address = c.Address,
                BusinessType = c.BusinessType,
                Status = c.Status,  // 直接赋值枚举，不再调用 ToString()
                Remark = c.Remark
            })
            .ToListAsync();

        // 注入客户业务统计 8 列（按「业务员+最终用户」关联订单聚合，仅当前页明细行回填）
        await AttachStatsAsync(items, query.SignDateFrom, query.SignDateTo, query.ShipDateFrom, query.ShipDateTo);

        return new PagedResult<CustomerProfileDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 区间模式分页：任一区间生效时只保留「激活列有数据」的客户行（与报表总览客户卡行过滤同口径）。
    /// 行过滤需在分页之前完成，故内存过滤后再切页——客户档案量级小（十位数量级），代价可忽略；
    /// <c>TotalCount</c> 返回过滤后的条数，前端「共 N 条记录」与显示行一致。
    /// </summary>
    private async Task<PagedResult<CustomerProfileDto>> GetPagedInRangeModeAsync(
        QueryParams query, IQueryable<CustomerProfile> queryable, bool signRangeMode, bool shipRangeMode)
    {
        var year = DateTime.Now.Year;
        var buckets = await BuildStatsAsync(_context, year,
            query.SignDateFrom, query.SignDateTo, query.ShipDateFrom, query.ShipDateTo);
        var processingBuckets = await BuildProcessingStatsAsync(year,
            query.SignDateFrom, query.SignDateTo, query.ShipDateFrom, query.ShipDateTo);

        var activeColumns = ActiveStatsColumns(signRangeMode, shipRangeMode);

        // 区间模式按「激活列有数据」过滤（销售档案按业务员+客户简称，加工档案按 CustomerId）
        var filtered = (await queryable.ToListAsync())
            .Where(c => c.BusinessType == CustomerBusinessType.Processing
                ? processingBuckets.TryGetValue(c.Id, out var pb) && HasDataInActiveColumns(pb, activeColumns)
                : HasDataInActiveColumns(buckets, MakeKey(c.Salesman, c.CustomerShortName), activeColumns))
            .ToList();

        var items = filtered
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(ToDto)
            .ToList();

        // 注入客户业务统计 8 列（同一份桶，随行过滤复用，不重复聚合）
        foreach (var dto in items)
        {
            if (dto.BusinessType == CustomerBusinessType.Processing)
            {
                if (processingBuckets.TryGetValue(dto.Id, out var pb))
                    ApplyStats(dto, pb);
                continue;
            }

            var key = MakeKey(dto.Salesman, dto.CustomerShortName);
            if (string.IsNullOrEmpty(key) || !buckets.TryGetValue(key, out var b))
                continue;
            ApplyStats(dto, b);
        }

        return new PagedResult<CustomerProfileDto>
        {
            Items = items,
            TotalCount = filtered.Count,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    // ========== 客户业务统计 8 列（按「业务员+客户简称」关联订单聚合，金额结算分治） ==========

    /// <summary>
    /// 为客户列表注入业务统计 8 列（每页加载时按当前自然年计算一次全量订单聚合，量级小）。
    /// 两个**互相独立**的区间，可单独或叠加使用：
    /// 传了 <paramref name="signFrom"/>/<paramref name="signTo"/> 则接单类列改按 SignDate 落区间；
    /// 传了 <paramref name="shipFrom"/>/<paramref name="shipTo"/> 则已发货类列改按 OutboundDate 落区间。
    /// 待发货/待在产属存量口径，不受任何区间影响。
    /// </summary>
    private async Task AttachStatsAsync(List<CustomerProfileDto> items,
        DateTime? signFrom = null, DateTime? signTo = null,
        DateTime? shipFrom = null, DateTime? shipTo = null)
    {
        if (items.Count == 0)
            return;

        var year = DateTime.Now.Year;
        var buckets = await BuildStatsAsync(_context, year, signFrom, signTo, shipFrom, shipTo);
        var hasProcessing = items.Any(i => i.BusinessType == CustomerBusinessType.Processing);
        var processingBuckets = hasProcessing
            ? await BuildProcessingStatsAsync(year, signFrom, signTo, shipFrom, shipTo)
            : null;

        foreach (var dto in items)
        {
            // 加工档案按 CustomerId 归桶（受托加工登记/台账口径），销售档案按「业务员+客户简称」归桶
            if (dto.BusinessType == CustomerBusinessType.Processing)
            {
                if (processingBuckets != null && processingBuckets.TryGetValue(dto.Id, out var pb))
                    ApplyStats(dto, pb);
                continue;
            }

            var key = MakeKey(dto.Salesman, dto.CustomerShortName);
            if (string.IsNullOrEmpty(key) || !buckets.TryGetValue(key, out var b))
                continue;

            ApplyStats(dto, b);
        }
    }

    /// <summary>把统计桶回填到 DTO 的 8 组三成分字段（单数/重量/金额）</summary>
    private static void ApplyStats(CustomerProfileDto dto, CustomerStatsBucket b)
    {
        dto.TotalOrderCount = b.TotalCount;
        dto.TotalOrderWeight = b.TotalWeight;
        dto.TotalOrderAmount = b.TotalAmount;
        dto.YearOrderCount = b.YearCount;
        dto.YearOrderWeight = b.YearWeight;
        dto.YearOrderAmount = b.YearAmount;
        dto.ShippedCompletedCount = b.ShippedDoneCount;
        dto.ShippedCompletedWeight = b.ShippedDoneWeight;
        dto.ShippedCompletedAmount = b.ShippedDoneAmount;
        dto.ShippedOtherCount = b.ShippedOtherCount;
        dto.ShippedOtherWeight = b.ShippedOtherWeight;
        dto.ShippedOtherAmount = b.ShippedOtherAmount;
        dto.StockCompletedCount = b.StockDoneCount;
        dto.StockCompletedWeight = b.StockDoneWeight;
        dto.StockCompletedAmount = b.StockDoneAmount;
        dto.StockOtherCount = b.StockOtherCount;
        dto.StockOtherWeight = b.StockOtherWeight;
        dto.StockOtherAmount = b.StockOtherAmount;
        dto.WipNoneCount = b.WipNoneCount;
        dto.WipNoneWeight = b.WipNoneWeight;
        dto.WipNoneAmount = b.WipNoneAmount;
        dto.WipPartialCount = b.WipPartialCount;
        dto.WipPartialWeight = b.WipPartialWeight;
        dto.WipPartialAmount = b.WipPartialAmount;
    }

    // ========== 区间模式下的「激活列」（与报表总览客户卡的列激活同口径，两处须同步） ==========

    /// <summary>接单区间生效时唯一有数据的统计列</summary>
    private static readonly string[] SignRangeColumns = ["YearOrder"];
    /// <summary>发货区间生效时唯一有数据的统计列</summary>
    private static readonly string[] ShipRangeColumns = ["ShippedDone", "ShippedOther"];

    private static string[] ActiveStatsColumns(bool signRangeMode, bool shipRangeMode)
    {
        var list = new List<string>(3);
        if (signRangeMode) list.AddRange(SignRangeColumns);
        if (shipRangeMode) list.AddRange(ShipRangeColumns);
        return list.ToArray();
    }

    /// <summary>该客户在激活列上是否有数据（单数或重量任一 &gt; 0；无桶即无数据）</summary>
    private static bool HasDataInActiveColumns(
        Dictionary<string, CustomerStatsBucket> buckets, string key, string[] activeColumns)
    {
        if (string.IsNullOrEmpty(key) || !buckets.TryGetValue(key, out var b))
            return false;
        return HasDataInActiveColumns(b, activeColumns);
    }

    /// <summary>桶级判定：激活列上任一列单数或重量 &gt; 0 即视为有数据</summary>
    private static bool HasDataInActiveColumns(CustomerStatsBucket? b, string[] activeColumns)
    {
        if (b == null) return false;

        foreach (var col in activeColumns)
        {
            var (count, weight) = col switch
            {
                "YearOrder" => (b.YearCount, b.YearWeight),
                "ShippedDone" => (b.ShippedDoneCount, b.ShippedDoneWeight),
                "ShippedOther" => (b.ShippedOtherCount, b.ShippedOtherWeight),
                _ => (0, 0m)
            };
            if (count > 0 || weight > 0m)
                return true;
        }
        return false;
    }

    /// <summary>
    /// 整单级订单→(业务员,最终用户) 统计桶。金额按结算分治：过磅=实际公斤计价不封顶；理算/过磅-负=封顶合同（发货→库存→在产阶梯认领，超产余料不计价）。
    /// <para>
    /// 两个**互相独立**的区间（2026-09-14 起拆分，互不干扰、可叠加）：
    /// <list type="bullet">
    /// <item><b>接单区间</b>（<paramref name="signFrom"/>/<paramref name="signTo"/> 任一有值）：接单类列（<c>YearOrder*</c>）改按 <c>SignDate ∈ 区间</c>。</item>
    /// <item><b>发货区间</b>（<paramref name="shipFrom"/>/<paramref name="shipTo"/> 任一有值）：已发货类列（<c>ShippedCompleted*</c>/<c>ShippedOther*</c>）改按 <c>OutboundDate ∈ 区间</c>。</item>
    /// </list>
    /// 未指定区间的维度仍按自然年 <paramref name="year"/> 统计；累计接单（<c>TotalOrder*</c>）与待发货/待在产（存量口径）恒为原语义。
    /// 前端在任一区间生效时，把不属于该区间的列渲染为「—」（详见 <c>ReportOverview</c> 的列激活判定）。结束日按闭区间含当天处理。
    /// </para>
    /// </summary>
    private static async Task<Dictionary<string, CustomerStatsBucket>> BuildStatsAsync(
        AppDbContext ctx, int year,
        DateTime? signFrom = null, DateTime? signTo = null,
        DateTime? shipFrom = null, DateTime? shipTo = null)
    {
        // 接单窗口：区间模式 ? [signFrom, signTo] : 自然年
        var signRangeMode = signFrom.HasValue || signTo.HasValue;
        var signFromBound = signFrom?.Date;
        var signToBoundExclusive = signTo?.Date.AddDays(1);
        // 发货窗口：区间模式 ? [shipFrom, shipTo] : 自然年
        var shipRangeMode = shipFrom.HasValue || shipTo.HasValue;
        var shipFromBound = shipFrom?.Date;
        var shipToBoundExclusive = shipTo?.Date.AddDays(1);

        // 1) 非取消订单基础信息（订单快照客户字段为文本关联键）
        var orders = await ctx.SalesOrders.AsNoTracking()
            .Where(so => so.Status != SalesOrderStatus.Cancelled)
            .Select(so => new { so.Id, so.OrderNumber, so.Salesman, so.CustomerShortName, so.SignDate })
            .ToListAsync();

        // 2) 订单成品读模型（入库/出库/库存 权威物化源 + 执行关注阶段）
        var summaries = await ctx.Set<OrderListSummary>().AsNoTracking()
            .Select(s => new { s.OrderId, s.ScheduleStage, s.FinishedInboundWeight, s.FinishedOutboundWeight, s.FinishedStockWeight })
            .ToListAsync();
        var summaryById = summaries.ToDictionary(s => s.OrderId);

        // 3) 项次按单/结算池聚合（固定池 = 理算+过磅-负；过磅池 = 单过磅）
        var itemRows = await ctx.OrderItems.AsNoTracking()
            .Select(oi => new { oi.SalesOrderId, IsFixed = oi.SettlementMethod != SettlementMethod.Weighing, oi.ContractWeight, Amount = oi.TotalPrice ?? 0m })
            .ToListAsync();
        var poolsById = new Dictionary<int, (decimal WWeigh, decimal MWeigh, decimal WFixed, decimal MFixed)>();
        foreach (var g in itemRows.GroupBy(x => x.SalesOrderId))
        {
            decimal ww = 0m, mw = 0m, wf = 0m, mf = 0m;
            foreach (var it in g)
            {
                if (it.IsFixed) { wf += it.ContractWeight; mf += it.Amount; }
                else { ww += it.ContractWeight; mw += it.Amount; }
            }
            poolsById[g.Key] = (ww, mw, wf, mf);
        }

        // 4) 销售出库重量：成品批次按工单号反查销售订单号归单，仅 SalesOut + 出库日期在目标窗口
        //    窗口 = 发货区间模式 ? [shipFrom, shipTo] 闭区间 : 自然年 year
        //    2026-11-16 阶段 6：库存批已无 MaterialType 列，订单成品 = 成品 + 合格；订单号已不落库，经工单号反查。
        // 2026-11-24：出库记录工单号优先（备料成品区/外来成品待检区销售出库手填/带出工单号需计入该单），
        // 回退库存批工单号；直接 JOIN 归单，无需再按批次 id 分片。
        var yearOutByOrder = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var outRows = await (from r in ctx.OutboundRecords.AsNoTracking()
                             join ib in ctx.InventoryBatches.AsNoTracking() on r.InventoryBatchId equals ib.Id
                             join w in ctx.WorkOrders.AsNoTracking() on (r.WorkOrderNo ?? ib.WorkOrderNo) equals w.WorkOrderNo
                             where r.OutboundType == OutboundType.SalesOut
                                && ib.MaterialForm == MaterialForm.Finished
                                && ib.QualityStatus == QualityStatus.Qualified
                                && w.SalesOrderNo != null
                                && (shipRangeMode
                                    ? (!shipFromBound.HasValue || r.OutboundDate >= shipFromBound.Value)
                                      && (!shipToBoundExclusive.HasValue || r.OutboundDate < shipToBoundExclusive.Value)
                                    : r.OutboundDate.Year == year)
                             select new { w.SalesOrderNo, r.OutboundWeight })
            .ToListAsync();
        foreach (var r in outRows)
        {
            yearOutByOrder.TryGetValue(r.SalesOrderNo!, out var cur);
            yearOutByOrder[r.SalesOrderNo!] = cur + r.OutboundWeight;
        }

        // 5) 逐单折算金额并归桶
        var buckets = new Dictionary<string, CustomerStatsBucket>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in orders)
        {
            var key = MakeKey(o.Salesman, o.CustomerShortName);
            if (string.IsNullOrEmpty(key))
                continue;
            if (!poolsById.TryGetValue(o.Id, out var pools))
                continue;

            var totalWeight = pools.WWeigh + pools.WFixed;
            var totalAmount = pools.MWeigh + pools.MFixed;
            if (totalWeight <= 0m)
                continue;

            summaryById.TryGetValue(o.Id, out var s);
            var inbound = s?.FinishedInboundWeight ?? 0m;
            var outbound = s?.FinishedOutboundWeight ?? 0m;
            var stock = s?.FinishedStockWeight ?? 0m;

            // 池级金额（重量切片按各池合同重占比近似划池；与报表业务总况同用 SettlementMoneyCalculator，防口径漂移）
            var (shipMoney, stockMoney, wipMoney) = SettlementMoneyCalculator.SplitOrder(
                inbound, outbound, stock,
                pools.WWeigh, pools.MWeigh, pools.WFixed, pools.MFixed);

            var isCompleted = s?.ScheduleStage == 1;
            // 接单窗口判定：接单区间模式 = SignDate 落 [signFrom, signTo]（闭区间）；否则 = 自然年
            var isSignedInWindow = signRangeMode
                ? (!signFromBound.HasValue || o.SignDate >= signFromBound.Value)
                  && (!signToBoundExclusive.HasValue || o.SignDate < signToBoundExclusive.Value)
                : o.SignDate.Year == year;

            var yearOutKg = yearOutByOrder.GetValueOrDefault(o.OrderNumber);
            var yearFactor = outbound > 0m ? Math.Min(yearOutKg, outbound) / outbound : 0m;
            var yearShipMoney = shipMoney * yearFactor;

            var b = GetBucket(buckets, key);

            // 接单量（累计恒为全时段；「当期」桶在区间模式下即区间接单，否则为本年接单）
            b.TotalCount++;
            b.TotalWeight += totalWeight;
            b.TotalAmount += totalAmount;
            if (isSignedInWindow)
            {
                b.YearCount++;
                b.YearWeight += totalWeight;
                b.YearAmount += totalAmount;
            }

            // 已发货（整单=工单完成 / 非整单；count=落入该桶的订单数）——窗口由第 4 步决定（区间模式=出库日期落区间，否则=自然年）
            if (yearOutKg > 0m)
            {
                if (isCompleted) { b.ShippedDoneCount++; b.ShippedDoneWeight += yearOutKg; b.ShippedDoneAmount += yearShipMoney; }
                else { b.ShippedOtherCount++; b.ShippedOtherWeight += yearOutKg; b.ShippedOtherAmount += yearShipMoney; }
            }

            // 待发货（成品库存，整单/非整单）
            if (stock > 0m)
            {
                if (isCompleted) { b.StockDoneCount++; b.StockDoneWeight += stock; b.StockDoneAmount += stockMoney; }
                else { b.StockOtherCount++; b.StockOtherWeight += stock; b.StockOtherAmount += stockMoney; }
            }

            // 待在产（整单未入库 / 扣除部分入库）：仅工单未完成（阶段≠1）订单计入；
            // 已整单完成(stage1) 即使欠产/未入库也视为订单结束，不再计在产
            if (!isCompleted)
            {
                if (inbound <= 0m)
                {
                    b.WipNoneCount++;
                    b.WipNoneWeight += totalWeight;
                    b.WipNoneAmount += wipMoney;
                }
                else if (inbound < totalWeight)
                {
                    b.WipPartialCount++;
                    b.WipPartialWeight += totalWeight - inbound;
                    b.WipPartialAmount += wipMoney;
                }
            }
        }

        return buckets;
    }

    /// <summary>
    /// 受托加工（业务类型=加工）客户 8 列统计桶，按 <c>CustomerId</c> 归桶。
    /// 口径（与销售档案 8 列一一映射）：
    /// <list type="bullet">
    /// <item>接单：受托加工登记项次（每行=1 单），重量=来料重量，金额=加工费估算（单价×计价取量，非元/米）。</item>
    /// <item>整单完成判定：与受托加工登记列表同源的派生状态（仅「已完成」计「整单」，其余计「非整单」）。</item>
    /// <item>已发货：成品区「交付加工品」出库，窗口口径与销售发货一致（区间模式按 OutboundDate 落区间，否则自然年）。</item>
    /// <item>待发货：成品区加工品入库量 − 已交付量（>0 的结存），金额按成品池阶梯认领。</item>
    /// <item>待在产：仅未完成项次——加工品入库为 0 → 整单未入库；入库 &lt; 来料重量 → 扣除部分入库。</item>
    /// </list>
    /// 金额折算复用 <see cref="SettlementMoneyCalculator.SplitOrder"/>（整单金额作为固定池封顶）。
    /// </summary>
    private async Task<Dictionary<int, CustomerStatsBucket>> BuildProcessingStatsAsync(
        int year,
        DateTime? signFrom = null, DateTime? signTo = null,
        DateTime? shipFrom = null, DateTime? shipTo = null)
    {
        var signRangeMode = signFrom.HasValue || signTo.HasValue;
        var signFromBound = signFrom?.Date;
        var signToBoundExclusive = signTo?.Date.AddDays(1);
        var shipRangeMode = shipFrom.HasValue || shipTo.HasValue;
        var shipFromBound = shipFrom?.Date;
        var shipToBoundExclusive = shipTo?.Date.AddDays(1);

        var overRatePercent = EntrustedProcessingAggregateHelper.DefaultInboundOverRatePercent;
        if (_configService != null)
        {
            var cfg = await _configService.GetConfigMapAsync(EntrustedProcessingAggregateHelper.ThresholdCategory);
            overRatePercent = cfg.GetValueOrDefault(
                EntrustedProcessingAggregateHelper.InboundOverRatePercentKey, overRatePercent);
        }

        var buckets = new Dictionary<int, CustomerStatsBucket>();
        var orders = await _context.EntrustedProcessingOrders.AsNoTracking().ToListAsync();
        if (orders.Count == 0) return buckets;

        var aggregates = await EntrustedProcessingAggregateHelper.BuildAggregatesAsync(_context, orders);

        // 窗口内交付出库重量：成品区台账 + FinishedDeliver，按单号+项次归属登记项次，再按 CustomerId 汇总
        var orderNos = orders.Select(o => o.OrderNo).Distinct().ToList();
        var batchRows = await _context.EntrustedInventoryBatches.AsNoTracking()
            .Where(b => orderNos.Contains(b.OrderNo) && b.Stage == EntrustedInventoryStage.Finished)
            .Select(b => new { b.Id, b.OrderNo, b.Sequence })
            .ToListAsync();
        var orderByKey = new Dictionary<(string, int), int>();
        foreach (var o in orders)
            orderByKey.TryAdd((o.OrderNo.ToUpperInvariant(), o.Sequence), o.Id);
        var orderIdByBatchId = new Dictionary<int, int>();
        foreach (var b in batchRows)
        {
            if (orderByKey.TryGetValue((b.OrderNo.ToUpperInvariant(), b.Sequence), out var orderId))
                orderIdByBatchId[b.Id] = orderId;
        }

        var windowOutByOrder = new Dictionary<int, decimal>();
        foreach (var chunk in orderIdByBatchId.Keys.Chunk(2000))
        {
            var rows = await _context.EntrustedOutboundRecords.AsNoTracking()
                .Where(r => chunk.Contains(r.EntrustedInventoryBatchId)
                    && r.OutboundType == EntrustedOutboundType.FinishedDeliver
                    && (shipRangeMode
                        ? (!shipFromBound.HasValue || r.OutboundDate >= shipFromBound.Value)
                          && (!shipToBoundExclusive.HasValue || r.OutboundDate < shipToBoundExclusive.Value)
                        : r.OutboundDate.Year == year))
                .Select(r => new { r.EntrustedInventoryBatchId, r.OutboundWeight })
                .ToListAsync();
            foreach (var r in rows)
            {
                if (!orderIdByBatchId.TryGetValue(r.EntrustedInventoryBatchId, out var orderId)) continue;
                windowOutByOrder[orderId] = windowOutByOrder.GetValueOrDefault(orderId) + r.OutboundWeight;
            }
        }

        foreach (var o in orders)
        {
            if (o.CustomerId <= 0) continue;

            var agg = aggregates.GetValueOrDefault(o.Id) ?? new EntrustedProcessingAggregateHelper.EntrustedAggregate();
            var status = EntrustedProcessingAggregateHelper.DeriveStatus(o, agg, overRatePercent);
            var isCompleted = status == EntrustedProcessingStatus.Completed;

            var totalWeight = o.IncomingWeight;
            var totalAmount = EstimateProcessingAmount(o);

            var targetWt = agg.TargetWt;
            var deliveredAll = agg.DeliveredWt;
            var stockWt = Math.Max(targetWt - deliveredAll, 0m);

            // 整单加工费作为固定池（按合同重量封顶）：整单金额 = 加工费估算，合同重量 = 来料重量
            var (shipMoney, stockMoney, wipMoney) = SettlementMoneyCalculator.SplitOrder(
                targetWt, deliveredAll, stockWt,
                0m, 0m, totalWeight, totalAmount);

            var isSignedInWindow = signRangeMode
                ? (!signFromBound.HasValue || o.RegisterDate >= signFromBound.Value)
                  && (!signToBoundExclusive.HasValue || o.RegisterDate < signToBoundExclusive.Value)
                : o.RegisterDate.Year == year;

            var windowOutKg = windowOutByOrder.GetValueOrDefault(o.Id);
            var windowFactor = deliveredAll > 0m ? Math.Min(windowOutKg, deliveredAll) / deliveredAll : 0m;
            var windowShipMoney = shipMoney * windowFactor;

            if (!buckets.TryGetValue(o.CustomerId, out var b))
            {
                b = new CustomerStatsBucket();
                buckets[o.CustomerId] = b;
            }

            // 接单（累计恒为全时段；「当期」桶在区间模式下即区间接单，否则为本年接单）
            b.TotalCount++;
            b.TotalWeight += totalWeight;
            b.TotalAmount += totalAmount;
            if (isSignedInWindow)
            {
                b.YearCount++;
                b.YearWeight += totalWeight;
                b.YearAmount += totalAmount;
            }

            // 已发货（整单=已完成 / 非整单）
            if (windowOutKg > 0m)
            {
                if (isCompleted) { b.ShippedDoneCount++; b.ShippedDoneWeight += windowOutKg; b.ShippedDoneAmount += windowShipMoney; }
                else { b.ShippedOtherCount++; b.ShippedOtherWeight += windowOutKg; b.ShippedOtherAmount += windowShipMoney; }
            }

            // 待发货（成品区结存，整单/非整单）
            if (stockWt > 0m)
            {
                if (isCompleted) { b.StockDoneCount++; b.StockDoneWeight += stockWt; b.StockDoneAmount += stockMoney; }
                else { b.StockOtherCount++; b.StockOtherWeight += stockWt; b.StockOtherAmount += stockMoney; }
            }

            // 待在产：仅未完成项次（整单未入库 / 扣除部分入库）
            if (!isCompleted)
            {
                if (targetWt <= 0m)
                {
                    b.WipNoneCount++;
                    b.WipNoneWeight += totalWeight;
                    b.WipNoneAmount += wipMoney;
                }
                else if (targetWt < totalWeight)
                {
                    b.WipPartialCount++;
                    b.WipPartialWeight += totalWeight - targetWt;
                    b.WipPartialAmount += wipMoney;
                }
            }
        }

        return buckets;
    }

    /// <summary>加工费估算金额（与受托加工登记 DTO.TotalAmount 同口径）：元/Kg 按来料重量、元/支按来料支数；元/米无取量口径计 0。</summary>
    private static decimal EstimateProcessingAmount(EntrustedProcessingOrder o)
    {
        if (!o.PricingUnit.HasValue || !o.UnitPrice.HasValue) return 0m;
        decimal? basis = o.PricingUnit.Value switch
        {
            PricingUnit.PerKg => o.IncomingWeight,
            PricingUnit.PerPiece => o.IncomingQuantity,
            _ => null
        };
        return basis.HasValue
            ? decimal.Round(o.UnitPrice.Value * basis.Value, 2, MidpointRounding.AwayFromZero)
            : 0m;
    }

    private static CustomerStatsBucket GetBucket(Dictionary<string, CustomerStatsBucket> buckets, string key)
    {
        if (!buckets.TryGetValue(key, out var b))
        {
            b = new CustomerStatsBucket();
            buckets[key] = b;
        }
        return b;
    }

    /// <summary>关联键：业务员 + 客户简称（文本快照匹配，忽略大小写；两端全空则不参与聚合）</summary>
    private static string MakeKey(string? salesman, string? customerShortName)
    {
        var s = (salesman ?? "").Trim();
        var e = (customerShortName ?? "").Trim();
        return string.IsNullOrEmpty(s) && string.IsNullOrEmpty(e) ? string.Empty : s + "\u001F" + e;
    }

    /// <summary>客户 8 列统计累加桶</summary>
    private sealed class CustomerStatsBucket
    {
        public int TotalCount;
        public decimal TotalWeight;
        public decimal TotalAmount;
        public int YearCount;
        public decimal YearWeight;
        public decimal YearAmount;
        public int ShippedDoneCount;
        public decimal ShippedDoneWeight;
        public decimal ShippedDoneAmount;
        public int ShippedOtherCount;
        public decimal ShippedOtherWeight;
        public decimal ShippedOtherAmount;
        public int StockDoneCount;
        public decimal StockDoneWeight;
        public decimal StockDoneAmount;
        public int StockOtherCount;
        public decimal StockOtherWeight;
        public decimal StockOtherAmount;
        public int WipNoneCount;
        public decimal WipNoneWeight;
        public decimal WipNoneAmount;
        public int WipPartialCount;
        public decimal WipPartialWeight;
        public decimal WipPartialAmount;
    }

    /// <summary>
    /// Get customer details by ID
    /// </summary>
    public async Task<CustomerProfileDto> GetByIdAsync(int id)
    {
        var entity = await _context.CustomerProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id);

        if (entity == null)
        {
            throw new BusinessException("客户不存在");
        }

        return ToDto(entity);
    }

    /// <summary>
    /// Create customer
    /// </summary>
    public async Task<CustomerProfileDto> CreateAsync(CreateCustomerRequest request)
    {
        // 客户简称必填（前端/数据工具同口径，服务端兜底）
        if (string.IsNullOrWhiteSpace(request.CustomerShortName))
        {
            throw new BusinessException("客户简称不能为空");
        }

        // 客户编码：留空则自动生成 CU0001、CU0002…（对齐供应商编码模式）
        var customerCode = string.IsNullOrWhiteSpace(request.CustomerCode)
            ? await CodeGenerator.GenerateNextAsync(_context.CustomerProfiles.Select(c => c.CustomerCode), "CU", await ResolveArchiveSeqDigitsAsync())
            : request.CustomerCode.Trim();

        // Check customer code uniqueness
        var exists = await _context.CustomerProfiles
            .AnyAsync(c => c.CustomerCode == customerCode);

        if (exists)
        {
            throw new BusinessException($"客户代码'{customerCode}'已存在");
        }

        // 订单新建/编辑按「业务员 + 客户简称」定位客户，故同一业务员 + 同一业务类型下简称必须唯一（销售与加工可同名并存）
        var sameShortName = await _context.CustomerProfiles.AnyAsync(c =>
            c.Salesman == request.Salesman
            && c.CustomerShortName == request.CustomerShortName.Trim()
            && c.BusinessType == request.BusinessType);
        if (sameShortName)
        {
            throw new BusinessException($"业务员'{request.Salesman}'下客户简称'{request.CustomerShortName.Trim()}'（{EnumHelper.GetDisplayName(request.BusinessType)}）已存在");
        }

        var entity = new CustomerProfile
        {
            CustomerCode = customerCode,
            Salesman = request.Salesman,
            CustomerUnit = request.CustomerUnit,
            EndCustomer = string.IsNullOrEmpty(request.EndCustomer) ? request.CustomerUnit : request.EndCustomer,
            CustomerShortName = request.CustomerShortName.Trim(),
            ContactPerson = request.ContactPerson,
            ContactPhone = request.ContactPhone,
            Address = request.Address,
            BusinessType = request.BusinessType,
            Status = request.Status,  // 直接使用枚举
            Remark = request.Remark
        };

        _context.CustomerProfiles.Add(entity);
        await _context.SaveChangesAsync();

        return ToDto(entity);
    }

    /// <summary>
    /// Update customer
    /// </summary>
    public async Task<CustomerProfileDto> UpdateAsync(int id, UpdateCustomerRequest request)
    {
        var entity = await _context.CustomerProfiles
            .FirstOrDefaultAsync(c => c.Id == id);

        if (entity == null)
        {
            throw new BusinessException("客户不存在");
        }

        // Check customer code uniqueness (exclude self)
        if (!string.IsNullOrEmpty(request.CustomerCode) && request.CustomerCode != entity.CustomerCode)
        {
            var exists = await _context.CustomerProfiles
                .AnyAsync(c => c.CustomerCode == request.CustomerCode && c.Id != id);

            if (exists)
            {
                throw new BusinessException($"客户代码'{request.CustomerCode}'已存在");
            }
            entity.CustomerCode = request.CustomerCode;
        }

        if (!string.IsNullOrEmpty(request.Salesman))
        {
            entity.Salesman = request.Salesman;
        }

        if (!string.IsNullOrEmpty(request.CustomerUnit))
        {
            entity.CustomerUnit = request.CustomerUnit;
        }

        if (request.EndCustomer != null)
        {
            entity.EndCustomer = request.EndCustomer;
        }

        // 客户简称必填：传 null = 不修改；传空白 = 非法，不允许清空
        if (request.CustomerShortName != null)
        {
            if (string.IsNullOrWhiteSpace(request.CustomerShortName))
            {
                throw new BusinessException("客户简称不能为空");
            }
            entity.CustomerShortName = request.CustomerShortName.Trim();
        }

        if (request.ContactPerson != null)
        {
            entity.ContactPerson = request.ContactPerson;
        }

        if (request.ContactPhone != null)
        {
            entity.ContactPhone = request.ContactPhone;
        }

        if (request.Address != null)
        {
            entity.Address = request.Address;
        }

        if (request.BusinessType.HasValue)
        {
            entity.BusinessType = request.BusinessType.Value;
        }

        if (request.Status.HasValue)
        {
            entity.Status = request.Status.Value;
        }

        if (request.Remark != null)
        {
            entity.Remark = request.Remark;
        }

        // 订单新建/编辑按「业务员 + 客户简称」定位客户，故同一业务员 + 同一业务类型下简称必须唯一
        var sameShortName = await _context.CustomerProfiles.AnyAsync(c =>
            c.Id != id
            && c.Salesman == entity.Salesman
            && c.CustomerShortName == entity.CustomerShortName
            && c.BusinessType == entity.BusinessType);
        if (sameShortName)
        {
            throw new BusinessException($"业务员'{entity.Salesman}'下客户简称'{entity.CustomerShortName}'（{EnumHelper.GetDisplayName(entity.BusinessType)}）已存在");
        }

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("客户信息已被其他用户修改，请刷新后重试");
        }

        // 客户信息变更不再刷新订单读模型——订单快照字段独立维护
        return ToDto(entity);
    }

    /// <summary>
    /// Delete customer (物理删除)
    /// </summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await _context.CustomerProfiles
            .FirstOrDefaultAsync(c => c.Id == id);

        if (entity == null)
        {
            throw new BusinessException("客户不存在");
        }

        // CustomerId FK 已移除，订单快照字段独立维护，可直接删除客户
        _context.CustomerProfiles.Remove(entity);
        await _context.SaveChangesAsync();
    }

    public async Task<List<CustomerSelectDto>> GetSelectListAsync()
    {
        return await _context.CustomerProfiles
            .AsNoTracking()
            .OrderBy(c => c.CustomerUnit)
            .Select(c => new CustomerSelectDto
            {
                Id = c.Id,
                CustomerUnit = c.CustomerUnit,
                Salesman = c.Salesman ?? string.Empty,
                CustomerShortName = c.CustomerShortName
            })
            .ToListAsync();
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.CustomerFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            // 注意：枚举列（Status）不在此处返回，
            // 由前端 EnumOptions fallback 直接提供带中文 Display 的选项，避免映射丢失。
            var all = await _context.CustomerProfiles
                .AsNoTracking()
                .Select(c => new
                {
                    c.CustomerCode,
                    c.Salesman,
                    c.CustomerUnit,
                    c.EndCustomer,
                    c.CustomerShortName,
                    c.ContactPerson,
                    c.ContactPhone,
                    c.Address,
                    c.Remark
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["CustomerCode"] = all.Select(x => x.CustomerCode).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["Salesman"] = all.Select(x => x.Salesman).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["CustomerUnit"] = all.Select(x => x.CustomerUnit).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["EndCustomer"] = all.Select(x => x.EndCustomer ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["CustomerShortName"] = all.Select(x => x.CustomerShortName).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["ContactPerson"] = all.Select(x => x.ContactPerson ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ContactPhone"] = all.Select(x => x.ContactPhone ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Address"] = all.Select(x => x.Address ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Remark"] = all.Select(x => x.Remark ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList()
            };

        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintCustomerBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        var result = new List<CustomerProfileDto>();
        foreach (var id in ids)
        {
            try
            {
                result.Add(await GetByIdAsync(id));
            }
            catch (BusinessException) { /* 跳过不存在的客户 */ }
        }
        return TablePrintHelper.GeneratePdf("客户档案列表", result, columns ?? []);
    }

    /// <summary>列表打印（Mode A）：前端已按可见列把当前页转成字典行，服务端仅做表格渲染</summary>
    public Task<byte[]> PrintCustomerListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 与订单列表打印同款：自适应列宽 + 单元格居中 + 表头自动换行
        return Task.FromResult(TablePrintHelper.GeneratePdf(
            string.IsNullOrWhiteSpace(title) ? "客户列表" : title,
            items,
            columns ?? [],
            autoWidth: true,
            alignCenter: true,
            headerMaxLines: 0));
    }

    private static CustomerProfileDto ToDto(CustomerProfile entity) => new()
    {
        Id = entity.Id,
        CustomerCode = entity.CustomerCode,
        Salesman = entity.Salesman,
        CustomerUnit = entity.CustomerUnit,
        EndCustomer = entity.EndCustomer,
        CustomerShortName = entity.CustomerShortName,
        ContactPerson = entity.ContactPerson,
        ContactPhone = entity.ContactPhone,
        Address = entity.Address,
        BusinessType = entity.BusinessType,
        Status = entity.Status,
        Remark = entity.Remark
    };
}
