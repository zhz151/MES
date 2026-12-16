using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Services.Helpers;

namespace MES.Services.Materials;

/// <summary>
/// 受托加工登记服务（扁平单表，单号 + 项次；不走工单）。
/// 本期仅登记与加工费计价；仓库联动/完成判定暂缓。
/// </summary>
public class EntrustedProcessingService : IEntrustedProcessingService
{
    private const string OrderNoPrefix = "JG";

    // 完成存疑阈值（配置表可调）：实时入库率(成品入库重量÷实收来料重量×100)超过此百分比判「完成存疑」。
    private const string ThresholdCategory = "EntrustedProcessingThreshold";
    private const string InboundOverRatePercentKey = "InboundOverRatePercent";
    private const decimal DefaultInboundOverRatePercent = 105m;

    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    public EntrustedProcessingService(AppDbContext context, IConfigParameterService configService)
    {
        _context = context;
        _configService = configService;
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    public async Task<PagedResult<EntrustedProcessingDto>> GetPagedAsync(EntrustedProcessingQueryParams query)
    {
        var queryable = _context.EntrustedProcessingOrders.AsNoTracking().AsQueryable();

        // 状态为派生值（不读库存储 Status）：从筛选条件中剥离 Status，其余筛选照常走 SQL，
        // 状态筛选在下方用派生四档做内存匹配。
        var statusKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<FilterDescriptor>? otherFilters = null;
        if (!string.IsNullOrEmpty(query.Status))
            statusKeys.Add(query.Status);
        if (query.Filters is { Count: > 0 })
        {
            foreach (var f in query.Filters)
            {
                if (string.Equals(f.Field, "Status", StringComparison.OrdinalIgnoreCase))
                {
                    if (f.Values != null)
                        foreach (var v in f.Values)
                            if (!string.IsNullOrWhiteSpace(v)) statusKeys.Add(v);
                }
                else
                {
                    (otherFilters ??= new()).Add(f);
                }
            }
        }

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.OrderNo.Contains(kw) ||
                (s.CustomerName != null && s.CustomerName.Contains(kw)) ||
                (s.IncomingStandardGrade != null && s.IncomingStandardGrade.Contains(kw)) ||
                (s.IncomingPlantGrade != null && s.IncomingPlantGrade.Contains(kw)) ||
                s.IncomingSpecification.Contains(kw) ||
                (s.ProcessContent != null && s.ProcessContent.Contains(kw)) ||
                (s.DeliverySpecification != null && s.DeliverySpecification.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)));
        }

        if (query.DateFrom.HasValue)
        {
            var from = query.DateFrom.Value.Date;
            queryable = queryable.Where(s => s.RegisterDate >= from);
        }
        if (query.DateTo.HasValue)
        {
            var to = query.DateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.RegisterDate < to);
        }

        // 状态筛选已在上面从 Filters 剥离，这里只应用其余（非 Status）筛选
        queryable = queryable.ApplyFilters(otherFilters);

        // 默认排序保证同一单号项次按序；显式排序则尊重入参
        if (string.IsNullOrEmpty(query.SortBy) || string.Equals(query.SortBy, "CreatedTime", StringComparison.OrdinalIgnoreCase))
        {
            queryable = query.IsDescending
                ? queryable.OrderByDescending(s => s.CreatedTime).ThenBy(s => s.OrderNo).ThenBy(s => s.Sequence)
                : queryable.OrderBy(s => s.CreatedTime).ThenBy(s => s.OrderNo).ThenBy(s => s.Sequence);
        }
        else
        {
            queryable = queryable.ApplySort(query.SortBy, query.IsDescending);
        }

        // 完成存疑阈值从配置表读取（缺失时回落默认 105%）。
        var overRatePercent = await GetConfigAsync(ThresholdCategory, InboundOverRatePercentKey, DefaultInboundOverRatePercent);

        // 状态为派生值（非库存储）：先按其余条件取全量候选，以派生四档做内存过滤，最后才分页。
        if (statusKeys.Count > 0)
        {
            var candidates = await queryable.ToListAsync();
            var candidateAggs = await BuildAggregatesAsync(candidates);
            var matchedIds = candidates
                .Where(o => statusKeys.Contains(DeriveStatus(o, candidateAggs.GetValueOrDefault(o.Id), overRatePercent).ToString()))
                .Select(o => o.Id)
                .ToList();
            if (matchedIds.Count == 0)
            {
                return new PagedResult<EntrustedProcessingDto>
                {
                    Items = new(),
                    TotalCount = 0,
                    PageIndex = query.PageIndex,
                    PageSize = query.PageSize
                };
            }
            queryable = queryable.Where(o => matchedIds.Contains(o.Id));
        }

        var totalCount = await queryable.CountAsync();
        var entities = await queryable.Skip(query.Skip).Take(query.PageSize).ToListAsync();
        var pageAggs = await BuildAggregatesAsync(entities);

        return new PagedResult<EntrustedProcessingDto>
        {
            Items = entities.Select(e => ToDto(e, pageAggs.GetValueOrDefault(e.Id), overRatePercent)).ToList(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<EntrustedProcessingDto>> CreateBatchAsync(CreateEntrustedProcessingBatchRequest request)
    {
        if (request.CustomerId <= 0) throw new BusinessException("请选择委托客户");
        if (request.Items.Count == 0) throw new BusinessException("请至少录入一条明细");

        var customerName = await ResolveCustomerNameAsync(request.CustomerId);

        foreach (var item in request.Items)
            ValidateItem(item);

        var gradeMap = await LoadGradeMapAsync();

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var orderNo = await GenerateOrderNoAsync();

            var entities = new List<EntrustedProcessingOrder>(request.Items.Count);
            var seq = 1;
            foreach (var item in request.Items)
            {
                var entity = new EntrustedProcessingOrder
                {
                    OrderNo = orderNo
                };
                FillEntityFromItem(entity, item, request.CustomerId, customerName, request.RegisterDate, seq++, gradeMap);
                entities.Add(entity);
            }

            _context.EntrustedProcessingOrders.AddRange(entities);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return entities.Select(e => ToDto(e)).ToList();
        }
    }

    public async Task<List<EntrustedProcessingDto>> GetBatchByOrderNoAsync(string orderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) throw new BusinessException("加工单号不能为空");

        var entities = await _context.EntrustedProcessingOrders.AsNoTracking()
            .Where(s => s.OrderNo == orderNo)
            .OrderBy(s => s.Sequence)
            .ToListAsync();
        if (entities.Count == 0) throw new BusinessException("受托加工单不存在");
        return entities.Select(e => ToDto(e)).ToList();
    }

    public async Task<List<EntrustedProcessingDto>> UpdateBatchAsync(UpdateEntrustedProcessingBatchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.OrderNo)) throw new BusinessException("加工单号不能为空");
        if (request.CustomerId <= 0) throw new BusinessException("请选择委托客户");
        if (request.Items.Count == 0) throw new BusinessException("请至少保留一条明细");

        var customerName = await ResolveCustomerNameAsync(request.CustomerId);

        foreach (var item in request.Items)
            ValidateItem(item);

        var gradeMap = await LoadGradeMapAsync();

        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            var existing = await _context.EntrustedProcessingOrders
                .Where(s => s.OrderNo == request.OrderNo)
                .ToListAsync();
            if (existing.Count == 0) throw new BusinessException("受托加工单不存在");

            var existingById = existing.ToDictionary(e => e.Id);
            var keepIds = new HashSet<int>();
            foreach (var item in request.Items)
            {
                if (item.Id > 0 && existingById.ContainsKey(item.Id))
                    keepIds.Add(item.Id);
            }

            // 第一段：删除未提交项次，并把保留项次的项次号挪到临时区，
            // 释放 (OrderNo, Sequence) 唯一键，避免后续重排时中间态冲突。
            var toDelete = existing.Where(e => !keepIds.Contains(e.Id)).ToList();
            if (toDelete.Count > 0)
                _context.EntrustedProcessingOrders.RemoveRange(toDelete);

            var tempSeq = 10_000_000;
            foreach (var e in existing.Where(e => keepIds.Contains(e.Id)))
                e.Sequence = tempSeq++;

            await _context.SaveChangesAsync();

            // 第二段：更新保留项次 / 新增项次，写入正确项次号与业务字段。
            var seq = 1;
            foreach (var item in request.Items)
            {
                EntrustedProcessingOrder entity;
                if (item.Id > 0 && existingById.TryGetValue(item.Id, out var found))
                {
                    entity = found;
                }
                else
                {
                    entity = new EntrustedProcessingOrder
                    {
                        OrderNo = request.OrderNo
                    };
                    _context.EntrustedProcessingOrders.Add(entity);
                }
                FillEntityFromItem(entity, item, request.CustomerId, customerName, request.RegisterDate, seq++, gradeMap);
            }
            await _context.SaveChangesAsync();

            var result = await _context.EntrustedProcessingOrders.AsNoTracking()
                .Where(s => s.OrderNo == request.OrderNo)
                .OrderBy(s => s.Sequence)
                .ToListAsync();
            await transaction.CommitAsync();
            return result.Select(e => ToDto(e)).ToList();
        }
    }

    /// <summary>校验客户存在且为「加工」业务类型，返回客户名称快照（简称优先，缺省回退单位）。</summary>
    private async Task<string> ResolveCustomerNameAsync(int customerId)
    {
        var customer = await _context.CustomerProfiles.AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new { c.CustomerShortName, c.CustomerUnit, c.BusinessType })
            .FirstOrDefaultAsync();
        if (customer == null) throw new BusinessException("委托客户不存在");
        if (customer.BusinessType != CustomerBusinessType.Processing)
            throw new BusinessException("委托客户必须是「加工」业务类型的客户");
        return string.IsNullOrWhiteSpace(customer.CustomerShortName)
            ? customer.CustomerUnit
            : customer.CustomerShortName;
    }

    /// <summary>标准牌号 → 工厂牌号 映射（同牌号多行时取首条；忽略大小写）。</summary>
    private async Task<Dictionary<string, string>> LoadGradeMapAsync()
    {
        var rows = await _context.StandardGradeMappings.AsNoTracking()
            .Select(m => new { m.StandardGrade, m.PlantGrade })
            .ToListAsync();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.StandardGrade) || string.IsNullOrWhiteSpace(row.PlantGrade)) continue;
            map.TryAdd(row.StandardGrade.Trim(), row.PlantGrade.Trim());
        }
        return map;
    }

    /// <summary>把明细行业务字段写入实体（不含单号/状态/创建信息）；新建与整单更新共用，避免字段漂移。</summary>
    private static void FillEntityFromItem(
        EntrustedProcessingOrder entity,
        CreateEntrustedProcessingItemRequest item,
        int customerId,
        string customerName,
        DateTime registerDate,
        int sequence,
        IReadOnlyDictionary<string, string> gradeMap)
    {
        entity.Sequence = sequence;
        entity.CustomerId = customerId;
        entity.CustomerName = customerName;
        entity.RegisterDate = registerDate;
        entity.RequireDeliveryDate = item.RequireDeliveryDate;
        entity.IncomingMaterialForm = item.IncomingMaterialForm;
        entity.IncomingStandardGrade = item.IncomingStandardGrade?.Trim();
        entity.IncomingPlantGrade = entity.IncomingStandardGrade != null
            && gradeMap.TryGetValue(entity.IncomingStandardGrade, out var plantGrade)
            ? plantGrade
            : item.IncomingPlantGrade;
        entity.IncomingSpecification = item.IncomingSpecification;
        entity.IncomingQuantity = item.IncomingQuantity;
        entity.IncomingWeight = item.IncomingWeight;
        entity.IncomingManufacturingStatus = item.IncomingManufacturingStatus;
        entity.IncomingManufacturingStatusAppendix = item.IncomingManufacturingStatusAppendix;
        entity.ProcessContent = item.ProcessContent;
        entity.DeliveryMaterialForm = item.DeliveryMaterialForm;
        entity.DeliverySpecification = item.DeliverySpecification;
        entity.DeliveryManufacturingStatus = item.DeliveryManufacturingStatus;
        entity.DeliveryManufacturingStatusAppendix = item.DeliveryManufacturingStatusAppendix;
        entity.DeliveryQuantity = item.DeliveryQuantity;
        entity.DeliveryWeight = item.DeliveryWeight;
        entity.RequiredDeliveryRate = item.RequiredDeliveryRate;
        entity.PricingUnit = item.PricingUnit;
        entity.UnitPrice = item.UnitPrice;
        entity.Remark = item.Remark;
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.EntrustedProcessingOrders.FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("受托加工登记不存在");

        _context.EntrustedProcessingOrders.Remove(entity);
        await _context.SaveChangesAsync();
    }

    private static void ValidateItem(CreateEntrustedProcessingItemRequest item)
    {
        if (string.IsNullOrWhiteSpace(item.IncomingStandardGrade))
            throw new BusinessException("标准牌号不能为空");
        if (string.IsNullOrWhiteSpace(item.IncomingSpecification))
            throw new BusinessException("来料规格不能为空");
        if (item.IncomingQuantity < 0)
            throw new BusinessException("来料支数不能为负数");
        if (item.IncomingWeight <= 0)
            throw new BusinessException("来料重量必须大于 0");
        if (item.DeliveryQuantity < 0)
            throw new BusinessException("交付目标支数不能为负数");
        if (item.DeliveryWeight < 0)
            throw new BusinessException("交付目标重量不能为负数");
        if (item.RequiredDeliveryRate <= 0m || item.RequiredDeliveryRate > 100m)
            throw new BusinessException("要求交付率必须大于 0 且不超过 100");
        if (item.UnitPrice is < 0m)
            throw new BusinessException("单价不能为负数");
    }

    private async Task<string> GenerateOrderNoAsync()
    {
        var prefix = $"{OrderNoPrefix}{DateTime.Now:yyMMdd}";
        var seqDigits = DocumentNumberHelper.ResolveDigits(
            await GetConfigAsync(NumberingRuleKeys.Category, NumberingRuleKeys.EntrustedProcessingSeqDigitsKey, NumberingRuleKeys.EntrustedProcessingSeqDigitsDefault),
            NumberingRuleKeys.EntrustedProcessingSeqDigitsDefault);
        var existingNos = await _context.EntrustedProcessingOrders
            .Where(s => s.OrderNo.StartsWith(prefix) && s.OrderNo.Length == prefix.Length + seqDigits)
            .Select(s => s.OrderNo)
            .Distinct()
            .ToListAsync();

        int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

        return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
    }

    private static EntrustedProcessingDto ToDto(EntrustedProcessingOrder entity, EntrustedAggregate? agg = null,
        decimal overRatePercent = DefaultInboundOverRatePercent)
    {
        var a = agg ?? new EntrustedAggregate();
        var rate = ComputeRate(a);

        return new()
        {
            Id = entity.Id,
            OrderNo = entity.OrderNo,
            Sequence = entity.Sequence,
            CustomerId = entity.CustomerId,
            CustomerName = entity.CustomerName ?? "",
            RegisterDate = entity.RegisterDate,
            RequireDeliveryDate = entity.RequireDeliveryDate,
            IncomingMaterialForm = entity.IncomingMaterialForm,
            IncomingStandardGrade = entity.IncomingStandardGrade,
            IncomingPlantGrade = entity.IncomingPlantGrade,
            IncomingSpecification = entity.IncomingSpecification,
            IncomingQuantity = entity.IncomingQuantity,
            IncomingWeight = entity.IncomingWeight,
            IncomingManufacturingStatus = entity.IncomingManufacturingStatus,
            IncomingManufacturingStatusAppendix = entity.IncomingManufacturingStatusAppendix,
            ProcessContent = entity.ProcessContent,
            DeliveryMaterialForm = entity.DeliveryMaterialForm,
            DeliverySpecification = entity.DeliverySpecification,
            DeliveryManufacturingStatus = entity.DeliveryManufacturingStatus,
            DeliveryManufacturingStatusAppendix = entity.DeliveryManufacturingStatusAppendix,
            DeliveryQuantity = entity.DeliveryQuantity,
            DeliveryWeight = entity.DeliveryWeight,
            RequiredDeliveryRate = entity.RequiredDeliveryRate,
            PricingUnit = entity.PricingUnit,
            UnitPrice = entity.UnitPrice,
            ReceivedIncomingQuantity = a.ReceivedQty,
            ReceivedIncomingWeight = a.ReceivedWt,
            TargetFinishedQuantity = a.TargetQty,
            TargetFinishedWeight = a.TargetWt,
            NonTargetFinishedQuantity = a.NonTargetQty,
            NonTargetFinishedWeight = a.NonTargetWt,
            RealtimeInboundRate = rate,
            Status = DeriveStatus(entity, a, overRatePercent),
            IsForceCompleted = entity.IsForceCompleted,
            Remark = entity.Remark,
            CreatedBy = entity.CreatedBy,
            CreatedTime = entity.CreatedTime,
            UpdatedBy = entity.UpdatedBy,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>实时入库率(%) =（目标品重量 + 非目标品重量）÷ 实收来料重量 × 100，1 位小数（远离零）；无实收来料时为 null。</summary>
    private static decimal? ComputeRate(EntrustedAggregate a)
        => a.ReceivedWt > 0
            ? decimal.Round((a.TargetWt + a.NonTargetWt) / a.ReceivedWt * 100m, 1, MidpointRounding.AwayFromZero)
            : (decimal?)null;

    /// <summary>
    /// 状态派生四档（不读库存储 Status）：强制完成 → 已完成（最优先）；
    /// 无实收来料且无成品入库 → 已登记；无实收来料但有成品入库（数据异常）→ 完成存疑；
    /// 实时入库率 &gt; 配置阈值（默认 105%）→ 完成存疑；≥ 要求交付率 → 已完成；否则 → 加工中。
    /// </summary>
    private static EntrustedProcessingStatus DeriveStatus(EntrustedProcessingOrder entity, EntrustedAggregate? agg,
        decimal overRatePercent)
    {
        if (entity.IsForceCompleted) return EntrustedProcessingStatus.Completed;

        var a = agg ?? new EntrustedAggregate();
        if (a.ReceivedWt <= 0)
        {
            // 无实收来料：已有成品入库（来料全部退回或漏登来料）属数据异常，判「完成存疑」待人工核对；
            // 否则视为尚未开始，判「已登记」。
            return a.TargetWt + a.NonTargetWt > 0m
                ? EntrustedProcessingStatus.CompletionDoubt
                : EntrustedProcessingStatus.Registered;
        }

        var rate = ComputeRate(a);
        if (rate is decimal over && over > overRatePercent) return EntrustedProcessingStatus.CompletionDoubt;
        if (rate is decimal r && r >= entity.RequiredDeliveryRate) return EntrustedProcessingStatus.Completed;
        return EntrustedProcessingStatus.Processing;
    }

    /// <summary>
    /// 按单号 + 项次批量聚合实收来料与成品入库（目标品 / 非目标品）。
    /// 实收来料 = 原料区初始入库 − 原料区未加工退货；成品区入库按交付四要素匹配拆分为目标品 / 非目标品。
    /// </summary>
    private async Task<Dictionary<int, EntrustedAggregate>> BuildAggregatesAsync(List<EntrustedProcessingOrder> orders)
    {
        var result = new Dictionary<int, EntrustedAggregate>();
        if (orders.Count == 0) return result;

        var orderNos = orders.Select(o => o.OrderNo).Distinct().ToList();
        var batches = await _context.EntrustedInventoryBatches.AsNoTracking()
            .Where(b => orderNos.Contains(b.OrderNo))
            .ToListAsync();
        if (batches.Count == 0) return result;

        // 原料区未加工退货（RawReturn）按批次聚合
        var returnsByBatch = new Dictionary<int, (int Qty, decimal Wt)>();
        var batchIds = batches.Select(b => b.Id).ToList();
        foreach (var chunk in batchIds.Chunk(2000))
        {
            var rows = await _context.EntrustedOutboundRecords.AsNoTracking()
                .Where(r => r.OutboundType == EntrustedOutboundType.RawReturn
                            && chunk.Contains(r.EntrustedInventoryBatchId))
                .Select(r => new { r.EntrustedInventoryBatchId, r.OutboundQuantity, r.OutboundWeight })
                .ToListAsync();
            foreach (var r in rows)
            {
                returnsByBatch.TryGetValue(r.EntrustedInventoryBatchId, out var cur);
                returnsByBatch[r.EntrustedInventoryBatchId] = (cur.Qty + r.OutboundQuantity, cur.Wt + r.OutboundWeight);
            }
        }

        var orderByKey = new Dictionary<(string, int), EntrustedProcessingOrder>();
        foreach (var o in orders)
            orderByKey.TryAdd((o.OrderNo.ToUpperInvariant(), o.Sequence), o);

        foreach (var b in batches)
        {
            if (!orderByKey.TryGetValue((b.OrderNo.ToUpperInvariant(), b.Sequence), out var order)) continue;
            if (!result.TryGetValue(order.Id, out var agg))
            {
                agg = new EntrustedAggregate();
                result[order.Id] = agg;
            }

            if (b.Stage == EntrustedInventoryStage.Raw)
            {
                agg.ReceivedQty += b.InitialQuantity;
                agg.ReceivedWt += b.InitialWeight;
                if (returnsByBatch.TryGetValue(b.Id, out var ret))
                {
                    agg.ReceivedQty -= ret.Qty;
                    agg.ReceivedWt -= ret.Wt;
                }
            }
            else // 成品区：按交付四要素匹配拆目标品 / 非目标品
            {
                if (MatchesDelivery(order, b))
                {
                    agg.TargetQty += b.InitialQuantity;
                    agg.TargetWt += b.InitialWeight;
                }
                else
                {
                    agg.NonTargetQty += b.InitialQuantity;
                    agg.NonTargetWt += b.InitialWeight;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 交付四要素（形态 + 规格 + 制造状态 + 制态附录）匹配即目标品；不比牌号。
    /// 交付要求字段为空 = 不约束该要素（通配），非空则须相等。
    /// </summary>
    private static bool MatchesDelivery(EntrustedProcessingOrder order, EntrustedInventoryBatch batch)
    {
        if (order.DeliveryMaterialForm is MaterialForm form && form != batch.MaterialForm) return false;
        if (!StringMatchOrWildcard(order.DeliverySpecification, batch.Specification)) return false;
        if (order.DeliveryManufacturingStatus is DeliveryState status && status != batch.ManufacturingStatus) return false;
        if (!StringMatchOrWildcard(order.DeliveryManufacturingStatusAppendix, batch.ManufacturingStatusAppendix)) return false;
        return true;
    }

    /// <summary>交付要求字段比较：要求为空 → 通配（不约束）；否则忽略大小写 + 去空格相等。</summary>
    private static bool StringMatchOrWildcard(string? required, string? actual)
    {
        var req = required?.Trim();
        if (string.IsNullOrEmpty(req)) return true;
        return string.Equals(req, actual?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>单条登记项次的派生量聚合容器（实收来料 / 目标品 / 非目标品）。</summary>
    private sealed class EntrustedAggregate
    {
        public int ReceivedQty;
        public decimal ReceivedWt;
        public int TargetQty;
        public decimal TargetWt;
        public int NonTargetQty;
        public decimal NonTargetWt;
    }
}
