using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Services.Helpers;
using EntrustedAggregate = MES.Services.Helpers.EntrustedProcessingAggregateHelper.EntrustedAggregate;

namespace MES.Services.Materials;

/// <summary>
/// 受托加工登记服务（扁平单表，单号 + 项次；不走工单）。
/// 本期仅登记与加工费计价；仓库联动/完成判定暂缓。
/// </summary>
public class EntrustedProcessingService : IEntrustedProcessingService
{
    private const string OrderNoPrefix = "JG";

    // 完成存疑阈值（配置表可调）：实时入库率(成品入库重量÷实收来料重量×100)超过此百分比判「完成存疑」。
    // 阈值键与状态派生/聚合口径统一在 EntrustedProcessingAggregateHelper（客户统计共用）。
    private const string ThresholdCategory = EntrustedProcessingAggregateHelper.ThresholdCategory;
    private const string InboundOverRatePercentKey = EntrustedProcessingAggregateHelper.InboundOverRatePercentKey;
    private const decimal DefaultInboundOverRatePercent = EntrustedProcessingAggregateHelper.DefaultInboundOverRatePercent;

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
            throw new BusinessException("单据来料支数不能为负数");
        if (item.IncomingWeight <= 0)
            throw new BusinessException("单据来料重量必须大于 0");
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
            RequiredDeliveryRate = entity.RequiredDeliveryRate,
            PricingUnit = entity.PricingUnit,
            UnitPrice = entity.UnitPrice,
            LastRawInboundDate = a.LastRawInboundDate,
            ReceivedIncomingQuantity = a.ReceivedQty,
            ReceivedIncomingWeight = a.ReceivedWt,
            LastFinishedInboundDate = a.LastFinishedInboundDate,
            TargetFinishedQuantity = a.TargetQty,
            TargetFinishedWeight = a.TargetWt,
            NonTargetFinishedQuantity = a.NonTargetQty,
            NonTargetFinishedWeight = a.NonTargetWt,
            PendingReturnQuantity = a.PendingReturnQty,
            PendingReturnWeight = a.PendingReturnWt,
            RealtimeInboundRate = rate,
            LastFinishedOutboundDate = a.LastFinishedOutboundDate,
            DeliveredFinishedQuantity = a.DeliveredQty,
            DeliveredFinishedWeight = a.DeliveredWt,
            RemainderOutboundQuantity = a.RemainderOutboundQty,
            RemainderOutboundWeight = a.RemainderOutboundWt,
            UnprocessedReturnQuantity = a.UnprocessedReturnQty,
            UnprocessedReturnWeight = a.UnprocessedReturnWt,
            Status = DeriveStatus(entity, a, overRatePercent),
            IsForceCompleted = entity.IsForceCompleted,
            Remark = entity.Remark,
            CreatedBy = entity.CreatedBy,
            CreatedTime = entity.CreatedTime,
            UpdatedBy = entity.UpdatedBy,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>实时入库率(%)：共享口径见 <see cref="EntrustedProcessingAggregateHelper.ComputeRate"/>。</summary>
    private static decimal? ComputeRate(EntrustedAggregate a)
        => EntrustedProcessingAggregateHelper.ComputeRate(a);

    /// <summary>状态派生四档：共享口径见 <see cref="EntrustedProcessingAggregateHelper.DeriveStatus"/>。</summary>
    private static EntrustedProcessingStatus DeriveStatus(EntrustedProcessingOrder entity, EntrustedAggregate? agg,
        decimal overRatePercent)
        => EntrustedProcessingAggregateHelper.DeriveStatus(entity, agg, overRatePercent);

