using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Materials;

public class PurchaseOrderService : IPurchaseOrderService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;
    private readonly INumberingRuleConfigService? _numberingRuleService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly ILogger<PurchaseOrderService> _logger;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly IOperationLogService? _operationLogService;

    // 空值筛选哨兵（与前端 ExcelFilter/BatchPlans 的 "__EXCEL_FILTER_NULL__" 一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    public PurchaseOrderService(AppDbContext context, IConfigParameterService configService,
        IWorkOrderExecutionService workOrderExecutionService, ILogger<PurchaseOrderService> logger, IMemoryCache cache,
        INumberingRuleConfigService? numberingRuleService = null,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _configService = configService;
        _numberingRuleService = numberingRuleService;
        _workOrderExecutionService = workOrderExecutionService;
        _logger = logger;
        _cache = cache;
        _operationLogService = operationLogService;
    }

    private async Task LogOperationAsync(int entityId, string operationType, string detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try { await _operationLogService.AddLogAsync("PurchaseOrder", entityId, operationType, detail, entityNo); }
        catch (Exception ex) { _logger.LogWarning(ex, "写操作日志失败（PurchaseOrder, {OperationType}, {EntityId}）", operationType, entityId); }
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
    /// 来源工单号变更后新旧都刷新，避免旧工单读模型残留
    /// </summary>
    private async Task TryRefreshExecutionSummaryBothAsync(string? oldSourceWorkOrderNo, string? newSourceWorkOrderNo)
    {
        var nos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(oldSourceWorkOrderNo)) nos.Add(oldSourceWorkOrderNo);
        if (!string.IsNullOrWhiteSpace(newSourceWorkOrderNo)) nos.Add(newSourceWorkOrderNo);
        foreach (var no in nos)
            await TryRefreshExecutionSummaryAsync(no);
    }

    /// <summary>
    /// 来源工单号变更级联：同步更新由该采购单入库的库存批次工单号。
    /// 订单成品区（FG）的归属工单由人工指定、不随物料单据变动，故排除；
    /// 出库记录一律不动（已出库部分按出库记录自身的工单号归属，保历史账不漂移）。
    /// </summary>
    private async Task TryCascadeInventoryBatchWorkOrderAsync(string orderNo, string? oldWorkOrderNo, string? newWorkOrderNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo)) return;
        if (string.Equals(oldWorkOrderNo ?? string.Empty, newWorkOrderNo ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var baseQuery = _context.InventoryBatches.Where(b => b.SourceOrderNo == orderNo);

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
            _logger.LogWarning(ex, "库存批次工单号级联失败（不影响主流程）: OrderNo={OrderNo}", orderNo);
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

    /// <summary>
    /// 按采购单号汇总退货量（仅统计退货出库 ReturnOut 的出库支数/重量）。
    /// 关联链：采购单号 → 仓库批（InventoryBatch.SourceOrderNo）→ 退货出库记录（ReturnSourceInventoryBatchNo）。
    /// 实现统一在 PurchaseOrderStatusHelper，入库同步与编辑共用同一份。
    /// </summary>
    private Task<Dictionary<string, (int Quantity, decimal Weight)>> BuildReturnSummaryAsync(IReadOnlyCollection<string> orderNos)
        => PurchaseOrderStatusHelper.GetReturnSummaryByOrderNoAsync(_context, orderNos);

    public async Task<PagedResult<PurchaseOrderDto>> GetPagedAsync(PurchaseOrderQueryParams query, PurchaseInProgressLinkFilterDto? linkFilter = null)
    {
        // 实体级查询（MaterialCategory 为字符串，用于 DB 端筛选和排序）
        var entityQuery = from p in _context.PurchaseOrders.AsNoTracking()
                          join w in _context.WorkOrders.AsNoTracking() on p.SourceWorkOrderNo equals w.WorkOrderNo into wj
                          from w in wj.DefaultIfEmpty()
                          join e in _context.WorkOrderExecutionSummaries.AsNoTracking() on p.SourceWorkOrderNo equals e.WorkOrderNo into ej
                          from e in ej.DefaultIfEmpty()
                          select new { p, w, e, MaterialCategory = p.MaterialCategory };

        // 在购卡片点击联动筛选（2026-12-09）：先按与单元格同源口径求出命中采购单号，再限定主表
        if (linkFilter != null)
        {
            var orderNos = await GetInProgressOrderNosAsync(linkFilter.IsFinished, linkFilter.SupplierName, linkFilter.UrgencyKey);
            if (orderNos.Count == 0)
            {
                return new PagedResult<PurchaseOrderDto>
                {
                    Items = new List<PurchaseOrderDto>(),
                    TotalCount = 0,
                    PageIndex = query.PageIndex,
                    PageSize = query.PageSize
                };
            }
            entityQuery = entityQuery.Where(x => orderNos.Contains(x.p.OrderNo));
        }

        // 关键词筛选（使用实体级字符串字段）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            entityQuery = entityQuery.Where(x =>
                x.p.OrderNo.Contains(kw) ||
                x.p.PlantGrade.Contains(kw) ||
                x.p.Specification.Contains(kw) ||
                (x.p.SupplierName != null && x.p.SupplierName.Contains(kw)) ||
                (x.p.SourceWorkOrderNo != null && x.p.SourceWorkOrderNo.Contains(kw)) ||
                (x.w.SalesOrderNo != null && x.w.SalesOrderNo.Contains(kw)) ||
                (x.w.Salesman != null && x.w.Salesman.Contains(kw)) ||
                (x.w.CustomerShortName != null && x.w.CustomerShortName.Contains(kw)) ||
                (x.w.PlantGrade != null && x.w.PlantGrade.Contains(kw)) ||
                (x.w.Specification != null && x.w.Specification.Contains(kw)) ||
                (x.w.DeliveryStateAppendix != null && x.w.DeliveryStateAppendix.Contains(kw)) ||
                (x.p.Remark != null && x.p.Remark.Contains(kw)));
        }

        // 状态筛选
        if (!string.IsNullOrEmpty(query.Status) && Enum.TryParse<PurchaseOrderStatus>(query.Status, out var parsedStatus))
        {
            entityQuery = entityQuery.Where(x => x.p.Status == parsedStatus);
        }

        // 下单日期筛选
        if (query.DateFrom.HasValue)
        {
            var from = query.DateFrom.Value.Date;
            entityQuery = entityQuery.Where(x => x.p.OrderDate >= from);
        }
        if (query.DateTo.HasValue)
        {
            var to = query.DateTo.Value.Date.AddDays(1);
            entityQuery = entityQuery.Where(x => x.p.OrderDate < to);
        }

        // 要求到货日筛选
        if (query.RequiredDateFrom.HasValue)
        {
            var from = query.RequiredDateFrom.Value.Date;
            entityQuery = entityQuery.Where(x => x.p.RequiredDate >= from);
        }
        if (query.RequiredDateTo.HasValue)
        {
            var to = query.RequiredDateTo.Value.Date.AddDays(1);
            entityQuery = entityQuery.Where(x => x.p.RequiredDate < to);
        }

        // 通用筛选 + 排序（通过 DTO 级查询桥接）
        var dtoQuery = entityQuery.Select(x => new
        {
            // 所有需要排序/筛选的字段（MaterialCategory 仍用字符串代理）
            x.p.Id, x.p.OrderNo, x.p.SupplierId, x.p.SupplierName,
            x.p.OrderDate, x.p.Status, x.p.IsForceCompleted, x.MaterialCategory,
            // 标准牌号（只读派生列）：采购工厂牌号与工单工厂牌号（去空格忽略大小写）一致且工单标准牌号非空 → 工单值；
            // 否则按采购工厂牌号查对照表（国数→美数→欧数）→ 兜底采购工厂牌号
            StandardGrade =
                x.w != null && x.w.StandardGrade != null && x.w.StandardGrade != ""
                && x.w.PlantGrade != null && x.p.PlantGrade != null
                && x.p.PlantGrade.Trim() == x.w.PlantGrade.Trim()
                    ? x.w.StandardGrade
                    : _context.StandardGradeMappings
                        .Where(m => m.PlantGrade.Trim() == (x.p.PlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryCn)
                        .Select(m => m.StandardGrade).FirstOrDefault()
                      ?? _context.StandardGradeMappings
                        .Where(m => m.PlantGrade.Trim() == (x.p.PlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryUs)
                        .Select(m => m.StandardGrade).FirstOrDefault()
                      ?? _context.StandardGradeMappings
                        .Where(m => m.PlantGrade.Trim() == (x.p.PlantGrade ?? "").Trim() && m.StandardGradeCategory == StandardGradeResolver.CategoryEu)
                        .Select(m => m.StandardGrade).FirstOrDefault()
                      ?? x.p.PlantGrade,
            x.p.PlantGrade, x.p.Specification, x.p.UnitWeight, x.p.Quantity,
            x.p.Weight, x.p.RequiredDate, x.p.PricingUnit, x.p.UnitPrice, x.p.TotalAmount,
            x.p.LastArrivalDate, x.p.ReceivedQuantity, x.p.ReceivedWeight,
            x.p.SourceWorkOrderNo, x.p.InputMultiple, x.p.YieldRate, x.p.Remark, x.p.CreatedTime,
            x.p.CreatedBy, x.p.UpdatedBy, x.p.UpdatedTime,
            WoSalesOrderNo = x.w != null ? x.w.SalesOrderNo : null,
            WoSignDate = x.w != null ? (DateTime?)x.w.SignDate : null,
            WoSalesman = x.w != null ? x.w.Salesman : null,
            CustomerShortName = x.w != null ? x.w.CustomerShortName : null,
            WoDeliveryDate = x.w != null ? (DateTime?)x.w.DeliveryDate : null,
            WoDelayPenalty = x.w != null && x.w.DelayPenalty,
            WoSettlementMethod = x.w != null ? (SettlementMethod?)x.w.SettlementMethod : null,
            WoPlantGrade = x.w != null ? x.w.PlantGrade : null,
            WoSpecification = x.w != null ? x.w.Specification : null,
            WoLengthStatus = x.w != null ? (LengthStatus?)x.w.LengthStatus : null,
            WoMaxLength = x.w != null ? x.w.MaxLength : null,
            WoTotalQuantity = x.w != null ? (int?)x.w.TotalQuantity : null,
            WoTotalWeight = x.w != null ? (decimal?)x.w.TotalWeight : null,
            WoDeliveryState = x.w != null ? (DeliveryState?)x.w.DeliveryState : null,
            WoDeliveryStateAppendix = x.w != null ? x.w.DeliveryStateAppendix : null,
            WoTotalItemCount = x.w != null ? (int?)x.w.TotalItemCount : null,
            ExecutionScheduleStage = x.e != null ? (int?)x.e.ScheduleStage : null,
            ExecutionUrgencyLevel = x.e != null ? x.e.UrgencyLevel : null,
            ExecutionRawMaterialLockRemark = x.e != null ? x.e.RawMaterialLockRemark : null,
            ExecutionTheoreticalCutoffDate = x.e != null ? (DateTime?)x.e.TheoreticalCutoffDate : null,
        });

        // 通用筛选
        dtoQuery = dtoQuery.ApplyFilters(query.Filters);

        var totalCount = await dtoQuery.CountAsync();

        // 排序：按 SortKey 反射属性名排序，覆盖全部列（含工单信息 G4 隐藏列）
        dtoQuery = dtoQuery.ApplySort(query.SortBy ?? "orderdate", query.IsDescending);

        var items = await dtoQuery
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        var dtos = items.Select(x => new PurchaseOrderDto
        {
            Id = x.Id,
            OrderNo = x.OrderNo,
            SupplierId = x.SupplierId,
            SupplierName = x.SupplierName ?? "",
            OrderDate = x.OrderDate,
            Status = x.Status,
            IsForceCompleted = x.IsForceCompleted,
            MaterialCategory = x.MaterialCategory,
            StandardGrade = x.StandardGrade,
            PlantGrade = x.PlantGrade ?? "",
            Specification = x.Specification,
            UnitWeight = x.UnitWeight,
            Quantity = x.Quantity,
            Weight = x.Weight,
            RequiredDate = x.RequiredDate,
            PricingUnit = x.PricingUnit,
            UnitPrice = x.UnitPrice,
            TotalAmount = x.TotalAmount,
            LastArrivalDate = x.LastArrivalDate,
            ReceivedQuantity = x.ReceivedQuantity,
            ReceivedWeight = x.ReceivedWeight,
            SourceWorkOrderNo = x.SourceWorkOrderNo,
            InputMultiple = x.InputMultiple,
            YieldRate = x.YieldRate,
            Remark = x.Remark,
            CreatedBy = x.CreatedBy,
            CreatedTime = x.CreatedTime,
            UpdatedBy = x.UpdatedBy,
            UpdatedTime = x.UpdatedTime,
            WoSalesOrderNo = x.WoSalesOrderNo,
            WoSignDate = x.WoSignDate,
            WoSalesman = x.WoSalesman,
            CustomerShortName = x.CustomerShortName,
            WoDeliveryDate = x.WoDeliveryDate,
            WoDelayPenalty = x.WoDelayPenalty,
            WoSettlementMethod = x.WoSettlementMethod,
            WoPlantGrade = x.WoPlantGrade,
            WoSpecification = x.WoSpecification,
            WoLengthStatus = x.WoLengthStatus,
            WoMaxLength = x.WoMaxLength,
            WoTotalQuantity = x.WoTotalQuantity,
            WoTotalWeight = x.WoTotalWeight,
            WoDeliveryState = x.WoDeliveryState,
            WoDeliveryStateAppendix = x.WoDeliveryStateAppendix,
            WoTotalItemCount = x.WoTotalItemCount,
            ExecutionScheduleStage = x.ExecutionScheduleStage,
            ExecutionUrgencyLevel = x.ExecutionUrgencyLevel,
            ExecutionRawMaterialLockRemark = x.ExecutionRawMaterialLockRemark,
            ExecutionTheoreticalCutoffDate = x.ExecutionTheoreticalCutoffDate,
        }).ToList();

        // 退货量（内存补充：按采购单号汇总退货出库 ReturnOut 支数/重量）
        var returnMap = await BuildReturnSummaryAsync(dtos.Select(d => d.OrderNo).ToList());
        foreach (var d in dtos)
        {
            var (rq, rw) = returnMap[d.OrderNo];
            d.ReturnQuantity = rq;
            d.ReturnWeight = rw;
        }

        return new PagedResult<PurchaseOrderDto>
        {
            Items = dtos,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<PurchaseOrderDto> GetByIdAsync(int id)
    {
        var item = await (from p in _context.PurchaseOrders.AsNoTracking()
                          join w in _context.WorkOrders.AsNoTracking() on p.SourceWorkOrderNo equals w.WorkOrderNo into wj
                          from w in wj.DefaultIfEmpty()
                          join e in _context.WorkOrderExecutionSummaries.AsNoTracking() on p.SourceWorkOrderNo equals e.WorkOrderNo into ej
                          from e in ej.DefaultIfEmpty()
                          where p.Id == id
                          select new { p, w, e, MaterialCategory = p.MaterialCategory }).FirstOrDefaultAsync();

        if (item == null) throw new BusinessException("采购单不存在");

        var dto = new PurchaseOrderDto
        {
            Id = item.p.Id,
            OrderNo = item.p.OrderNo,
            SupplierId = item.p.SupplierId,
            SupplierName = item.p.SupplierName ?? "",
            OrderDate = item.p.OrderDate,
            Status = item.p.Status,
            IsForceCompleted = item.p.IsForceCompleted,
            MaterialCategory = item.MaterialCategory,
            PlantGrade = item.p.PlantGrade,
            Specification = item.p.Specification,
            UnitWeight = item.p.UnitWeight,
            Quantity = item.p.Quantity,
            Weight = item.p.Weight,
            RequiredDate = item.p.RequiredDate,
            PricingUnit = item.p.PricingUnit,
            UnitPrice = item.p.UnitPrice,
            TotalAmount = item.p.TotalAmount,
            LastArrivalDate = item.p.LastArrivalDate,
            ReceivedQuantity = item.p.ReceivedQuantity,
            ReceivedWeight = item.p.ReceivedWeight,
            SourceWorkOrderNo = item.p.SourceWorkOrderNo,
            InputMultiple = item.p.InputMultiple,
            YieldRate = item.p.YieldRate,
            Remark = item.p.Remark,
            CreatedBy = item.p.CreatedBy,
            CreatedTime = item.p.CreatedTime,
            UpdatedBy = item.p.UpdatedBy,
            UpdatedTime = item.p.UpdatedTime,
            WoSalesOrderNo = item.w?.SalesOrderNo,
            WoSignDate = (DateTime?)item.w?.SignDate,
            WoSalesman = item.w?.Salesman,
            CustomerShortName = item.w?.CustomerShortName,
            WoDeliveryDate = (DateTime?)item.w?.DeliveryDate,
            WoDelayPenalty = item.w != null && item.w.DelayPenalty,
            WoSettlementMethod = item.w != null ? (SettlementMethod?)item.w.SettlementMethod : null,
            WoPlantGrade = item.w?.PlantGrade,
            WoSpecification = item.w?.Specification,
            WoLengthStatus = item.w != null ? (LengthStatus?)item.w.LengthStatus : null,
            WoMaxLength = item.w?.MaxLength,
            WoTotalQuantity = (int?)item.w?.TotalQuantity,
            WoTotalWeight = (decimal?)item.w?.TotalWeight,
            WoDeliveryState = item.w != null ? (DeliveryState?)item.w.DeliveryState : null,
            WoDeliveryStateAppendix = item.w?.DeliveryStateAppendix,
            WoTotalItemCount = (int?)item.w?.TotalItemCount,
            ExecutionScheduleStage = item.e != null ? (int?)item.e.ScheduleStage : null,
            ExecutionUrgencyLevel = item.e != null ? item.e.UrgencyLevel : null,
            ExecutionRawMaterialLockRemark = item.e != null ? item.e.RawMaterialLockRemark : null,
            ExecutionTheoreticalCutoffDate = item.e != null ? (DateTime?)item.e.TheoreticalCutoffDate : null,
        };

        var returnMap = await BuildReturnSummaryAsync(new[] { dto.OrderNo });
        var (rq, rw) = returnMap[dto.OrderNo];
        dto.ReturnQuantity = rq;
        dto.ReturnWeight = rw;

        // 标准牌号（只读计算字段）
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var sgWorkOrders = new Dictionary<string, StandardGradeResolver.WorkOrderGradeSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (item.w != null && !string.IsNullOrWhiteSpace(item.w.WorkOrderNo))
            sgWorkOrders[item.w.WorkOrderNo.Trim()] = new StandardGradeResolver.WorkOrderGradeSnapshot(item.w.PlantGrade, item.w.StandardGrade);
        dto.StandardGrade = StandardGradeResolver.ResolveForPurchase(item.p.PlantGrade, item.p.SourceWorkOrderNo, sgWorkOrders, sgLookup);
        return dto;
    }

    /// <summary>
    /// 用料成品比相关字段必填校验：按来源工单长度状态判定 ——
    /// 定尺族「投料制成倍」必填（&gt; 0）；非定尺族「成材率(%)」必填（&gt; 0）。
    /// 无来源工单 / 工单不存在 → 不校验（成品比显示「-」）。
    /// </summary>
    private async Task ValidateMaterialPlanFieldsAsync(
        IReadOnlyList<(string? SourceWorkOrderNo, int? InputMultiple, decimal? YieldRate)> rows,
        bool withRowNo = false)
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

            var prefix = withRowNo ? $"第{i + 1}行：" : "";
            if (lengthStatus.IsFixedFamily())
            {
                if (!row.InputMultiple.HasValue || row.InputMultiple.Value <= 0)
                    throw new BusinessException($"{prefix}来源工单为定尺族，「投料制成倍」必填且须大于 0");
            }
            else if (!row.YieldRate.HasValue || row.YieldRate.Value <= 0)
            {
                throw new BusinessException($"{prefix}来源工单为非定尺族，「成材率(%)」必填且须大于 0");
            }
        }
    }

    public async Task<PurchaseOrderDto> CreateAsync(CreatePurchaseOrderRequest request)
    {
        await ValidateMaterialPlanFieldsAsync(new[] { (request.SourceWorkOrderNo, request.InputMultiple, request.YieldRate) });

        // Serializable事务：防止并发读取到相同maxSeq导致唯一键冲突
        PurchaseOrder entity = null!;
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

                var pricingUnit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
                var unitPrice = request.UnitPrice;

                entity = new PurchaseOrder
                {
                    OrderNo = orderNo,
                    SupplierId = request.SupplierId,
                    SupplierName = supplierName,
                    OrderDate = request.OrderDate,
                    MaterialCategory = request.MaterialCategory,
                    PlantGrade = request.PlantGrade,
                    Specification = request.Specification,
                    UnitWeight = request.UnitWeight,
                    Quantity = request.Quantity,
                    Weight = request.Weight,
                    RequiredDate = request.RequiredDate,
                    PricingUnit = pricingUnit,
                    UnitPrice = unitPrice,
                    SourceWorkOrderNo = request.SourceWorkOrderNo,
                    InputMultiple = request.InputMultiple,
                    YieldRate = request.YieldRate,
                    Remark = request.Remark
                };

                // 总金额 = 按计价单位取量（PerKg→重量kg、PerPiece→支数）
                entity.TotalAmount = MaterialPricingDefaults.ComputeTotal(pricingUnit, unitPrice, request.Weight, request.Quantity, null);

                _context.PurchaseOrders.Add(entity);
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
        await TryRefreshExecutionSummaryAsync(entity.SourceWorkOrderNo);
        return dto;
    }

    public async Task<List<PurchaseOrderDto>> CreateBatchAsync(List<CreatePurchaseOrderRequest> requests)
    {
        if (requests == null || requests.Count == 0)
            throw new BusinessException("请求列表不能为空");

        await ValidateMaterialPlanFieldsAsync(
            requests.Select(r => (r.SourceWorkOrderNo, r.InputMultiple, r.YieldRate)).ToList(),
            withRowNo: true);

        // Serializable事务：防止并发读取到相同maxSeq导致唯一键冲突
        var entities = new List<PurchaseOrder>();
        var transaction = await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        using (transaction)
        {
            try
            {
                // 一次查询，批量生成所有唯一单号（基于数值计算，避免字符串排序的009>010问题）
                var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.PurchaseOrder);
                var prefix = rule.BuildPrefix(DateTime.Now);
                var seqDigits = rule.SeqDigits;
                var existingNos = await _context.PurchaseOrders
                    .Where(p => p.OrderNo.StartsWith(prefix) && p.OrderNo.Length == prefix.Length + seqDigits)
                    .Select(p => p.OrderNo)
                    .ToListAsync();

                int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);
                int seq = maxSeq + 1;

                // 批量查询供应商简称（无简称时回退全称）
                var supplierIdsBatch = requests.Select(r => r.SupplierId).Distinct().ToList();
                var supplierNames = await _context.SupplierProfiles
                    .Where(s => supplierIdsBatch.Contains(s.Id))
                    .ToDictionaryAsync(s => s.Id, s => s.SupplierName ?? s.SupplierFullName);

                foreach (var request in requests)
                {
                    var orderNo = DocumentNumberHelper.FormatSequence(prefix, seq, seqDigits);
                    seq++;

                    var pricingUnit = request.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
                    var unitPrice = request.UnitPrice;

                    var entity = new PurchaseOrder
                    {
                        OrderNo = orderNo,
                        SupplierId = request.SupplierId,
                        SupplierName = supplierNames.GetValueOrDefault(request.SupplierId),
                        OrderDate = request.OrderDate,
                        MaterialCategory = request.MaterialCategory,
                        PlantGrade = request.PlantGrade,
                        Specification = request.Specification,
                        UnitWeight = request.UnitWeight,
                        Quantity = request.Quantity,
                        Weight = request.Weight,
                        RequiredDate = request.RequiredDate,
                        PricingUnit = pricingUnit,
                        UnitPrice = unitPrice,
                        SourceWorkOrderNo = request.SourceWorkOrderNo,
                        InputMultiple = request.InputMultiple,
                        YieldRate = request.YieldRate,
                        Remark = request.Remark
                    };

                    entity.TotalAmount = MaterialPricingDefaults.ComputeTotal(pricingUnit, unitPrice, request.Weight, request.Quantity, null);

                    _context.PurchaseOrders.Add(entity);
                    entities.Add(entity);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        var distinctWoNos = entities
            .Select(e => e.SourceWorkOrderNo)
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Distinct()
            .ToList();
        foreach (var woNo in distinctWoNos) await TryRefreshExecutionSummaryAsync(woNo);

        return entities.Select(ToDto).ToList();
    }

    public async Task<PurchaseOrderDto> UpdateAsync(int id, UpdatePurchaseOrderRequest request, bool isAdmin = false)
    {
        var entity = await _context.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == id);
        if (entity == null) throw new BusinessException("采购单不存在");

        // 来源工单号变更时，旧工单读模型也需刷新（G4~G10 可用余量等）
        var oldSourceWorkOrderNo = entity.SourceWorkOrderNo;

        var oldSupplierName = entity.SupplierName;
        var oldMaterialCategory = entity.MaterialCategory;
        var oldPlantGrade = entity.PlantGrade;
        var oldSpecification = entity.Specification;
        var oldQuantity = entity.Quantity;
        var oldWeight = entity.Weight;
        var oldRequiredDate = entity.RequiredDate;
        var oldPricingUnit = entity.PricingUnit;
        var oldUnitPrice = entity.UnitPrice;
        var oldTotalAmount = entity.TotalAmount;
        var oldInputMultiple = entity.InputMultiple;
        var oldYieldRate = entity.YieldRate;
        var oldRemark = entity.Remark;
        var oldStatus = entity.Status;

        // 管理员可无视状态编辑任何采购单（Completed 也可改），但改了内容同样必须重算状态
        // ⚠️ 2026-11-09：原管理员分支直接返回、跳过 RecalcPurchaseStatus，导致管理员改重量/支数后状态长期背离实际到货
        if (entity.Status == PurchaseOrderStatus.Completed && !isAdmin)
        {
            // 已完成：非管理员仅允许修改来源工单号
            entity.SourceWorkOrderNo = request.SourceWorkOrderNo ?? entity.SourceWorkOrderNo;
        }
        else
        {
            var oldSupplierId = entity.SupplierId;
            MapUpdateFields(entity, request);
            if (entity.SupplierId != oldSupplierId)
            {
                entity.SupplierName = await _context.SupplierProfiles
                    .Where(s => s.Id == entity.SupplierId)
                    .Select(s => s.SupplierName ?? s.SupplierFullName)
                    .FirstOrDefaultAsync();
            }

            // 非强制完成时自动计算状态（净到货 = 已到货 - 退货）
            if (!entity.IsForceCompleted)
            {
                var ratio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.97m);
                var deviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
                var overRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);
                var overDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseOverDeviation", 100m);
                var retW = (await BuildReturnSummaryAsync(new[] { entity.OrderNo })).GetValueOrDefault(entity.OrderNo).Weight;
                RecalcPurchaseStatus(entity, ratio, deviation, overRatio, overDeviation, retW);
            }
        }

        await ValidateMaterialPlanFieldsAsync(new[] { (entity.SourceWorkOrderNo, entity.InputMultiple, entity.YieldRate) });

        await _context.SaveChangesAsync();

        var changes = new List<string>();
        if (entity.SupplierName != oldSupplierName) changes.Add($"供应商：{oldSupplierName ?? "-"} → {entity.SupplierName ?? "-"}");
        if (entity.MaterialCategory != oldMaterialCategory) changes.Add($"物料分类：{EnumHelper.GetDisplayName(oldMaterialCategory)} → {EnumHelper.GetDisplayName(entity.MaterialCategory)}");
        if (entity.PlantGrade != oldPlantGrade) changes.Add($"牌号：{oldPlantGrade ?? "-"} → {entity.PlantGrade ?? "-"}");
        if (entity.Specification != oldSpecification) changes.Add($"规格：{oldSpecification ?? "-"} → {entity.Specification ?? "-"}");
        if (entity.Quantity != oldQuantity) changes.Add($"数量：{oldQuantity?.ToString() ?? "-"} → {entity.Quantity?.ToString() ?? "-"}");
        if (entity.Weight != oldWeight) changes.Add($"重量：{oldWeight:0.#} → {entity.Weight:0.#}");
        if (entity.RequiredDate != oldRequiredDate) changes.Add($"要求到货日期：{oldRequiredDate:yyyy-MM-dd} → {entity.RequiredDate:yyyy-MM-dd}");
        if (entity.PricingUnit != oldPricingUnit) changes.Add($"计价单位：{(oldPricingUnit.HasValue ? EnumHelper.GetDisplayName(oldPricingUnit.Value) : "-")} → {(entity.PricingUnit.HasValue ? EnumHelper.GetDisplayName(entity.PricingUnit.Value) : "-")}");
        if (entity.UnitPrice != oldUnitPrice) changes.Add($"单价：{oldUnitPrice?.ToString("G29") ?? "-"} → {entity.UnitPrice?.ToString("G29") ?? "-"}");
        if (entity.TotalAmount != oldTotalAmount) changes.Add($"总金额：{oldTotalAmount:0.##} → {entity.TotalAmount:0.##}");
        if (entity.InputMultiple != oldInputMultiple) changes.Add($"投料制成倍：{oldInputMultiple?.ToString() ?? "-"} → {entity.InputMultiple?.ToString() ?? "-"}");
        if (entity.YieldRate != oldYieldRate) changes.Add($"成材率(%)：{oldYieldRate?.ToString("G29") ?? "-"} → {entity.YieldRate?.ToString("G29") ?? "-"}");
        if (!string.Equals(entity.SourceWorkOrderNo, oldSourceWorkOrderNo, StringComparison.OrdinalIgnoreCase))
            changes.Add($"来源工单号：{oldSourceWorkOrderNo ?? "-"} → {entity.SourceWorkOrderNo ?? "-"}");
        if (entity.Remark != oldRemark) changes.Add($"备注：{oldRemark ?? "-"} → {entity.Remark ?? "-"}");
        if (entity.Status != oldStatus) changes.Add($"状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(entity.Status)}");
        if (changes.Count > 0)
            await LogOperationAsync(entity.Id, "变更", $"采购单号={entity.OrderNo}；" + string.Join("；", changes), entity.OrderNo);

        // 来源工单号变更 → 级联更新该采购单入库的库存批次（排除订单成品区）
        await TryCascadeInventoryBatchWorkOrderAsync(entity.OrderNo, oldSourceWorkOrderNo, entity.SourceWorkOrderNo);

        var dto2 = ToDto(entity);
        await TryRefreshExecutionSummaryBothAsync(oldSourceWorkOrderNo, entity.SourceWorkOrderNo);
        return dto2;
    }

    private static void MapUpdateFields(PurchaseOrder entity, UpdatePurchaseOrderRequest request)
    {
        entity.SupplierId = request.SupplierId;
        entity.MaterialCategory = request.MaterialCategory;
        entity.PlantGrade = request.PlantGrade;
        entity.Specification = request.Specification;
        entity.UnitWeight = request.UnitWeight ?? entity.UnitWeight;
        entity.Quantity = request.Quantity ?? entity.Quantity;
        entity.Weight = request.Weight;
        entity.RequiredDate = request.RequiredDate;
        entity.PricingUnit = request.PricingUnit ?? entity.PricingUnit;
        entity.UnitPrice = request.UnitPrice ?? entity.UnitPrice;
        entity.InputMultiple = request.InputMultiple;
        entity.YieldRate = request.YieldRate;
        entity.SourceWorkOrderNo = request.SourceWorkOrderNo ?? entity.SourceWorkOrderNo;
        entity.Remark = request.Remark ?? entity.Remark;

        // 重新计算总金额（按计价单位取量：PerKg→重量kg、PerPiece→支数）
        var pricingUnit = entity.PricingUnit ?? MaterialPricingDefaults.DefaultPricingUnit;
        entity.TotalAmount = MaterialPricingDefaults.ComputeTotal(pricingUnit, entity.UnitPrice, entity.Weight, entity.Quantity, null);
    }

    public async Task SyncAllAsync()
    {
        var orders = await _context.PurchaseOrders
            .ToListAsync();

        var orderNos = orders.Select(o => o.OrderNo).ToList();
        var batches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .ToListAsync();

        // 退货量（按采购单号，一次性查询避免 N+1）
        var returnSummary = await BuildReturnSummaryAsync(orderNos);

        foreach (var order in orders)
        {
            var orderBatches = batches.Where(b => string.Equals(b.SourceOrderNo, order.OrderNo, StringComparison.OrdinalIgnoreCase)).ToList();

            // 关联批次可能已删光（无匹配）→ 到货字段回退为 0，避免残留快照（空批次 Sum=0，Max 需判空）
            order.ReceivedQuantity = orderBatches.Sum(b => b.InitialQuantity);
            order.ReceivedWeight = orderBatches.Sum(b => b.InitialWeight);
            order.LastArrivalDate = orderBatches.Count > 0 ? orderBatches.Max(b => b.InboundDate) : null;

            if (!order.IsForceCompleted)
            {
                var ratio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.97m);
                var deviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
                var overRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);
                var overDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseOverDeviation", 100m);
                RecalcPurchaseStatus(order, ratio, deviation, overRatio, overDeviation, returnSummary.GetValueOrDefault(order.OrderNo).Weight);
            }
        }

        await _context.SaveChangesAsync();

        // 去重刷新关联工单的执行状况
        foreach (var woNo in orders.Where(o => !string.IsNullOrWhiteSpace(o.SourceWorkOrderNo))
                         .Select(o => o.SourceWorkOrderNo)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            await TryRefreshExecutionSummaryAsync(woNo!);
    }

    public async Task UpdateStatusAsync(int id, UpdateOrderStatusRequest request)
    {
        var entity = await _context.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == id);
        if (entity == null) throw new BusinessException("采购单不存在");

        entity.IsForceCompleted = request.IsForceCompleted;

        var oldStatus = entity.Status;

        if (entity.IsForceCompleted)
            entity.Status = PurchaseOrderStatus.Completed;
        else
        {
            var ratio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.97m);
            var deviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
            var overRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);
            var overDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseOverDeviation", 100m);
            var retW = (await BuildReturnSummaryAsync(new[] { entity.OrderNo })).GetValueOrDefault(entity.OrderNo).Weight;
            RecalcPurchaseStatus(entity, ratio, deviation, overRatio, overDeviation, retW);
        }

        await _context.SaveChangesAsync();
        if (entity.Status != oldStatus)
            await LogOperationAsync(entity.Id, "变更",
                $"采购单号={entity.OrderNo}；状态：{EnumHelper.GetDisplayName(oldStatus)} → {EnumHelper.GetDisplayName(entity.Status)}（强制完成={entity.IsForceCompleted}）",
                entity.OrderNo);
        await TryRefreshExecutionSummaryAsync(entity.SourceWorkOrderNo);
    }

    public async Task DeleteAsync(int id, bool isAdmin = false)
    {
        var entity = await _context.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == id);
        if (entity == null) throw new BusinessException("采购单不存在");

        // 已有入库记录引用 → 不允许删除（避免入库批成为孤儿）
        var referenced = await _context.InventoryBatches
            .AsNoTracking()
            .AnyAsync(b => b.SourceOrderNo == entity.OrderNo);
        if (referenced)
            throw new BusinessException($"采购单「{entity.OrderNo}」已有入库记录引用，不能删除");

        // 管理员可无视状态删除任何采购单
        if (!isAdmin)
        {
            if (entity.Status == PurchaseOrderStatus.Completed) throw new BusinessException("已完成的采购单无法删除");
        }

        var deletedWoNo = entity.SourceWorkOrderNo;
        _context.PurchaseOrders.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(entity.Id, "删除",
            $"采购单号={entity.OrderNo}；供应商={entity.SupplierName ?? "-"}；物料分类={entity.MaterialCategory}；牌号={entity.PlantGrade}；规格={entity.Specification}；数量={entity.Quantity}；重量={entity.Weight:0.#}；状态={EnumHelper.GetDisplayName(entity.Status)}",
            entity.OrderNo);

        await TryRefreshExecutionSummaryAsync(deletedWoNo);
    }

    // 净到货量 = 已到货量（多次到货累加）- 退货量（不合格退回回冲），统一实现见 PurchaseOrderStatusHelper
    private static void RecalcPurchaseStatus(PurchaseOrder order, decimal purchaseCompleteRatio, decimal purchaseCompleteDeviation, decimal purchaseOverRatio, decimal purchaseOverDeviation, decimal returnWeight)
        => PurchaseOrderStatusHelper.Recalc(order, purchaseCompleteRatio, purchaseCompleteDeviation,
            purchaseOverRatio, purchaseOverDeviation, returnWeight);

    private async Task<string> GenerateOrderNoAsync()
    {
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.PurchaseOrder);
        var prefix = rule.BuildPrefix(DateTime.Now);
        var seqDigits = rule.SeqDigits;
        var existingNos = await _context.PurchaseOrders
            .Where(p => p.OrderNo.StartsWith(prefix) && p.OrderNo.Length == prefix.Length + seqDigits)
            .Select(p => p.OrderNo)
            .ToListAsync();

        int maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

        return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
    }

    private static PurchaseOrderDto ToDto(PurchaseOrder entity) => new()
    {
        Id = entity.Id,
        OrderNo = entity.OrderNo,
        SupplierId = entity.SupplierId,
        SupplierName = entity.SupplierName ?? "",
        OrderDate = entity.OrderDate,
        Status = entity.Status,
        IsForceCompleted = entity.IsForceCompleted,
        MaterialCategory = entity.MaterialCategory,
        PlantGrade = entity.PlantGrade,
        Specification = entity.Specification,
        UnitWeight = entity.UnitWeight,
        Quantity = entity.Quantity,
        Weight = entity.Weight,
        RequiredDate = entity.RequiredDate,
        PricingUnit = entity.PricingUnit,
        UnitPrice = entity.UnitPrice,
        TotalAmount = entity.TotalAmount,
        LastArrivalDate = entity.LastArrivalDate,
        ReceivedQuantity = entity.ReceivedQuantity,
        ReceivedWeight = entity.ReceivedWeight,
        SourceWorkOrderNo = entity.SourceWorkOrderNo,
        InputMultiple = entity.InputMultiple,
        YieldRate = entity.YieldRate,
        Remark = entity.Remark,
        CreatedBy = entity.CreatedBy,
        CreatedTime = entity.CreatedTime,
        UpdatedBy = entity.UpdatedBy,
        UpdatedTime = entity.UpdatedTime
    };

    public async Task<List<ProcurementStatusDto>> GetProcurementStatusAsync()
    {
        var purchaseCompleteRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.97m);
        var purchaseCompleteDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
        var purchaseOverRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);

        // 1. 分别查询两个表的 WorkOrderId（避免 Union 不同 DbSet 导致 EF Core 翻译失败）
        var semiWorkOrderIds = await _context.PurchaseSemiPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0)
            .Select(p => p.WorkOrderId)
            .Distinct()
            .ToListAsync();

        var finishedWorkOrderIds = await _context.PurchaseFinishedPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0)
            .Select(p => p.WorkOrderId)
            .Distinct()
            .ToListAsync();

        var workOrderIds = semiWorkOrderIds.Union(finishedWorkOrderIds).ToList();
        if (workOrderIds.Count == 0)
            return new List<ProcurementStatusDto>();

        // 2. 获取工单号映射（含源订单号，供工单进度树链接）
        var workOrderRows = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => workOrderIds.Contains(w.Id))
            .Select(w => new { w.Id, w.WorkOrderNo, w.SalesOrderNo })
            .ToListAsync();
        var workOrders = workOrderRows.ToDictionary(w => w.Id, w => w.WorkOrderNo);
        var workOrderSalesOrderNos = workOrderRows.ToDictionary(w => w.Id, w => w.SalesOrderNo);

        var allWorkOrderNos = workOrders.Values.ToList();

        // 3. 原料采购计划：按工单号+原料类型汇总（工厂牌号取计划行级，同组多牌号去重）
        var semiPlanData = await _context.PurchaseSemiPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0 && workOrderIds.Contains(p.WorkOrderId))
            .GroupBy(p => new { p.WorkOrderId, p.RawMaterialType })
            .Select(g => new
            {
                g.Key.WorkOrderId,
                CategoryName = g.Key.RawMaterialType == MaterialForm.RoughTube ? MaterialForm.RoughTube : MaterialForm.SemiFinished,
                PlanWeight = g.Sum(p => p.RequiredWeight),
                PlantGrades = g.Select(p => p.PlantGrade).Distinct().ToList()
            })
            .ToListAsync();

        // 4. 成品采购计划：按工单号汇总（工厂牌号取计划行级，同组多牌号去重）
        var finishedPlanData = await _context.PurchaseFinishedPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0 && workOrderIds.Contains(p.WorkOrderId))
            .GroupBy(p => p.WorkOrderId)
            .Select(g => new
            {
                WorkOrderId = g.Key,
                CategoryName = MaterialForm.Finished,
                PlanWeight = g.Sum(p => p.RequiredWeight),
                PlantGrades = g.Select(p => p.PlantGrade).Distinct().ToList()
            })
            .ToListAsync();

        // 5. 按工单号+物料分类聚合已采购重量（与计划分组对齐，避免同工单多类计划串量）
        var purchaseWeights = new Dictionary<string, decimal>();
        if (allWorkOrderNos.Count > 0)
        {
            var purchaseData = await _context.PurchaseOrders
                .AsNoTracking()
                .Where(p => p.SourceWorkOrderNo != null && allWorkOrderNos.Contains(p.SourceWorkOrderNo))
                .GroupBy(p => new { p.SourceWorkOrderNo, p.MaterialCategory })
                .Select(g => new { g.Key.SourceWorkOrderNo, g.Key.MaterialCategory, Weight = g.Sum(p => p.Weight) })
                .ToListAsync();
            purchaseWeights = purchaseData
                .ToDictionary(x => $"{x.SourceWorkOrderNo}|{x.MaterialCategory}", x => x.Weight, StringComparer.OrdinalIgnoreCase);
        }

        // 6. 按工单号关联工单执行状况读模型（工单关注/原锁执行/工单计划性）
        var execMap = await BuildExecutionMapAsync(allWorkOrderNos);

        // 7. 合并原料+成品计划数据，计算采购执行状态（执行量=已采购，委外穿孔不属采购计划）
        var allPlanData = semiPlanData.Concat(finishedPlanData)
            .Select(x =>
            {
                var workOrderNo = workOrders.GetValueOrDefault(x.WorkOrderId, "");
                var purchaseW = purchaseWeights.GetValueOrDefault($"{workOrderNo}|{x.CategoryName}", 0);
                var (execStage, execUrgency, execLock) = execMap.GetValueOrDefault(workOrderNo);
                return new ProcurementStatusDto
                {
                    WorkOrderNo = workOrderNo,
                    SalesOrderNo = workOrderSalesOrderNos.GetValueOrDefault(x.WorkOrderId),
                    MaterialName = workOrderNo,
                    MaterialCategory = x.CategoryName,
                    PlantGrade = x.PlantGrades.Count > 0 ? string.Join("、", x.PlantGrades) : null,
                    PlanWeight = x.PlanWeight,
                    PurchaseWeight = purchaseW,
                    MissingWeight = Math.Max(0, x.PlanWeight - purchaseW),
                    ExecutionScheduleStage = execStage,
                    ExecutionUrgencyLevel = execUrgency,
                    ExecutionRawMaterialLockRemark = execLock,
                    StatusText = purchaseW == 0 ? "未采购"
                        : purchaseW > x.PlanWeight * purchaseOverRatio ? "超额采购"
                        : IsThresholdMet(purchaseW, x.PlanWeight, purchaseCompleteRatio, purchaseCompleteDeviation) ? "已采购"
                        : "部分采购"
                };
            })
            .Where(x => x.StatusText != "已采购" && !string.IsNullOrEmpty(x.WorkOrderNo))
            .OrderBy(x => x.WorkOrderNo)
            .ThenBy(x => x.MaterialCategory)
            .ToList();

        return allPlanData;
    }

    public async Task<List<ProcurementStatusDto>> GetPiercingProcurementStatusAsync()
    {
        var purchaseCompleteRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.97m);
        var purchaseCompleteDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
        var purchaseOverRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);

        // 1. 查询圆棒穿孔计划的工单ID
        var piercingWorkOrderIds = await _context.RoundBarPiercingPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0)
            .Select(p => p.WorkOrderId)
            .Distinct()
            .ToListAsync();

        if (piercingWorkOrderIds.Count == 0)
            return new List<ProcurementStatusDto>();

        // 2. 获取工单号映射（含源订单号，供工单进度树链接）
        var workOrderRows = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => piercingWorkOrderIds.Contains(w.Id))
            .Select(w => new { w.Id, w.WorkOrderNo, w.SalesOrderNo })
            .ToListAsync();
        var workOrders = workOrderRows.ToDictionary(w => w.Id, w => w.WorkOrderNo);
        var workOrderSalesOrderNos = workOrderRows.ToDictionary(w => w.Id, w => w.SalesOrderNo);

        var allWorkOrderNos = workOrders.Values.ToList();

        // 3. 圆棒穿孔计划：按工单号汇总（工厂牌号取计划行级，同工单多牌号去重）
        var piercingPlanData = await _context.RoundBarPiercingPlans
            .AsNoTracking()
            .Where(p => p.RequiredWeight > 0 && piercingWorkOrderIds.Contains(p.WorkOrderId))
            .GroupBy(p => p.WorkOrderId)
            .Select(g => new
            {
                WorkOrderId = g.Key,
                PlanWeight = g.Sum(p => p.RequiredWeight),
                PlantGrades = g.Select(p => p.PlantGrade).Distinct().ToList()
            })
            .ToListAsync();

        // 4. 按工单号聚合已委外重量（按 ReturnItems RequiredWeight 汇总）
        var subcontractWeights = new Dictionary<string, decimal>();
        if (allWorkOrderNos.Count > 0)
        {
            var subcontractData = await _context.SubcontractReturnItems
                .AsNoTracking()
                .Where(r => r.SourceWorkOrderNo != null && allWorkOrderNos.Contains(r.SourceWorkOrderNo))
                .GroupBy(r => r.SourceWorkOrderNo!)
                .Select(g => new { SourceWorkOrderNo = g.Key, Weight = g.Sum(r => r.RequiredWeight ?? 0) })
                .ToListAsync();
            subcontractWeights = subcontractData.ToDictionary(x => x.SourceWorkOrderNo, x => x.Weight, StringComparer.OrdinalIgnoreCase);
        }

        // 5. 按工单号关联工单执行状况读模型（工单关注/原锁执行/工单计划性）
        var execMap = await BuildExecutionMapAsync(allWorkOrderNos);

        // 6. 合并数据，计算执行状态（执行量=已委外，缺少量=计划-已委外）
        var result = piercingPlanData
            .Select(x =>
            {
                var workOrderNo = workOrders.GetValueOrDefault(x.WorkOrderId, "");
                var subW = subcontractWeights.GetValueOrDefault(workOrderNo, 0);
                var (execStage, execUrgency, execLock) = execMap.GetValueOrDefault(workOrderNo);
                return new ProcurementStatusDto
                {
                    WorkOrderNo = workOrderNo,
                    SalesOrderNo = workOrderSalesOrderNos.GetValueOrDefault(x.WorkOrderId),
                    MaterialName = workOrderNo,
                    MaterialCategory = MaterialForm.RoundBar,
                    PlantGrade = x.PlantGrades.Count > 0 ? string.Join("、", x.PlantGrades) : null,
                    PlanWeight = x.PlanWeight,
                    PurchaseWeight = 0,
                    SubcontractWeight = subW,
                    MissingWeight = Math.Max(0, x.PlanWeight - subW),
                    ExecutionScheduleStage = execStage,
                    ExecutionUrgencyLevel = execUrgency,
                    ExecutionRawMaterialLockRemark = execLock,
                    StatusText = subW == 0 ? "未穿孔"
                        : subW > x.PlanWeight * purchaseOverRatio ? "超额穿孔"
                        : IsThresholdMet(subW, x.PlanWeight, purchaseCompleteRatio, purchaseCompleteDeviation) ? "已穿孔"
                        : "部分穿孔"
                };
            })
            .Where(x => x.StatusText != "已穿孔" && !string.IsNullOrEmpty(x.WorkOrderNo))
            .OrderBy(x => x.WorkOrderNo)
            .ToList();

        return result;
    }

    /// <summary>
    /// 按工单号集合构建工单执行状况读模型映射（工单关注/原锁执行/工单计划性），无记录返回 null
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

    // ========== 采购首页汇总（荒管/成品） ==========

    // 荒管物料分类（采购单 MaterialCategory 存储值）
    private static readonly MaterialForm[] SemiCategories = { MaterialForm.RoughTube, MaterialForm.SemiFinished };

    // 成品物料分类（物料形态仅「成品」一档，「临界/订单成品」区分已随 MaterialType 删除而合并）
    private static readonly MaterialForm[] FinishedCategories = { MaterialForm.Finished };

    private static HashSet<MaterialForm> GetCategorySet(bool isFinished)
        => new(isFinished ? FinishedCategories : SemiCategories);

    /// <summary>
    /// 待购实时数据（荒管/成品）：按（工单号+物料分类）聚合，待购量=Max(0, 计划总量-已采购量)；
    /// 厂内钢种/规格=组内计划多值合并；工单关注/原锁执行/工单计划性按工单号关联读模型（无记录 null）
    /// </summary>
    public async Task<List<PurchasePendingDto>> GetPurchasePendingAsync(bool isFinished)
    {
        var categorySet = GetCategorySet(isFinished);

        // 1. 计划明细（荒管 PurchaseSemiPlans / 成品 PurchaseFinishedPlans）
        List<(int WorkOrderId, MaterialForm CategoryName, string PlantGrade, string Spec, decimal PlanWeight)> planRows;
        if (isFinished)
        {
            var rows = await _context.PurchaseFinishedPlans.AsNoTracking()
                .Where(p => p.RequiredWeight > 0)
                .Select(p => new { p.WorkOrderId, p.PlantGrade, p.Specification, p.RequiredWeight })
                .ToListAsync();
            planRows = rows.Select(p => (
                p.WorkOrderId,
                CategoryName: MaterialForm.Finished,
                p.PlantGrade, p.Specification, p.RequiredWeight)).ToList();
        }
        else
        {
            var rows = await _context.PurchaseSemiPlans.AsNoTracking()
                .Where(p => p.RequiredWeight > 0)
                .Select(p => new { p.WorkOrderId, p.RawMaterialType, p.PlantGrade, Spec = p.RawMaterialSpec, p.RequiredWeight })
                .ToListAsync();
            planRows = rows.Select(p => (
                p.WorkOrderId,
                CategoryName: p.RawMaterialType == MaterialForm.RoughTube ? MaterialForm.RoughTube : MaterialForm.SemiFinished,
                p.PlantGrade, p.Spec, p.RequiredWeight)).ToList();
        }
        if (planRows.Count == 0)
            return new List<PurchasePendingDto>();

        // 2. 工单号映射（含订单关联冗余：业务员/最终客户，2026-09-17 用户指定展示在「工单关注」列之前）
        var woIds = planRows.Select(p => p.WorkOrderId).Distinct().ToList();
        var workOrders = await _context.WorkOrders.AsNoTracking()
            .Where(w => woIds.Contains(w.Id))
            .Select(w => new { w.Id, w.WorkOrderNo, w.Salesman, w.CustomerShortName, w.SalesOrderNo })
            .ToListAsync();
        var woById = workOrders.ToDictionary(w => w.Id);
        var allWorkOrderNos = workOrders.Select(w => w.WorkOrderNo).ToList();

        // 3. 已采购按（工单号+物料分类）聚合
        var purchaseWeights = new Dictionary<string, decimal>();
        if (allWorkOrderNos.Count > 0)
        {
            var purchaseData = await _context.PurchaseOrders.AsNoTracking()
                .Where(p => p.SourceWorkOrderNo != null && allWorkOrderNos.Contains(p.SourceWorkOrderNo)
                         && categorySet.Contains(p.MaterialCategory))
                .GroupBy(p => new { p.SourceWorkOrderNo, p.MaterialCategory })
                .Select(g => new { g.Key.SourceWorkOrderNo, g.Key.MaterialCategory, Weight = g.Sum(p => p.Weight) })
                .ToListAsync();
            purchaseWeights = purchaseData
                .ToDictionary(x => $"{x.SourceWorkOrderNo}|{x.MaterialCategory}", x => x.Weight, StringComparer.OrdinalIgnoreCase);
        }

        // 4. 工单执行读模型
        var execMap = await BuildExecutionMapAsync(allWorkOrderNos);

        // 5. 按（工单号+物料分类）分组聚合
        return planRows
            .GroupBy(x => new { x.WorkOrderId, x.CategoryName })
            .Select(g =>
            {
                var wo = woById.GetValueOrDefault(g.Key.WorkOrderId);
                var workOrderNo = wo?.WorkOrderNo ?? "";
                var purchaseW = purchaseWeights.GetValueOrDefault($"{workOrderNo}|{g.Key.CategoryName}", 0);
                var (execStage, execUrgency, execLock) = execMap.GetValueOrDefault(workOrderNo);
                return new PurchasePendingDto
                {
                    WorkOrderNo = workOrderNo,
                    MaterialCategory = g.Key.CategoryName,
                    PlantGrade = string.Join(",", g.Select(x => x.PlantGrade).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    Specification = string.Join(",", g.Select(x => x.Spec).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    PendingWeight = Math.Max(0, g.Sum(x => x.PlanWeight) - purchaseW),
                    Salesman = wo?.Salesman ?? "",
                    CustomerShortName = wo?.CustomerShortName,
                    SalesOrderNo = wo?.SalesOrderNo,
                    ExecutionScheduleStage = execStage,
                    ExecutionUrgencyLevel = execUrgency,
                    ExecutionRawMaterialLockRemark = execLock
                };
            })
            .Where(x => x.PendingWeight > 0 && !string.IsNullOrEmpty(x.WorkOrderNo))
            .OrderBy(x => x.WorkOrderNo)
            .ThenBy(x => x.MaterialCategory)
            .ToList();
    }

    /// <summary>
    /// 在购卡片点击联动筛选（2026-12-09）：返回与所选「供应商×紧急性」单元格同源的采购单号集合
    /// —— 状态已下单+部分到货、物料分类匹配、逐单在购量(采购重量+退货量-已到货量) &gt; 0 才计入。
    /// supplierName/urgencyKey 为 null = 不限该维度；urgencyKey 空串 = 未分级（无来源工单或工单无执行记录）。
    /// 与 <see cref="GetPurchaseInProgressAsync"/> 单元格口径逐单一致，故联动行集与格值对齐。
    /// </summary>
    private async Task<List<string>> GetInProgressOrderNosAsync(bool isFinished, string? supplierName, string? urgencyKey)
    {
        var categorySet = GetCategorySet(isFinished);
        var statuses = new[] { PurchaseOrderStatus.Open, PurchaseOrderStatus.Partial };

        var orders = await _context.PurchaseOrders.AsNoTracking()
            .Where(p => statuses.Contains(p.Status) && categorySet.Contains(p.MaterialCategory))
            .Select(p => new { p.OrderNo, p.SupplierName, p.Weight, p.ReceivedWeight, p.SourceWorkOrderNo })
            .ToListAsync();
        if (orders.Count == 0)
            return new List<string>();

        var filterSupplier = string.IsNullOrWhiteSpace(supplierName) ? null : supplierName.Trim();
        var returnSummary = await BuildReturnSummaryAsync(orders.Select(o => o.OrderNo).ToList());
        var sourceNos = orders.Select(o => o.SourceWorkOrderNo).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().Distinct().ToList();
        var execMap = await BuildExecutionMapAsync(sourceNos);

        var result = new List<string>();
        foreach (var o in orders)
        {
            var retW = returnSummary.GetValueOrDefault(o.OrderNo).Weight;
            var inProgress = o.Weight + retW - o.ReceivedWeight;
            if (inProgress <= 0)
                continue;

            var supplier = string.IsNullOrWhiteSpace(o.SupplierName) ? "未填写供应商" : o.SupplierName.Trim();
            if (filterSupplier != null && !string.Equals(supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
                continue;

            if (urgencyKey != null)
            {
                var key = "";
                if (!string.IsNullOrEmpty(o.SourceWorkOrderNo))
                {
                    var (_, urgency, _) = execMap.GetValueOrDefault(o.SourceWorkOrderNo!);
                    key = UrgencyLevelKeys.ToKey(urgency) ?? "";
                }
                if (!string.Equals(key, urgencyKey, StringComparison.Ordinal))
                    continue;
            }
            result.Add(o.OrderNo);
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// 在购实时数据（荒管/成品）：状态=已下单+部分到货的采购单，按（供应商×厂内钢种）二维聚合；
    /// 单元格值=采购重量+退货量-已到货量，急量=计划性 A+急/A急 的在购量；含合计行
    /// </summary>
    public async Task<PurchaseInProgressResultDto> GetPurchaseInProgressAsync(bool isFinished)
    {
        var result = new PurchaseInProgressResultDto();
        var categorySet = GetCategorySet(isFinished);
        var statuses = new[] { PurchaseOrderStatus.Open, PurchaseOrderStatus.Partial };

        // 1. 在购采购单（已下单+部分到货）
        var orders = await _context.PurchaseOrders.AsNoTracking()
            .Where(p => statuses.Contains(p.Status) && categorySet.Contains(p.MaterialCategory))
            .Select(p => new { p.OrderNo, p.SupplierName, p.PlantGrade, p.Weight, p.ReceivedWeight, p.SourceWorkOrderNo })
            .ToListAsync();
        if (orders.Count == 0)
            return result;

        // 2. 退货量（按采购单号）
        var returnSummary = await BuildReturnSummaryAsync(orders.Select(o => o.OrderNo).ToList());

        // 3. 急单（计划性 A+急/A急）与紧急性分档：按工单号关联读模型
        var sourceNos = orders.Select(o => o.SourceWorkOrderNo).Where(n => !string.IsNullOrEmpty(n)).Cast<string>().Distinct().ToList();
        var execMap = await BuildExecutionMapAsync(sourceNos);

        // 4. 按（供应商+厂内钢种）聚合：总量=采购重量+退货量-已到货量，急量=急单的总量；
        //    同时按（供应商+紧急性）聚合（采购订单页「供应商×紧急性」视图，空键=未分级）
        var cellMap = new Dictionary<string, Dictionary<string, (decimal Total, decimal Urgent)>>(StringComparer.OrdinalIgnoreCase);
        var totalMap = new Dictionary<string, (decimal Total, decimal Urgent)>(StringComparer.OrdinalIgnoreCase);
        var urgencyBySupplier = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.OrdinalIgnoreCase);
        var urgencyTotals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var hasUnclassified = false;
        foreach (var o in orders)
        {
            var supplier = string.IsNullOrWhiteSpace(o.SupplierName) ? "未填写供应商" : o.SupplierName.Trim();
            var grade = string.IsNullOrWhiteSpace(o.PlantGrade) ? "" : o.PlantGrade.Trim();
            var retW = returnSummary.GetValueOrDefault(o.OrderNo).Weight;
            var inProgress = o.Weight + retW - o.ReceivedWeight;
            if (inProgress <= 0)
                continue; // 已到完/超收，不计在购

            // 紧急性 Key（无来源工单 / 工单无执行记录 / 非法值 → 空 = 未分级）
            var urgencyKey = "";
            if (!string.IsNullOrEmpty(o.SourceWorkOrderNo))
            {
                var (_, urgency, _) = execMap.GetValueOrDefault(o.SourceWorkOrderNo!);
                urgencyKey = UrgencyLevelKeys.ToKey(urgency) ?? "";
            }
            var isUrgent = UrgencyLevelKeys.IsUrgent(urgencyKey);

            if (!cellMap.TryGetValue(supplier, out var supplierCells))
            {
                supplierCells = new Dictionary<string, (decimal, decimal)>(StringComparer.OrdinalIgnoreCase);
                cellMap[supplier] = supplierCells;
            }
            var (t, u) = supplierCells.GetValueOrDefault(grade);
            supplierCells[grade] = (t + inProgress, u + (isUrgent ? inProgress : 0));

            var (st, su) = totalMap.GetValueOrDefault(supplier);
            totalMap[supplier] = (st + inProgress, su + (isUrgent ? inProgress : 0));

            if (!urgencyBySupplier.TryGetValue(supplier, out var supplierUrgency))
            {
                supplierUrgency = new Dictionary<string, decimal>(StringComparer.Ordinal);
                urgencyBySupplier[supplier] = supplierUrgency;
            }
            supplierUrgency[urgencyKey] = supplierUrgency.GetValueOrDefault(urgencyKey) + inProgress;
            urgencyTotals[urgencyKey] = urgencyTotals.GetValueOrDefault(urgencyKey) + inProgress;
            if (urgencyKey.Length == 0) hasUnclassified = true;
        }

        // 5. 构建二维结果 + 合计行
        var steelGrades = cellMap.Values
            .SelectMany(d => d.Keys)
            .Where(g => !string.IsNullOrEmpty(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
        result.SteelGrades = steelGrades;

        // 紧急性列：固定六档；仅当存在未分级在购量时末尾追空空键（前端显示「未分级」）
        result.UrgencyLevels = UrgencyLevelKeys.All.ToList();
        if (hasUnclassified) result.UrgencyLevels.Add("");

        foreach (var kvp in cellMap.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var cells = new Dictionary<string, PurchaseInProgressCellDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in steelGrades)
            {
                var (t, u) = kvp.Value.GetValueOrDefault(g);
                cells[g] = new PurchaseInProgressCellDto { TotalWeight = t, UrgentWeight = u };
            }
            var (gt, gu) = totalMap.GetValueOrDefault(kvp.Key);
            var supplierUrgency = urgencyBySupplier.GetValueOrDefault(kvp.Key);
            result.Rows.Add(new PurchaseInProgressRowDto
            {
                SupplierName = kvp.Key,
                Cells = cells,
                Total = new PurchaseInProgressCellDto { TotalWeight = gt, UrgentWeight = gu },
                UrgencyCells = result.UrgencyLevels.ToDictionary(
                    k => k,
                    k => supplierUrgency?.GetValueOrDefault(k) ?? 0m,
                    StringComparer.Ordinal)
            });
        }

        // 合计行
        var grandTotal = new PurchaseInProgressCellDto
        {
            TotalWeight = result.Rows.Sum(r => r.Total.TotalWeight),
            UrgentWeight = result.Rows.Sum(r => r.Total.UrgentWeight)
        };
        var gradeTotals = steelGrades.ToDictionary(
            g => g,
            g => new PurchaseInProgressCellDto
            {
                TotalWeight = result.Rows.Sum(r => r.Cells.GetValueOrDefault(g)?.TotalWeight ?? 0),
                UrgentWeight = result.Rows.Sum(r => r.Cells.GetValueOrDefault(g)?.UrgentWeight ?? 0)
            },
            StringComparer.OrdinalIgnoreCase);
        result.Rows.Add(new PurchaseInProgressRowDto
        {
            SupplierName = "合计",
            Cells = gradeTotals,
            Total = grandTotal,
            UrgencyCells = result.UrgencyLevels.ToDictionary(
                k => k,
                k => urgencyTotals.GetValueOrDefault(k),
                StringComparer.Ordinal)
        });

        return result;
    }

    /// <summary>
    /// 在购二维表单元格下钻（荒管/成品）：一行 = 一个（工单号 × 物料分类），
    /// 在途量 = Σ 逐单 Math.Max(0, 采购重量 + 退货量 − 已到货量)（与单元格口径同源，故弹窗合计 ≡ 格值）；
    /// supplierName/plantGrade 任一为空 = 该维度不限；urgencyKey 为空 = 不限（空串 = 仅未分级）；空供应商以「未填写供应商」表达。
    /// </summary>
    public async Task<List<InProgressOrderDto>> GetInProgressOrdersAsync(bool isFinished, string? supplierName, string? plantGrade, string? urgencyKey = null)
    {
        var categorySet = GetCategorySet(isFinished);
        var statuses = new[] { PurchaseOrderStatus.Open, PurchaseOrderStatus.Partial };

        var orders = await _context.PurchaseOrders.AsNoTracking()
            .Where(p => statuses.Contains(p.Status) && categorySet.Contains(p.MaterialCategory))
            .Select(p => new { p.OrderNo, p.SupplierName, p.PlantGrade, p.Specification, p.MaterialCategory, p.Weight, p.ReceivedWeight, p.SourceWorkOrderNo })
            .ToListAsync();
        if (orders.Count == 0)
            return new List<InProgressOrderDto>();

        var filterSupplier = string.IsNullOrWhiteSpace(supplierName) ? null : supplierName.Trim();
        var filterGrade = string.IsNullOrWhiteSpace(plantGrade) ? null : plantGrade.Trim();

        var returnSummary = await BuildReturnSummaryAsync(orders.Select(o => o.OrderNo).ToList());

        // 逐单在购量 > 0 才计（与单元格一致）
        var rows = new List<(string WorkOrderNo, MaterialForm Category, string PlantGrade, string Spec, decimal InProgress)>();
        foreach (var o in orders)
        {
            var supplier = string.IsNullOrWhiteSpace(o.SupplierName) ? "未填写供应商" : o.SupplierName.Trim();
            var grade = string.IsNullOrWhiteSpace(o.PlantGrade) ? "" : o.PlantGrade.Trim();
            if (filterSupplier != null && !string.Equals(supplier, filterSupplier, StringComparison.OrdinalIgnoreCase))
                continue;
            if (filterGrade != null && !string.Equals(grade, filterGrade, StringComparison.OrdinalIgnoreCase))
                continue;

            var retW = returnSummary.GetValueOrDefault(o.OrderNo).Weight;
            var inProgress = o.Weight + retW - o.ReceivedWeight;
            if (inProgress <= 0)
                continue;

            rows.Add((o.SourceWorkOrderNo ?? "", o.MaterialCategory, grade, o.Specification ?? "", inProgress));
        }
        if (rows.Count == 0)
            return new List<InProgressOrderDto>();

        // 工单冗余（业务员/最终客户）+ 执行读模型（工单关注/原锁执行/工单计划性）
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
        var execMap = await BuildExecutionMapAsync(workOrderNos);

        // 工单紧急性过滤（null = 不限；"" = 仅未分级；其余按 Key 精确匹配）
        if (urgencyKey != null)
        {
            var effectiveKey = urgencyKey;
            rows = rows.Where(r =>
            {
                var key = "";
                if (!string.IsNullOrEmpty(r.WorkOrderNo))
                {
                    var (_, urg, _) = execMap.GetValueOrDefault(r.WorkOrderNo);
                    key = UrgencyLevelKeys.ToKey(urg) ?? "";
                }
                return string.Equals(key, effectiveKey, StringComparison.Ordinal);
            }).ToList();
            if (rows.Count == 0)
                return new List<InProgressOrderDto>();
        }

        return rows
            .GroupBy(r => new { r.WorkOrderNo, r.Category })
            .Select(g =>
            {
                var wo = woMap.GetValueOrDefault(g.Key.WorkOrderNo);
                var (execStage, execUrgency, execLock) = execMap.GetValueOrDefault(g.Key.WorkOrderNo);
                return new InProgressOrderDto
                {
                    WorkOrderNo = string.IsNullOrEmpty(g.Key.WorkOrderNo) ? "-" : g.Key.WorkOrderNo,
                    Salesman = wo.Salesman ?? "",
                    CustomerShortName = wo.CustomerShortName,
                    SalesOrderNo = wo.SalesOrderNo,
                    MaterialCategory = g.Key.Category,
                    PlantGrade = string.Join(",", g.Select(x => x.PlantGrade).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    Specification = string.Join(",", g.Select(x => x.Spec).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)),
                    InTransitWeight = g.Sum(x => x.InProgress),
                    ExecutionScheduleStage = execStage,
                    ExecutionUrgencyLevel = execUrgency,
                    ExecutionRawMaterialLockRemark = execLock
                };
            })
            .OrderBy(x => x.WorkOrderNo)
            .ThenBy(x => x.MaterialCategory)
            .ToList();
    }

    /// <summary>
    /// 月度采购数据（荒管/成品）：按下单日期分月（本年1月~12月），按供应商聚合；
    /// 单元格格式「购X/回Y」，购=该月下单采购重量，回=已到货量-退货量；合计列=12月购/回各自求和；
    /// 现在购=状态已下单+部分到货的 采购重量+退货量-已到货量（不分厂内钢种）；含合计行
    /// </summary>
    public async Task<PurchaseMonthlyResultDto> GetPurchaseMonthlyAsync(bool isFinished)
    {
        var result = new PurchaseMonthlyResultDto();
        var categorySet = GetCategorySet(isFinished);
        var year = DateTime.Today.Year;
        var labels = Enumerable.Range(1, 12).Select(m => $"{year}-{m:00}").ToList();
        result.MonthLabels = labels;

        // 1. 本年采购单（所有状态，含已完成）
        var orders = await _context.PurchaseOrders.AsNoTracking()
            .Where(p => p.OrderDate.Year == year && categorySet.Contains(p.MaterialCategory))
            .Select(p => new { p.OrderNo, p.SupplierName, p.OrderDate, p.Weight, p.ReceivedWeight, p.Status })
            .ToListAsync();
        if (orders.Count == 0)
        {
            // 无本年订单时仅保留全 0 合计行，前端仍可渲染表结构
            result.Rows = new List<PurchaseMonthlyRowDto>
            {
                new() { SupplierName = "合计", Months = labels.Select(_ => new PurchaseMonthlyValueDto()).ToList() }
            };
            return result;
        }

        // 2. 退货量（按采购单号）
        var returnSummary = await BuildReturnSummaryAsync(orders.Select(o => o.OrderNo).ToList());

        // 3. 按供应商聚合（12月购/回 + 合计 + 现在购）
        var rowMap = new Dictionary<string, PurchaseMonthlyRowDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in orders)
        {
            var supplier = string.IsNullOrWhiteSpace(o.SupplierName) ? "未填写供应商" : o.SupplierName.Trim();
            if (!rowMap.TryGetValue(supplier, out var row))
            {
                row = new PurchaseMonthlyRowDto
                {
                    SupplierName = supplier,
                    Months = labels.Select(_ => new PurchaseMonthlyValueDto()).ToList()
                };
                rowMap[supplier] = row;
            }

            var monthIdx = o.OrderDate.Month - 1;
            var retW = returnSummary.GetValueOrDefault(o.OrderNo).Weight;
            var buy = o.Weight;
            var ret = Math.Max(0, o.ReceivedWeight - retW);
            row.Months[monthIdx].BuyWeight += buy;
            row.Months[monthIdx].ReturnWeight += ret;
            row.Total.BuyWeight += buy;
            row.Total.ReturnWeight += ret;

            if (o.Status is PurchaseOrderStatus.Open or PurchaseOrderStatus.Partial)
            {
                var inProgress = o.Weight + retW - o.ReceivedWeight;
                if (inProgress > 0)
                    row.NowInProgress += inProgress;
            }
        }

        result.Rows = rowMap.Values.OrderBy(x => x.SupplierName, StringComparer.OrdinalIgnoreCase).ToList();

        // 4. 合计行
        var totalRow = new PurchaseMonthlyRowDto
        {
            SupplierName = "合计",
            Months = labels.Select(_ => new PurchaseMonthlyValueDto()).ToList()
        };
        foreach (var r in result.Rows)
        {
            for (var i = 0; i < labels.Count; i++)
            {
                totalRow.Months[i].BuyWeight += r.Months[i].BuyWeight;
                totalRow.Months[i].ReturnWeight += r.Months[i].ReturnWeight;
            }
            totalRow.Total.BuyWeight += r.Total.BuyWeight;
            totalRow.Total.ReturnWeight += r.Total.ReturnWeight;
            totalRow.NowInProgress += r.NowInProgress;
        }
        result.Rows.Add(totalRow);

        return result;
    }

    public async Task<List<OrderMismatchInfo>> GetMismatchedPurchaseOrdersAsync()
    {
        // 1. 有来源工单号的采购单
        var purchaseOrders = await _context.PurchaseOrders
            .AsNoTracking()
            .Where(p => p.SourceWorkOrderNo != null && p.SourceWorkOrderNo != "")
            .Select(p => new { p.OrderNo, p.SourceWorkOrderNo, p.MaterialCategory })
            .ToListAsync();

        if (purchaseOrders.Count == 0)
            return new List<OrderMismatchInfo>();

        // 2. 来源工单是否存在
        var workOrderNos = purchaseOrders.Select(p => p.SourceWorkOrderNo!.Trim()).Distinct().ToList();
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => workOrderNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.Id, w.WorkOrderNo })
            .ToListAsync();
        var woIdByNo = workOrders.ToDictionary(w => w.WorkOrderNo, w => w.Id, StringComparer.OrdinalIgnoreCase);
        var woIds = workOrders.Select(w => w.Id).ToList();

        // 3. 各类采购用料计划的工单集（按物料类型区分：荒管/半成品 → 荒管采购计划；成品/订单成品 → 成品采购计划）
        var semiWoIds = woIds.Count == 0
            ? new HashSet<int>()
            : (await _context.PurchaseSemiPlans.AsNoTracking()
                .Where(p => woIds.Contains(p.WorkOrderId) && p.RequiredWeight > 0)
                .Select(p => p.WorkOrderId).Distinct().ToListAsync()).ToHashSet();
        var finishWoIds = woIds.Count == 0
            ? new HashSet<int>()
            : (await _context.PurchaseFinishedPlans.AsNoTracking()
                .Where(p => woIds.Contains(p.WorkOrderId) && p.RequiredWeight > 0)
                .Select(p => p.WorkOrderId).Distinct().ToListAsync()).ToHashSet();

        // 4. 逐单判定（衔接点必须涉及物料类型）
        var mismatches = new List<OrderMismatchInfo>();
        foreach (var po in purchaseOrders)
        {
            var woNo = po.SourceWorkOrderNo!.Trim();
            var issues = new List<string>();

            if (!woIdByNo.TryGetValue(woNo, out var woId))
            {
                issues.Add($"采购单号「{po.OrderNo}」的来源工单号「{woNo}」在工单管理中不存在，需修改！");
            }
            else
            {
                var hasSemiPlan = semiWoIds.Contains(woId);
                var hasFinishPlan = finishWoIds.Contains(woId);
                var cat = po.MaterialCategory;

                if (!hasSemiPlan && !hasFinishPlan)
                {
                    issues.Add($"采购单号「{po.OrderNo}」的来源工单号「{woNo}」已不关联采购用料计划，需修改！");
                }
                else if ((cat is MaterialForm.RoughTube or MaterialForm.SemiFinished) && !hasSemiPlan)
                {
                    issues.Add($"采购单号「{po.OrderNo}」的物料类别为「{GetMaterialFormText(cat)}」，"
                        + $"但来源工单「{woNo}」的用料计划中只有成品采购计划、没有荒管采购计划，物料类别需修改！");
                }
                else if (cat == MaterialForm.Finished && !hasFinishPlan)
                {
                    issues.Add($"采购单号「{po.OrderNo}」的物料类别为「{GetMaterialFormText(cat)}」，"
                        + $"但来源工单「{woNo}」的用料计划中只有荒管采购计划、没有成品采购计划，物料类别需修改！");
                }
            }

            if (issues.Count == 0) continue;

            mismatches.Add(new OrderMismatchInfo
            {
                OrderNo = po.OrderNo,
                MismatchedWorkOrderNos = new List<string> { woNo },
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
        var workOrder = await _context.WorkOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.WorkOrderNo == workOrderNo);
        if (workOrder == null) return null;

        var category = EnumHelper.TryParse<MaterialForm>(materialCategory);

        // 原料采购（荒管/半成品）
        if (category is MaterialForm.RoughTube or MaterialForm.SemiFinished)
        {
            var semiPlan = await _context.PurchaseSemiPlans
                .AsNoTracking()
                .Where(p => p.WorkOrderId == workOrder.Id && p.RequiredWeight > 0)
                .FirstOrDefaultAsync();
            if (semiPlan == null) return null;

            return new PlanDetailDto
            {
                WorkOrderNo = workOrderNo,
                MaterialCategory = category,
                PlantGrade = semiPlan.PlantGrade,
                Specification = semiPlan.RawMaterialSpec,
                UnitWeight = semiPlan.RequiredUnitWeight,
                Quantity = semiPlan.RequiredPieces,
                Weight = semiPlan.RequiredWeight,
                Remark = semiPlan.Remark,
                RequiredDate = semiPlan.RequiredDate,
                InputMultiple = semiPlan.InputMultiple,
                YieldRate = semiPlan.YieldRate
            };
        }

        // 成品采购
        if (category == MaterialForm.Finished)
        {
            var finishedPlan = await _context.PurchaseFinishedPlans
                .AsNoTracking()
                .Where(p => p.WorkOrderId == workOrder.Id && p.RequiredWeight > 0)
                .FirstOrDefaultAsync();
            if (finishedPlan == null) return null;

            return new PlanDetailDto
            {
                WorkOrderNo = workOrderNo,
                MaterialCategory = category,
                PlantGrade = finishedPlan.PlantGrade,
                Specification = finishedPlan.Specification,
                Quantity = finishedPlan.RequiredPiece,
                Weight = finishedPlan.RequiredWeight,
                Remark = finishedPlan.Remark,
                RequiredDate = finishedPlan.RequiredDate,
                InputMultiple = finishedPlan.InputMultiple
            };
        }

        // 圆棒穿孔
        var piercingPlan = await _context.RoundBarPiercingPlans
            .AsNoTracking()
            .Where(p => p.WorkOrderId == workOrder.Id && p.RequiredWeight > 0)
            .FirstOrDefaultAsync();
        if (piercingPlan == null) return null;

        return new PlanDetailDto
        {
            WorkOrderNo = workOrderNo,
            MaterialCategory = MaterialForm.RoughTube, // 圆棒穿孔实际消耗的是荒管
            PlantGrade = piercingPlan.PlantGrade,
            Specification = piercingPlan.PiercingSpec,
            UnitWeight = piercingPlan.RequiredUnitWeight,
            Quantity = piercingPlan.RequiredPieces,
            Weight = piercingPlan.RequiredWeight,
            Remark = piercingPlan.Remark,
            RequiredDate = piercingPlan.RequiredDate,
            InputMultiple = piercingPlan.InputMultiple,
            YieldRate = piercingPlan.YieldRate
        };
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.PurchaseOrderFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var query = from p in _context.PurchaseOrders.AsNoTracking()
                        join w in _context.WorkOrders.AsNoTracking() on p.SourceWorkOrderNo equals w.WorkOrderNo into wj
                        from w in wj.DefaultIfEmpty()
                        join e in _context.WorkOrderExecutionSummaries.AsNoTracking() on p.SourceWorkOrderNo equals e.WorkOrderNo into ej
                        from e in ej.DefaultIfEmpty()
                        select new
                        {
                            p.OrderNo,
                            p.OrderDate,
                            p.RequiredDate,
                            p.LastArrivalDate,
                            p.MaterialCategory,
                            p.PlantGrade,
                            p.Specification,
                            p.SourceWorkOrderNo,
                            p.SupplierName,
                            WoSalesOrderNo = w.SalesOrderNo,
                            WoSignDate = (DateTime?)w.SignDate,
                            WoSalesman = w.Salesman,
                            CustomerShortName = w.CustomerShortName,
                            WoDeliveryDate = (DateTime?)w.DeliveryDate,
                            WoPlantGrade = w.PlantGrade,
                            WoStandardGrade = w.StandardGrade,
                            WoSpecification = w.Specification,
                            WoDeliveryStateAppendix = w.DeliveryStateAppendix,
                            ExecutionUrgencyLevel = e != null ? e.UrgencyLevel : null,
                            ExecutionRawMaterialLockRemark = e != null ? e.RawMaterialLockRemark : null,
                            ExecutionTheoreticalCutoffDate = e != null ? (DateTime?)e.TheoreticalCutoffDate : null,
                            p.Remark,
                            p.CreatedBy,
                            p.CreatedTime,
                            p.UpdatedBy,
                            p.UpdatedTime
                        };

            var all = await query.ToListAsync();

            var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
            var sgWorkOrders = new Dictionary<string, StandardGradeResolver.WorkOrderGradeSnapshot>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in all)
            {
                if (string.IsNullOrWhiteSpace(x.SourceWorkOrderNo)) continue;
                var woKey = x.SourceWorkOrderNo.Trim();
                if (!sgWorkOrders.ContainsKey(woKey))
                    sgWorkOrders[woKey] = new StandardGradeResolver.WorkOrderGradeSnapshot(x.WoPlantGrade, x.WoStandardGrade);
            }
            var standardGrades = all
                .Select(x => StandardGradeResolver.ResolveForPurchase(x.PlantGrade, x.SourceWorkOrderNo, sgWorkOrders, sgLookup))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["OrderNo"] = all.Select(x => x.OrderNo).Distinct().OrderBy(x => x).ToList(),
                ["SourceWorkOrderNo"] = all.Where(x => x.SourceWorkOrderNo != null).Select(x => x.SourceWorkOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["OrderDate"] = all.Select(x => x.OrderDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["RequiredDate"] = all.Select(x => x.RequiredDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["LastArrivalDate"] = all.Where(x => x.LastArrivalDate != null)
                    .Select(x => x.LastArrivalDate!.Value.ToString("yyyy-MM-dd"))
                    .Distinct().OrderBy(x => x).ToList(),
                ["MaterialCategory"] = all.Select(x => x.MaterialCategory.ToString()).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = standardGrades,
                ["PlantGrade"] = all.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = all.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["SupplierName"] = all.Where(x => x.SupplierName != null).Select(x => x.SupplierName!).Distinct().OrderBy(x => x).ToList(),
                ["WoSalesOrderNo"] = all.Where(x => x.WoSalesOrderNo != null).Select(x => x.WoSalesOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["WoSignDate"] = all.Where(x => x.WoSignDate != null).Select(x => x.WoSignDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["WoSalesman"] = all.Where(x => x.WoSalesman != null).Select(x => x.WoSalesman!).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = all.Where(x => x.CustomerShortName != null).Select(x => x.CustomerShortName!).Distinct().OrderBy(x => x).ToList(),
                ["WoDeliveryDate"] = all.Where(x => x.WoDeliveryDate != null).Select(x => x.WoDeliveryDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["WoPlantGrade"] = all.Where(x => x.WoPlantGrade != null).Select(x => x.WoPlantGrade!).Distinct().OrderBy(x => x).ToList(),
                ["WoSpecification"] = all.Where(x => x.WoSpecification != null).Select(x => x.WoSpecification!).Distinct().OrderBy(x => x).ToList(),
                ["WoDeliveryStateAppendix"] = all.Where(x => x.WoDeliveryStateAppendix != null).Select(x => x.WoDeliveryStateAppendix!).Distinct().OrderBy(x => x).ToList(),
                // 空值（无工单号/读模型无记录）以哨兵 "__EXCEL_FILTER_NULL__" 输出，供筛选下拉「空值」选项体现
                ["ExecutionUrgencyLevel"] = all
                    .Select(x => x.ExecutionUrgencyLevel ?? FilterNull)
                    .Distinct()
                    .OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x)
                    .ToList(),
                ["ExecutionRawMaterialLockRemark"] = all
                    .Select(x => x.ExecutionRawMaterialLockRemark ?? FilterNull)
                    .Distinct()
                    .OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x)
                    .ToList(),
                ["ExecutionTheoreticalCutoffDate"] = all
                    .Select(x => x.ExecutionTheoreticalCutoffDate != null ? x.ExecutionTheoreticalCutoffDate.Value.ToString("yyyy-MM-dd") : FilterNull)
                    .Distinct()
                    .OrderBy(x => x == FilterNull ? 0 : 1).ThenBy(x => x)
                    .ToList(),
                ["Remark"] = all.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedBy"] = all.Where(x => x.CreatedBy != null).Select(x => x.CreatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["CreatedTime"] = all.Select(x => x.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedBy"] = all.Where(x => x.UpdatedBy != null).Select(x => x.UpdatedBy!).Distinct().OrderBy(x => x).ToList(),
                ["UpdatedTime"] = all.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
            };

        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintOrderAsync(int id, List<PrintColumnDef>? columns = null)
    {
        var dto = await GetByIdAsync(id);
        return PrintOrderCore("采购订单", new List<Dictionary<string, object>> { ToPrintDict(dto) }, columns);
    }

    public async Task<byte[]> PrintOrderBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        var orders = await GetByIdsAsync(ids);
        return PrintOrderCore("采购订单", orders.Select(ToPrintDict).ToList(), columns);
    }

    /// <summary>采购订单打印统一出口：渲染前校验「前端请求打印列 ⊆ ToPrintDict 已注册列」，缺列即抛业务异常提示补齐，
    /// 防止手写白名单加列漏同步时打印格子静默空白（2026-09-09 PricingUnit/UnitPrice/TotalAmount 曾漏 → 此护栏防复发）。</summary>
    private static byte[] PrintOrderCore(string title, List<Dictionary<string, object>> rows, List<PrintColumnDef>? columns)
    {
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影(ToPrintDict)中注册，请同步补 key，否则打印该列将空白");
        }
        return TablePrintHelper.GeneratePdf(title, rows, columns ?? []);
    }

    public async Task<List<PurchaseOrderDto>> GetByIdsAsync(int[] ids)
    {
        var items = await (from p in _context.PurchaseOrders.AsNoTracking()
                           join w in _context.WorkOrders.AsNoTracking() on p.SourceWorkOrderNo equals w.WorkOrderNo into wj
                           from w in wj.DefaultIfEmpty()
                           join e in _context.WorkOrderExecutionSummaries.AsNoTracking() on p.SourceWorkOrderNo equals e.WorkOrderNo into ej
                           from e in ej.DefaultIfEmpty()
                           where ids.Contains(p.Id)
                           select new { p, w, e, MaterialCategory = p.MaterialCategory }).ToListAsync();

        var dtos = items.Select(x => new PurchaseOrderDto
        {
            Id = x.p.Id,
            OrderNo = x.p.OrderNo,
            SupplierId = x.p.SupplierId,
            SupplierName = x.p.SupplierName ?? "",
            OrderDate = x.p.OrderDate,
            Status = x.p.Status,
            IsForceCompleted = x.p.IsForceCompleted,
            MaterialCategory = x.MaterialCategory,
            PlantGrade = x.p.PlantGrade,
            Specification = x.p.Specification,
            UnitWeight = x.p.UnitWeight,
            Quantity = x.p.Quantity,
            Weight = x.p.Weight,
            RequiredDate = x.p.RequiredDate,
            PricingUnit = x.p.PricingUnit,
            UnitPrice = x.p.UnitPrice,
            TotalAmount = x.p.TotalAmount,
            LastArrivalDate = x.p.LastArrivalDate,
            ReceivedQuantity = x.p.ReceivedQuantity,
            ReceivedWeight = x.p.ReceivedWeight,
            SourceWorkOrderNo = x.p.SourceWorkOrderNo,
            InputMultiple = x.p.InputMultiple,
            YieldRate = x.p.YieldRate,
            Remark = x.p.Remark,
            CreatedBy = x.p.CreatedBy,
            CreatedTime = x.p.CreatedTime,
            UpdatedBy = x.p.UpdatedBy,
            UpdatedTime = x.p.UpdatedTime,
            WoSalesOrderNo = x.w?.SalesOrderNo,
            WoSignDate = x.w != null ? (DateTime?)x.w.SignDate : null,
            WoSalesman = x.w?.Salesman,
            CustomerShortName = x.w?.CustomerShortName,
            WoDeliveryDate = x.w != null ? (DateTime?)x.w.DeliveryDate : null,
            WoDelayPenalty = x.w != null && x.w.DelayPenalty,
            WoSettlementMethod = x.w != null ? (SettlementMethod?)x.w.SettlementMethod : null,
            WoPlantGrade = x.w?.PlantGrade,
            WoSpecification = x.w?.Specification,
            WoLengthStatus = x.w != null ? (LengthStatus?)x.w.LengthStatus : null,
            WoMaxLength = x.w?.MaxLength,
            WoTotalQuantity = x.w != null ? (int?)x.w.TotalQuantity : null,
            WoTotalWeight = x.w != null ? (decimal?)x.w.TotalWeight : null,
            WoDeliveryState = x.w != null ? (DeliveryState?)x.w.DeliveryState : null,
            WoDeliveryStateAppendix = x.w != null ? x.w.DeliveryStateAppendix : null,
            WoTotalItemCount = x.w != null ? (int?)x.w.TotalItemCount : null,
            ExecutionScheduleStage = x.e != null ? (int?)x.e.ScheduleStage : null,
            ExecutionUrgencyLevel = x.e != null ? x.e.UrgencyLevel : null,
            ExecutionRawMaterialLockRemark = x.e != null ? x.e.RawMaterialLockRemark : null,
            ExecutionTheoreticalCutoffDate = x.e != null ? (DateTime?)x.e.TheoreticalCutoffDate : null,
        }).ToList();

        // 退货量（内存补充）
        var returnMap = await BuildReturnSummaryAsync(dtos.Select(d => d.OrderNo).ToList());
        foreach (var d in dtos)
        {
            var (rq, rw) = returnMap[d.OrderNo];
            d.ReturnQuantity = rq;
            d.ReturnWeight = rw;
        }

        // 标准牌号（只读计算字段）
        var sgLookup = await StandardGradeResolver.LoadPlantGradeLookupAsync(_context);
        var sgWorkOrders = new Dictionary<string, StandardGradeResolver.WorkOrderGradeSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in items)
        {
            if (x.w == null || string.IsNullOrWhiteSpace(x.w.WorkOrderNo)) continue;
            var woKey = x.w.WorkOrderNo.Trim();
            if (!sgWorkOrders.ContainsKey(woKey))
                sgWorkOrders[woKey] = new StandardGradeResolver.WorkOrderGradeSnapshot(x.w.PlantGrade, x.w.StandardGrade);
        }
        foreach (var d in dtos)
            d.StandardGrade = StandardGradeResolver.ResolveForPurchase(d.PlantGrade, d.SourceWorkOrderNo, sgWorkOrders, sgLookup);
        return dtos;
    }

    private static Dictionary<string, object> ToPrintDict(PurchaseOrderDto dto) => new()
    {
        ["OrderNo"] = dto.OrderNo,
        ["OrderDate"] = dto.OrderDate,
        ["SourceWorkOrderNo"] = (object?)dto.SourceWorkOrderNo ?? "",
        ["MaterialCategory"] = EnumHelper.GetDisplayName(dto.MaterialCategory),
        ["StandardGrade"] = (object?)dto.StandardGrade ?? "",
        ["PlantGrade"] = dto.PlantGrade,
        ["Specification"] = dto.Specification,
        ["UnitWeight"] = (object?)dto.UnitWeight ?? "",
        ["Quantity"] = (object?)dto.Quantity ?? "",
        ["InputMultiple"] = (object?)dto.InputMultiple ?? "",
        ["YieldRate"] = (object?)dto.YieldRate ?? "",
        ["MaterialPlanRate"] = (object?)dto.MaterialPlanRate ?? "",
        ["Weight"] = dto.Weight,
        // 计价（与前端 RenderCell 口径一致：计价单位中文、单价/总价 G29 去零）
        ["PricingUnit"] = dto.PricingUnit.HasValue ? EnumHelper.GetDisplayName(dto.PricingUnit.Value) : "-",
        ["UnitPrice"] = dto.UnitPrice?.ToString("G29") ?? "-",
        ["TotalAmount"] = dto.TotalAmount?.ToString("G29") ?? "-",
        ["RequiredDate"] = dto.RequiredDate,
        ["SupplierName"] = dto.SupplierName,
        ["Status"] = dto.Status,
        ["ArrivalDate"] = dto.LastArrivalDate?.ToString("yyyy-MM-dd") ?? "",
        ["Received"] = dto.ReceivedQuantity == 0 && dto.ReceivedWeight == 0m
            ? "-"
            : $"{dto.ReceivedQuantity}支/{dto.ReceivedWeight:G29}kg",
        ["Returned"] = dto.ReturnQuantity == 0 && dto.ReturnWeight == 0m
            ? "-"
            : $"{dto.ReturnQuantity}支/{dto.ReturnWeight:G29}kg",
        ["IsForceCompleted"] = dto.IsForceCompleted ? "是" : "-",
        ["Remark"] = (object?)dto.Remark ?? "",
        // 工单信息字段
        ["WoSalesOrderNo"] = (object?)dto.WoSalesOrderNo ?? "",
        ["WoSignDate"] = (object?)dto.WoSignDate ?? "",
        ["WoSalesman"] = (object?)dto.WoSalesman ?? "",
        ["CustomerShortName"] = (object?)dto.CustomerShortName ?? "",
        ["WoDeliveryDate"] = (object?)dto.WoDeliveryDate ?? "",
        ["WoDelayPenalty"] = dto.WoDelayPenalty,
        ["WoSettlementMethod"] = (object?)dto.WoSettlementMethod ?? "",
        ["WoPlantGrade"] = (object?)dto.WoPlantGrade ?? "",
        ["WoSpecification"] = (object?)dto.WoSpecification ?? "",
        ["WoLengthStatus"] = (object?)dto.WoLengthStatus ?? "",
        ["WoMaxLength"] = (object?)dto.WoMaxLength ?? "",
        ["WoTotalQuantity"] = (object?)dto.WoTotalQuantity ?? "",
        ["WoTotalWeight"] = (object?)dto.WoTotalWeight ?? "",
        ["WoDeliveryState"] = (object?)dto.WoDeliveryState ?? "",
        ["WoDeliveryStateAppendix"] = (object?)dto.WoDeliveryStateAppendix ?? "",
        ["WoTotalItemCount"] = (object?)dto.WoTotalItemCount ?? "",
        // 工单实时关注组（与前端 RenderCell 口径一致）
        ["ExecutionScheduleStage"] = dto.ExecutionScheduleStage.HasValue ? IntStatusDisplayHelper.GetScheduleStageText(dto.ExecutionScheduleStage.Value) : "-",
        ["ExecutionUrgencyLevel"] = string.IsNullOrEmpty(dto.ExecutionUrgencyLevel) ? "-" : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, dto.ExecutionUrgencyLevel) ?? "-"),
        ["ExecutionRawMaterialLockRemark"] = string.IsNullOrEmpty(dto.ExecutionRawMaterialLockRemark) ? "-" : (DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, dto.ExecutionRawMaterialLockRemark) ?? "-"),
        ["ExecutionTheoreticalCutoffDate"] = dto.ExecutionTheoreticalCutoffDate?.ToString("yyyy-MM-dd") ?? "-",
        // 审计信息（与前端 RenderCell 口径一致）
        ["CreatedBy"] = string.IsNullOrEmpty(dto.CreatedBy) ? "-" : dto.CreatedBy,
        ["CreatedTime"] = dto.CreatedTime == default ? "-" : dto.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        ["UpdatedBy"] = string.IsNullOrEmpty(dto.UpdatedBy) ? "-" : dto.UpdatedBy,
        ["UpdatedTime"] = dto.UpdatedTime == default ? "-" : dto.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
    };

    /// <summary>
    /// 判断执行量是否达到完成阈值：
    /// total >= planWeight * purchaseCompleteRatio（完成率≥阈值）
    /// 且 total >= planWeight - purchaseCompleteDeviation（绝对偏差≤阈值kg）
    /// </summary>
    internal static bool IsThresholdMet(decimal total, decimal planWeight, decimal purchaseCompleteRatio, decimal purchaseCompleteDeviation)
        => PurchaseOrderStatusHelper.IsThresholdMet(total, planWeight, purchaseCompleteRatio, purchaseCompleteDeviation);
}
