using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Order;

using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.WorkOrder;

/// <summary>
/// 工单需求调整服务
/// </summary>
public class OrderDemandAdjustmentService : IOrderDemandAdjustmentService
{
    private readonly AppDbContext _context;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IMemoryCache _cache;
    private readonly IBatchPlanScheduleService? _batchPlanScheduleService;

    public OrderDemandAdjustmentService(AppDbContext context, IWorkOrderExecutionService workOrderExecutionService, IMemoryCache cache, IBatchPlanScheduleService? batchPlanScheduleService = null)
    {
        _context = context;
        _workOrderExecutionService = workOrderExecutionService;
        _cache = cache;
        _batchPlanScheduleService = batchPlanScheduleService;
    }

    public async Task<PagedResult<OrderDemandAdjustmentDto>> GetPagedAsync(QueryParams query, DateTime? signDateFrom = null, DateTime? signDateTo = null, DateTime? deliveryDateStart = null, DateTime? deliveryDateEnd = null)
    {
        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var urgingQuery = _context.Set<OrderDemandAdjustment>().AsNoTracking();
        var orderSummaries = _context.Set<OrderListSummary>().AsNoTracking();

        // LEFT JOIN: WorkOrderExecutionSummary LEFT JOIN OrderDemandAdjustment
        var q = from e in summaryQuery
                join u in urgingQuery on e.WorkOrderId equals u.WorkOrderId into uj
                from u in uj.DefaultIfEmpty()
                join wo in _context.WorkOrders.AsNoTracking() on e.WorkOrderId equals wo.Id into woj
                from wo in woj.DefaultIfEmpty()
                select new OrderDemandAdjustmentDto
                {
                    Id = e.Id,
                    WorkOrderId = e.WorkOrderId,
                    WorkOrderNo = e.WorkOrderNo,
                    Salesman = e.Salesman,
                    CustomerShortName = e.CustomerShortName,
                    SignDate = e.SignDate,
                    DeliveryDate = e.DeliveryDate,
                    DelayPenalty = e.DelayPenalty,
                    SettlementMethod = string.IsNullOrEmpty(e.SettlementMethod) ? default : Enum.Parse<SettlementMethod>(e.SettlementMethod),
                    SalesOrderNo = e.SalesOrderNo,
                    MaterialName = e.MaterialName,
                    DeliveryState = string.IsNullOrEmpty(e.DeliveryState) ? default : Enum.Parse<DeliveryState>(e.DeliveryState),
                    // 三字段读模型无列，回查源 WorkOrder（Option B：关联子查询，零迁移、恒实时）
                    DeliveryStateAppendix = wo != null ? wo.DeliveryStateAppendix : null,
                    PlantGrade = e.PlantGrade,
                    StandardGrade = wo != null ? wo.StandardGrade : null,
                    Specification = e.Specification,
                    LengthStatus = string.IsNullOrEmpty(e.LengthStatus) ? default : Enum.Parse<LengthStatus>(e.LengthStatus),
                    WallThicknessType = wo != null ? wo.WallThicknessType : default,
                    MinLength = e.MinLength,
                    MaxLength = e.MaxLength,
                    TotalItemCount = e.TotalItemCount,
                    TotalQuantity = e.TotalQuantity,
                    TotalMeters = e.TotalMeters,
                    TotalWeight = e.TotalWeight,
                    // 订单阶段（跨表：订单号 → OrderListSummary.ScheduleStage；无订单读模型行 → null=未排）
                    OrderScheduleStage = orderSummaries.Where(o => o.OrderNumber == e.SalesOrderNo).Select(o => (int?)o.ScheduleStage).FirstOrDefault(),
                    ScheduleStage = e.ScheduleStage,
                    TotalRemainingWorkDays = e.TotalRemainingWorkDays,
                    CapacityWorkDays = e.CapacityWorkDays,
                    UrgencyLevel = e.UrgencyLevel,
                    EstimatedProcessCompletionDate = e.EstimatedProcessCompletionDate,
                    DaysDiffFromDelivery = e.DaysDiffFromDelivery,
                    RawMaterialLockRemark = e.RawMaterialLockRemark,
                    IsUrging = u != null && u.IsUrging,
                    IsBatchDelivery = u != null && u.IsBatchDelivery,
                    IsPaused = u != null && u.IsPaused,
                    IsForceCompleted = u != null && u.IsForceCompleted,
                    AdjustmentRemark = u != null ? u.AdjustmentRemark : null,
                    CreatedBy = wo != null ? wo.CreatedBy : null,
                    CreatedTime = wo != null ? wo.CreatedTime : default,
                    UpdatedBy = wo != null ? wo.UpdatedBy : null,
                    UpdatedTime = wo != null ? wo.UpdatedTime : default,
                };

        // 订单日期范围筛选（签订日期）
        if (signDateFrom.HasValue)
            q = q.Where(x => x.SignDate >= signDateFrom.Value);
        if (signDateTo.HasValue)
            q = q.Where(x => x.SignDate < signDateTo.Value.AddDays(1));

        // 交货日期范围筛选
        if (deliveryDateStart.HasValue)
            q = q.Where(x => x.DeliveryDate >= deliveryDateStart.Value);
        if (deliveryDateEnd.HasValue)
            q = q.Where(x => x.DeliveryDate < deliveryDateEnd.Value.AddDays(1));

        // 关键词搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            q = q.Where(x =>
                x.WorkOrderNo.Contains(kw) ||
                x.SalesOrderNo.Contains(kw) ||
                x.Salesman.Contains(kw) ||
                x.CustomerShortName.Contains(kw) ||
                x.PlantGrade.Contains(kw) ||
                x.Specification.Contains(kw) ||
                x.MaterialName.Contains(kw) ||
                (x.StandardGrade != null && x.StandardGrade.Contains(kw)) ||
                (x.DeliveryStateAppendix != null && x.DeliveryStateAppendix.Contains(kw)) ||
                (x.UrgencyLevel != null && x.UrgencyLevel.Contains(kw)) ||
                (x.RawMaterialLockRemark != null && x.RawMaterialLockRemark.Contains(kw)) ||
                (x.AdjustmentRemark != null && x.AdjustmentRemark.Contains(kw)));
        }

        // 筛选：订单阶段含空值（未排）逻辑需跨表子查询，故先从通用路径剔除、单独处理
        var orderStageFilter = query.Filters?
            .FirstOrDefault(f => string.Equals(f.Field, "OrderScheduleStage", StringComparison.OrdinalIgnoreCase));
        var remainingFilters = query.Filters?
            .Where(f => !string.Equals(f.Field, "OrderScheduleStage", StringComparison.OrdinalIgnoreCase))
            .ToList();
        q = q.ApplyFilters(remainingFilters);

        if (orderStageFilter?.Values is { Count: > 0 } orderStageValues)
        {
            var orderStageVals = orderStageValues.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
            var includeUnplanned = orderStageValues.Any(string.IsNullOrWhiteSpace);
            if (includeUnplanned && orderStageVals.Count > 0)
                q = q.Where(x =>
                    !orderSummaries.Any(o => o.OrderNumber == x.SalesOrderNo)
                    || orderSummaries.Any(o => o.OrderNumber == x.SalesOrderNo
                        && o.ScheduleStage != null && orderStageVals.Contains(o.ScheduleStage.Value)));
            else if (includeUnplanned)
                q = q.Where(x => !orderSummaries.Any(o => o.OrderNumber == x.SalesOrderNo));
            else if (orderStageVals.Count > 0)
                q = q.Where(x =>
                    orderSummaries.Any(o => o.OrderNumber == x.SalesOrderNo
                        && o.ScheduleStage != null && orderStageVals.Contains(o.ScheduleStage.Value)));
        }

        // 排序
        q = ApplySorting(q, query.SortBy, query.IsDescending);

        var totalCount = await q.CountAsync();
        var items = await q
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        // 订单工单分布（本页涉及的订单一次分组计数回填）
        var orderDistributionMap = await OrderStageDistributionHelper.LoadDistributionMapAsync(_context, items.Select(i => i.SalesOrderNo));
        foreach (var item in items)
        {
            if (orderDistributionMap.TryGetValue(item.SalesOrderNo, out var dist))
                item.OrderWorkOrderDistribution = dist;
        }

        return new PagedResult<OrderDemandAdjustmentDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<bool> SaveUrgingAsync(int workOrderId, bool isUrging, bool isBatchDelivery, bool isPaused, bool isForceCompleted, string? adjustmentRemark)
    {
        // 暂停/强制完成均为工单独立（原「同主号联动连带」已取消）。
        // 互斥：暂停与强制完成不能同时为真（前端 Switch 互斥，此处后端兜底保留强制完成、解除暂停）。
        if (isPaused && isForceCompleted)
        {
            isPaused = false;
        }

        var existingAdj = await _context.Set<OrderDemandAdjustment>()
            .FirstOrDefaultAsync(u => u.WorkOrderId == workOrderId);

        if (existingAdj != null)
        {
            existingAdj.IsUrging = isUrging;
            existingAdj.IsBatchDelivery = isBatchDelivery;
            existingAdj.AdjustmentRemark = adjustmentRemark;
            existingAdj.IsPaused = isPaused;
            existingAdj.IsForceCompleted = isForceCompleted;
            _context.Entry(existingAdj).State = EntityState.Modified;
        }
        else
        {
            _context.Set<OrderDemandAdjustment>().Add(new OrderDemandAdjustment
            {
                WorkOrderId = workOrderId,
                IsUrging = isUrging,
                IsBatchDelivery = isBatchDelivery,
                IsPaused = isPaused,
                IsForceCompleted = isForceCompleted,
                AdjustmentRemark = adjustmentRemark,
            });
        }

        await _context.SaveChangesAsync();

        // 实时同步读模型：IsPaused 变化需立即反映到 WorkOrderExecutionSummary.UrgencyLevel（E停）及关注状态
        // 增量刷新：仅刷新当前工单（从 WorkOrders 取工单号，保证无 summary 行也能刷新）
        var affectedNos = (await _context.WorkOrders
                .AsNoTracking()
                .Where(w => w.Id == workOrderId)
                .Select(w => w.WorkOrderNo)
                .ToListAsync())
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (affectedNos.Count > 0)
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(affectedNos);
        }

        // 需求调整（催单/暂停等）改变重点判定与暂停位 → 刷新该工单下活跃批次计划薄表（G13 + G11）
        if (_batchPlanScheduleService != null && affectedNos.Count > 0)
        {
            try { await _batchPlanScheduleService.RefreshByWorkOrderNosAsync(affectedNos); }
            catch { /* 刷新失败不影响主流程 */ }
        }

        return true;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.OrderDemandAdjustmentFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var query = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();

            var all = await query
                .Select(s => new
                {
                    s.WorkOrderId,
                    s.WorkOrderNo,
                    s.Salesman,
                    s.CustomerShortName,
                    s.SalesOrderNo,
                    s.PlantGrade,
                    s.Specification,
                    s.UrgencyLevel,
                    s.RawMaterialLockRemark,
                    s.SignDate,
                    s.DeliveryDate,
                    s.MinLength,
                    s.MaxLength,
                    s.TotalItemCount,
                    s.TotalQuantity,
                    s.TotalMeters,
                    s.TotalWeight,
                    s.EstimatedProcessCompletionDate,
                    s.DaysDiffFromDelivery,
                    s.TotalRemainingWorkDays,
                    s.CapacityWorkDays,
                })
                .ToListAsync();

            // AdjustmentRemark 来自 OrderDemandAdjustment 表（LEFT JOIN）
            var workOrderIds = all.Select(x => x.WorkOrderId).Distinct().ToHashSet();

            // 三字段读模型无列，回查源 WorkOrder 供筛选下拉取值（Option B：零迁移、恒实时）
            var threeFieldMap = new Dictionary<int, (string? StandardGrade, string? DeliveryStateAppendix)>();
            // 审计信息（创建人/创建时间/更新人/更新时间）来自源 WorkOrder
            var auditMap = new Dictionary<int, (string? CreatedBy, DateTimeOffset CreatedTime, string? UpdatedBy, DateTimeOffset UpdatedTime)>();
            if (workOrderIds.Count > 0)
            {
                var threeFieldRows = await _context.WorkOrders.AsNoTracking()
                    .Where(w => workOrderIds.Contains(w.Id))
                    .Select(w => new { w.Id, w.StandardGrade, w.DeliveryStateAppendix, w.CreatedBy, w.CreatedTime, w.UpdatedBy, w.UpdatedTime })
                    .ToListAsync();
                foreach (var r in threeFieldRows)
                {
                    threeFieldMap[r.Id] = (r.StandardGrade, r.DeliveryStateAppendix);
                    auditMap[r.Id] = (r.CreatedBy, r.CreatedTime, r.UpdatedBy, r.UpdatedTime);
                }
            }

            static List<string> NumInt(IEnumerable<int> vs) => vs.Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList();
            static List<string> NumNullableInt(IEnumerable<int?> vs) => vs.Where(v => v.HasValue).Select(v => v!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList();
            static List<string> NumDecimal(IEnumerable<decimal> vs) => vs.Distinct().OrderBy(v => v).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            static List<string> NumNullableDecimal(IEnumerable<decimal?> vs) => vs.Where(v => v.HasValue).Select(v => v!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            static List<string> DateStr(IEnumerable<DateTime> vs) => vs.Select(v => v.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList();
            static List<string> NullableDateStr(IEnumerable<DateTime?> vs) => vs.Where(v => v.HasValue).Select(v => v!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList();

            var adjustmentRemarks = workOrderIds.Count > 0
                ? await _context.Set<OrderDemandAdjustment>()
                    .Where(u => workOrderIds.Contains(u.WorkOrderId))
                    .Where(u => u.AdjustmentRemark != null)
                    .Select(u => u.AdjustmentRemark!)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToListAsync()
                : new List<string>();

            return new Dictionary<string, List<string>>
            {
                ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["Salesman"] = all.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = all.Select(x => x.CustomerShortName).Distinct().OrderBy(x => x).ToList(),
                ["SalesOrderNo"] = all.Select(x => x.SalesOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["PlantGrade"] = all.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = all.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = threeFieldMap.Values.Where(v => v.StandardGrade != null).Select(v => v.StandardGrade!).Distinct().OrderBy(x => x).ToList(),
                ["DeliveryStateAppendix"] = threeFieldMap.Values.Where(v => v.DeliveryStateAppendix != null).Select(v => v.DeliveryStateAppendix!).Distinct().OrderBy(x => x).ToList(),
                ["UrgencyLevel"] = all.Where(x => x.UrgencyLevel != null).Select(x => x.UrgencyLevel!).Distinct().OrderBy(x => x).ToList(),
                ["RawMaterialLockRemark"] = all.Where(x => x.RawMaterialLockRemark != null).Select(x => x.RawMaterialLockRemark!).Distinct().OrderBy(x => x).ToList(),
                ["AdjustmentRemark"] = adjustmentRemarks,
                ["SignDate"] = DateStr(all.Select(x => x.SignDate)),
                ["DeliveryDate"] = DateStr(all.Select(x => x.DeliveryDate)),
                ["MinLength"] = NumNullableDecimal(all.Select(x => x.MinLength)),
                ["MaxLength"] = NumNullableDecimal(all.Select(x => x.MaxLength)),
                ["TotalItemCount"] = NumInt(all.Select(x => x.TotalItemCount)),
                ["TotalQuantity"] = NumInt(all.Select(x => x.TotalQuantity)),
                ["TotalMeters"] = NumDecimal(all.Select(x => x.TotalMeters)),
                ["TotalWeight"] = NumDecimal(all.Select(x => x.TotalWeight)),
                ["EstimatedProcessCompletionDate"] = NullableDateStr(all.Select(x => x.EstimatedProcessCompletionDate)),
                ["DaysDiffFromDelivery"] = NumNullableInt(all.Select(x => x.DaysDiffFromDelivery)),
                ["TotalRemainingWorkDays"] = NumNullableInt(all.Select(x => x.TotalRemainingWorkDays)),
                ["CapacityWorkDays"] = NumNullableInt(all.Select(x => x.CapacityWorkDays)),
                ["CreatedBy"] = auditMap.Values.Where(v => v.CreatedBy != null).Select(v => v.CreatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedTime"] = auditMap.Values.Select(v => v.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedBy"] = auditMap.Values.Where(v => v.UpdatedBy != null).Select(v => v.UpdatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = auditMap.Values.Select(v => v.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
            };

        }) ?? new Dictionary<string, List<string>>();
    }

    private static IQueryable<OrderDemandAdjustmentDto> ApplySorting(
        IQueryable<OrderDemandAdjustmentDto> query, string? sortBy, bool isDescending)
    {
        if (string.Equals(sortBy, "OrderScheduleStage", StringComparison.OrdinalIgnoreCase))
        {
            // 订单阶段：未排（null）以 99 排最后
            return isDescending
                ? query.OrderByDescending(x => x.OrderScheduleStage ?? 99)
                : query.OrderBy(x => x.OrderScheduleStage ?? 99);
        }

        return string.IsNullOrWhiteSpace(sortBy)
            ? query.OrderByDescending(x => x.ScheduleStage)
            : query.ApplySort(sortBy, isDescending);
    }

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = OrderDemandAdjustmentPrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