    /// <summary>按单号 + 项次批量聚合派生量：共享口径见 <see cref="EntrustedProcessingAggregateHelper.BuildAggregatesAsync"/>。</summary>
    private Task<Dictionary<int, EntrustedAggregate>> BuildAggregatesAsync(List<EntrustedProcessingOrder> orders)
        => EntrustedProcessingAggregateHelper.BuildAggregatesAsync(_context, orders);

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0) throw new BusinessException("请先选择要打印的受托加工项次");

        var entities = await _context.EntrustedProcessingOrders.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.OrderNo).ThenBy(s => s.Sequence)
            .ToListAsync();
        var overRatePercent = await GetConfigAsync(ThresholdCategory, InboundOverRatePercentKey, DefaultInboundOverRatePercent);
        var aggs = await BuildAggregatesAsync(entities);
        var rows = entities.Select(e => ToPrintDict(ToDto(e, aggs.GetValueOrDefault(e.Id), overRatePercent))).ToList();

        // 护栏：前端请求打印列必须已在 ToPrintDict 注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影(ToPrintDict)中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("受托加工登记列表", rows, columns ?? []);
    }

    /// <summary>打印投影（与前端 RenderCell 显示口径保持一致）</summary>
    private static Dictionary<string, object> ToPrintDict(EntrustedProcessingDto dto) => new()
    {
        ["FullOrderNo"] = dto.FullOrderNo,
        ["CustomerName"] = string.IsNullOrWhiteSpace(dto.CustomerName) ? "-" : dto.CustomerName,
        ["RegisterDate"] = dto.RegisterDate.ToString("yyyy-MM-dd"),
        ["Status"] = EnumHelper.GetDisplayName(dto.Status),
        ["IncomingMaterialForm"] = EnumHelper.GetDisplayName(dto.IncomingMaterialForm),
        ["IncomingStandardGrade"] = string.IsNullOrWhiteSpace(dto.IncomingStandardGrade) ? "-" : dto.IncomingStandardGrade,
        ["IncomingPlantGrade"] = string.IsNullOrWhiteSpace(dto.IncomingPlantGrade) ? "-" : dto.IncomingPlantGrade,
        ["IncomingSpecification"] = dto.IncomingSpecification,
        ["IncomingManufacturingStatus"] = dto.IncomingManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(dto.IncomingManufacturingStatus.Value) : "-",
        ["IncomingManufacturingStatusAppendix"] = string.IsNullOrWhiteSpace(dto.IncomingManufacturingStatusAppendix) ? "-" : dto.IncomingManufacturingStatusAppendix,
        ["IncomingQuantity"] = dto.IncomingQuantity,
        ["IncomingWeight"] = WeightRoundingHelper.Round(dto.IncomingWeight).ToString("G29"),
        ["ProcessContent"] = string.IsNullOrWhiteSpace(dto.ProcessContent) ? "-" : dto.ProcessContent,
        ["Remark"] = string.IsNullOrWhiteSpace(dto.Remark) ? "-" : dto.Remark,
        ["DeliveryMaterialForm"] = dto.DeliveryMaterialForm.HasValue ? EnumHelper.GetDisplayName(dto.DeliveryMaterialForm.Value) : "-",
        ["DeliverySpecification"] = string.IsNullOrWhiteSpace(dto.DeliverySpecification) ? "-" : dto.DeliverySpecification,
        ["DeliveryManufacturingStatus"] = dto.DeliveryManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(dto.DeliveryManufacturingStatus.Value) : "-",
        ["DeliveryManufacturingStatusAppendix"] = string.IsNullOrWhiteSpace(dto.DeliveryManufacturingStatusAppendix) ? "-" : dto.DeliveryManufacturingStatusAppendix,
        ["RequiredDeliveryRate"] = dto.RequiredDeliveryRate.ToString("0.0") + "%",
        ["RequireDeliveryDate"] = dto.RequireDeliveryDate?.ToString("yyyy-MM-dd") ?? "-",
        ["LastRawInboundDate"] = dto.LastRawInboundDate?.ToString("yyyy-MM-dd") ?? "-",
        ["ReceivedIncomingSummary"] = $"{dto.ReceivedIncomingQuantity}支 / {WeightRoundingHelper.Round(dto.ReceivedIncomingWeight).ToString("G29")}kg",
        ["LastFinishedInboundDate"] = dto.LastFinishedInboundDate?.ToString("yyyy-MM-dd") ?? "-",
        ["TargetFinishedSummary"] = $"{dto.TargetFinishedQuantity}支 / {WeightRoundingHelper.Round(dto.TargetFinishedWeight).ToString("G29")}kg",
        ["NonTargetFinishedSummary"] = $"{dto.NonTargetFinishedQuantity}支 / {WeightRoundingHelper.Round(dto.NonTargetFinishedWeight).ToString("G29")}kg",
        ["PendingReturnSummary"] = $"{dto.PendingReturnQuantity}支 / {WeightRoundingHelper.Round(dto.PendingReturnWeight).ToString("G29")}kg",
        ["RealtimeInboundRate"] = dto.RealtimeInboundRate.HasValue ? dto.RealtimeInboundRate.Value.ToString("0.0") + "%" : "-",
        ["LastFinishedOutboundDate"] = dto.LastFinishedOutboundDate?.ToString("yyyy-MM-dd") ?? "-",
        ["DeliveredFinishedSummary"] = $"{dto.DeliveredFinishedQuantity}支 / {WeightRoundingHelper.Round(dto.DeliveredFinishedWeight).ToString("G29")}kg",
        ["RemainderOutboundSummary"] = $"{dto.RemainderOutboundQuantity}支 / {WeightRoundingHelper.Round(dto.RemainderOutboundWeight).ToString("G29")}kg",
        ["UnprocessedReturnSummary"] = $"{dto.UnprocessedReturnQuantity}支 / {WeightRoundingHelper.Round(dto.UnprocessedReturnWeight).ToString("G29")}kg",
        ["PricingUnit"] = dto.PricingUnit.HasValue ? EnumHelper.GetDisplayName(dto.PricingUnit.Value) : "-",
        ["UnitPrice"] = dto.UnitPrice.HasValue ? dto.UnitPrice.Value.ToString("G29") : "-",
        ["TotalAmount"] = dto.TotalAmount.HasValue ? dto.TotalAmount.Value.ToString("G29") : "-",
        ["CreatedBy"] = string.IsNullOrEmpty(dto.CreatedBy) ? "-" : dto.CreatedBy,
        ["CreatedTime"] = dto.CreatedTime == default ? "-" : dto.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        ["UpdatedBy"] = string.IsNullOrEmpty(dto.UpdatedBy) ? "-" : dto.UpdatedBy,
        ["UpdatedTime"] = dto.UpdatedTime == default ? "-" : dto.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
    };
}
