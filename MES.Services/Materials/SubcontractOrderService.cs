using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Materials;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Materials;

public class SubcontractOrderService : ISubcontractOrderService
{
    private readonly AppDbContext _context;
    private readonly IPurchaseOrderService _purchaseService;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly ILogger<SubcontractOrderService> _logger;
    private readonly INumberingRuleConfigService? _numberingRuleService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly IOperationLogService? _operationLogService;

    // 空值筛选哨兵（与前端 ExcelFilter/BatchPlans 的 "__EXCEL_FILTER_NULL__" 一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    public SubcontractOrderService(AppDbContext context, IPurchaseOrderService purchaseService,
        IConfigParameterService configService, IWorkOrderExecutionService workOrderExecutionService,
        ILogger<SubcontractOrderService> logger, IMemoryCache cache,
        INumberingRuleConfigService? numberingRuleService = null,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _purchaseService = purchaseService;
        _configService = configService;
        _workOrderExecutionService = workOrderExecutionService;
        _logger = logger;
        _cache = cache;
        _numberingRuleService = numberingRuleService;
        _operationLogService = operationLogService;
    }

    private async Task LogOperationAsync(int entityId, string operationType, string detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try { await _operationLogService.AddLogAsync("SubcontractOrder", entityId, operationType, detail, entityNo); }
        catch (Exception ex) { _logger.LogWarning(ex, "写操作日志失败（SubcontractOrder, {OperationType}, {EntityId}）", operationType, entityId); }
    }

    private async Task TryRefreshExecutionSummaryAsync(string? sourceWorkOrderNo)
    {
        if (string.IsNullOrWhiteSpace(sourceWorkOrderNo)) return;
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(new List<string> { sourceWorkOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行状况刷新失败（不影响主流程）: SourceWorkOrderNo={SourceWorkOrderNo}", sourceWorkOrderNo);
        }
    }

    /// <summary>
    /// 子项来源工单号变更级联：同步更新该序号回收入库的库存批次工单号。
    /// 订单成品区（FG）的归属工单由人工指定、不随物料单据变动，故排除；
    /// 出库记录一律不动（已出库部分按出库记录自身的工单号归属，保历史账不漂移）。
    /// </summary>
    private async Task TryCascadeInventoryBatchWorkOrderAsync(
        string orderNo, int sequence, string? oldWorkOrderNo, string? newWorkOrderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) return;
        if (string.Equals(oldWorkOrderNo ?? string.Empty, newWorkOrderNo ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var baseQuery = _context.InventoryBatches
                .Where(b => b.SourceOrderNo == orderNo && b.SourceOrderSequence == sequence);

            if (_context.Database.IsRelational())
            {
                await baseQuery
                    .Where(b => b.Warehouse.Code != WarehouseCodes.FinishedGoods)
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.WorkOrderNo, newWorkOrderNo));
            }
            else
            {
                var batches = await baseQuery.Include(b => b.Warehouse)
                    .Where(b => b.Warehouse.Code != WarehouseCodes.FinishedGoods)
                    .ToListAsync();
                foreach (var b in batches) b.WorkOrderNo = newWorkOrderNo;
                await _context.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "库存批次工单号级联失败（不影响主流程）: OrderNo={OrderNo}, Sequence={Sequence}",
                orderNo, sequence);
        }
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

    public async Task<PagedResult<SubcontractOrderDto>> GetPagedAsync(SubcontractQueryParams query)
    {
        var queryable = _context.SubcontractOrders
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;

            queryable = queryable.Where(s =>
                s.OrderNo.Contains(kw) ||
                s.ProcessType.Contains(kw) ||
                s.OutPlantGrade.Contains(kw) ||
                s.OutSpecification.Contains(kw) ||
                (s.SupplierName != null && s.SupplierName.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)));
        }

        // 状态筛选
        if (!string.IsNullOrEmpty(query.Status) && Enum.TryParse<SubcontractOrderStatus>(query.Status, out var parsedStatus))
        {
            queryable = queryable.Where(s => s.Status == parsedStatus);
        }

        // 下单日期筛选
        if (query.DateFrom.HasValue)
        {
            var from = query.DateFrom.Value.Date;
            queryable = queryable.Where(s => s.OrderDate >= from);
        }
        if (query.DateTo.HasValue)
        {
            var to = query.DateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.OrderDate < to);
        }

        // 标准牌号（只读派生列，一律按 OutPlantGrade 查对照表 国数→美数→欧数，兜底 OutPlantGrade）筛选
        if (query.Filters != null)
        {
            var standardGradeFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("StandardGrade", StringComparison.OrdinalIgnoreCase));
            if (standardGradeFilter != null)
            {
                var sgValues = (standardGradeFilter.Values ?? new List<string>())
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .ToList();
                if (sgValues.Count > 0)
                {
                    queryable = queryable.Where(s => sgValues.Contains(
                        (_context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? _context.StandardGradeMappings
                            .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                            .Select(m => m.StandardGrade).FirstOrDefault()
                        ?? s.OutPlantGrade)!));
                }
                query.Filters.Remove(standardGradeFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        // 标准牌号排序表达式（只读派生列）
        Expression<Func<SubcontractOrder, string?>> standardGradeSelector = s =>
            _context.StandardGradeMappings
                .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                .Select(m => m.StandardGrade).FirstOrDefault()
            ?? _context.StandardGradeMappings
                .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                .Select(m => m.StandardGrade).FirstOrDefault()
            ?? _context.StandardGradeMappings
                .Where(m => m.PlantGrade.Trim() == s.OutPlantGrade.Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                .Select(m => m.StandardGrade).FirstOrDefault()
            ?? s.OutPlantGrade;

        // 排序
        queryable = query.SortBy?.ToLower() switch
        {
            "orderno" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OrderNo)
                : queryable.OrderBy(s => s.OrderNo),
            "orderdate" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OrderDate)
                : queryable.OrderBy(s => s.OrderDate),
            "processtype" => query.IsDescending
                ? queryable.OrderByDescending(s => s.ProcessType)
                : queryable.OrderBy(s => s.ProcessType),
            "outmaterialcategory" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OutMaterialCategory)
                : queryable.OrderBy(s => s.OutMaterialCategory),
            "outplantgrade" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OutPlantGrade)
                : queryable.OrderBy(s => s.OutPlantGrade),
            "standardgrade" => query.IsDescending
                ? queryable.OrderByDescending(standardGradeSelector)
                : queryable.OrderBy(standardGradeSelector),
            "outspecification" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OutSpecification)
                : queryable.OrderBy(s => s.OutSpecification),
            "outquantity" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OutQuantity)
                : queryable.OrderBy(s => s.OutQuantity),
            "outweight" => query.IsDescending
                ? queryable.OrderByDescending(s => s.OutWeight)
                : queryable.OrderBy(s => s.OutWeight),
            "returndeadline" => query.IsDescending
                ? queryable.OrderByDescending(s => s.ReturnDeadline)
                : queryable.OrderBy(s => s.ReturnDeadline),
            "requiredrecoveryrate" => query.IsDescending
                ? queryable.OrderByDescending(s => s.RequiredRecoveryRate)
                : queryable.OrderBy(s => s.RequiredRecoveryRate),
            "suppliername" => query.IsDescending
                ? queryable.OrderByDescending(s => s.SupplierName ?? "")
                : queryable.OrderBy(s => s.SupplierName ?? ""),
            "status" => query.IsDescending
                ? queryable.OrderByDescending(s => s.Status)
                : queryable.OrderBy(s => s.Status),
            "isforcecompleted" => query.IsDescending
                ? queryable.OrderByDescending(s => s.IsForceCompleted)
                : queryable.OrderBy(s => s.IsForceCompleted),
            "inquantity" => query.IsDescending
                ? queryable.OrderByDescending(s => s.InQuantity ?? 0)
                : queryable.OrderBy(s => s.InQuantity ?? 0),
            "inweight" => query.IsDescending
                ? queryable.OrderByDescending(s => s.InWeight ?? 0)
                : queryable.OrderBy(s => s.InWeight ?? 0),
            "remark" => query.IsDescending
                ? queryable.OrderByDescending(s => s.Remark ?? "")
                : queryable.OrderBy(s => s.Remark ?? ""),
            _ => query.IsDescending
                ? queryable.OrderByDescending(s => s.CreatedTime)
                : queryable.OrderBy(s => s.CreatedTime)
        };

        var totalCount = await queryable.CountAsync();
        var entityList = await queryable
            .Include(s => s.ReturnItems.OrderBy(r => r.Sequence))
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        var items = entityList.Select(ToDto).ToList();

        // 标准牌号（只读计算字段，一律按 OutPlantGrade 查对照表）
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        foreach (var item in items)
            item.StandardGrade = StandardGradeResolver.ResolveByPlantGrade(item.OutPlantGrade, sgLookup);

        // 批量查询实发量（仓库出库汇总）
        var orderNos = items.Select(i => i.OrderNo).ToList();
        var outboundWeights = await _context.OutboundRecords
            .Where(r => r.OutboundType == OutboundType.SubcontractOut
                && r.SourceOrderNo != null
                && orderNos.Contains(r.SourceOrderNo))
            .GroupBy(r => r.SourceOrderNo)
            .Select(g => new { OrderNo = g.Key, Quantity = g.Sum(r => (int?)r.OutboundQuantity), Weight = g.Sum(r => (decimal?)r.OutboundWeight) })
            .ToListAsync();
        var weightMap = outboundWeights.ToDictionary(x => x.OrderNo!, x => (decimal?)x.Weight, StringComparer.OrdinalIgnoreCase);
        var quantityMap = outboundWeights.ToDictionary(x => x.OrderNo!, x => (int?)x.Quantity, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            item.ActualOutboundWeight = weightMap.GetValueOrDefault(item.OrderNo);
            item.ActualOutboundQuantity = quantityMap.GetValueOrDefault(item.OrderNo);
        }

        // 批量查询退货量（委外单号级，各序号求和）
        if (orderNos.Count > 0)
        {
            var returnSummary = await BuildReturnSummaryAsync(orderNos);
            foreach (var item in items)
            {
                if (returnSummary.TryGetValue(item.OrderNo, out var rs))
                {
                    item.ReturnQuantity = rs.BySequence.Values.Sum(x => x.Quantity);
                    item.ReturnWeight = rs.BySequence.Values.Sum(x => x.Weight);
                }
            }
        }

        // 回收形态拆分（2026-12-07）：回收批形态 = 委外单「实际发出形态」→ 圆棒未加工（未加工原料退回，不涉及子项）；
        // 荒管已回收 = 总回收 − 圆棒未加工，保证两列之和与落库总回收一致。
        // ⚠️ 实际发出形态以「出库记录(SubcontractOut) → 原批 MaterialForm」为准：单头 OutMaterialCategory 为创建页
        //    人工选择，可能与实际发出不一致（真库 WW261207001 单头记荒管、实际发出批为圆棒 → 未加工退回被误记入荒管已回收）；
        //    仅在无出库记录可查时回落单头字段。
        if (orderNos.Count > 0)
        {
            var recoveryForms = await _context.InventoryBatches.AsNoTracking()
                .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
                .Select(b => new { b.SourceOrderNo, b.MaterialForm, b.InitialQuantity, b.InitialWeight })
                .ToListAsync();
            var formsByOrder = recoveryForms
                .Where(b => !string.IsNullOrWhiteSpace(b.SourceOrderNo))
                .GroupBy(b => b.SourceOrderNo!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var issuedRows = await (
                from r in _context.OutboundRecords.AsNoTracking()
                where r.OutboundType == OutboundType.SubcontractOut
                      && r.SourceOrderNo != null
                      && r.InventoryBatchNo != null
                      && orderNos.Contains(r.SourceOrderNo)
                join b in _context.InventoryBatches.AsNoTracking()
                    on r.InventoryBatchNo! equals b.InventoryBatchNo
                select new { r.SourceOrderNo, b.MaterialForm })
                .ToListAsync();
            var issuedFormsByOrder = issuedRows
                .Where(x => x.SourceOrderNo != null)
                .GroupBy(x => x.SourceOrderNo!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.MaterialForm).ToHashSet(),
                    StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                var unprocessedQty = 0;
                var unprocessedWgt = 0m;
                if (formsByOrder.TryGetValue(item.OrderNo, out var batches))
                {
                    var issuedForms = issuedFormsByOrder.TryGetValue(item.OrderNo, out var forms) && forms.Count > 0
                        ? forms
                        : new HashSet<MaterialForm> { item.OutMaterialCategory };
                    var unprocessed = batches.Where(b => issuedForms.Contains(b.MaterialForm)).ToList();
                    unprocessedQty = unprocessed.Sum(b => b.InitialQuantity);
                    unprocessedWgt = unprocessed.Sum(b => b.InitialWeight);
                }
                item.UnprocessedQuantity = unprocessedQty;
                item.UnprocessedWeight = unprocessedWgt;
                item.MachinedQuantity = Math.Max(0, (item.InQuantity ?? 0) - unprocessedQty);
                item.MachinedWeight = Math.Max(0m, (item.InWeight ?? 0m) - unprocessedWgt);
            }
        }

        return new PagedResult<SubcontractOrderDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<SubcontractOrderDto> GetByIdAsync(int id)
    {
        var entity = await _context.SubcontractOrders
            .AsNoTracking()
            .Include(s => s.ReturnItems.OrderBy(r => r.Sequence))
            .FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外单不存在");

        var dto = ToDto(entity);

        // 收集所有 ReturnItem 的 SourceWorkOrderNo，批量查询 WorkOrder
        var woNos = entity.ReturnItems
            .Where(r => !string.IsNullOrEmpty(r.SourceWorkOrderNo))
            .Select(r => r.SourceWorkOrderNo!)
            .Distinct()
            .ToList();

        var workOrders = new Dictionary<string, WoEntity>();
        if (woNos.Count > 0)
        {
            workOrders = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => woNos.Contains(w.WorkOrderNo))
                .ToDictionaryAsync(w => w.WorkOrderNo, w => w);
        }

        // 退货量补充：委外单号级（详情表头「退货总量」）+ 序号级（明细「退货量」）
        var returnSummary = await BuildReturnSummaryAsync(new[] { entity.OrderNo });
        var returnBySequence = returnSummary.TryGetValue(entity.OrderNo, out var rs) ? rs.BySequence : new Dictionary<int, (int Quantity, decimal Weight)>();
        dto.ReturnQuantity = returnBySequence.Values.Sum(x => x.Quantity);
        dto.ReturnWeight = returnBySequence.Values.Sum(x => x.Weight);

        // 标准牌号（只读计算字段，一律按工厂牌号查对照表）
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        dto.StandardGrade = StandardGradeResolver.ResolveByPlantGrade(dto.OutPlantGrade, sgLookup);

        dto.ReturnItems = entity.ReturnItems.Select(r =>
        {
            var itemDto = new SubcontractReturnItemDto
            {
                Id = r.Id,
                SubcontractOrderId = r.SubcontractOrderId,
                Sequence = r.Sequence,
                MaterialCategory = r.MaterialCategory,
                StandardGrade = StandardGradeResolver.ResolveByPlantGrade(r.PlantGrade, sgLookup),
                PlantGrade = r.PlantGrade,
                ProcessSpecification = r.ProcessSpecification,
                UnitWeight = r.UnitWeight,
                RequiredQuantity = r.RequiredQuantity,
                RequiredWeight = r.RequiredWeight,
                InputMultiple = r.InputMultiple,
                YieldRate = r.YieldRate,
                Remark = r.Remark,
                PricingUnit = r.PricingUnit,
                ProcessUnitPrice = r.ProcessUnitPrice,
                ProcessTotalAmount = r.ProcessTotalAmount,
                SourceWorkOrderNo = r.SourceWorkOrderNo,
                ReturnedQuantity = r.ReturnedQuantity,
                ReturnedWeight = r.ReturnedWeight,
                ProcessStatus = Enum.TryParse<SubcontractOrderStatus>(r.ProcessStatus, out var ps) ? ps : default,
                IsForceCompleted = r.IsForceCompleted
            };

            // 序号级退货量补充
            if (returnBySequence.TryGetValue(r.Sequence, out var ret))
            {
                itemDto.ReturnQuantity = ret.Quantity;
                itemDto.ReturnWeight = ret.Weight;
            }

            // 按每个 ReturnItem 各自的 SourceWorkOrderNo 填充 Wo* 字段
            if (r.SourceWorkOrderNo != null && workOrders.TryGetValue(r.SourceWorkOrderNo, out var wo))
            {
                FillWorkOrderFields(itemDto, wo);
            }

            return itemDto;
        }).ToList();

        return dto;
    }

    /// <summary>
    /// 加工要求明细「用料成品比」相关字段必填校验：按来源工单长度状态判定 ——
    /// 定尺族「投料制成倍」必填（&gt; 0）；非定尺族「成材率(%)」必填（&gt; 0）。
    /// 无来源工单 / 工单不存在 → 不校验（成品比显示「-」）。
    /// </summary>
    private async Task ValidateMaterialPlanFieldsAsync(
        IReadOnlyList<(string? SourceWorkOrderNo, int? InputMultiple, decimal? YieldRate)> rows)
    {
        var woNos = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.SourceWorkOrderNo))
            .Select(r => r.SourceWorkOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (woNos.Count == 0) return;

        var wos = await _context.WorkOrders.AsNoTracking()
            .Where(w => woNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.WorkOrderNo, w.LengthStatus })
            .ToListAsync();
        var map = new Dictionary<string, LengthStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in wos) map[w.WorkOrderNo.Trim()] = w.LengthStatus;

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (string.IsNullOrWhiteSpace(row.SourceWorkOrderNo)) continue;
            if (!map.TryGetValue(row.SourceWorkOrderNo.Trim(), out var lengthStatus)) continue;

            if (lengthStatus.IsFixedFamily())
            {
                if (!row.InputMultiple.HasValue || row.InputMultiple.Value <= 0)
                    throw new BusinessException($"第{i + 1}条明细：来源工单为定尺族，「投料制成倍」必填且须大于 0");
            }
            else if (!row.YieldRate.HasValue || row.YieldRate.Value <= 0)
            {
                throw new BusinessException($"第{i + 1}条明细：来源工单为非定尺族，「成材率(%)」必填且须大于 0");
            }
        }
    }

    public async Task<SubcontractOrderDto> CreateAsync(CreateSubcontractOrderRequest request)
    {
        if (request.ReturnItems == null || request.ReturnItems.Count == 0)
            throw new BusinessException("至少需要一条委外明细要求");

        await ValidateMaterialPlanFieldsAsync(
            request.ReturnItems.Select(r => (r.SourceWorkOrderNo, r.InputMultiple, r.YieldRate)).ToList());

        // Serializable事务：防止并发读取到相同maxSeq导致唯一键冲突
        SubcontractOrder entity = null!;
        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            try
            {
                var orderNo = await GenerateOrderNoAsync();
                var supplierName = await _context.SupplierProfiles
                    .Where(s => s.Id == request.SupplierId)
                    .Select(s => s.SupplierName ?? s.SupplierFullName)
                    .FirstOrDefaultAsync();

                entity = new SubcontractOrder
                {
                    OrderNo = orderNo,
                    SupplierId = request.SupplierId,
                    SupplierName = supplierName,
                    OrderDate = request.OrderDate,
                    ProcessType = "Piercing",
                    OutMaterialCategory = request.OutMaterialCategory,
                    OutPlantGrade = request.OutPlantGrade,
                    OutSpecification = request.OutSpecification,
                    OutQuantity = request.OutQuantity,
                    OutWeight = request.OutWeight,
                    ReturnDeadline = request.ReturnDeadline,
                    RequiredRecoveryRate = ValidateRecoveryRate(request.RequiredRecoveryRate),
                    Remark = request.Remark
                };

                int seq = 1;
                foreach (var item in request.ReturnItems)
                {
                    var (pricingUnit, unitPrice, totalAmount) = ResolveItemPricing(item);
                    entity.ReturnItems.Add(new SubcontractReturnItem
                    {
                        Sequence = seq++,
                        MaterialCategory = item.MaterialCategory,
                        PlantGrade = item.PlantGrade,
                        ProcessSpecification = item.ProcessSpecification,
                        UnitWeight = item.UnitWeight,
                        RequiredQuantity = item.RequiredQuantity,
                        RequiredWeight = item.RequiredWeight,
                        InputMultiple = item.InputMultiple,
                        YieldRate = item.YieldRate,
                        Remark = item.Remark,
                        PricingUnit = pricingUnit,
                        ProcessUnitPrice = unitPrice,
                        ProcessTotalAmount = totalAmount,
                        SourceWorkOrderNo = item.SourceWorkOrderNo
                    });
                }

                _context.SubcontractOrders.Add(entity);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        var dto = ToDto(entity);

        foreach (var ri in entity.ReturnItems)
            await TryRefreshExecutionSummaryAsync(ri.SourceWorkOrderNo);

        dto.ReturnItems = entity.ReturnItems.Select(r => new SubcontractReturnItemDto
        {
            Id = r.Id,
            SubcontractOrderId = r.SubcontractOrderId,
            Sequence = r.Sequence,
            MaterialCategory = r.MaterialCategory,
            PlantGrade = r.PlantGrade,
            ProcessSpecification = r.ProcessSpecification,
            UnitWeight = r.UnitWeight,
            RequiredQuantity = r.RequiredQuantity,
            RequiredWeight = r.RequiredWeight,
            InputMultiple = r.InputMultiple,
            YieldRate = r.YieldRate,
            Remark = r.Remark,
            PricingUnit = r.PricingUnit,
            ProcessUnitPrice = r.ProcessUnitPrice,
            ProcessTotalAmount = r.ProcessTotalAmount,
            SourceWorkOrderNo = r.SourceWorkOrderNo,
            ReturnedQuantity = r.ReturnedQuantity,
            ReturnedWeight = r.ReturnedWeight,
            ProcessStatus = Enum.TryParse<SubcontractOrderStatus>(r.ProcessStatus, out var ps) ? ps : default,
            IsForceCompleted = r.IsForceCompleted
        }).ToList();

        return dto;
    }

    public async Task<SubcontractOrderDto> UpdateAsync(int id, UpdateSubcontractOrderRequest request)
    {
        var entity = await _context.SubcontractOrders
            .Include(s => s.ReturnItems)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外单不存在");

        // 明细来源工单号变更时，旧工单读模型也需刷新
        var oldSourceWorkOrderNos = entity.ReturnItems
            .Select(r => r.SourceWorkOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var oldSupplierName = entity.SupplierName;
        var oldOutMaterialCategory = entity.OutMaterialCategory;
        var oldOutPlantGrade = entity.OutPlantGrade;
        var oldOutSpecification = entity.OutSpecification;
        var oldOutQuantity = entity.OutQuantity;
        var oldOutWeight = entity.OutWeight;
        var oldReturnDeadline = entity.ReturnDeadline;
        var oldRequiredRecoveryRate = entity.RequiredRecoveryRate;
        var oldRemark = entity.Remark;
        var oldStatus = entity.Status;
        var oldItemCount = entity.ReturnItems.Count;

        // 级联用：按序号记录旧来源工单号（全量替换子表后原集合失效，故先快照）
        var oldSourceWorkOrderBySeq = entity.ReturnItems
            .GroupBy(r => r.Sequence)
            .ToDictionary(g => g.Key, g => g.First().SourceWorkOrderNo);

        if (entity.Status == SubcontractOrderStatus.Completed)
        {
            // 已完成：仅允许修改明细中的来源工单号
            var itemSeq = 0;
            foreach (var item in request.ReturnItems)
            {
                if (itemSeq < entity.ReturnItems.Count)
                {
                    entity.ReturnItems[itemSeq].SourceWorkOrderNo = item.SourceWorkOrderNo;
                }
                itemSeq++;
            }
        }
        else
        {
            entity.SupplierId = request.SupplierId;
            entity.SupplierName = await _context.SupplierProfiles
                .Where(s => s.Id == request.SupplierId)
                .Select(s => s.SupplierName ?? s.SupplierFullName)
                .FirstOrDefaultAsync();
            entity.ProcessType = "Piercing";
            entity.OutMaterialCategory = request.OutMaterialCategory;
            entity.OutPlantGrade = request.OutPlantGrade;
            entity.OutSpecification = request.OutSpecification;
            entity.OutQuantity = request.OutQuantity;
            entity.OutWeight = request.OutWeight;
            entity.ReturnDeadline = request.ReturnDeadline ?? entity.ReturnDeadline;
            entity.RequiredRecoveryRate = ValidateRecoveryRate(request.RequiredRecoveryRate);
            entity.Remark = request.Remark ?? entity.Remark;

            // 全量替换子表
            _context.SubcontractReturnItems.RemoveRange(entity.ReturnItems);

            int seq = 1;
            foreach (var item in request.ReturnItems)
            {
                var (pricingUnit, unitPrice, totalAmount) = ResolveItemPricing(item);
                entity.ReturnItems.Add(new SubcontractReturnItem
                {
                    Sequence = seq++,
                    MaterialCategory = item.MaterialCategory,
                    PlantGrade = item.PlantGrade,
                    ProcessSpecification = item.ProcessSpecification,
                    UnitWeight = item.UnitWeight,
                    RequiredQuantity = item.RequiredQuantity,
                    RequiredWeight = item.RequiredWeight,
                    InputMultiple = item.InputMultiple,
                    YieldRate = item.YieldRate,
                    Remark = item.Remark,
                    PricingUnit = pricingUnit,
                    ProcessUnitPrice = unitPrice,
                    ProcessTotalAmount = totalAmount,
                    SourceWorkOrderNo = item.SourceWorkOrderNo,
                    IsForceCompleted = item.IsForceCompleted
                });
            }

            // 全量替换子表后重新同步回收数据（防替换丢失已进库的回收支数/重量）
            var batches = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.SourceOrderNo == entity.OrderNo)
                .ToListAsync();
            var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverRatio", 1.05m);
            var overDeviation = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverDeviation", 100m);
            // 退货量（序号级）：状态判定按「净回收 = 回收 - 退货」
            var returnSummary = await BuildReturnSummaryAsync(new[] { entity.OrderNo });
            var returnBySequence = returnSummary.TryGetValue(entity.OrderNo, out var rs) ? rs.BySequence : null;
            var orderReturnWeight = returnBySequence?.Values.Sum(x => x.Weight) ?? 0m;
            entity.InQuantity = batches.Sum(b => b.InitialQuantity);
            entity.InWeight = batches.Sum(b => b.InitialWeight);
            foreach (var item in entity.ReturnItems)
                SubcontractHelper.SyncReturnItemFromBatches(item, batches, overRatio, overDeviation, returnBySequence);
            if (!entity.IsForceCompleted)
                await RecalcSubcontractStatusAsync(entity, orderReturnWeight);
            else
                ForceCompleteAllReturnItems(entity);
        }

        await ValidateMaterialPlanFieldsAsync(
            entity.ReturnItems.Select(r => (r.SourceWorkOrderNo, r.InputMultiple, r.YieldRate)).ToList());

        await _context.SaveChangesAsync();

        var changes = new List<string>();
        if (entity.SupplierName != oldSupplierName) changes.Add($"委外单位：{oldSupplierName ?? "-"} → {entity.SupplierName ?? "-"}");
        if (entity.OutMaterialCategory != oldOutMaterialCategory) changes.Add($"委外物料分类：{EnumHelper.GetDisplayName(oldOutMaterialCategory)} → {EnumHelper.GetDisplayName(entity.OutMaterialCategory)}");
        if (entity.OutPlantGrade != oldOutPlantGrade) changes.Add($"委外牌号：{oldOutPlantGrade ?? "-"} → {entity.OutPlantGrade ?? "-"}");
        if (entity.OutSpecification != oldOutSpecification) changes.Add($"委外规格：{oldOutSpecification ?? "-"} → {entity.OutSpecification ?? "-"}");
        if (entity.OutQuantity != oldOutQuantity) changes.Add($"发出数量：{oldOutQuantity} → {entity.OutQuantity}");
        if (entity.OutWeight != oldOutWeight) changes.Add($"发出重量：{oldOutWeight:0.#} → {entity.OutWeight:0.#}");
        if (entity.ReturnDeadline != oldReturnDeadline) changes.Add($"回收截止日期：{oldReturnDeadline:yyyy-MM-dd} → {entity.ReturnDeadline:yyyy-MM-dd}");
        if (entity.RequiredRecoveryRate != oldRequiredRecoveryRate) changes.Add($"要求回收率：{oldRequiredRecoveryRate} → {entity.RequiredRecoveryRate}");
        if (entity.Remark != oldRemark) changes.Add($"备注：{oldRemark ?? "-"} → {entity.Remark ?? "-"}");
        if (entity.ReturnItems.Count != oldItemCount) changes.Add($"明细条数：{oldItemCount} → {entity.ReturnItems.Count}");
        if (entity.Status != oldStatus) changes.Add($"状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(entity.Status)}");
        if (changes.Count > 0)
            await LogOperationAsync(entity.Id, "变更", $"委外单号={entity.OrderNo}；" + string.Join("；", changes), entity.OrderNo);

        // 来源工单号变更 → 级联更新对应序号的回收入库批（排除订单成品区）
        var savedItems = await _context.SubcontractReturnItems.AsNoTracking()
            .Where(r => r.SubcontractOrderId == entity.Id)
            .Select(r => new { r.Sequence, r.SourceWorkOrderNo })
            .ToListAsync();
        foreach (var si in savedItems)
        {
            oldSourceWorkOrderBySeq.TryGetValue(si.Sequence, out var oldWo);
            await TryCascadeInventoryBatchWorkOrderAsync(entity.OrderNo, si.Sequence, oldWo, si.SourceWorkOrderNo);
        }

        var dto = ToDto(entity);
        dto.ReturnItems = entity.ReturnItems.OrderBy(r => r.Sequence).Select(r => new SubcontractReturnItemDto
        {
            Id = r.Id,
            SubcontractOrderId = r.SubcontractOrderId,
            Sequence = r.Sequence,
            MaterialCategory = r.MaterialCategory,
            PlantGrade = r.PlantGrade,
            ProcessSpecification = r.ProcessSpecification,
            UnitWeight = r.UnitWeight,
            RequiredQuantity = r.RequiredQuantity,
            RequiredWeight = r.RequiredWeight,
            InputMultiple = r.InputMultiple,
            YieldRate = r.YieldRate,
            Remark = r.Remark,
            PricingUnit = r.PricingUnit,
            ProcessUnitPrice = r.ProcessUnitPrice,
            ProcessTotalAmount = r.ProcessTotalAmount,
            SourceWorkOrderNo = r.SourceWorkOrderNo,
            ReturnedQuantity = r.ReturnedQuantity,
            ReturnedWeight = r.ReturnedWeight,
            ProcessStatus = Enum.TryParse<SubcontractOrderStatus>(r.ProcessStatus, out var ps) ? ps : default,
            IsForceCompleted = r.IsForceCompleted
        }).ToList();

        foreach (var ri in entity.ReturnItems)
            await TryRefreshExecutionSummaryAsync(ri.SourceWorkOrderNo);

        // 明细来源工单号变更后，旧工单也刷新（避免读模型残留）
        var newSourceWorkOrderNos = entity.ReturnItems
            .Select(r => r.SourceWorkOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var oldNo in oldSourceWorkOrderNos)
        {
            if (!newSourceWorkOrderNos.Contains(oldNo))
                await TryRefreshExecutionSummaryAsync(oldNo);
        }

        return dto;
    }

    public async Task SyncAllAsync()
    {
        var orders = await _context.SubcontractOrders
            .Include(s => s.ReturnItems)
            .ToListAsync();

        var orderNos = orders.Select(o => o.OrderNo).ToList();
        var batches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .ToListAsync();

        // 穿孔子表超量回收配置（专属参数，与工段委外 SubcontractOverRatio 分开配置）
        var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverRatio", 1.05m);
        var overDeviation = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverDeviation", 100m);

        // 退货量（序号级）：状态判定按「净回收 = 回收 - 退货」
        var returnSummary = await BuildReturnSummaryAsync(orderNos);

        foreach (var order in orders)
        {
            // SQL 查询后内存过滤须忽略大小写（SQL 排序规则不区分大小写，C# 默认 == 区分，委外单号手输可能大小写不一）
            var orderBatches = batches.Where(b => string.Equals(b.SourceOrderNo, order.OrderNo, StringComparison.OrdinalIgnoreCase)).ToList();

            order.InQuantity = orderBatches.Sum(b => b.InitialQuantity);
            order.InWeight = orderBatches.Sum(b => b.InitialWeight);

            var returnBySequence = returnSummary.TryGetValue(order.OrderNo, out var rs) ? rs.BySequence : null;
            var orderReturnWeight = returnBySequence?.Values.Sum(x => x.Weight) ?? 0m;

            // 同步每个 ReturnItem 的回收数据
            foreach (var item in order.ReturnItems)
            {
                SubcontractHelper.SyncReturnItemFromBatches(item, orderBatches, overRatio, overDeviation, returnBySequence);
            }

            // 主表强制完成 → 子表全部强制完成
            if (order.IsForceCompleted)
                ForceCompleteAllReturnItems(order);
            else
                await RecalcSubcontractStatusAsync(order, orderReturnWeight);
        }

        await _context.SaveChangesAsync();

        foreach (var order in orders)
            foreach (var item in order.ReturnItems)
                await TryRefreshExecutionSummaryAsync(item.SourceWorkOrderNo);
    }

public async Task UpdateStatusAsync(int id, UpdateOrderStatusRequest request)
    {
        var entity = await _context.SubcontractOrders
            .Include(s => s.ReturnItems)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外单不存在");

        entity.IsForceCompleted = request.IsForceCompleted;

        var oldStatus = entity.Status;

        if (entity.IsForceCompleted)
        {
            entity.Status = SubcontractOrderStatus.Completed;
            // 级联：主表强制完成 → 子表全部强制完成
            ForceCompleteAllReturnItems(entity);
        }
        else
        {
            // 穿孔子表超量回收配置（专属参数，与工段委外 SubcontractOverRatio 分开配置）
            var overRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverRatio", 1.05m);
            var overDeviation = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverDeviation", 100m);
            // 退货量（序号级）：状态判定按「净回收 = 回收 - 退货」
            var returnSummary = await BuildReturnSummaryAsync(new[] { entity.OrderNo });
            var returnBySequence = returnSummary.TryGetValue(entity.OrderNo, out var rs) ? rs.BySequence : null;
            var orderReturnWeight = returnBySequence?.Values.Sum(x => x.Weight) ?? 0m;

            await RecalcSubcontractStatusAsync(entity, orderReturnWeight);
            // 取消级联：每个子表按实际净回收数据重新计算
            foreach (var item in entity.ReturnItems)
            {
                item.IsForceCompleted = false;
                var returnQuantity = 0;
                var returnWeight = 0m;
                if (returnBySequence != null && returnBySequence.TryGetValue(item.Sequence, out var ret))
                {
                    returnQuantity = ret.Quantity;
                    returnWeight = ret.Weight;
                }
                SubcontractHelper.RecalcReturnItemStatus(item, overRatio, overDeviation, returnQuantity, returnWeight);
            }
        }

        await _context.SaveChangesAsync();

        if (entity.Status != oldStatus)
            await LogOperationAsync(entity.Id, "变更",
                $"委外单号={entity.OrderNo}；状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(entity.Status)}（强制完成={entity.IsForceCompleted}）",
                entity.OrderNo);

        foreach (var item in entity.ReturnItems)
            await TryRefreshExecutionSummaryAsync(item.SourceWorkOrderNo);
    }

    private static void ForceCompleteAllReturnItems(SubcontractOrder order)
    {
        foreach (var item in order.ReturnItems)
        {
            item.IsForceCompleted = true;
            item.ProcessStatus = SubcontractOrderStatus.Completed.ToString();
        }
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.SubcontractOrders
            .Include(s => s.ReturnItems)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (entity == null) throw new BusinessException("委外单不存在");

        // 已有入库记录引用 → 不允许删除（避免入库批成为孤儿）
        var referenced = await _context.InventoryBatches
            .AsNoTracking()
            .AnyAsync(b => b.SourceOrderNo == entity.OrderNo);
        if (referenced)
            throw new BusinessException($"委外单「{entity.OrderNo}」已有入库记录引用，不能删除");

        if (entity.Status == SubcontractOrderStatus.Completed) throw new BusinessException("已完成的委外单无法删除");

        var woNos = entity.ReturnItems
            .Select(r => r.SourceWorkOrderNo)
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Distinct()
            .ToList();
        _context.SubcontractOrders.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(entity.Id, "删除",
            $"委外单号={entity.OrderNo}；委外单位={entity.SupplierName ?? "-"}；委外物料分类={entity.OutMaterialCategory}；委外牌号={entity.OutPlantGrade}；委外规格={entity.OutSpecification}；发出数量={entity.OutQuantity}；发出重量={entity.OutWeight:0.#}；明细条数={entity.ReturnItems.Count}；状态={EnumHelper.GetDisplayName(entity.Status)}",
            entity.OrderNo);

        foreach (var woNo in woNos) await TryRefreshExecutionSummaryAsync(woNo);
    }

    // ========== 用料计划执行状态 ==========

    public async Task<List<ProcurementStatusDto>> GetProcurementStatusAsync()
    {
        return await _purchaseService.GetPiercingProcurementStatusAsync();
    }

    public async Task<List<OrderMismatchInfo>> GetMismatchedSubcontractOrdersAsync()
    {
        // 委外明细中挂了来源工单号的记录（含物料类别，用于衔接点物料类型校验）
        var returnItems = await _context.SubcontractReturnItems
            .AsNoTracking()
            .Where(r => r.SourceWorkOrderNo != null && r.SourceWorkOrderNo != "")
            .Select(r => new { r.SubcontractOrderId, r.SourceWorkOrderNo, r.MaterialCategory })
            .ToListAsync();

        if (returnItems.Count == 0)
            return new List<OrderMismatchInfo>();

        // 委外单号映射
        var subcontractIds = returnItems.Select(r => r.SubcontractOrderId).Distinct().ToList();
        var orderNoMap = await _context.SubcontractOrders
            .AsNoTracking()
            .Where(o => subcontractIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.OrderNo);

        // 来源工单是否存在 + 是否仍关联圆棒穿孔计划
        // 委外侧基准 = RoundBarPiercingPlan（圆棒穿孔计划），不是采购用料计划
        var woNos = returnItems.Select(r => r.SourceWorkOrderNo!.Trim()).Distinct().ToList();
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => woNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.Id, w.WorkOrderNo })
            .ToListAsync();
        var woIdByNo = workOrders.ToDictionary(w => w.WorkOrderNo, w => w.Id, StringComparer.OrdinalIgnoreCase);
        var woIds = workOrders.Select(w => w.Id).ToList();
        var piercingWoIdSet = woIds.Count == 0
            ? new HashSet<int>()
            : (await _context.RoundBarPiercingPlans
                .AsNoTracking()
                .Where(p => woIds.Contains(p.WorkOrderId) && p.RequiredWeight > 0)
                .Select(p => p.WorkOrderId)
                .Distinct()
                .ToListAsync()).ToHashSet();

        var mismatches = new List<OrderMismatchInfo>();
        foreach (var group in returnItems.GroupBy(r => r.SubcontractOrderId))
        {
            var orderNo = orderNoMap.GetValueOrDefault(group.Key, "");
            if (string.IsNullOrEmpty(orderNo)) continue;

            var issues = new List<string>();
            foreach (var r in group)
            {
                var woNo = r.SourceWorkOrderNo!.Trim();
                if (!woIdByNo.TryGetValue(woNo, out var woId))
                {
                    issues.Add($"委外单号「{orderNo}」的来源工单号「{woNo}」在工单管理中不存在，需修改！");
                }
                else if (!piercingWoIdSet.Contains(woId))
                {
                    issues.Add($"委外单号「{orderNo}」的来源工单号「{woNo}」已不关联圆棒穿孔计划，需修改！");
                }
                else if (r.MaterialCategory != MaterialForm.RoughTube)
                {
                    issues.Add($"委外单号「{orderNo}」中来源工单「{woNo}」的明细物料类别为「{GetMaterialFormText(r.MaterialCategory)}」，圆棒穿孔的回收物料类别应为「荒管」，需修改！");
                }
            }

            if (issues.Count == 0) continue;

            mismatches.Add(new OrderMismatchInfo
            {
                OrderNo = orderNo,
                MismatchedWorkOrderNos = group.Select(r => r.SourceWorkOrderNo!).Distinct().ToList(),
                Issues = issues
            });
        }

        return mismatches;
    }

    /// <summary>物料形态 → 中文显示名（衔接异常提示用）</summary>
    private static string GetMaterialFormText(MaterialForm materialCategory)
        => EnumHelper.GetDisplayName(materialCategory);

    public async Task<PlanDetailDto?> GetPlanDetailAsync(string workOrderNo, string materialCategory)
    {
        return await _purchaseService.GetPlanDetailAsync(workOrderNo, materialCategory);
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SubcontractOrderFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var query = from s in _context.SubcontractOrders.AsNoTracking()
                        select new
                        {
                            s.OrderNo,
                            s.OrderDate,
                            s.ProcessType,
                            s.OutMaterialCategory,
                            s.OutPlantGrade,
                            s.OutSpecification,
                            s.ReturnDeadline,
                            s.SupplierName,
                            s.CreatedBy,
                            s.CreatedTime,
                            s.UpdatedBy,
                            s.UpdatedTime
                        };

            var all = await query.ToListAsync();

            var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
            var standardGrades = all
                .Select(x => StandardGradeResolver.ResolveByPlantGrade(x.OutPlantGrade, sgLookup))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["OrderNo"] = all.Select(x => x.OrderNo).Distinct().OrderBy(x => x).ToList(),
                ["OrderDate"] = all.Select(x => x.OrderDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ProcessType"] = all.Select(x => x.ProcessType).Distinct().OrderBy(x => x).ToList(),
                ["OutMaterialCategory"] = all.Select(x => x.OutMaterialCategory.ToString()).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = standardGrades,
                ["OutPlantGrade"] = all.Select(x => x.OutPlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["OutSpecification"] = all.Select(x => x.OutSpecification).Distinct().OrderBy(x => x).ToList(),
                ["ReturnDeadline"] = all.Where(x => x.ReturnDeadline != null).Select(x => x.ReturnDeadline!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["SupplierName"] = all.Where(x => x.SupplierName != null).Select(x => x.SupplierName!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedBy"] = all.Where(x => x.CreatedBy != null).Select(x => x.CreatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedTime"] = all.Select(x => x.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedBy"] = all.Where(x => x.UpdatedBy != null).Select(x => x.UpdatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = all.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
            };

        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 子项执行查询 ==========

    public async Task<PagedResult<SubcontractReturnItemListDto>> GetReturnItemListAsync(QueryParams query, string? status = null, SubcontractPiercingLinkFilterDto? linkFilter = null)
    {
        var queryable = _context.SubcontractReturnItems
            .AsNoTracking()
            .AsQueryable();

        // 关键字搜索（SQL 层保留，减少加载量）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(i =>
                (i.OrderNo != null && i.OrderNo.Contains(kw)) ||
                (i.SourceWorkOrderNo != null && i.SourceWorkOrderNo.Contains(kw)) ||
                (i.SubcontractOrder.SupplierName != null && i.SubcontractOrder.SupplierName.Contains(kw)) ||
                (i.PlantGrade != null && i.PlantGrade.Contains(kw)) ||
                i.ProcessSpecification.Contains(kw));
        }

        // 状态筛选（SQL 层保留）
        if (!string.IsNullOrEmpty(status))
            queryable = queryable.Where(i => i.ProcessStatus == status);

        // 全量加载到内存，后续筛选/排序/分页均在内存中完成
        var rawItems = await queryable
            .Select(i => new
            {
                Id = i.Id,
                SubcontractOrderId = i.SubcontractOrderId,
                Sequence = i.Sequence,
                OrderNo = i.OrderNo ?? i.SubcontractOrder.OrderNo,
                SupplierName = i.SubcontractOrder.SupplierName,
                OrderDate = i.SubcontractOrder.OrderDate,
                SourceWorkOrderNo = i.SourceWorkOrderNo,
                PlantGrade = i.PlantGrade,
                ProcessSpecification = i.ProcessSpecification,
                UnitWeight = i.UnitWeight,
                RequiredQuantity = i.RequiredQuantity,
                RequiredWeight = i.RequiredWeight,
                ReturnDeadline = i.SubcontractOrder.ReturnDeadline,
                PricingUnit = i.PricingUnit,
                ProcessUnitPrice = i.ProcessUnitPrice,
                ProcessTotalAmount = i.ProcessTotalAmount,
                Remark = i.Remark,
                ReturnedQuantity = i.ReturnedQuantity,
                ReturnedWeight = i.ReturnedWeight,
                IsForceCompleted = i.IsForceCompleted,
                ProcessStatus = i.ProcessStatus
            })
            .ToListAsync();

        var allItems = rawItems.Select(i => new SubcontractReturnItemListDto
        {
            Id = i.Id,
            SubcontractOrderId = i.SubcontractOrderId,
            Sequence = i.Sequence,
            OrderNo = i.OrderNo,
            SupplierName = i.SupplierName,
            OrderDate = i.OrderDate,
            SourceWorkOrderNo = i.SourceWorkOrderNo,
            PlantGrade = i.PlantGrade,
            ProcessSpecification = i.ProcessSpecification,
            UnitWeight = i.UnitWeight,
            RequiredQuantity = i.RequiredQuantity,
            RequiredWeight = i.RequiredWeight,
            RequiredArrivalDate = i.ReturnDeadline,
            PricingUnit = i.PricingUnit,
            ProcessUnitPrice = i.ProcessUnitPrice,
            ProcessTotalAmount = i.ProcessTotalAmount,
            Remark = i.Remark,
            ReturnedQuantity = i.ReturnedQuantity,
            ReturnedWeight = i.ReturnedWeight,
            IsForceCompleted = i.IsForceCompleted,
            ProcessStatus = EnumHelper.TryParse<SubcontractOrderStatus>(i.ProcessStatus)
        }).ToList();

        // 退货量（序号级）+ 截止回收日补充（退货出库 ReturnSourceInventoryBatchNo → 原仓库批 → SourceOrderNo==委外单号；截止回收日=仓库批 InboundDate 最大值）
        var orderNos = allItems.Select(x => x.OrderNo)
            .Where(x => !string.IsNullOrEmpty(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (orderNos.Count > 0)
        {
            var returnSummary = await BuildReturnSummaryAsync(orderNos);
            foreach (var item in allItems)
            {
                if (item.OrderNo != null && returnSummary.TryGetValue(item.OrderNo, out var rs))
                {
                    if (rs.BySequence.TryGetValue(item.Sequence, out var s))
                    {
                        item.ReturnQuantity = s.Quantity;
                        item.ReturnWeight = s.Weight;
                    }
                    item.ReturnDeadline = rs.LastDate;
                }
            }
        }

        // 工单实时关注：按来源工单号关联工单执行状况读模型（无记录默认 null → 前端 "-"）
        var workOrderNos = allItems.Where(x => !string.IsNullOrEmpty(x.SourceWorkOrderNo))
            .Select(x => x.SourceWorkOrderNo!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (workOrderNos.Count > 0)
        {
            var execLookup = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                .Where(e => workOrderNos.Contains(e.WorkOrderNo))
                .Select(e => new { e.WorkOrderNo, e.ScheduleStage, e.UrgencyLevel, e.RawMaterialLockRemark, e.TheoreticalCutoffDate })
                .ToListAsync();
            var execMap = execLookup.ToDictionary(e => e.WorkOrderNo, e => e, StringComparer.OrdinalIgnoreCase);

            // 来源工单所属订单号（供列表「来源工单号」列打开工单进度树；工单不存在则留空 → 单元格退化为纯文本）
            var salesOrderMap = await _context.WorkOrders.AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.SalesOrderNo })
                .ToDictionaryAsync(w => w.WorkOrderNo, w => w.SalesOrderNo, StringComparer.OrdinalIgnoreCase);

            foreach (var item in allItems)
            {
                if (item.SourceWorkOrderNo != null && salesOrderMap.TryGetValue(item.SourceWorkOrderNo, out var salesOrderNo))
                    item.SalesOrderNo = salesOrderNo;

                if (item.SourceWorkOrderNo != null && execMap.TryGetValue(item.SourceWorkOrderNo, out var exec))
                {
                    item.ExecutionScheduleStage = exec.ScheduleStage;
                    item.ExecutionUrgencyLevel = exec.UrgencyLevel;
                    item.ExecutionRawMaterialLockRemark = exec.RawMaterialLockRemark;
                    item.ExecutionTheoreticalCutoffDate = exec.TheoreticalCutoffDate;
                }
            }
        }

        // 在穿孔卡片点击联动筛选（2026-12-09）：与 GetPiercingInProgressAsync 单元格同源
        // —— 未完成子项、逐子项在穿孔量>0、委外单位与工单紧急性匹配，故联动行集与格值对齐。
        if (linkFilter != null)
        {
            var filterSupplier = string.IsNullOrWhiteSpace(linkFilter.SupplierName) ? null : linkFilter.SupplierName.Trim();
            allItems = allItems.Where(item =>
            {
                if (!IsUnfinished(item))
                    return false;
                var pending = Math.Max(0, (item.RequiredWeight ?? 0m) - Math.Max(0, item.ReturnedWeight - item.ReturnWeight));
                if (pending <= 0)
                    return false;

                var supplier = string.IsNullOrWhiteSpace(item.SupplierName) ? "未填写单位" : item.SupplierName.Trim();
                if (filterSupplier != null && !string.Equals(supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
                    return false;

                if (linkFilter.UrgencyKey != null)
                {
                    var key = string.IsNullOrWhiteSpace(item.SourceWorkOrderNo)
                        ? ""
                        : (UrgencyLevelKeys.ToKey(item.ExecutionUrgencyLevel) ?? "");
                    if (!string.Equals(key, linkFilter.UrgencyKey, StringComparison.Ordinal))
                        return false;
                }
                return true;
            }).ToList();
        }

        // 内存筛选 — 支持所有 DTO 属性（包括跨表字段如 OrderNo、ReturnDeadline）
        if (query.Filters?.Count > 0)
        {
            var dtoType = typeof(SubcontractReturnItemListDto);
            foreach (var filter in query.Filters)
            {
                var prop = dtoType.GetProperty(filter.Field, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop == null) continue;

                var op = filter.Operator ?? "contains";
                if (op == "isnull")
                {
                    // 空值筛选：仅匹配 null（无工单号/读模型无记录）
                    allItems = allItems.Where(item => prop.GetValue(item) == null).ToList();
                }
                else if (op == "in" && filter.Values?.Count > 0)
                {
                    var filterValues = filter.Values;
                    allItems = allItems.Where(item =>
                    {
                        var val = prop.GetValue(item);
                        if (val == null) return filter.IncludeNull; // 空值记录仅当勾选空值时保留
                        return filterValues.Contains(FormatFilterValue(val), StringComparer.OrdinalIgnoreCase);
                    }).ToList();
                }
                else if (op == "contains" && !string.IsNullOrEmpty(filter.Value))
                {
                    var fv = filter.Value;
                    allItems = allItems.Where(item =>
                    {
                        var val = prop.GetValue(item);
                        if (val == null) return false;
                        return val.ToString()?.Contains(fv, StringComparison.OrdinalIgnoreCase) == true;
                    }).ToList();
                }
                else if (op == "equals" && !string.IsNullOrEmpty(filter.Value))
                {
                    var fv = filter.Value;
                    allItems = allItems.Where(item =>
                    {
                        var val = prop.GetValue(item);
                        if (val == null) return false;
                        return string.Equals(FormatFilterValue(val), fv, StringComparison.OrdinalIgnoreCase);
                    }).ToList();
                }
                else if (op == "range")
                {
                    allItems = allItems.Where(item =>
                    {
                        var val = prop.GetValue(item);
                        if (val is DateTime dtVal)
                        {
                            if (filter.From is DateTime fromDt && dtVal < fromDt) return false;
                            if (filter.To is DateTime toDt && dtVal > toDt) return false;
                        }
                        return true;
                    }).ToList();
                }
            }
        }

        // 内存排序
        var sorted = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("orderno", true) => allItems.OrderByDescending(i => i.OrderNo ?? ""),
            ("orderno", false) => allItems.OrderBy(i => i.OrderNo ?? ""),
            ("sequence", true) => allItems.OrderByDescending(i => i.Sequence),
            ("sequence", false) => allItems.OrderBy(i => i.Sequence),
            ("suppliername", true) => allItems.OrderByDescending(i => i.SupplierName ?? ""),
            ("suppliername", false) => allItems.OrderBy(i => i.SupplierName ?? ""),
            ("orderdate", true) => allItems.OrderByDescending(i => i.OrderDate),
            ("orderdate", false) => allItems.OrderBy(i => i.OrderDate),
            ("sourceworkorderno", true) => allItems.OrderByDescending(i => i.SourceWorkOrderNo ?? ""),
            ("sourceworkorderno", false) => allItems.OrderBy(i => i.SourceWorkOrderNo ?? ""),
            ("plantgrade", true) => allItems.OrderByDescending(i => i.PlantGrade ?? ""),
            ("plantgrade", false) => allItems.OrderBy(i => i.PlantGrade ?? ""),
            ("processspecification", true) => allItems.OrderByDescending(i => i.ProcessSpecification),
            ("processspecification", false) => allItems.OrderBy(i => i.ProcessSpecification),
            ("unitweight", true) => allItems.OrderByDescending(i => i.UnitWeight),
            ("unitweight", false) => allItems.OrderBy(i => i.UnitWeight),
            ("requiredquantity", true) => allItems.OrderByDescending(i => i.RequiredQuantity),
            ("requiredquantity", false) => allItems.OrderBy(i => i.RequiredQuantity),
            ("requiredweight", true) => allItems.OrderByDescending(i => i.RequiredWeight),
            ("requiredweight", false) => allItems.OrderBy(i => i.RequiredWeight),
            ("requiredarrivaldate", true) => allItems.OrderByDescending(i => i.RequiredArrivalDate),
            ("requiredarrivaldate", false) => allItems.OrderBy(i => i.RequiredArrivalDate),
            ("remark", true) => allItems.OrderByDescending(i => i.Remark ?? ""),
            ("remark", false) => allItems.OrderBy(i => i.Remark ?? ""),
            ("returndeadline", true) => allItems.OrderByDescending(i => i.ReturnDeadline),
            ("returndeadline", false) => allItems.OrderBy(i => i.ReturnDeadline),
            ("returnedquantity", true) => allItems.OrderByDescending(i => i.ReturnedQuantity),
            ("returnedquantity", false) => allItems.OrderBy(i => i.ReturnedQuantity),
            ("returnedweight", true) => allItems.OrderByDescending(i => i.ReturnedWeight),
            ("returnedweight", false) => allItems.OrderBy(i => i.ReturnedWeight),
            ("returnquantity", true) => allItems.OrderByDescending(i => i.ReturnQuantity),
            ("returnquantity", false) => allItems.OrderBy(i => i.ReturnQuantity),
            ("returnweight", true) => allItems.OrderByDescending(i => i.ReturnWeight),
            ("returnweight", false) => allItems.OrderBy(i => i.ReturnWeight),
            ("isforcecompleted", true) => allItems.OrderByDescending(i => i.IsForceCompleted),
            ("isforcecompleted", false) => allItems.OrderBy(i => i.IsForceCompleted),
            ("processstatus", true) => allItems.OrderByDescending(i => i.ProcessStatus),
            ("processstatus", false) => allItems.OrderBy(i => i.ProcessStatus),
            ("executionschedulestage", true) => allItems.OrderByDescending(i => i.ExecutionScheduleStage),
            ("executionschedulestage", false) => allItems.OrderBy(i => i.ExecutionScheduleStage),
            ("executionurgencylevel", true) => allItems.OrderByDescending(i => i.ExecutionUrgencyLevel ?? ""),
            ("executionurgencylevel", false) => allItems.OrderBy(i => i.ExecutionUrgencyLevel ?? ""),
            ("executionrawmateriallockremark", true) => allItems.OrderByDescending(i => i.ExecutionRawMaterialLockRemark ?? ""),
            ("executionrawmateriallockremark", false) => allItems.OrderBy(i => i.ExecutionRawMaterialLockRemark ?? ""),
            ("executiontheoreticalcutoffdate", true) => allItems.OrderByDescending(i => i.ExecutionTheoreticalCutoffDate),
            ("executiontheoreticalcutoffdate", false) => allItems.OrderBy(i => i.ExecutionTheoreticalCutoffDate),
            _ => allItems.OrderByDescending(i => i.Id)
        };

        var totalCount = sorted.Count();
        var items = sorted.Skip(query.Skip).Take(query.PageSize).ToList();

        return new PagedResult<SubcontractReturnItemListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    // ========== 圆钢穿孔汇总（按子项聚合） ==========

    /// <summary>是否未完成子项（排除强制完成/已完成/超量回收；ProcessStatus 空视为未完成）</summary>
    private static bool IsUnfinished(SubcontractReturnItemListDto i)
        => !i.IsForceCompleted
           && i.ProcessStatus is not (SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived);

    /// <summary>
    /// 待穿孔缺少量进表下限（kg，配置 SubcontractThreshold/PiercingMissingMinDisplayKg，默认 0.5）：
    /// 缺少量在前端一律按整数展示（`FormatKg` 取整），
    /// 小于下限的尾差（穿孔计划重量保 3 位小数、委外子项需求重量取整）会显示成「0」引起误解，
    /// 故按「四舍五入后仍 &gt; 0」判定，与展示口径对齐。
    /// </summary>
    private const string PiercingMissingMinDisplayKgKey = "PiercingMissingMinDisplayKg";

    /// <summary>
    /// 加载全部子项执行数据（含序号级退货量 + 工单实时关注），供三个穿孔汇总表复用。
    /// 退货量/工单关注口径与 GetReturnItemListAsync 完全一致。
    /// </summary>
    private async Task<List<SubcontractReturnItemListDto>> LoadPiercingSummaryItemsAsync()
    {
        var rawItems = await _context.SubcontractReturnItems
            .AsNoTracking()
            .Select(i => new
            {
                Id = i.Id,
                SubcontractOrderId = i.SubcontractOrderId,
                Sequence = i.Sequence,
                OrderNo = i.OrderNo ?? i.SubcontractOrder.OrderNo,
                SupplierName = i.SubcontractOrder.SupplierName,
                OrderDate = i.SubcontractOrder.OrderDate,
                SourceWorkOrderNo = i.SourceWorkOrderNo,
                PlantGrade = i.PlantGrade,
                ProcessSpecification = i.ProcessSpecification,
                RequiredWeight = i.RequiredWeight,
                ReturnedWeight = i.ReturnedWeight,
                IsForceCompleted = i.IsForceCompleted,
                ProcessStatus = i.ProcessStatus
            })
            .ToListAsync();

        var allItems = rawItems.Select(i => new SubcontractReturnItemListDto
        {
            Id = i.Id,
            SubcontractOrderId = i.SubcontractOrderId,
            Sequence = i.Sequence,
            OrderNo = i.OrderNo,
            SupplierName = i.SupplierName,
            OrderDate = i.OrderDate,
            SourceWorkOrderNo = i.SourceWorkOrderNo,
            PlantGrade = i.PlantGrade,
            ProcessSpecification = i.ProcessSpecification,
            RequiredWeight = i.RequiredWeight,
            ReturnedWeight = i.ReturnedWeight,
            IsForceCompleted = i.IsForceCompleted,
            ProcessStatus = EnumHelper.TryParse<SubcontractOrderStatus>(i.ProcessStatus)
        }).ToList();

        // 退货量（序号级）
        var orderNos = allItems.Where(x => !string.IsNullOrEmpty(x.OrderNo)).Select(x => x.OrderNo!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (orderNos.Count > 0)
        {
            var returnSummary = await BuildReturnSummaryAsync(orderNos);
            foreach (var item in allItems)
            {
                if (item.OrderNo != null && returnSummary.TryGetValue(item.OrderNo, out var rs)
                    && rs.BySequence.TryGetValue(item.Sequence, out var s))
                {
                    item.ReturnQuantity = s.Quantity;
                    item.ReturnWeight = s.Weight;
                }
            }
        }

        // 工单实时关注（按来源工单号关联工单执行状况读模型）
        var workOrderNos = allItems.Where(x => !string.IsNullOrEmpty(x.SourceWorkOrderNo)).Select(x => x.SourceWorkOrderNo!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (workOrderNos.Count > 0)
        {
            var execLookup = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                .Where(e => workOrderNos.Contains(e.WorkOrderNo))
                .Select(e => new { e.WorkOrderNo, e.ScheduleStage, e.UrgencyLevel, e.RawMaterialLockRemark })
                .ToListAsync();
            var execMap = execLookup.ToDictionary(e => e.WorkOrderNo, e => e, StringComparer.OrdinalIgnoreCase);
            foreach (var item in allItems)
            {
                if (item.SourceWorkOrderNo != null && execMap.TryGetValue(item.SourceWorkOrderNo, out var exec))
                {
                    item.ExecutionScheduleStage = exec.ScheduleStage;
                    item.ExecutionUrgencyLevel = exec.UrgencyLevel;
                    item.ExecutionRawMaterialLockRemark = exec.RawMaterialLockRemark;
                }
            }
        }

        return allItems;
    }

    /// <summary>
    /// 按工单号关联工单执行状况读模型（工单关注/原锁执行/工单计划性），无记录返回默认
    /// </summary>
    private async Task<Dictionary<string, (int? Stage, string? Urgency, string? LockRemark)>> BuildExecutionMapAsync(List<string> workOrderNos)
    {
        var result = new Dictionary<string, (int?, string?, string?)>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count == 0)
            return result;

        var rows = await _context.WorkOrderExecutionSummaries
            .AsNoTracking()
            .Where(e => workOrderNos.Contains(e.WorkOrderNo))
            .Select(e => new { e.WorkOrderNo, e.ScheduleStage, e.UrgencyLevel, e.RawMaterialLockRemark })
            .ToListAsync();

        foreach (var r in rows)
            result[r.WorkOrderNo] = (r.ScheduleStage, r.UrgencyLevel, r.RawMaterialLockRemark);

        return result;
    }

    /// <summary>
    /// 圆钢待穿孔（明细，行=工单）：数据源=圆棒穿孔计划需求 − 已下委外量（子项需求重量按工单聚合）；
    /// 缺少量=Max(0, 需求重量-已下委外量)，列结构对齐「荒管待购」（仅缺少量，规格只留穿孔规格）。
    /// 尚未决定穿孔单位，故无委外单号/序号/委外单位列；含工单实时关注
    /// </summary>
    public async Task<List<SubcontractPiercingPendingDto>> GetPiercingPendingAsync()
    {
        var minDisplayKg = await GetConfigAsync("SubcontractThreshold", PiercingMissingMinDisplayKgKey, 0.5m);
        // 1. 圆棒穿孔计划（需要穿孔的圆钢需求）
        var planRows = await _context.RoundBarPiercingPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0)
            .Select(p => new { p.WorkOrderId, p.PlantGrade, p.PiercingSpec, p.RequiredWeight })
            .ToListAsync();
        if (planRows.Count == 0)
            return new List<SubcontractPiercingPendingDto>();

        // 2. 工单号映射（含订单关联冗余：业务员/最终客户，2026-09-17 用户指定展示在「工单关注」列之前）
        var woIds = planRows.Select(p => p.WorkOrderId).Distinct().ToList();
        var workOrders = await _context.WorkOrders.AsNoTracking()
            .Where(w => woIds.Contains(w.Id))
            .Select(w => new { w.Id, w.WorkOrderNo, w.Salesman, w.CustomerShortName, w.SalesOrderNo })
            .ToListAsync();
        var woById = workOrders.ToDictionary(w => w.Id);
        var allWorkOrderNos = workOrders.Select(w => w.WorkOrderNo).ToList();

        // 3. 已下委外量 = 子项需求重量按工单聚合（发出量口径，与 GetPiercingProcurementStatusAsync 一致）
        var dispatchedWeights = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (allWorkOrderNos.Count > 0)
        {
            var subData = await _context.SubcontractReturnItems
                .AsNoTracking()
                .Where(r => r.SourceWorkOrderNo != null && allWorkOrderNos.Contains(r.SourceWorkOrderNo))
                .GroupBy(r => r.SourceWorkOrderNo!)
                .Select(g => new { g.Key, Weight = g.Sum(r => r.RequiredWeight ?? 0) })
                .ToListAsync();
            dispatchedWeights = subData.ToDictionary(x => x.Key, x => x.Weight, StringComparer.OrdinalIgnoreCase);
        }

        // 4. 工单实时关注
        var execMap = await BuildExecutionMapAsync(allWorkOrderNos);

        // 5. 按工单号分组聚合
        return planRows
            .GroupBy(x => x.WorkOrderId)
            .Select(g =>
            {
                var wo = woById.GetValueOrDefault(g.Key);
                var workOrderNo = wo?.WorkOrderNo ?? "";
                var dispatched = dispatchedWeights.GetValueOrDefault(workOrderNo, 0);
                var (stage, urgency, lockRemark) = execMap.GetValueOrDefault(workOrderNo);
                return new SubcontractPiercingPendingDto
                {
                    WorkOrderNo = workOrderNo,
                    Salesman = wo?.Salesman ?? "",
                    CustomerShortName = wo?.CustomerShortName,
                    SalesOrderNo = wo?.SalesOrderNo,
                    PlantGrade = string.Join(",", g.Select(x => x.PlantGrade).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    PiercingSpec = string.Join(",", g.Select(x => x.PiercingSpec).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    MissingWeight = Math.Max(0, g.Sum(x => x.RequiredWeight) - dispatched),
                    ExecutionScheduleStage = stage,
                    ExecutionUrgencyLevel = urgency,
                    ExecutionRawMaterialLockRemark = lockRemark
                };
            })
            .Where(x => x.MissingWeight >= minDisplayKg && !string.IsNullOrEmpty(x.WorkOrderNo))
            .OrderBy(x => x.WorkOrderNo)
            .ToList();
    }

    /// <summary>
    /// 圆钢在穿孔（二维：委外单位×加工规格）：在穿孔量=Max(0, 需求-净回收)，排除已完成/强制完成；
    /// 不含急量；含合计行
    /// </summary>
    public async Task<SubcontractPiercingInProgressResultDto> GetPiercingInProgressAsync()
    {
        var result = new SubcontractPiercingInProgressResultDto();
        var items = await LoadPiercingSummaryItemsAsync();

        var unfinished = items
            .Where(IsUnfinished)
            .Select(i =>
            {
                var pending = Math.Max(0, (i.RequiredWeight ?? 0m) - Math.Max(0, i.ReturnedWeight - i.ReturnWeight));
                // 紧急性 Key（无来源工单 / 工单无执行记录 / 非法值 → 空 = 未分级）
                var urgencyKey = "";
                if (!string.IsNullOrWhiteSpace(i.SourceWorkOrderNo))
                    urgencyKey = UrgencyLevelKeys.ToKey(i.ExecutionUrgencyLevel) ?? "";
                return new
                {
                    Supplier = string.IsNullOrWhiteSpace(i.SupplierName) ? "未填写单位" : i.SupplierName.Trim(),
                    Spec = string.IsNullOrWhiteSpace(i.ProcessSpecification) ? "" : i.ProcessSpecification.Trim(),
                    Pending = pending,
                    UrgencyKey = urgencyKey
                };
            })
            .Where(x => x.Pending > 0)
            .ToList();
        if (unfinished.Count == 0)
        {
            // 无数据时仅保留全 0 合计行，前端仍可渲染表结构
            result.UrgencyLevels = UrgencyLevelKeys.All.ToList();
            result.Rows.Add(new SubcontractPiercingInProgressRowDto
            {
                SupplierName = "合计",
                UrgencyCells = result.UrgencyLevels.ToDictionary(k => k, _ => 0m, StringComparer.Ordinal)
            });
            return result;
        }

        result.Specifications = unfinished.Select(x => x.Spec)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rowMap = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        var totalMap = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var urgencyBySupplier = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        var urgencyTotals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var hasUnclassified = false;
        foreach (var x in unfinished)
        {
            if (!rowMap.TryGetValue(x.Supplier, out var cells))
            {
                cells = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                rowMap[x.Supplier] = cells;
            }
            cells[x.Spec] = cells.GetValueOrDefault(x.Spec) + x.Pending;
            totalMap[x.Supplier] = totalMap.GetValueOrDefault(x.Supplier) + x.Pending;

            // 按（委外单位×紧急性）并列聚合（子项查询页「委外单位×工单紧急性」视图，空键=未分级）
            if (!urgencyBySupplier.TryGetValue(x.Supplier, out var supplierUrgency))
            {
                supplierUrgency = new Dictionary<string, decimal>(StringComparer.Ordinal);
                urgencyBySupplier[x.Supplier] = supplierUrgency;
            }
            supplierUrgency[x.UrgencyKey] = supplierUrgency.GetValueOrDefault(x.UrgencyKey) + x.Pending;
            urgencyTotals[x.UrgencyKey] = urgencyTotals.GetValueOrDefault(x.UrgencyKey) + x.Pending;
            if (x.UrgencyKey.Length == 0) hasUnclassified = true;
        }

        // 紧急性列：固定六档；仅当存在未分级在穿孔量时末尾追加空键（前端显示「未分级」）
        result.UrgencyLevels = UrgencyLevelKeys.All.ToList();
        if (hasUnclassified) result.UrgencyLevels.Add("");

        foreach (var kvp in rowMap.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var cells = new Dictionary<string, SubcontractPiercingInProgressCellDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in result.Specifications)
                cells[s] = new SubcontractPiercingInProgressCellDto { TotalWeight = kvp.Value.GetValueOrDefault(s) };
            var supplierUrgency = urgencyBySupplier.GetValueOrDefault(kvp.Key);
            result.Rows.Add(new SubcontractPiercingInProgressRowDto
            {
                SupplierName = kvp.Key,
                Cells = cells,
                Total = new SubcontractPiercingInProgressCellDto { TotalWeight = totalMap.GetValueOrDefault(kvp.Key) },
                UrgencyCells = result.UrgencyLevels.ToDictionary(
                    k => k,
                    k => supplierUrgency?.GetValueOrDefault(k) ?? 0m,
                    StringComparer.Ordinal)
            });
        }

        // 合计行
        var specTotals = result.Specifications.ToDictionary(
            s => s,
            s => new SubcontractPiercingInProgressCellDto
            {
                TotalWeight = result.Rows.Sum(r => r.Cells.GetValueOrDefault(s)?.TotalWeight ?? 0)
            },
            StringComparer.OrdinalIgnoreCase);
        result.Rows.Add(new SubcontractPiercingInProgressRowDto
        {
            SupplierName = "合计",
            Cells = specTotals,
            Total = new SubcontractPiercingInProgressCellDto { TotalWeight = result.Rows.Sum(r => r.Total.TotalWeight) },
            UrgencyCells = result.UrgencyLevels.ToDictionary(
                k => k,
                k => urgencyTotals.GetValueOrDefault(k),
                StringComparer.Ordinal)
        });

        return result;
    }

    /// <summary>
    /// 在穿孔二维表单元格下钻（委外单位×加工规格）：一行 = 一个（工单号 × 物料分类），
    /// 在途量 = Σ Max(0, 需求重量 − 净回收重量)（仅未完成子项、&gt;0 才计，与单元格口径同源，故弹窗合计 ≡ 格值）；
    /// supplierName/processSpec 任一为空 = 该维度不限；urgencyKey 为空 = 不限（空串 = 仅未分级）；空委外单位以「未填写单位」表达。
    /// </summary>
    public async Task<List<InProgressOrderDto>> GetPiercingInProgressOrdersAsync(string? supplierName, string? processSpec, string? urgencyKey = null)
    {
        var items = await LoadPiercingSummaryItemsAsync();
        if (items.Count == 0)
            return new List<InProgressOrderDto>();

        var filterSupplier = string.IsNullOrWhiteSpace(supplierName) ? null : supplierName.Trim();
        var filterSpec = string.IsNullOrWhiteSpace(processSpec) ? null : processSpec.Trim();

        // 逐子项在穿孔量 > 0 才计（与单元格一致）
        var rows = new List<(int Id, string WorkOrderNo, string Spec, string PlantGrade, decimal Pending,
            int? Stage, string? Urgency, string? LockRemark)>();
        foreach (var i in items)
        {
            if (!IsUnfinished(i))
                continue;
            var pending = Math.Max(0, (i.RequiredWeight ?? 0m) - Math.Max(0, i.ReturnedWeight - i.ReturnWeight));
            if (pending <= 0)
                continue;

            var supplier = string.IsNullOrWhiteSpace(i.SupplierName) ? "未填写单位" : i.SupplierName.Trim();
            var spec = string.IsNullOrWhiteSpace(i.ProcessSpecification) ? "" : i.ProcessSpecification.Trim();
            if (filterSupplier != null && !string.Equals(supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
                continue;
            if (filterSpec != null && !string.Equals(spec, filterSpec, StringComparison.OrdinalIgnoreCase))
                continue;

            if (urgencyKey != null)
            {
                var itemUrgency = "";
                if (!string.IsNullOrWhiteSpace(i.SourceWorkOrderNo))
                    itemUrgency = UrgencyLevelKeys.ToKey(i.ExecutionUrgencyLevel) ?? "";
                if (!string.Equals(itemUrgency, urgencyKey, StringComparison.Ordinal))
                    continue;
            }

            rows.Add((i.Id, i.SourceWorkOrderNo ?? "", spec, i.PlantGrade ?? "", pending,
                i.ExecutionScheduleStage, i.ExecutionUrgencyLevel, i.ExecutionRawMaterialLockRemark));
        }
        if (rows.Count == 0)
            return new List<InProgressOrderDto>();

        // 物料形态（按子项 Id 回查）
        var categoryById = new Dictionary<int, MaterialForm>();
        foreach (var chunk in rows.Select(r => r.Id).Distinct().Chunk(1000))
        {
            var cats = await _context.SubcontractReturnItems.AsNoTracking()
                .Where(i => chunk.Contains(i.Id))
                .Select(i => new { i.Id, i.MaterialCategory })
                .ToListAsync();
            foreach (var c in cats)
                categoryById[c.Id] = c.MaterialCategory;
        }

        // 工单冗余（业务员/最终客户）
        var workOrderNos = rows.Select(r => r.WorkOrderNo).Where(n => !string.IsNullOrEmpty(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var woMap = new Dictionary<string, (string Salesman, string? CustomerShortName, string? SalesOrderNo)>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count > 0)
        {
            var wos = await _context.WorkOrders.AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.Salesman, w.CustomerShortName, w.SalesOrderNo })
                .ToListAsync();
            foreach (var w in wos)
                woMap[w.WorkOrderNo] = (w.Salesman, w.CustomerShortName, w.SalesOrderNo);
        }

        return rows
            .GroupBy(r => new { r.WorkOrderNo, CategoryName = (MaterialForm?)categoryById.GetValueOrDefault(r.Id) })
            .Select(g =>
            {
                var wo = woMap.GetValueOrDefault(g.Key.WorkOrderNo);
                var first = g.First();
                return new InProgressOrderDto
                {
                    WorkOrderNo = string.IsNullOrEmpty(g.Key.WorkOrderNo) ? "-" : g.Key.WorkOrderNo,
                    Salesman = wo.Salesman ?? "",
                    CustomerShortName = wo.CustomerShortName,
                    SalesOrderNo = wo.SalesOrderNo,
                    MaterialCategory = g.Key.CategoryName,
                    PlantGrade = string.Join(",", g.Select(x => x.PlantGrade).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    Specification = string.Join(",", g.Select(x => x.Spec).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    InTransitWeight = g.Sum(x => x.Pending),
                    ExecutionScheduleStage = first.Stage,
                    ExecutionUrgencyLevel = first.Urgency,
                    ExecutionRawMaterialLockRemark = first.LockRemark
                };
            })
            .OrderBy(x => x.WorkOrderNo)
            .ThenBy(x => x.MaterialCategory)
            .ToList();
    }

    /// <summary>
    /// 圆钢月度穿孔数据（二维：委外单位×1~12月）：发=该月下单的需求重量，回=净回收重量；
    /// 现在穿=未完成子项的在穿孔量（不分加工规格）；含合计行。发/回仅统计本年下单子项（同采购月度口径）。
    /// </summary>
    public async Task<SubcontractPiercingMonthlyResultDto> GetPiercingMonthlyAsync()
    {
        var result = new SubcontractPiercingMonthlyResultDto();
        var year = DateTime.Today.Year;
        var labels = Enumerable.Range(1, 12).Select(m => $"{year}-{m:00}").ToList();
        result.MonthLabels = labels;

        var items = await LoadPiercingSummaryItemsAsync();
        if (items.Count == 0)
        {
            // 无子项时仅保留全 0 合计行，前端仍可渲染表结构
            result.Rows.Add(new SubcontractPiercingMonthlyRowDto
            {
                SupplierName = "合计",
                Months = labels.Select(_ => new SubcontractPiercingMonthlyValueDto()).ToList()
            });
            return result;
        }

        var rowMap = new Dictionary<string, SubcontractPiercingMonthlyRowDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items)
        {
            // 发/回仅统计本年下单的子项
            if (i.OrderDate.Year != year) continue;

            var supplier = string.IsNullOrWhiteSpace(i.SupplierName) ? "未填写单位" : i.SupplierName.Trim();
            if (!rowMap.TryGetValue(supplier, out var row))
            {
                row = new SubcontractPiercingMonthlyRowDto
                {
                    SupplierName = supplier,
                    Months = labels.Select(_ => new SubcontractPiercingMonthlyValueDto()).ToList()
                };
                rowMap[supplier] = row;
            }

            var monthIdx = i.OrderDate.Month - 1;
            var req = i.RequiredWeight ?? 0m;
            var net = Math.Max(0, i.ReturnedWeight - i.ReturnWeight);
            row.Months[monthIdx].SendWeight += req;
            row.Months[monthIdx].RecoverWeight += net;
            row.Total.SendWeight += req;
            row.Total.RecoverWeight += net;

            // 现在穿 = 未完成子项的在穿孔量
            if (IsUnfinished(i))
            {
                var pending = Math.Max(0, req - net);
                if (pending > 0) row.NowPiercing += pending;
            }
        }

        result.Rows = rowMap.Values.OrderBy(x => x.SupplierName, StringComparer.OrdinalIgnoreCase).ToList();

        // 合计行
        var totalRow = new SubcontractPiercingMonthlyRowDto
        {
            SupplierName = "合计",
            Months = labels.Select(_ => new SubcontractPiercingMonthlyValueDto()).ToList()
        };
        foreach (var r in result.Rows)
        {
            for (var i = 0; i < labels.Count; i++)
            {
                totalRow.Months[i].SendWeight += r.Months[i].SendWeight;
                totalRow.Months[i].RecoverWeight += r.Months[i].RecoverWeight;
            }
            totalRow.Total.SendWeight += r.Total.SendWeight;
            totalRow.Total.RecoverWeight += r.Total.RecoverWeight;
            totalRow.NowPiercing += r.NowPiercing;
        }
        result.Rows.Add(totalRow);

        return result;
    }

    private static string FormatFilterValue(object val)
    {
        return val switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd"),
            DateTimeOffset dto => dto.ToString("yyyy-MM-dd"),
            _ => val.ToString() ?? ""
        };
    }

    public async Task<Dictionary<string, List<string>>> GetReturnItemFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.SubcontractOrderReturnItemFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.SubcontractReturnItems
                .AsNoTracking()
                .Select(i => new
                {
                    i.OrderNo,
                    i.SourceWorkOrderNo,
                    i.PlantGrade,
                    i.ProcessSpecification,
                    i.ProcessStatus,
                    SupplierName = i.SubcontractOrder.SupplierName,
                    ParentOrderNo = i.SubcontractOrder.OrderNo,
                    OrderDate = i.SubcontractOrder.OrderDate,
                    ReturnDeadline = i.SubcontractOrder.ReturnDeadline,
                    i.Remark,
                    i.IsForceCompleted
                })
                .ToListAsync();

            // 委外单号集合（子项 OrderNo 优先，回退主表 OrderNo）
            var subOrderNos = all
                .Select(x => x.OrderNo ?? x.ParentOrderNo)
                .Where(x => !string.IsNullOrEmpty(x))
                .Select(x => x!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 截止回收日下拉：按委外单号反查仓库批实际入库日期 InboundDate
            // 注意：DateTime.ToString 无法在 SQL Server LINQ 内翻译，须先投影日期到内存再格式化
            var returnDeadlineDates = subOrderNos.Count > 0
                ? (await _context.InventoryBatches.AsNoTracking()
                    .Where(b => b.SourceOrderNo != null && subOrderNos.Contains(b.SourceOrderNo))
                    .Select(b => b.InboundDate)
                    .Distinct()
                    .ToListAsync())
                    .Select(x => x.ToString("yyyy-MM-dd"))
                    .OrderBy(x => x)
                    .ToList()
                : new List<string>();

            // 工单实时关注筛选上下文：按来源工单号关联工单执行状况读模型（无记录不参与 DISTINCT）
            var execWoNos = all.Where(x => x.SourceWorkOrderNo != null)
                .Select(x => x.SourceWorkOrderNo!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var execMap = new Dictionary<string, (string? UrgencyLevel, string? RawMaterialLockRemark, DateTime? TheoreticalCutoffDate)>(StringComparer.OrdinalIgnoreCase);
            if (execWoNos.Count > 0)
            {
                var execRows = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                    .Where(e => execWoNos.Contains(e.WorkOrderNo))
                    .Select(e => new { e.WorkOrderNo, e.UrgencyLevel, e.RawMaterialLockRemark, e.TheoreticalCutoffDate })
                    .ToListAsync();
                foreach (var r in execRows)
                    execMap[r.WorkOrderNo] = (r.UrgencyLevel, r.RawMaterialLockRemark, r.TheoreticalCutoffDate);
            }

            // 空值（无工单号/读模型无记录）以哨兵 "__EXCEL_FILTER_NULL__" 输出，供筛选下拉「空值」选项体现
            var hasNullExec = all.Any(x => string.IsNullOrEmpty(x.SourceWorkOrderNo) || !execMap.ContainsKey(x.SourceWorkOrderNo!));
            var execUrgencyLevels = execMap.Values.Select(x => x.UrgencyLevel ?? FilterNull).Distinct().ToList();
            var execLockRemarks = execMap.Values.Select(x => x.RawMaterialLockRemark ?? FilterNull).Distinct().ToList();
            var execCutoffDates = execMap.Values
                .Select(x => x.TheoreticalCutoffDate != null ? x.TheoreticalCutoffDate.Value.ToString("yyyy-MM-dd") : FilterNull)
                .Distinct().ToList();
            if (hasNullExec)
            {
                if (!execUrgencyLevels.Contains(FilterNull)) execUrgencyLevels.Add(FilterNull);
                if (!execLockRemarks.Contains(FilterNull)) execLockRemarks.Add(FilterNull);
                if (!execCutoffDates.Contains(FilterNull)) execCutoffDates.Add(FilterNull);
            }

            return new Dictionary<string, List<string>>
            {
                ["OrderNo"] = all.Where(x => x.OrderNo != null || x.ParentOrderNo != null)
                    .Select(x => x.OrderNo ?? x.ParentOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["SourceWorkOrderNo"] = all.Where(x => x.SourceWorkOrderNo != null).Select(x => x.SourceWorkOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["SupplierName"] = all.Where(x => x.SupplierName != null).Select(x => x.SupplierName!).Distinct().OrderBy(x => x).ToList(),
                ["PlantGrade"] = all.Where(x => x.PlantGrade != null).Select(x => x.PlantGrade!).Distinct().OrderBy(x => x).ToList(),
                ["ProcessSpecification"] = all.Select(x => x.ProcessSpecification).Distinct().OrderBy(x => x).ToList(),
                ["ProcessStatus"] = all.Select(x => x.ProcessStatus).Distinct().OrderBy(x => x).ToList(),
                ["OrderDate"] = all.Select(x => x.OrderDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["RequiredArrivalDate"] = all.Where(x => x.ReturnDeadline != null)
                    .Select(x => x.ReturnDeadline!.Value.ToString("yyyy-MM-dd"))
                    .Distinct().OrderBy(x => x).ToList(),
                ["ReturnDeadline"] = returnDeadlineDates,
                ["Remark"] = all.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList(),
                ["IsForceCompleted"] = all.Select(x => x.IsForceCompleted ? "True" : "False").Distinct().OrderBy(x => x).ToList(),
                ["ExecutionUrgencyLevel"] = execUrgencyLevels.OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x).ToList(),
                ["ExecutionRawMaterialLockRemark"] = execLockRemarks.OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x).ToList(),
                ["ExecutionTheoreticalCutoffDate"] = execCutoffDates.OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x).ToList(),
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// 按「委外单号 × 序号」汇总其退货量：退货出库 ReturnSourceInventoryBatchNo（原入库号）→ 反查 InventoryBatch.ProductionBatchNo → 其 SourceOrderNo == 委外单号。
    /// 返回（委外单号 →（序号 → 退货量/退货重, 截止回收日））；截止回收日=该委外单号回收入库仓库批 InboundDate 的最大值（实际收回入库日期）。
    /// 委外单号级退货量由 BySequence 各序号求和派生（详情表头/列表页/主表状态判定使用）。
    /// 聚合复用 SubcontractHelper.AggregateReturnsBySequence（与 InventorySyncService 退货口径一致）。
    /// </summary>
    private async Task<Dictionary<string, (Dictionary<int, (int Quantity, decimal Weight)> BySequence, DateTime? LastDate)>> BuildReturnSummaryAsync(IReadOnlyCollection<string> orderNos)
    {
        var result = new Dictionary<string, (Dictionary<int, (int Quantity, decimal Weight)> BySequence, DateTime? LastDate)>(StringComparer.OrdinalIgnoreCase);
        if (orderNos.Count == 0) return result;

        foreach (var no in orderNos.Distinct(StringComparer.OrdinalIgnoreCase))
            result[no] = (new Dictionary<int, (int, decimal)>(), null);

        // 按委外单号查其回收入库的仓库批
        var batches = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Select(b => new { b.InventoryBatchNo, b.SourceOrderNo, b.SourceOrderSequence, b.InboundDate })
            .ToListAsync();

        // 截止回收日：按委外单号取 InboundDate 最大值（无回收入库 → 保持 null）
        var lastDateByOrderNo = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches.Where(b => !string.IsNullOrEmpty(b.SourceOrderNo)))
        {
            if (lastDateByOrderNo.TryGetValue(b.SourceOrderNo!, out var cur) && cur >= b.InboundDate) continue;
            lastDateByOrderNo[b.SourceOrderNo!] = b.InboundDate;
        }
        foreach (var no in result.Keys.ToList())
        {
            if (lastDateByOrderNo.TryGetValue(no, out var d))
            {
                var (bySeq, _) = result[no];
                result[no] = (bySeq, d);
            }
        }

        var batchNos = batches.Where(b => !string.IsNullOrEmpty(b.InventoryBatchNo)).Select(b => b.InventoryBatchNo!).ToList();
        if (batchNos.Count == 0) return result;

        var outbounds = new List<OutboundRecord>();
        foreach (var chunk in batchNos.Chunk(1000))
        {
            outbounds.AddRange(await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ReturnOut
                         && o.ReturnSourceInventoryBatchNo != null
                         && chunk.Contains(o.ReturnSourceInventoryBatchNo))
                .ToListAsync());
        }

        var bySeqMap = SubcontractHelper.AggregateReturnsBySequence(
            outbounds,
            batches.Select(b => (b.InventoryBatchNo, b.SourceOrderNo, b.SourceOrderSequence)));

        foreach (var no in result.Keys.ToList())
        {
            if (bySeqMap.TryGetValue(no, out var bySeq))
            {
                var (_, d) = result[no];
                result[no] = (bySeq, d);
            }
        }

        return result;
    }

    /// <summary>
    /// 委外单号级退货重量（主表净回收状态判定用，= 各序号退货重量之和）。
    /// </summary>
    private async Task<decimal> GetOrderReturnWeightAsync(string orderNo)
    {
        var summary = await BuildReturnSummaryAsync(new[] { orderNo });
        return summary.TryGetValue(orderNo, out var rs) ? rs.BySequence.Values.Sum(x => x.Weight) : 0m;
    }

    public async Task<byte[]> PrintReturnItemSelectedAsync(int[] ids, List<PrintColumnDef>? columns)
    {
        var rawItems = await _context.SubcontractReturnItems
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .Select(i => new
            {
                Id = i.Id,
                SubcontractOrderId = i.SubcontractOrderId,
                Sequence = i.Sequence,
                OrderNo = i.OrderNo ?? i.SubcontractOrder.OrderNo,
                SupplierName = i.SubcontractOrder.SupplierName,
                OrderDate = i.SubcontractOrder.OrderDate,
                SourceWorkOrderNo = i.SourceWorkOrderNo,
                PlantGrade = i.PlantGrade,
                ProcessSpecification = i.ProcessSpecification,
                UnitWeight = i.UnitWeight,
                RequiredQuantity = i.RequiredQuantity,
                RequiredWeight = i.RequiredWeight,
                ReturnDeadline = i.SubcontractOrder.ReturnDeadline,
                PricingUnit = i.PricingUnit,
                ProcessUnitPrice = i.ProcessUnitPrice,
                ProcessTotalAmount = i.ProcessTotalAmount,
                Remark = i.Remark,
                ReturnedQuantity = i.ReturnedQuantity,
                ReturnedWeight = i.ReturnedWeight,
                IsForceCompleted = i.IsForceCompleted,
                ProcessStatus = i.ProcessStatus
            })
            .ToListAsync();

        var items = rawItems.Select(i => new SubcontractReturnItemListDto
        {
            Id = i.Id,
            SubcontractOrderId = i.SubcontractOrderId,
            Sequence = i.Sequence,
            OrderNo = i.OrderNo,
            SupplierName = i.SupplierName,
            OrderDate = i.OrderDate,
            SourceWorkOrderNo = i.SourceWorkOrderNo,
            PlantGrade = i.PlantGrade,
            ProcessSpecification = i.ProcessSpecification,
            UnitWeight = i.UnitWeight,
            RequiredQuantity = i.RequiredQuantity,
            RequiredWeight = i.RequiredWeight,
            RequiredArrivalDate = i.ReturnDeadline,
            PricingUnit = i.PricingUnit,
            ProcessUnitPrice = i.ProcessUnitPrice,
            ProcessTotalAmount = i.ProcessTotalAmount,
            Remark = i.Remark,
            ReturnedQuantity = i.ReturnedQuantity,
            ReturnedWeight = i.ReturnedWeight,
            IsForceCompleted = i.IsForceCompleted,
            ProcessStatus = EnumHelper.TryParse<SubcontractOrderStatus>(i.ProcessStatus)
        }).ToList();

        // 退货量（序号级）+ 截止回收日补充（同 GetReturnItemListAsync）
        var orderNos = items.Select(x => x.OrderNo)
            .Where(x => !string.IsNullOrEmpty(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (orderNos.Count > 0)
        {
            var returnSummary = await BuildReturnSummaryAsync(orderNos);
            foreach (var item in items)
            {
                if (item.OrderNo != null && returnSummary.TryGetValue(item.OrderNo, out var rs))
                {
                    if (rs.BySequence.TryGetValue(item.Sequence, out var s))
                    {
                        item.ReturnQuantity = s.Quantity;
                        item.ReturnWeight = s.Weight;
                    }
                    item.ReturnDeadline = rs.LastDate;
                }
            }
        }

        // 工单实时关注：按来源工单号关联工单执行状况读模型（同 GetReturnItemListAsync，无记录默认 null → 打印 "-"）
        var workOrderNos = items.Where(x => !string.IsNullOrEmpty(x.SourceWorkOrderNo))
            .Select(x => x.SourceWorkOrderNo!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (workOrderNos.Count > 0)
        {
            var execLookup = await _context.WorkOrderExecutionSummaries.AsNoTracking()
                .Where(e => workOrderNos.Contains(e.WorkOrderNo))
                .Select(e => new { e.WorkOrderNo, e.ScheduleStage, e.UrgencyLevel, e.RawMaterialLockRemark, e.TheoreticalCutoffDate })
                .ToListAsync();
            var execMap = execLookup.ToDictionary(e => e.WorkOrderNo, e => e, StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                if (item.SourceWorkOrderNo != null && execMap.TryGetValue(item.SourceWorkOrderNo, out var exec))
                {
                    item.ExecutionScheduleStage = exec.ScheduleStage;
                    item.ExecutionUrgencyLevel = exec.UrgencyLevel;
                    item.ExecutionRawMaterialLockRemark = exec.RawMaterialLockRemark;
                    item.ExecutionTheoreticalCutoffDate = exec.TheoreticalCutoffDate;
                }
            }
        }

        var resolvers = new Dictionary<string, Func<object?, string>>
        {
            ["ProcessStatus"] = v => v is SubcontractOrderStatus ps
                ? EnumHelper.GetDisplayName(ps)
                : "-"
        };

        return TablePrintHelper.GeneratePdf("子项查询", items, columns ?? new List<PrintColumnDef>(), resolvers);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintOrderAsync(int id)
    {
        var dto = await GetByIdAsync(id);
        return SubcontractOrderPrintHelper.GeneratePdf(dto);
    }

    public async Task<byte[]> PrintOrderBatchAsync(int[] ids, bool includeAmounts = true)
    {
        var orders = await GetByIdsAsync(ids);
        return SubcontractOrderPrintHelper.GenerateBatchPdf(orders, includeAmounts);
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    public Task<byte[]> PrintSubcontractOrderListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 打印选中列表：列表显示模式（内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);
        return Task.FromResult(pdfBytes);
    }

    public async Task<List<SubcontractOrderDto>> GetByIdsAsync(int[] ids)
    {
        var entities = await _context.SubcontractOrders
            .AsNoTracking()
            .Include(s => s.ReturnItems.OrderBy(r => r.Sequence))
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();

        var woNos = entities.SelectMany(e => e.ReturnItems)
            .Where(r => !string.IsNullOrEmpty(r.SourceWorkOrderNo))
            .Select(r => r.SourceWorkOrderNo!)
            .Distinct()
            .ToList();
        var workOrders = new Dictionary<string, WoEntity>();
        if (woNos.Count > 0)
        {
            workOrders = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => woNos.Contains(w.WorkOrderNo))
                .ToDictionaryAsync(w => w.WorkOrderNo, w => w);
        }

        // 退货量补充：委外单号级（各序号求和）+ 序号级
        var orderNos = entities.Select(e => e.OrderNo).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var returnSummary = orderNos.Count > 0 ? await BuildReturnSummaryAsync(orderNos) : new Dictionary<string, (Dictionary<int, (int Quantity, decimal Weight)> BySequence, DateTime? LastDate)>(StringComparer.OrdinalIgnoreCase);
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);

        // 实发量（仓库出库汇总）：委外穿孔单打印「实发支数/实发重量」取此值
        var packedOrderNos = orderNos.ToList();
        var outboundSums = packedOrderNos.Count > 0
            ? await _context.OutboundRecords.AsNoTracking()
                .Where(r => r.OutboundType == OutboundType.SubcontractOut
                    && r.SourceOrderNo != null
                    && packedOrderNos.Contains(r.SourceOrderNo))
                .GroupBy(r => r.SourceOrderNo)
                .Select(g => new { OrderNo = g.Key!, Quantity = g.Sum(r => (int?)r.OutboundQuantity), Weight = g.Sum(r => (decimal?)r.OutboundWeight) })
                .ToListAsync()
            : new();
        var actualWeightMap = outboundSums.ToDictionary(x => x.OrderNo, x => (decimal?)x.Weight, StringComparer.OrdinalIgnoreCase);
        var actualQuantityMap = outboundSums.ToDictionary(x => x.OrderNo, x => (int?)x.Quantity, StringComparer.OrdinalIgnoreCase);

        return entities.Select(e =>
        {
            var dto = ToDto(e);

            var returnBySequence = returnSummary.TryGetValue(e.OrderNo, out var rs) ? rs.BySequence : new Dictionary<int, (int Quantity, decimal Weight)>();
            dto.ReturnQuantity = returnBySequence.Values.Sum(x => x.Quantity);
            dto.ReturnWeight = returnBySequence.Values.Sum(x => x.Weight);
            dto.StandardGrade = StandardGradeResolver.ResolveByPlantGrade(dto.OutPlantGrade, sgLookup);
            dto.ActualOutboundQuantity = actualQuantityMap.GetValueOrDefault(e.OrderNo);
            dto.ActualOutboundWeight = actualWeightMap.GetValueOrDefault(e.OrderNo);

            dto.ReturnItems = e.ReturnItems.Select(r =>
            {
                var itemDto = new SubcontractReturnItemDto
                {
                    Id = r.Id,
                    SubcontractOrderId = r.SubcontractOrderId,
                    Sequence = r.Sequence,
                    MaterialCategory = r.MaterialCategory,
                    StandardGrade = StandardGradeResolver.ResolveByPlantGrade(r.PlantGrade, sgLookup),
                    PlantGrade = r.PlantGrade,
                    ProcessSpecification = r.ProcessSpecification,
                    UnitWeight = r.UnitWeight,
                    RequiredQuantity = r.RequiredQuantity,
                    RequiredWeight = r.RequiredWeight,
                    InputMultiple = r.InputMultiple,
                    YieldRate = r.YieldRate,
                    Remark = r.Remark,
                    PricingUnit = r.PricingUnit,
                    ProcessUnitPrice = r.ProcessUnitPrice,
                    ProcessTotalAmount = r.ProcessTotalAmount,
                    SourceWorkOrderNo = r.SourceWorkOrderNo,
                    ReturnedQuantity = r.ReturnedQuantity,
                    ReturnedWeight = r.ReturnedWeight,
                    ProcessStatus = Enum.TryParse<SubcontractOrderStatus>(r.ProcessStatus, out var ps) ? ps : default,
                    IsForceCompleted = r.IsForceCompleted
                };
                if (returnBySequence.TryGetValue(r.Sequence, out var ret))
                {
                    itemDto.ReturnQuantity = ret.Quantity;
                    itemDto.ReturnWeight = ret.Weight;
                }
                if (r.SourceWorkOrderNo != null && workOrders.TryGetValue(r.SourceWorkOrderNo, out var wo))
                    FillWorkOrderFields(itemDto, wo);
                return itemDto;
            }).ToList();

            return dto;
        }).ToList();
    }

    // ========== 私有方法 ==========

    private async Task RecalcSubcontractStatusAsync(SubcontractOrder order, decimal? knownReturnWeight = null)
    {
        // 净回收 = 总回收 - 退货量（与采购订单「按回收量-退货量计算真正的回收量」口径一致）
        var returnWeight = knownReturnWeight ?? await GetOrderReturnWeightAsync(order.OrderNo);

        // 完成基准 = 实发重量（仓库实际出库汇总）；无出库记录时回退计划发出重量
        var actualOutboundWeight = await _context.OutboundRecords
            .Where(r => r.OutboundType == OutboundType.SubcontractOut
                     && r.SourceOrderNo == order.OrderNo)
            .SumAsync(r => (decimal?)r.OutboundWeight);

        SubcontractHelper.RecalcOrderStatus(order, returnWeight, actualOutboundWeight);
    }

    /// <summary>要求回收率校验：百分比口径，必须 (0, 100]。</summary>
    private static decimal ValidateRecoveryRate(decimal rate)
    {
        if (rate <= 0m || rate > 100m)
            throw new BusinessException("要求回收率必须在 0~100 之间");
        return rate;
    }

    private async Task<string> GenerateOrderNoAsync()
    {
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.SubcontractOrder);
        var prefix = rule.BuildPrefix(DateTime.Now);
        var seqDigits = rule.SeqDigits;
        var existingNos = await _context.SubcontractOrders
            .Where(s => s.OrderNo.StartsWith(prefix) && s.OrderNo.Length == prefix.Length + seqDigits)
            .Select(s => s.OrderNo)
            .ToListAsync();

        int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

        return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
    }

    private static SubcontractOrderDto ToDto(SubcontractOrder entity)
    {
        var amounts = entity.ReturnItems?
            .Where(r => r.ProcessTotalAmount.HasValue)
            .Select(r => r.ProcessTotalAmount!.Value)
            .ToList();

        return new SubcontractOrderDto
        {
            Id = entity.Id,
            OrderNo = entity.OrderNo,
            SupplierId = entity.SupplierId,
            SupplierName = entity.SupplierName ?? "",
            OrderDate = entity.OrderDate,
            Status = entity.Status,
            IsForceCompleted = entity.IsForceCompleted,
            ProcessType = entity.ProcessType ?? "Piercing",
            OutMaterialCategory = entity.OutMaterialCategory,
            OutPlantGrade = entity.OutPlantGrade,
            OutSpecification = entity.OutSpecification,
            OutQuantity = entity.OutQuantity,
            OutWeight = entity.OutWeight,
            ReturnDeadline = entity.ReturnDeadline,
            RequiredRecoveryRate = entity.RequiredRecoveryRate,
            InQuantity = entity.InQuantity,
            InWeight = entity.InWeight,
            // 委外金额合计（元）= Σ 明细 ProcessTotalAmount
            TotalAmount = amounts is { Count: > 0 } ? amounts.Sum() : null,
            Remark = entity.Remark,
            CreatedBy = entity.CreatedBy,
            CreatedTime = entity.CreatedTime,
            UpdatedBy = entity.UpdatedBy,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>
    /// 委外明细计价三字段解析：计价单位默认 PerKg；单价只取手填值（不再按生产模式自动带默认价）；
    /// 总价 = 手填优先，否则单价存在时按计价单位自动算（PerKg→RequiredWeight、PerPiece→RequiredQuantity）。
    /// </summary>
    private static (PricingUnit Unit, decimal? UnitPrice, decimal? TotalAmount) ResolveItemPricing(CreateReturnItemRequest item)
    {
        var unit = item.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
        var unitPrice = item.ProcessUnitPrice;

        decimal? total;
        if (item.ProcessTotalAmount.HasValue)
            total = item.ProcessTotalAmount; // 手动总价优先
        else if (unitPrice.HasValue)
            total = MaterialPricingDefaults.ComputeTotal(unit, unitPrice, item.RequiredWeight, item.RequiredQuantity, null);
        else
            total = null;

        return (unit, unitPrice, total);
    }

    private static void FillWorkOrderFields(SubcontractReturnItemDto dto, WoEntity wo)
    {
        dto.WoSalesOrderNo = wo.SalesOrderNo;
        dto.WoSignDate = wo.SignDate;
        dto.WoSalesman = wo.Salesman;
        dto.CustomerShortName = wo.CustomerShortName;
        dto.WoDeliveryDate = wo.DeliveryDate;
        dto.WoDelayPenalty = wo.DelayPenalty;
        dto.WoSettlementMethod = wo.SettlementMethod;
        dto.WoPlantGrade = wo.PlantGrade;
        dto.WoSpecification = wo.Specification;
        dto.WoLengthStatus = wo.LengthStatus;
        dto.WoMaxLength = wo.MaxLength;
        dto.WoTotalQuantity = wo.TotalQuantity;
        dto.WoTotalWeight = wo.TotalWeight;
        dto.WoDeliveryState = wo.DeliveryState;
        dto.WoDeliveryStateAppendix = wo.DeliveryStateAppendix;
        dto.WoTotalItemCount = wo.TotalItemCount;
    }
}
