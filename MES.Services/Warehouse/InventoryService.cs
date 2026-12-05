using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Linq.Expressions;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Warehouse;
using MES.Services.Helpers;
using MES.Services.Printing;
using MES.Core.Helpers;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;

namespace MES.Services.Warehouse;

public class InventoryService : IInventoryService
{
    private readonly AppDbContext _context;
    private readonly IInventoryBatchWriteService _batchWriteService;
    private readonly IOutboundWriteService _outboundWriteService;
    private readonly IInventorySyncService _syncService;
    private readonly ILogger<InventoryService> _logger;
    private readonly IMemoryCache _cache;
    private readonly IPendingDeliveryQueryService _pendingDeliveryQueryService;

    // ========== DTO 映射辅助 ==========

    private static InventoryBatchDto ToDto(
        InventoryBatch b,
        IReadOnlyDictionary<string, (DeliveryState State, string? Appendix, string? StandardGrade, string? SalesOrderNo, string? OrderItemIds)>? workOrderStates = null,
        IReadOnlyDictionary<string, string?>? sourceWorkOrderMap = null,
        IReadOnlyDictionary<string, string?>? productionBatchWorkOrderMap = null)
    {
        var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus);

        DeliveryState? woState = null;
        string? woAppendix = null;
        string? standardGrade = null;
        string? salesOrderNo = null;
        string? orderItemIds = null;
        if (workOrderStates != null && !string.IsNullOrWhiteSpace(b.WorkOrderNo)
            && workOrderStates.TryGetValue(b.WorkOrderNo!, out var wo))
        {
            woState = wo.State;
            woAppendix = wo.Appendix;
            standardGrade = wo.StandardGrade;
            salesOrderNo = wo.SalesOrderNo;
            orderItemIds = wo.OrderItemIds;
        }

        return new InventoryBatchDto
        {
            Id = b.Id,
            InventoryBatchNo = b.InventoryBatchNo,
            WarehouseId = b.WarehouseId,
            MaterialForm = b.MaterialForm,
            QualityStatus = b.QualityStatus,
            OrderMatch = OrderMatchHelper.Resolve(
                b.MaterialForm, b.WorkOrderNo, manufacturingStatus, b.ManufacturingStatusAppendix, woState, woAppendix),
            PlantGrade = b.PlantGrade,
            StandardGrade = standardGrade,
            Specification = b.Specification,
            InboundSource = b.InboundSource ?? string.Empty,
            SourceName = b.SourceName,
            SourceRemark = b.SourceRemark,
            ProductionType = b.ProductionType,
            InboundDate = b.InboundDate,
            HeatNo = b.HeatNo,
            ProductionBatchNo = b.ProductionBatchNo,
            AdditionalBatchEntries = b.AdditionalBatchEntries,
            PackagingNo = b.PackagingNo,
            LengthStatus = EnumHelper.TryParse<LengthStatus>(b.LengthStatus),
            MinLength = b.MinLength,
            MaxLength = b.MaxLength,
            CutLengthMatchType = EnumHelper.TryParse<CutLengthMatchType>(b.CutLengthMatchType),
            InitialQuantity = b.InitialQuantity,
            InitialWeight = b.InitialWeight,
            UnitWeight = b.UnitWeight,
            Meters = b.Meters,
            RemainingMeters = b.RemainingMeters,
            RemainingQuantity = b.RemainingQuantity,
            RemainingWeight = b.RemainingWeight,
            ActualSpecification = b.ActualSpecification,
            ManufacturingStatus = manufacturingStatus,
            ManufacturingStatusAppendix = b.ManufacturingStatusAppendix,
            LocationArea = b.LocationArea,
            LocationRack = b.LocationRack,
            Remark = b.Remark,
            WorkOrderNo = b.WorkOrderNo,
            SalesOrderNo = salesOrderNo,
            OrderItemIds = orderItemIds,
            SourceOrderNo = b.SourceOrderNo,
            SourceOrderSequence = b.SourceOrderSequence,
            SourceWorkOrderNo = ResolveSourceWorkOrderNo(b, sourceWorkOrderMap, productionBatchWorkOrderMap),
            CreatedBy = b.CreatedBy,
            CreatedTime = b.CreatedTime,
            UpdatedBy = b.UpdatedBy,
            UpdatedTime = b.UpdatedTime
        };
    }

    /// <summary>
    /// 按工单号批量加载工单交货状态（OrderMatch 推导用）。
    /// ⚠️ SQL Server 大小写不敏感，字典必须用 OrdinalIgnoreCase；大 IN 查询按 1000 分片防参数上限。
    /// </summary>
    private async Task<Dictionary<string, (DeliveryState State, string? Appendix, string? StandardGrade, string? SalesOrderNo, string? OrderItemIds)>> LoadWorkOrderDeliveryStateMapAsync(
        IEnumerable<string?> workOrderNos)
    {
        var keys = workOrderNos
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var map = new Dictionary<string, (DeliveryState State, string? Appendix, string? StandardGrade, string? SalesOrderNo, string? OrderItemIds)>(StringComparer.OrdinalIgnoreCase);
        if (keys.Count == 0) return map;

        const int chunkSize = 1000;
        for (var i = 0; i < keys.Count; i += chunkSize)
        {
            var chunk = keys.Skip(i).Take(chunkSize).ToList();
            var rows = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => chunk.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.DeliveryState, w.DeliveryStateAppendix, w.StandardGrade, w.SalesOrderNo, w.OrderItemIds })
                .ToListAsync();

            foreach (var row in rows)
                map[row.WorkOrderNo] = (row.DeliveryState, row.DeliveryStateAppendix, row.StandardGrade, row.SalesOrderNo, row.OrderItemIds);
        }

        return map;
    }

    /// <summary>
    /// 按（来源单号, 委外序号）批量加载来源单当前工单号（纯展示派生，不落库）。
    /// 采购单按单号匹配（序号为空）；委外明细按（单号 + 序号）匹配。
    /// ⚠️ 大 IN 查询按 1000 分片防 SQL Server 参数上限。
    /// </summary>
    private async Task<Dictionary<string, string?>> LoadSourceWorkOrderMapAsync(IEnumerable<InventoryBatch> batches)
    {
        var purchaseNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var subNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches)
        {
            if (string.IsNullOrWhiteSpace(b.SourceOrderNo)) continue;
            if (b.SourceOrderSequence.HasValue) subNos.Add(b.SourceOrderNo!);
            else purchaseNos.Add(b.SourceOrderNo!);
        }

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in purchaseNos.Chunk(1000))
        {
            var rows = await _context.PurchaseOrders
                .AsNoTracking()
                .Where(o => chunk.Contains(o.OrderNo))
                .Select(o => new { o.OrderNo, o.SourceWorkOrderNo })
                .ToListAsync();
            foreach (var r in rows)
                map[BuildSourceWorkOrderKey(r.OrderNo, null)] = r.SourceWorkOrderNo;
        }

        foreach (var chunk in subNos.Chunk(1000))
        {
            var rows = await _context.SubcontractReturnItems
                .AsNoTracking()
                .Where(r => chunk.Contains(r.SubcontractOrder.OrderNo))
                .Select(r => new { r.SubcontractOrder.OrderNo, r.Sequence, r.SourceWorkOrderNo })
                .ToListAsync();
            foreach (var r in rows)
                map[BuildSourceWorkOrderKey(r.OrderNo, r.Sequence)] = r.SourceWorkOrderNo;
        }

        return map;
    }

    private static string BuildSourceWorkOrderKey(string orderNo, int? sequence)
        => sequence.HasValue ? $"{orderNo}|{sequence.Value}" : orderNo;

    /// <summary>
    /// 「来源工单」派生（纯展示，不落库）：
    /// 外购 / 委外 → 按来源单号（委外含序号）取来源单当前挂的工单；
    /// 生产 / 检验 → 按生产批号取生产批次的代表工单（2026-11-19）。
    /// 其余来源无派生依据，返回 null。
    /// </summary>
    private static string? ResolveSourceWorkOrderNo(
        InventoryBatch b,
        IReadOnlyDictionary<string, string?>? sourceWorkOrderMap,
        IReadOnlyDictionary<string, string?>? productionBatchWorkOrderMap)
    {
        if (!string.IsNullOrWhiteSpace(b.SourceOrderNo) && sourceWorkOrderMap != null)
            return sourceWorkOrderMap.GetValueOrDefault(BuildSourceWorkOrderKey(b.SourceOrderNo!, b.SourceOrderSequence));

        if (productionBatchWorkOrderMap != null
            && InboundSourceKeys.IsProductionBatchBound(b.InboundSource)
            && !string.IsNullOrWhiteSpace(b.ProductionBatchNo))
            return productionBatchWorkOrderMap.GetValueOrDefault(b.ProductionBatchNo!);

        return null;
    }

    /// <summary>
    /// 按生产批号批量加载生产批次的代表工单号（生产/检验入库的「来源工单」派生用）。
    /// ⚠️ 大 IN 查询按 1000 分片防 SQL Server 参数上限。
    /// </summary>
    private async Task<Dictionary<string, string?>> LoadProductionBatchWorkOrderMapAsync(IEnumerable<InventoryBatch> batches)
    {
        var batchNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches)
        {
            if (!InboundSourceKeys.IsProductionBatchBound(b.InboundSource)) continue;
            if (string.IsNullOrWhiteSpace(b.ProductionBatchNo)) continue;
            batchNos.Add(b.ProductionBatchNo!);
        }

        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in batchNos.Chunk(1000))
        {
            var rows = await _context.ProductionBatches
                .AsNoTracking()
                .Where(p => chunk.Contains(p.ProductionBatchNo))
                .Select(p => new { p.ProductionBatchNo, p.WorkOrderNo })
                .ToListAsync();
            foreach (var r in rows)
                map[r.ProductionBatchNo] = r.WorkOrderNo;
        }

        return map;
    }

    private static readonly Expression<Func<OutboundRecord, OutboundRecordDto>> OutboundToDtoExpr = r => new OutboundRecordDto
    {
        Id = r.Id,
        InventoryBatchId = r.InventoryBatchId,
        InventoryBatchNo = r.InventoryBatchNo,
        OutboundType = r.OutboundType,
        WorkOrderNo = r.WorkOrderNo,
        ReturnSourceInventoryBatchNo = r.ReturnSourceInventoryBatchNo,
        SourceOrderNo = r.SourceOrderNo,
        TargetCompany = r.TargetCompany,
        TargetWarehouseId = r.TargetWarehouseId,
        TargetInboundBatchId = r.TargetInboundBatchId,
        OutboundQuantity = r.OutboundQuantity,
        OutboundWeight = r.OutboundWeight,
        OutboundMeters = r.OutboundMeters,
        OutboundDate = r.OutboundDate,
        Remark = r.Remark,
        CreatedBy = r.CreatedBy,
        CreatedTime = r.CreatedTime,
        UpdatedBy = r.UpdatedBy,
        UpdatedTime = r.UpdatedTime
    };

    public InventoryService(
        AppDbContext context,
        IInventoryBatchWriteService batchWriteService,
        IOutboundWriteService outboundWriteService,
        IInventorySyncService syncService,
        ILogger<InventoryService> logger,
        IMemoryCache cache,
        IPendingDeliveryQueryService pendingDeliveryQueryService)
    {
        _context = context;
        _batchWriteService = batchWriteService;
        _outboundWriteService = outboundWriteService;
        _syncService = syncService;
        _logger = logger;
        _cache = cache;
        _pendingDeliveryQueryService = pendingDeliveryQueryService;
    }

    // ========== 入库批次查询 ==========

    public async Task<PagedResult<InventoryBatchDto>> GetPagedAsync(InventoryQueryParams query)
    {
        var queryable = BuildInventoryQuery(query);

        var totalCount = await queryable.CountAsync();
        var entities = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        var workOrderStates = await LoadWorkOrderDeliveryStateMapAsync(entities.Select(e => e.WorkOrderNo));
        var sourceWorkOrderMap = await LoadSourceWorkOrderMapAsync(entities);
        var productionBatchWorkOrderMap = await LoadProductionBatchWorkOrderMapAsync(entities);
        var items = entities.Select(e => ToDto(e, workOrderStates, sourceWorkOrderMap, productionBatchWorkOrderMap)).ToList();

        return new PagedResult<InventoryBatchDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    private IQueryable<InventoryBatch> BuildInventoryQuery(InventoryQueryParams query)
    {
        var queryable = _context.InventoryBatches
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            // 预计算枚举显示名匹配 — 支持用户输入中文搜索
            var currentKeywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in currentKeywords)
            {
                var keyword = kw;
                var matchedMaterialForms = Enum.GetValues<MaterialForm>()
                    .Where(e => EnumHelper.GetDisplayName(e).Contains(keyword))
                    .ToList();
                var matchedQualityStatuses = Enum.GetValues<QualityStatus>()
                    .Where(e => EnumHelper.GetDisplayName(e).Contains(keyword))
                    .ToList();
                var matchedInboundSources = InboundSourceKeys.All
                    .Where(k => (InboundSourceKeys.ToChinese(k) ?? k).Contains(keyword))
                    .ToList();

                queryable = queryable.Where(b =>
                    b.InventoryBatchNo.Contains(keyword) ||
                    (b.SourceOrderNo != null && b.SourceOrderNo.Contains(keyword)) ||
                    (b.SourceName != null && b.SourceName.Contains(keyword)) ||
                    (matchedMaterialForms.Count > 0 && matchedMaterialForms.Contains(b.MaterialForm)) ||
                    (b.QualityStatus.HasValue && matchedQualityStatuses.Contains(b.QualityStatus.Value)) ||
                    b.PlantGrade.Contains(keyword) ||
                    b.Specification.Contains(keyword) ||
                    (b.HeatNo != null && b.HeatNo.Contains(keyword)) ||
                    (b.ManufacturingStatus != null && b.ManufacturingStatus.Contains(keyword)) ||
                    (b.ManufacturingStatusAppendix != null && b.ManufacturingStatusAppendix.Contains(keyword)) ||
                    (b.WorkOrderNo != null && b.WorkOrderNo.Contains(keyword)) ||
                    (b.ProductionBatchNo != null && b.ProductionBatchNo.Contains(keyword)) ||
                    b.InboundSource.Contains(keyword) ||
                    (matchedInboundSources.Count > 0 && matchedInboundSources.Contains(b.InboundSource)) ||
                    (b.ActualSpecification != null && b.ActualSpecification.Contains(keyword)) ||
                    (b.LocationArea != null && b.LocationArea.Contains(keyword)) ||
                    (b.LocationRack != null && b.LocationRack.Contains(keyword)) ||
                    (b.Remark != null && b.Remark.Contains(keyword)) ||
                    (b.SourceRemark != null && b.SourceRemark.Contains(keyword)) ||
                    (b.ProductionType != null && b.ProductionType.Contains(keyword)) ||
                    (b.LengthStatus != null && b.LengthStatus.Contains(keyword)));
            }
        }

        if (query.WarehouseId.HasValue)
            queryable = queryable.Where(b => b.WarehouseId == query.WarehouseId.Value);

        if (!string.IsNullOrEmpty(query.MaterialForm)
            && Enum.TryParse<MaterialForm>(query.MaterialForm, out var formFilter))
            queryable = queryable.Where(b => b.MaterialForm == formFilter);

        if (!string.IsNullOrEmpty(query.QualityStatus)
            && Enum.TryParse<QualityStatus>(query.QualityStatus, out var qualityFilter))
            queryable = queryable.Where(b => b.QualityStatus == qualityFilter);

        if (!string.IsNullOrEmpty(query.PlantGrade))
            queryable = queryable.Where(b => b.PlantGrade == query.PlantGrade);

        if (query.OnlyWithStock)
            queryable = queryable.Where(b => b.RemainingWeight > 0);

        if (!string.IsNullOrEmpty(query.WorkOrderNo))
            queryable = queryable.Where(b => b.WorkOrderNo == query.WorkOrderNo);

        if (!string.IsNullOrEmpty(query.InventoryBatchNo))
            queryable = queryable.Where(b => b.InventoryBatchNo.Contains(query.InventoryBatchNo));

        if (!string.IsNullOrEmpty(query.InboundSource))
            queryable = queryable.Where(b => b.InboundSource == query.InboundSource);

        if (!string.IsNullOrEmpty(query.SourceName))
            queryable = queryable.Where(b => b.SourceName != null && b.SourceName.Contains(query.SourceName));

        if (query.InboundDateFrom.HasValue)
            queryable = queryable.Where(b => b.InboundDate >= query.InboundDateFrom.Value);

        if (query.InboundDateTo.HasValue)
            queryable = queryable.Where(b => b.InboundDate < query.InboundDateTo.Value.AddDays(1));

        if (!string.IsNullOrEmpty(query.HeatNo))
            queryable = queryable.Where(b => b.HeatNo != null && b.HeatNo.Contains(query.HeatNo));

        if (!string.IsNullOrEmpty(query.Specification))
            queryable = queryable.Where(b => b.Specification.Contains(query.Specification));

        if (!string.IsNullOrEmpty(query.LengthStatus))
            queryable = queryable.Where(b => b.LengthStatus == query.LengthStatus);

        if (!string.IsNullOrEmpty(query.ManufacturingStatus))
            queryable = queryable.Where(b => b.ManufacturingStatus == query.ManufacturingStatus);

        if (!string.IsNullOrEmpty(query.ProductionBatchNo))
            queryable = queryable.Where(b => b.ProductionBatchNo != null && b.ProductionBatchNo.Contains(query.ProductionBatchNo));

        if (!string.IsNullOrEmpty(query.ActualSpecification))
            queryable = queryable.Where(b => b.ActualSpecification != null && b.ActualSpecification.Contains(query.ActualSpecification));

        // 纯 DTO 派生列筛选（2026-11-19）：来源工单 / 订单号 / 项次 / 标准牌号。
        // 这些列不是 InventoryBatch 实体属性，通用 ApplyFilters 会静默丢弃（prop == null → continue），
        // 故先按工单/来源单派生口径处理，其余筛选仍交给 ApplyFilters。
        if (query.Filters is { Count: > 0 })
        {
            queryable = ApplyDerivedColumnFilters(queryable, query.Filters);
            queryable = queryable.ApplyFilters(
                query.Filters.Where(f => !IsDerivedColumnFilter(f.Field)).ToList());
        }

        // 纯 DTO 派生列排序（2026-11-19）：与列表展示同口径（工单关联 / 来源单三段派生）
        Expression<Func<InventoryBatch, string>> salesOrderNoSelector = b => _context.WorkOrders
            .Where(w => w.WorkOrderNo == b.WorkOrderNo).Select(w => w.SalesOrderNo).FirstOrDefault() ?? "";
        Expression<Func<InventoryBatch, string>> orderItemIdsSelector = b => _context.WorkOrders
            .Where(w => w.WorkOrderNo == b.WorkOrderNo).Select(w => w.OrderItemIds).FirstOrDefault() ?? "";
        Expression<Func<InventoryBatch, string>> standardGradeSelector = b => _context.WorkOrders
            .Where(w => w.WorkOrderNo == b.WorkOrderNo).Select(w => w.StandardGrade).FirstOrDefault() ?? "";
        Expression<Func<InventoryBatch, string>> sourceWorkOrderNoSelector = b =>
            b.SourceOrderNo != null && b.SourceOrderSequence == null
                ? (_context.PurchaseOrders.Where(o => o.OrderNo == b.SourceOrderNo)
                    .Select(o => o.SourceWorkOrderNo).FirstOrDefault() ?? "")
                : b.SourceOrderNo != null && b.SourceOrderSequence != null
                    ? (_context.SubcontractReturnItems
                        .Where(r => r.SubcontractOrder.OrderNo == b.SourceOrderNo && r.Sequence == b.SourceOrderSequence)
                        .Select(r => r.SourceWorkOrderNo).FirstOrDefault() ?? "")
                    : (b.InboundSource == InboundSourceKeys.ProductionInbound
                       || b.InboundSource == InboundSourceKeys.InspectionInbound)
                      && b.ProductionBatchNo != null
                        ? (_context.ProductionBatches.Where(p => p.ProductionBatchNo == b.ProductionBatchNo)
                            .Select(p => p.WorkOrderNo).FirstOrDefault() ?? "")
                        : "";

        queryable = query.SortBy?.ToLower() switch
        {
            "salesorderno" => query.IsDescending
                ? queryable.OrderByDescending(salesOrderNoSelector)
                : queryable.OrderBy(salesOrderNoSelector),
            "orderitemids" => query.IsDescending
                ? queryable.OrderByDescending(orderItemIdsSelector)
                : queryable.OrderBy(orderItemIdsSelector),
            "standardgrade" => query.IsDescending
                ? queryable.OrderByDescending(standardGradeSelector)
                : queryable.OrderBy(standardGradeSelector),
            "sourceworkorderno" => query.IsDescending
                ? queryable.OrderByDescending(sourceWorkOrderNoSelector)
                : queryable.OrderBy(sourceWorkOrderNoSelector),
            "inventorybatchno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.InventoryBatchNo)
                : queryable.OrderBy(b => b.InventoryBatchNo),
            // 新三列（2026-11-16）：枚举列按业务声明顺序排序（字母序会把 Defect/Finished 排最前）
            "materialform" => query.IsDescending
                ? queryable.OrderByDescending(b => b.MaterialForm == MaterialForm.RoughTube ? 1 : b.MaterialForm == MaterialForm.SemiFinished ? 2 : b.MaterialForm == MaterialForm.Finished ? 3 : 4)
                : queryable.OrderBy(b => b.MaterialForm == MaterialForm.RoughTube ? 1 : b.MaterialForm == MaterialForm.SemiFinished ? 2 : b.MaterialForm == MaterialForm.Finished ? 3 : 4),
            "qualitystatus" => query.IsDescending
                ? queryable.OrderByDescending(b => b.QualityStatus == null ? 0 : b.QualityStatus == QualityStatus.Qualified ? 1 : b.QualityStatus == QualityStatus.Defect ? 2 : 3)
                : queryable.OrderBy(b => b.QualityStatus == null ? 0 : b.QualityStatus == QualityStatus.Qualified ? 1 : b.QualityStatus == QualityStatus.Defect ? 2 : 3),
            "inbounddate" => query.IsDescending
                ? queryable.OrderByDescending(b => b.InboundDate)
                : queryable.OrderBy(b => b.InboundDate),
            "remainingweight" => query.IsDescending
                ? queryable.OrderByDescending(b => b.RemainingWeight)
                : queryable.OrderBy(b => b.RemainingWeight),
            "remainingmeters" => query.IsDescending
                ? queryable.OrderByDescending(b => b.RemainingMeters ?? 0)
                : queryable.OrderBy(b => b.RemainingMeters ?? 0),
            "plantgrade" => query.IsDescending
                ? queryable.OrderByDescending(b => b.PlantGrade)
                : queryable.OrderBy(b => b.PlantGrade),
            "specification" => query.IsDescending
                ? queryable.OrderByDescending(b => b.Specification)
                : queryable.OrderBy(b => b.Specification),
            "heatno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.HeatNo ?? "")
                : queryable.OrderBy(b => b.HeatNo ?? ""),
            "remainingquantity" => query.IsDescending
                ? queryable.OrderByDescending(b => b.RemainingQuantity)
                : queryable.OrderBy(b => b.RemainingQuantity),
            "initialquantity" => query.IsDescending
                ? queryable.OrderByDescending(b => b.InitialQuantity)
                : queryable.OrderBy(b => b.InitialQuantity),
            "initialweight" => query.IsDescending
                ? queryable.OrderByDescending(b => b.InitialWeight)
                : queryable.OrderBy(b => b.InitialWeight),
            "unitweight" => query.IsDescending
                ? queryable.OrderByDescending(b => b.UnitWeight ?? 0)
                : queryable.OrderBy(b => b.UnitWeight ?? 0),
            "inboundsource" => query.IsDescending
                ? queryable.OrderByDescending(b => b.InboundSource)
                : queryable.OrderBy(b => b.InboundSource),
            "productionbatchno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.ProductionBatchNo ?? "")
                : queryable.OrderBy(b => b.ProductionBatchNo ?? ""),
            "sourceremark" => query.IsDescending
                ? queryable.OrderByDescending(b => b.SourceRemark ?? "")
                : queryable.OrderBy(b => b.SourceRemark ?? ""),
            "productiontype" => query.IsDescending
                ? queryable.OrderByDescending(b => b.ProductionType ?? "")
                : queryable.OrderBy(b => b.ProductionType ?? ""),
            "packagingno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.PackagingNo ?? "")
                : queryable.OrderBy(b => b.PackagingNo ?? ""),
            "manufacturingstatus" => query.IsDescending
                ? queryable.OrderByDescending(b => b.ManufacturingStatus ?? "")
                : queryable.OrderBy(b => b.ManufacturingStatus ?? ""),
            "manufacturingstatusappendix" => query.IsDescending
                ? queryable.OrderByDescending(b => b.ManufacturingStatusAppendix ?? "")
                : queryable.OrderBy(b => b.ManufacturingStatusAppendix ?? ""),
            "lengthstatus" => query.IsDescending
                ? queryable.OrderByDescending(b => b.LengthStatus ?? "")
                : queryable.OrderBy(b => b.LengthStatus ?? ""),
            "workorderno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.WorkOrderNo ?? "")
                : queryable.OrderBy(b => b.WorkOrderNo ?? ""),
            "sourcename" => query.IsDescending
                ? queryable.OrderByDescending(b => b.SourceName)
                : queryable.OrderBy(b => b.SourceName),
            "sourceorderno" => query.IsDescending
                ? queryable.OrderByDescending(b => b.SourceOrderNo ?? "")
                : queryable.OrderBy(b => b.SourceOrderNo ?? ""),
            "minlength" => query.IsDescending
                ? queryable.OrderByDescending(b => b.MinLength ?? 0)
                : queryable.OrderBy(b => b.MinLength ?? 0),
            "maxlength" => query.IsDescending
                ? queryable.OrderByDescending(b => b.MaxLength ?? 0)
                : queryable.OrderBy(b => b.MaxLength ?? 0),
            "meters" => query.IsDescending
                ? queryable.OrderByDescending(b => b.Meters ?? 0)
                : queryable.OrderBy(b => b.Meters ?? 0),
            "actualspecification" => query.IsDescending
                ? queryable.OrderByDescending(b => b.ActualSpecification ?? "")
                : queryable.OrderBy(b => b.ActualSpecification ?? ""),
            "locationarea" => query.IsDescending
                ? queryable.OrderByDescending(b => b.LocationArea ?? "")
                : queryable.OrderBy(b => b.LocationArea ?? ""),
            "locationrack" => query.IsDescending
                ? queryable.OrderByDescending(b => b.LocationRack ?? "")
                : queryable.OrderBy(b => b.LocationRack ?? ""),
            "remark" => query.IsDescending
                ? queryable.OrderByDescending(b => b.Remark ?? "")
                : queryable.OrderBy(b => b.Remark ?? ""),
            "sourceordersequence" => query.IsDescending
                ? queryable.OrderByDescending(b => b.SourceOrderSequence ?? 0)
                : queryable.OrderBy(b => b.SourceOrderSequence ?? 0),
            // 审计信息四列（列为默认隐藏、可在「字段」面板打开）
            "createdby" => query.IsDescending
                ? queryable.OrderByDescending(b => b.CreatedBy ?? "")
                : queryable.OrderBy(b => b.CreatedBy ?? ""),
            "createdtime" => query.IsDescending
                ? queryable.OrderByDescending(b => b.CreatedTime)
                : queryable.OrderBy(b => b.CreatedTime),
            "updatedby" => query.IsDescending
                ? queryable.OrderByDescending(b => b.UpdatedBy ?? "")
                : queryable.OrderBy(b => b.UpdatedBy ?? ""),
            "updatedtime" => query.IsDescending
                ? queryable.OrderByDescending(b => b.UpdatedTime)
                : queryable.OrderBy(b => b.UpdatedTime),
            _ => query.IsDescending
                ? queryable.OrderByDescending(b => b.CreatedTime)
                : queryable.OrderBy(b => b.CreatedTime)
        };

        return queryable;
    }

    /// <summary>
    /// 仅展示于 DTO、不落库的派生列筛选字段（2026-11-19）。
    /// </summary>
    private static readonly string[] DerivedColumnFilterFields =
        ["SourceWorkOrderNo", "SalesOrderNo", "OrderItemIds", "StandardGrade"];

    private static bool IsDerivedColumnFilter(string? field)
        => !string.IsNullOrWhiteSpace(field)
           && DerivedColumnFilterFields.Contains(field!, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 纯 DTO 派生列筛选（2026-11-19），与列表展示同口径：
    /// 订单号/项次/标准牌号 = 工单号关联 WorkOrders；
    /// 来源工单 = 采购单（无委外序号）/ 委外明细（单号+序号）/ 生产批次（生产·检验入库）三段派生。
    /// 前端列筛选统一发 in（多选精确匹配）。
    /// </summary>
    private IQueryable<InventoryBatch> ApplyDerivedColumnFilters(
        IQueryable<InventoryBatch> queryable, List<FilterDescriptor> filters)
    {
        foreach (var filter in filters)
        {
            if (!IsDerivedColumnFilter(filter.Field)) continue;

            var values = (filter.Values ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();
            if (values.Count == 0) continue;

            queryable = filter.Field.ToLowerInvariant() switch
            {
                "salesorderno" => queryable.Where(b => b.WorkOrderNo != null
                    && _context.WorkOrders.Any(w => w.WorkOrderNo == b.WorkOrderNo
                        && values.Contains(w.SalesOrderNo))),
                "orderitemids" => queryable.Where(b => b.WorkOrderNo != null
                    && _context.WorkOrders.Any(w => w.WorkOrderNo == b.WorkOrderNo
                        && values.Contains(w.OrderItemIds))),
                "standardgrade" => queryable.Where(b => b.WorkOrderNo != null
                    && _context.WorkOrders.Any(w => w.WorkOrderNo == b.WorkOrderNo
                        && w.StandardGrade != null && values.Contains(w.StandardGrade))),
                "sourceworkorderno" => queryable.Where(b =>
                    (b.SourceOrderNo != null && b.SourceOrderSequence == null
                        && _context.PurchaseOrders.Any(o => o.OrderNo == b.SourceOrderNo
                            && o.SourceWorkOrderNo != null && values.Contains(o.SourceWorkOrderNo)))
                    || (b.SourceOrderNo != null && b.SourceOrderSequence != null
                        && _context.SubcontractReturnItems.Any(r => r.SubcontractOrder.OrderNo == b.SourceOrderNo
                            && r.Sequence == b.SourceOrderSequence
                            && r.SourceWorkOrderNo != null && values.Contains(r.SourceWorkOrderNo)))
                    || ((b.InboundSource == InboundSourceKeys.ProductionInbound
                         || b.InboundSource == InboundSourceKeys.InspectionInbound)
                        && b.ProductionBatchNo != null
                        && _context.ProductionBatches.Any(p => p.ProductionBatchNo == b.ProductionBatchNo
                            && values.Contains(p.WorkOrderNo)))),
                _ => queryable
            };
        }

        return queryable;
    }

    public async Task<InventoryBatchDto> GetByIdAsync(int id)
        => await _batchWriteService.GetByIdAsync(id);

    /// <summary>
    /// 库存/出库数据写操作后失效列筛选上下文缓存（Outbound/InventoryFilterContexts），
    /// 避免下拉选项残留已删值或缺失新增值
    /// </summary>
    private void InvalidateFilterContexts()
    {
        _cache.Remove(CacheKeys.InventoryOutboundFilterContexts);
        _cache.Remove(CacheKeys.InventoryFilterContexts);
    }

    public async Task<InventoryBatchDto> InboundAsync(CreateInboundRequest request)
    {
        var result = await _batchWriteService.InboundAsync(request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task<BatchInboundResult> BatchInboundAsync(BatchInboundRequest request)
    {
        var result = await _batchWriteService.BatchInboundAsync(request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task<InventoryBatchDto> UpdateInventoryBatchAsync(int id, UpdateInventoryBatchRequest request)
    {
        var result = await _batchWriteService.UpdateInventoryBatchAsync(id, request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task HardDeleteInventoryBatchAsync(int id)
    {
        await _batchWriteService.HardDeleteInventoryBatchAsync(id);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
    }

    // ========== 出库操作 ==========

    public async Task<OutboundRecordDto> OutboundAsync(CreateOutboundRequest request)
    {
        var result = await _outboundWriteService.OutboundAsync(request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task<BatchOutboundResult> BatchOutboundAsync(BatchOutboundRequest request)
    {
        var result = await _outboundWriteService.BatchOutboundAsync(request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task<PagedResult<OutboundRecordDto>> GetOutboundRecordsAsync(OutboundQueryParams query)
    {
        var queryable = _context.OutboundRecords
            .AsNoTracking()
            .AsQueryable();

        if (query.InventoryBatchId.HasValue)
            queryable = queryable.Where(r => r.InventoryBatchId == query.InventoryBatchId.Value);

        if (query.WarehouseId.HasValue)
            queryable = queryable.Where(r => _context.InventoryBatches
                .Where(b => b.WarehouseId == query.WarehouseId.Value)
                .Select(b => b.Id)
                .Contains(r.InventoryBatchId));

        if (query.TargetWarehouseId.HasValue)
            queryable = queryable.Where(r => r.TargetWarehouseId == query.TargetWarehouseId.Value);

        if (!string.IsNullOrEmpty(query.OutboundType) && Enum.TryParse<OutboundType>(query.OutboundType, out var parsedOutType))
            queryable = queryable.Where(r => r.OutboundType == parsedOutType);

        if (query.StartDate.HasValue)
            queryable = queryable.Where(r => r.OutboundDate >= query.StartDate.Value);

        if (query.EndDate.HasValue)
            queryable = queryable.Where(r => r.OutboundDate < query.EndDate.Value.AddDays(1));

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                var matchedOutboundType = Enum.TryParse<OutboundType>(keyword, ignoreCase: true, out var parsedType);
                if (matchedOutboundType)
                {
                    var outboundType = parsedType;
                    queryable = queryable.Where(r =>
                        (r.TargetCompany != null && r.TargetCompany.Contains(keyword)) ||
                        (r.CreatedBy != null && r.CreatedBy.Contains(keyword)) ||
                        (r.WorkOrderNo != null && r.WorkOrderNo.Contains(keyword)) ||
                        (r.ReturnSourceInventoryBatchNo != null && r.ReturnSourceInventoryBatchNo.Contains(keyword)) ||
                        (r.SourceOrderNo != null && r.SourceOrderNo.Contains(keyword)) ||
                        (r.Remark != null && r.Remark.Contains(keyword)) ||
                        (r.InventoryBatchNo != null && r.InventoryBatchNo.Contains(keyword)) ||
                        r.OutboundType == outboundType);
                }
                else
                {
                    queryable = queryable.Where(r =>
                        (r.TargetCompany != null && r.TargetCompany.Contains(keyword)) ||
                        (r.CreatedBy != null && r.CreatedBy.Contains(keyword)) ||
                        (r.WorkOrderNo != null && r.WorkOrderNo.Contains(keyword)) ||
                        (r.ReturnSourceInventoryBatchNo != null && r.ReturnSourceInventoryBatchNo.Contains(keyword)) ||
                        (r.SourceOrderNo != null && r.SourceOrderNo.Contains(keyword)) ||
                        (r.Remark != null && r.Remark.Contains(keyword)) ||
                        (r.InventoryBatchNo != null && r.InventoryBatchNo.Contains(keyword)));
                }
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        queryable = query.SortBy?.ToLower() switch
        {
            "inventorybatchno" => query.IsDescending
                ? queryable.OrderByDescending(r => r.InventoryBatchNo ?? "")
                : queryable.OrderBy(r => r.InventoryBatchNo ?? ""),
            "outbounddate" => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundDate)
                : queryable.OrderBy(r => r.OutboundDate),
            "outboundtype" => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundType)
                : queryable.OrderBy(r => r.OutboundType),
            "usagedestination" => query.IsDescending
                ? queryable.OrderByDescending(r => r.UsageDestination)
                : queryable.OrderBy(r => r.UsageDestination),
            "workorderno" => query.IsDescending
                ? queryable.OrderByDescending(r => r.WorkOrderNo ?? "")
                : queryable.OrderBy(r => r.WorkOrderNo ?? ""),
            "outboundquantity" => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundQuantity)
                : queryable.OrderBy(r => r.OutboundQuantity),
            "outboundweight" => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundWeight)
                : queryable.OrderBy(r => r.OutboundWeight),
            "targetcompany" => query.IsDescending
                ? queryable.OrderByDescending(r => r.TargetCompany ?? "")
                : queryable.OrderBy(r => r.TargetCompany ?? ""),
            "createdby" => query.IsDescending
                ? queryable.OrderByDescending(r => r.CreatedBy ?? "")
                : queryable.OrderBy(r => r.CreatedBy ?? ""),
            "sourceorderno" => query.IsDescending
                ? queryable.OrderByDescending(r => r.SourceOrderNo ?? "")
                : queryable.OrderBy(r => r.SourceOrderNo ?? ""),
            "returnsourceinventorybatchno" => query.IsDescending
                ? queryable.OrderByDescending(r => r.ReturnSourceInventoryBatchNo ?? "")
                : queryable.OrderBy(r => r.ReturnSourceInventoryBatchNo ?? ""),
            "remark" => query.IsDescending
                ? queryable.OrderByDescending(r => r.Remark ?? "")
                : queryable.OrderBy(r => r.Remark ?? ""),
            "outboundmeters" => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundMeters)
                : queryable.OrderBy(r => r.OutboundMeters),
            _ => query.IsDescending
                ? queryable.OrderByDescending(r => r.OutboundDate)
                : queryable.OrderBy(r => r.OutboundDate)
        };

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(OutboundToDtoExpr)
            .ToListAsync();

        // 退货-原采购(委外)号：按原入库号反查原入库批的 SourceOrderNo（只读展示增强，不落库，2026-11-24）
        var returnBatchNos = items
            .Where(i => !string.IsNullOrWhiteSpace(i.ReturnSourceInventoryBatchNo))
            .Select(i => i.ReturnSourceInventoryBatchNo!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (returnBatchNos.Count > 0)
        {
            var orderNoMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in returnBatchNos.Chunk(1000))
            {
                var pairs = await _context.InventoryBatches.AsNoTracking()
                    .Where(b => b.InventoryBatchNo != null
                             && chunk.Contains(b.InventoryBatchNo)
                             && b.SourceOrderNo != null)
                    .Select(b => new { b.InventoryBatchNo, b.SourceOrderNo })
                    .ToListAsync();
                foreach (var pair in pairs)
                    if (!string.IsNullOrEmpty(pair.InventoryBatchNo) && !string.IsNullOrEmpty(pair.SourceOrderNo))
                        orderNoMap[pair.InventoryBatchNo!] = pair.SourceOrderNo!;
            }
            foreach (var item in items)
                if (!string.IsNullOrWhiteSpace(item.ReturnSourceInventoryBatchNo)
                    && orderNoMap.TryGetValue(item.ReturnSourceInventoryBatchNo!, out var orderNo))
                    item.ReturnSourceOrderNo = orderNo;
        }

        // 免检转出展示增强（2026-12-05）：目标仓库名称 + 转入批信息 + 转出/转入差异（只读，不落库）
        var targetWarehouseIds = items
            .Where(i => i.TargetWarehouseId.HasValue)
            .Select(i => i.TargetWarehouseId!.Value)
            .Distinct()
            .ToList();
        var targetWarehouseNameMap = new Dictionary<int, string>();
        foreach (var chunk in targetWarehouseIds.Chunk(1000))
        {
            var warehouses = await _context.Warehouses.AsNoTracking()
                .Where(w => chunk.Contains(w.Id))
                .Select(w => new { w.Id, w.Name })
                .ToListAsync();
            foreach (var w in warehouses)
                targetWarehouseNameMap[w.Id] = w.Name;
        }

        var targetInboundIds = items
            .Where(i => i.TargetInboundBatchId.HasValue)
            .Select(i => i.TargetInboundBatchId!.Value)
            .Distinct()
            .ToList();
        var targetInboundMap = new Dictionary<int, (string? No, int Quantity, decimal Weight)>();
        foreach (var chunk in targetInboundIds.Chunk(1000))
        {
            var batches = await _context.InventoryBatches.AsNoTracking()
                .Where(b => chunk.Contains(b.Id))
                .Select(b => new { b.Id, b.InventoryBatchNo, b.InitialQuantity, b.InitialWeight })
                .ToListAsync();
            foreach (var b in batches)
                targetInboundMap[b.Id] = (b.InventoryBatchNo, b.InitialQuantity, b.InitialWeight);
        }

        foreach (var item in items)
        {
            if (item.TargetWarehouseId.HasValue
                && targetWarehouseNameMap.TryGetValue(item.TargetWarehouseId.Value, out var targetName))
                item.TargetWarehouseName = targetName;

            if (item.TargetInboundBatchId.HasValue
                && targetInboundMap.TryGetValue(item.TargetInboundBatchId.Value, out var inbound))
            {
                item.TargetInboundBatchNo = inbound.No;
                item.TargetInboundQuantity = inbound.Quantity;
                item.TargetInboundWeight = inbound.Weight;
                // 差异 = 转入 − 转出（负值=短收，正值=溢收）
                item.TransferDiffQuantity = inbound.Quantity - item.OutboundQuantity;
                item.TransferDiffWeight = inbound.Weight - item.OutboundWeight;
            }
        }

        return new PagedResult<OutboundRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 待确认的免检转入清单（2026-12-05）：某目标仓库下「免检转出且尚未回写目标入库批」的记录。
    /// 附源库存批的字段快照，供入库确认页直接回填。
    /// </summary>
    public async Task<List<PendingExemptTransferDto>> GetPendingExemptTransfersAsync(int warehouseId)
    {
        var rows = await (from r in _context.OutboundRecords.AsNoTracking()
                          join b0 in _context.InventoryBatches.AsNoTracking() on r.InventoryBatchId equals b0.Id into gj
                          from b in gj.DefaultIfEmpty()
                          where r.OutboundType == OutboundType.ExemptTransferOut
                                && r.TargetWarehouseId == warehouseId
                                && r.TargetInboundBatchId == null
                          orderby r.OutboundDate descending, r.Id descending
                          select new { r, b })
            .ToListAsync();

        if (rows.Count == 0) return new List<PendingExemptTransferDto>();

        var warehouseIds = rows.Where(x => x.b != null)
            .Select(x => x.b!.WarehouseId)
            .Concat(rows.Select(x => x.r.TargetWarehouseId!.Value))
            .Distinct()
            .ToList();
        var warehouseMap = (await _context.Warehouses.AsNoTracking()
                .Where(w => warehouseIds.Contains(w.Id))
                .Select(w => new { w.Id, w.Code, w.Name })
                .ToListAsync())
            .ToDictionary(w => w.Id);

        var result = new List<PendingExemptTransferDto>();
        foreach (var row in rows)
        {
            var r = row.r;
            var b = row.b;
            warehouseMap.TryGetValue(b?.WarehouseId ?? 0, out var sourceWarehouse);
            warehouseMap.TryGetValue(r.TargetWarehouseId!.Value, out var targetWarehouse);
            result.Add(new PendingExemptTransferDto
            {
                OutboundRecordId = r.Id,
                SourceWarehouseId = b?.WarehouseId ?? 0,
                SourceWarehouseCode = sourceWarehouse?.Code,
                SourceWarehouseName = sourceWarehouse?.Name,
                TargetWarehouseId = r.TargetWarehouseId.Value,
                TargetWarehouseCode = targetWarehouse?.Code,
                TargetWarehouseName = targetWarehouse?.Name,
                InventoryBatchId = r.InventoryBatchId,
                InventoryBatchNo = r.InventoryBatchNo,
                OutboundQuantity = r.OutboundQuantity,
                OutboundWeight = r.OutboundWeight,
                OutboundMeters = r.OutboundMeters,
                OutboundDate = r.OutboundDate,
                CreatedBy = r.CreatedBy,
                CreatedTime = r.CreatedTime,
                Remark = r.Remark,
                SourceName = b?.SourceName,
                PlantGrade = b?.PlantGrade ?? string.Empty,
                Specification = b?.Specification ?? string.Empty,
                ActualSpecification = b?.ActualSpecification,
                MaterialForm = b?.MaterialForm,
                QualityStatus = b?.QualityStatus,
                HeatNo = b?.HeatNo,
                ProductionBatchNo = b?.ProductionBatchNo,
                PackagingNo = b?.PackagingNo,
                LengthStatus = EnumHelper.TryParse<LengthStatus>(b?.LengthStatus),
                MinLength = b?.MinLength,
                MaxLength = b?.MaxLength,
                UnitWeight = b?.UnitWeight,
                ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(b?.ManufacturingStatus),
                ManufacturingStatusAppendix = b?.ManufacturingStatusAppendix,
                WorkOrderNo = r.WorkOrderNo,
                LocationArea = b?.LocationArea,
                LocationRack = b?.LocationRack
            });
        }

        return result;
    }

    public async Task<OutboundRecordDto> UpdateOutboundRecordAsync(long id, UpdateOutboundRecordRequest request)
    {
        var result = await _outboundWriteService.UpdateOutboundRecordAsync(id, request);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
        return result;
    }

    public async Task HardDeleteOutboundRecordAsync(long id)
    {
        await _outboundWriteService.HardDeleteOutboundRecordAsync(id);
        await _pendingDeliveryQueryService.InvalidateCachesAsync();
        InvalidateFilterContexts();
    }

    // ========== 来源单验证与同步 ==========

    public async Task<SourceOrderValidationResult> ValidateSourceOrderAsync(string sourceOrderNo, string inboundSource, int? sourceOrderSequence = null)
        => await _syncService.ValidateSourceOrderAsync(sourceOrderNo, inboundSource, sourceOrderSequence);

    public async Task<SourceOrderValidationResult> ValidateProductionBatchAsync(string productionBatchNo)
        => await _syncService.ValidateProductionBatchAsync(productionBatchNo);

    public async Task<SourceOrderValidationResult> ResolveLinkedWorkOrderAsync(int inventoryBatchId)
        => await _syncService.ResolveLinkedWorkOrderAsync(inventoryBatchId);

    /// <summary>
    /// 退货出库「原采购/委外单」候选：BFS 沿投料链溯源
    /// 退货批次 →（生产批号）生产批次 → ProductionBatchInventory 投料来源（库存批次 / 源生产批次）→ 外购/委外入库批 → 原采购/委外单。
    /// 只收集「外购 / 委外」且带原单号的入库批；用 生产批号 / 投料链均可回溯，最多 200 步防环。
    /// ⚠️ 2026-11-25 退货口径收紧：只有「退货批形态 == 来料入库批形态」才算正常退货候选；
    /// 原材料厂家不接受加工过的料退货，形态不一致的（如荒管采购退成品）不得走退货，应改走「其它」出库。
    /// </summary>
    public async Task<List<ReturnSourceCandidateDto>> GetReturnSourceCandidatesAsync(int inventoryBatchId)
    {
        var result = new List<ReturnSourceCandidateDto>();
        // 退货批自身的形态作为基准（批次不存在时直接无候选）
        var returnBatchForm = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.Id == inventoryBatchId)
            .Select(b => (MaterialForm?)b.MaterialForm)
            .FirstOrDefaultAsync();
        if (!returnBatchForm.HasValue) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visitedInventories = new HashSet<int> { inventoryBatchId };
        var visitedProductionBatches = new HashSet<int>();
        var inventoryQueue = new Queue<int>();
        var productionQueue = new Queue<int>();
        inventoryQueue.Enqueue(inventoryBatchId);

        void AddCandidate(BatchTraceInfo info)
        {
            if (!InboundSourceKeys.IsSourceOrderBound(info.InboundSource)) return;
            if (string.IsNullOrWhiteSpace(info.SourceOrderNo)) return;
            // 形态必须与来料一致，否则不是正常退货
            if (info.MaterialForm != returnBatchForm.Value) return;
            var key = $"{info.SourceOrderNo}|{info.SourceOrderSequence}|{info.InventoryBatchNo}";
            if (!seen.Add(key)) return;
            result.Add(new ReturnSourceCandidateDto
            {
                SourceOrderNo = info.SourceOrderNo!,
                InboundSource = info.InboundSource,
                SupplierName = info.SourceName,
                InventoryBatchNo = info.InventoryBatchNo,
                SourceOrderSequence = info.SourceOrderSequence,
                PlantGrade = info.PlantGrade,
                Specification = info.Specification
            });
        }

        for (var guard = 0; guard < 200 && (inventoryQueue.Count > 0 || productionQueue.Count > 0); guard++)
        {
            if (inventoryQueue.Count > 0)
            {
                var batchId = inventoryQueue.Dequeue();
                var info = await _context.InventoryBatches
                    .AsNoTracking()
                    .Where(b => b.Id == batchId)
                    .Select(b => new BatchTraceInfo
                    {
                        InventoryBatchNo = b.InventoryBatchNo,
                        InboundSource = b.InboundSource,
                        SourceOrderNo = b.SourceOrderNo,
                        SourceOrderSequence = b.SourceOrderSequence,
                        ProductionBatchNo = b.ProductionBatchNo,
                        SourceName = b.SourceName,
                        PlantGrade = b.PlantGrade,
                        Specification = b.Specification,
                        MaterialForm = b.MaterialForm
                    })
                    .FirstOrDefaultAsync();

                if (info == null) continue;
                AddCandidate(info);

                if (!InboundSourceKeys.IsSourceOrderBound(info.InboundSource)
                    && !string.IsNullOrWhiteSpace(info.ProductionBatchNo))
                {
                    var productionBatchId = await _context.ProductionBatches
                        .AsNoTracking()
                        .Where(p => p.ProductionBatchNo == info.ProductionBatchNo)
                        .Select(p => (int?)p.Id)
                        .FirstOrDefaultAsync();
                    if (productionBatchId is > 0 && visitedProductionBatches.Add(productionBatchId.Value))
                        productionQueue.Enqueue(productionBatchId.Value);
                }
            }
            else
            {
                var productionBatchId = productionQueue.Dequeue();
                var links = await _context.ProductionBatchInventories
                    .AsNoTracking()
                    .Where(pi => pi.ProductionBatchId == productionBatchId)
                    .Select(pi => new { pi.InventoryBatchId, pi.SourceProductionBatchId })
                    .ToListAsync();

                foreach (var invId in links.Where(l => l.InventoryBatchId.HasValue)
                             .Select(l => l.InventoryBatchId!.Value).Distinct())
                    if (visitedInventories.Add(invId)) inventoryQueue.Enqueue(invId);

                foreach (var prodId in links.Where(l => l.SourceProductionBatchId.HasValue)
                             .Select(l => l.SourceProductionBatchId!.Value).Distinct())
                    if (visitedProductionBatches.Add(prodId)) productionQueue.Enqueue(prodId);
            }
        }

        return result
            .OrderBy(c => c.SourceOrderNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.SourceOrderSequence)
            .ThenBy(c => c.InventoryBatchNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 按出库工单号查客户简称（销售出库「目标单位」自动填充，2026-11-24）。
    /// </summary>
    public async Task<string?> GetWorkOrderCustomerNameAsync(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return null;
        var no = workOrderNo.Trim();
        return await _context.WorkOrders.AsNoTracking()
            .Where(w => w.WorkOrderNo == no)
            .Select(w => w.CustomerShortName)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// 按委外单号查供应商名称（委外出库「目标单位」自动填充，2026-11-24）。
    /// 先查委外-穿孔单（WW），未命中再查委外制成品单（WZ）。
    /// </summary>
    public async Task<string?> GetSourceOrderSupplierNameAsync(string sourceOrderNo)
    {
        if (string.IsNullOrWhiteSpace(sourceOrderNo)) return null;
        var no = sourceOrderNo.Trim();
        var supplier = await _context.SubcontractOrders.AsNoTracking()
            .Where(o => o.OrderNo == no)
            .Select(o => o.SupplierName)
            .FirstOrDefaultAsync();
        if (!string.IsNullOrWhiteSpace(supplier)) return supplier;
        return await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(o => o.OrderNo == no)
            .Select(o => o.SupplierName)
            .FirstOrDefaultAsync();
    }

    private sealed class BatchTraceInfo
    {
        public string InventoryBatchNo { get; set; } = null!;
        public string InboundSource { get; set; } = null!;
        public string? SourceOrderNo { get; set; }
        public int? SourceOrderSequence { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? SourceName { get; set; }
        public string? PlantGrade { get; set; }
        public string? Specification { get; set; }
        public MaterialForm MaterialForm { get; set; }
    }

    public async Task<List<InventoryBatchWorkOrderMismatchDto>> GetMismatchedWorkOrderBatchesAsync(int? warehouseId = null)
        => await _syncService.GetMismatchedWorkOrderBatchesAsync(warehouseId);

    public async Task<List<SourceOrderChangedBatchDto>> GetSourceOrderChangedBatchesAsync(int? warehouseId = null)
        => await _syncService.GetSourceOrderChangedBatchesAsync(warehouseId);

    public async Task<List<string>> GetDistinctWorkOrderNosByWarehouseAsync(int warehouseId)
        => await _syncService.GetDistinctWorkOrderNosByWarehouseAsync(warehouseId);

    // ========== 打印 ==========

    public async Task<byte[]> PrintStockSelectedAsync(InventoryPrintSelectedRequest request)
    {
        var entities = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => request.Ids.Contains(b.Id))
            .ToListAsync();

        var workOrderStates = await LoadWorkOrderDeliveryStateMapAsync(entities.Select(e => e.WorkOrderNo));
        var sourceWorkOrderMap = await LoadSourceWorkOrderMapAsync(entities);
        var productionBatchWorkOrderMap = await LoadProductionBatchWorkOrderMapAsync(entities);
        var items = entities.Select(e => ToDto(e, workOrderStates, sourceWorkOrderMap, productionBatchWorkOrderMap)).ToList();
        return TablePrintHelper.GeneratePdf("库 存 批 次 打 印", items, request.Columns, GetInventoryPrintResolvers());
    }

    public async Task<byte[]> PrintInboundSelectedAsync(InventoryPrintSelectedRequest request)
    {
        var entities = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => request.Ids.Contains(b.Id))
            .ToListAsync();

        var workOrderStates = await LoadWorkOrderDeliveryStateMapAsync(entities.Select(e => e.WorkOrderNo));
        var sourceWorkOrderMap = await LoadSourceWorkOrderMapAsync(entities);
        var productionBatchWorkOrderMap = await LoadProductionBatchWorkOrderMapAsync(entities);
        var items = entities.Select(e => ToDto(e, workOrderStates, sourceWorkOrderMap, productionBatchWorkOrderMap)).ToList();
        return TablePrintHelper.GeneratePdf("入 库 批 次 打 印", items, request.Columns, GetInventoryPrintResolvers());
    }

    /// <summary>
    /// 库存/入库批次打印的列值解析器。
    /// <para>
    /// 枚举、bool、decimal、DateTime 由 <see cref="TablePrintHelper"/> 统一格式化（枚举转中文、是/否、G29、yyyy-MM-dd）；
    /// 此处只处理它无法识别的两类：字典键（来源类型）与「,批号:支数,」原始串（附加生产批号）。
    /// </para>
    /// </summary>
    private static Dictionary<string, Func<object?, string>> GetInventoryPrintResolvers()
    {
        return new Dictionary<string, Func<object?, string>>
        {
            ["LengthStatus"] = v => EnumHelper.GetDisplayName<LengthStatus>(v?.ToString()),
            ["InboundSource"] = v => v == null
                ? ""
                : DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, v.ToString()!) ?? "",
            ["AdditionalBatchEntries"] = v =>
            {
                if (v == null) return "";
                var entries = BatchEntryHelper.Parse(v.ToString());
                if (entries.Count == 0) return "";
                return string.Join("，", entries.Select(e =>
                    e.Quantity.HasValue ? $"{e.ProductionBatchNo}:{e.Quantity.Value}" : e.ProductionBatchNo));
            }
        };
    }

    public async Task<byte[]> PrintOutboundSelectedAsync(OutboundPrintSelectedRequest request)
    {
        var items = await _context.OutboundRecords
            .AsNoTracking()
            .Where(r => request.Ids.Contains(r.Id))
            .Select(OutboundToDtoExpr)
            .ToListAsync();

        var resolvers = GetOutboundPrintResolvers();
        return TablePrintHelper.GeneratePdf("出 库 记 录 打 印", items, request.Columns, resolvers);
    }

    private static Dictionary<string, Func<object?, string>> GetOutboundPrintResolvers()
    {
        return new Dictionary<string, Func<object?, string>>
        {
            ["OutboundType"] = raw =>
            {
                if (raw == null) return "";
                if (raw is OutboundType ot) return EnumHelper.GetDisplayName(ot);
                return Enum.TryParse<OutboundType>(raw.ToString(), out var parsed)
                    ? EnumHelper.GetDisplayName(parsed)
                    : raw.ToString() ?? "";
            }
        };
    }

    // ========== 筛选上下文 ==========

    public async Task<Dictionary<string, List<string>>> GetOutboundFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.InventoryOutboundFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var records = _context.OutboundRecords.AsNoTracking();

            return new Dictionary<string, List<string>>
            {
                ["InventoryBatchNo"] = await records.Where(r => r.InventoryBatchNo != null).Select(r => r.InventoryBatchNo!).Distinct().OrderBy(x => x).ToListAsync(),
                ["OutboundType"] = (await records.Select(r => r.OutboundType).Distinct().ToListAsync()).Select(e => e.ToString()).OrderBy(x => x).ToList(),
                ["WorkOrderNo"] = await records.Where(r => r.WorkOrderNo != null).Select(r => r.WorkOrderNo!).Distinct().OrderBy(x => x).ToListAsync(),
                ["ReturnSourceInventoryBatchNo"] = await records.Where(r => r.ReturnSourceInventoryBatchNo != null).Select(r => r.ReturnSourceInventoryBatchNo!).Distinct().OrderBy(x => x).ToListAsync(),
                ["SourceOrderNo"] = await records.Where(r => r.SourceOrderNo != null).Select(r => r.SourceOrderNo!).Distinct().OrderBy(x => x).ToListAsync(),
                ["TargetCompany"] = await records.Where(r => r.TargetCompany != null).Select(r => r.TargetCompany!).Distinct().OrderBy(x => x).ToListAsync(),
                ["Remark"] = await records.Where(r => r.Remark != null).Select(r => r.Remark!).Distinct().OrderBy(x => x).ToListAsync(),
                ["CreatedBy"] = await records.Select(r => r.CreatedBy).Distinct().OrderBy(x => x).ToListAsync(),
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<Dictionary<string, List<string>>> GetInventoryFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.InventoryFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            // 订单号/项次由工单号 LEFT JOIN WorkOrders 实时派生（批次表已不落库）
            var results = await (from b in _context.InventoryBatches.AsNoTracking()
                                 join w in _context.WorkOrders.AsNoTracking()
                                     on b.WorkOrderNo equals w.WorkOrderNo into wj
                                 from w in wj.DefaultIfEmpty()
                                 select new
                                 {
                                     b.InventoryBatchNo,
                                     b.InboundDate,
                                     b.SourceOrderNo,
                                     b.SourceOrderSequence,
                                     b.MaterialForm,
                                     b.QualityStatus,
                                     b.SourceName,
                                     b.SourceRemark,
                                     b.ProductionType,
                                     b.ManufacturingStatus,
                                     b.ManufacturingStatusAppendix,
                                     b.LocationArea,
                                     b.LocationRack,
                                     b.HeatNo,
                                     b.PlantGrade,
                                     b.Specification,
                                     b.Remark,
                                     b.WorkOrderNo,
                                     SalesOrderNo = w == null ? null : w.SalesOrderNo,
                                     StandardGrade = w == null ? null : w.StandardGrade,
                                     b.ProductionBatchNo,
                                     b.PackagingNo,
                                     b.ActualSpecification,
                                     b.InboundSource,
                                     b.LengthStatus,
                                     OrderItemIds = w == null ? null : w.OrderItemIds
                                 })
                .ToListAsync();

            // 来源工单候选值（2026-11-19）：与列表展示同口径 —— 采购单（无委外序号）/ 委外明细（单号+序号）/ 生产批次三段派生
            var purchaseNos = results
                .Where(x => !string.IsNullOrEmpty(x.SourceOrderNo) && x.SourceOrderSequence == null)
                .Select(x => x.SourceOrderNo!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var subcontractNos = results
                .Where(x => !string.IsNullOrEmpty(x.SourceOrderNo) && x.SourceOrderSequence != null)
                .Select(x => x.SourceOrderNo!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var productionBatchNos = results
                .Where(x => !string.IsNullOrEmpty(x.ProductionBatchNo)
                    && (x.InboundSource == InboundSourceKeys.ProductionInbound
                        || x.InboundSource == InboundSourceKeys.InspectionInbound))
                .Select(x => x.ProductionBatchNo!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            // ⚠️ 大 IN 查询按 1000 分片防 SQL Server 2100 参数上限（同 LoadSourceWorkOrderMapAsync）
            var purchaseMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in purchaseNos.Chunk(1000))
            {
                var rows = await _context.PurchaseOrders.AsNoTracking()
                    .Where(o => chunk.Contains(o.OrderNo))
                    .Select(o => new { o.OrderNo, o.SourceWorkOrderNo })
                    .ToListAsync();
                foreach (var r in rows)
                    purchaseMap[r.OrderNo] = r.SourceWorkOrderNo;
            }

            var subcontractKeys = results
                .Where(x => !string.IsNullOrEmpty(x.SourceOrderNo) && x.SourceOrderSequence != null)
                .Select(x => (No: x.SourceOrderNo!, Seq: x.SourceOrderSequence!.Value))
                .Distinct()
                .ToList();
            var subcontractKeySet = subcontractKeys
                .Select(k => BuildSourceWorkOrderKey(k.No, k.Seq).ToUpperInvariant())
                .ToHashSet();
            var subcontractMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in subcontractNos.Chunk(1000))
            {
                var rows = await _context.SubcontractReturnItems.AsNoTracking()
                    .Where(r => chunk.Contains(r.SubcontractOrder.OrderNo))
                    .Select(r => new { r.SubcontractOrder.OrderNo, r.Sequence, r.SourceWorkOrderNo })
                    .ToListAsync();
                foreach (var r in rows)
                {
                    var key = BuildSourceWorkOrderKey(r.OrderNo, r.Sequence);
                    if (subcontractKeySet.Contains(key.ToUpperInvariant()))
                        subcontractMap[key] = r.SourceWorkOrderNo;
                }
            }

            var productionBatchMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var chunk in productionBatchNos.Chunk(1000))
            {
                var rows = await _context.ProductionBatches.AsNoTracking()
                    .Where(p => chunk.Contains(p.ProductionBatchNo))
                    .Select(p => new { p.ProductionBatchNo, p.WorkOrderNo })
                    .ToListAsync();
                foreach (var r in rows)
                    productionBatchMap[r.ProductionBatchNo] = r.WorkOrderNo;
            }

            var sourceWorkOrderValues = results
                .Where(x => !string.IsNullOrWhiteSpace(x.SourceOrderNo))
                .Select(x => x.SourceOrderSequence.HasValue
                    ? subcontractMap.GetValueOrDefault(BuildSourceWorkOrderKey(x.SourceOrderNo!, x.SourceOrderSequence))
                    : purchaseMap.GetValueOrDefault(BuildSourceWorkOrderKey(x.SourceOrderNo!, null)))
                .Concat(results
                    .Where(x => !string.IsNullOrWhiteSpace(x.ProductionBatchNo)
                        && (x.InboundSource == InboundSourceKeys.ProductionInbound
                            || x.InboundSource == InboundSourceKeys.InspectionInbound))
                    .Select(x => productionBatchMap.GetValueOrDefault(x.ProductionBatchNo!)))
                .Where(v => !string.IsNullOrEmpty(v))
                .Select(v => v!)
                .Distinct()
                .OrderBy(v => v)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["InventoryBatchNo"] = results.Select(x => x.InventoryBatchNo).Distinct().OrderBy(x => x).ToList(),
                ["InboundDate"] = results.Select(x => x.InboundDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["SourceOrderNo"] = results.Where(x => x.SourceOrderNo != null).Select(x => x.SourceOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["MaterialForm"] = results.Select(x => x.MaterialForm.ToString()).Distinct().OrderBy(x => x).ToList(),
                ["QualityStatus"] = results.Where(x => x.QualityStatus != null).Select(x => x.QualityStatus!.Value.ToString()).Distinct().OrderBy(x => x).ToList(),
                ["SourceName"] = results.Select(x => x.SourceName).Distinct().OrderBy(x => x).ToList(),
                ["SourceRemark"] = results.Where(x => x.SourceRemark != null).Select(x => x.SourceRemark!).Distinct().OrderBy(x => x).ToList(),
                ["ProductionType"] = results.Where(x => x.ProductionType != null).Select(x => x.ProductionType!).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingStatus"] = results.Where(x => x.ManufacturingStatus != null).Select(x => x.ManufacturingStatus!).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingStatusAppendix"] = results.Where(x => x.ManufacturingStatusAppendix != null).Select(x => x.ManufacturingStatusAppendix!).Distinct().OrderBy(x => x).ToList(),
                ["LocationArea"] = results.Where(x => x.LocationArea != null).Select(x => x.LocationArea!).Distinct().OrderBy(x => x).ToList(),
                ["LocationRack"] = results.Where(x => x.LocationRack != null).Select(x => x.LocationRack!).Distinct().OrderBy(x => x).ToList(),
                ["HeatNo"] = results.Where(x => x.HeatNo != null).Select(x => x.HeatNo!).Distinct().OrderBy(x => x).ToList(),
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = results.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["Remark"] = results.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToList(),
                ["WorkOrderNo"] = results.Where(x => x.WorkOrderNo != null).Select(x => x.WorkOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["SalesOrderNo"] = results.Where(x => x.SalesOrderNo != null).Select(x => x.SalesOrderNo!).Distinct().OrderBy(x => x).ToList(),
                ["ProductionBatchNo"] = results.Where(x => x.ProductionBatchNo != null).Select(x => x.ProductionBatchNo!).Distinct().OrderBy(x => x).ToList(),
                ["PackagingNo"] = results.Where(x => x.PackagingNo != null).Select(x => x.PackagingNo!).Distinct().OrderBy(x => x).ToList(),
                ["ActualSpecification"] = results.Where(x => x.ActualSpecification != null).Select(x => x.ActualSpecification!).Distinct().OrderBy(x => x).ToList(),
                ["InboundSource"] = results.Select(x => x.InboundSource).Distinct().OrderBy(x => x).ToList(),
                ["LengthStatus"] = results.Where(x => x.LengthStatus != null).Select(x => x.LengthStatus!).Distinct().OrderBy(x => x).ToList(),
                ["OrderItemIds"] = results.Where(x => x.OrderItemIds != null).Select(x => x.OrderItemIds!).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = results.Where(x => x.StandardGrade != null).Select(x => x.StandardGrade!).Distinct().OrderBy(x => x).ToList(),
                ["SourceWorkOrderNo"] = sourceWorkOrderValues,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 物料进出存报表行排序：库房固定顺序 + 物料类型固定顺序 + 来源/类型固定顺序 ==========

    private static readonly Dictionary<string, int> WarehouseDisplayOrder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["圆棒库"] = 1,
        ["荒管库"] = 2,
        ["半成品库"] = 3,
        ["余料库"] = 4,
        ["外来成品待检区"] = 5,
        ["订单成品区"] = 6,
        ["备料成品区"] = 7,
        ["成品不合格区"] = 8
    };

    private static readonly Dictionary<MaterialForm, int> FormDisplayOrder = new()
    {
        [MaterialForm.RoundBar] = 1,       // 圆棒
        [MaterialForm.RoughTube] = 2,      // 荒管
        [MaterialForm.SemiFinished] = 3,   // 半成品
        [MaterialForm.Finished] = 4,       // 成品管
        [MaterialForm.Surplus] = 5         // 余料
    };

    private static readonly Dictionary<QualityStatus, int> QualityDisplayOrder = new()
    {
        [QualityStatus.Qualified] = 1,     // 合格
        [QualityStatus.Defect] = 2,        // 次品
        [QualityStatus.Scrap] = 3          // 报废
    };

    private static readonly Dictionary<string, int> InboundSourceDisplayOrder = new(StringComparer.OrdinalIgnoreCase)
    {
        [InboundSourceKeys.Purchase] = 1,                     // 外购
        [InboundSourceKeys.Subcontract] = 2,                  // 委外穿孔
        [InboundSourceKeys.SubcontractManufacturing] = 3,     // 委外制成品
        [InboundSourceKeys.ProductionInbound] = 4,            // 生产
        [InboundSourceKeys.InspectionInbound] = 5,            // 检验
        [InboundSourceKeys.Other] = 6,                        // 其它
        [InboundSourceKeys.ExemptTransferIn] = 7               // 免检转入
    };

    private static readonly Dictionary<string, int> OutboundTypeDisplayOrder = new(StringComparer.OrdinalIgnoreCase)
    {
        [OutboundType.ProductionPick.ToString()] = 1,                  // 生产领用
        [OutboundType.SalesOut.ToString()] = 2,                        // 销售出库
        [OutboundType.ReturnOut.ToString()] = 3,                       // 退货出库
        [OutboundType.SubcontractOut.ToString()] = 4,                  // 委外穿孔
        [OutboundType.SubcontractManufacturingOut.ToString()] = 5,     // 委外制成品
        [OutboundType.OtherOut.ToString()] = 6,                        // 其它出库
        [OutboundType.ExemptTransferOut.ToString()] = 7                // 免检转出
    };

    /// <summary>
    /// 物料进出存报表（月度库存变化）汇总：行=库房×形态×质量等级（库房合并单元格；2026-11-16 阶段 6 起），
    /// 列=期初（上年末全口径结存）+ 12月×（入/出/结）+ 全年合计。
    /// 同一数据集支撑 4 报表切换（入库/出库/库存/物料进出存，仅展示列不同）。
    /// 入库/出库报表额外返回来源/类型粒度行（InboundSourceRows/OutboundTypeRows）。
    /// 结存为真实库存余额（全口径），无入/出筛选维度、无合计行。
    /// </summary>
    public async Task<MonthlyStockSummaryResultDto> GetMonthlyStockSummaryAsync()
    {
        var year = DateTime.Today.Year;
        var start = new DateTime(year, 1, 1);

        // ===== 1. 加载库房名 + 全部入库批次（期初需截至去年底的累计）/ 出库记录 =====
        var warehouseNames = await _context.Warehouses.AsNoTracking()
            .ToDictionaryAsync(w => w.Id, w => w.Name ?? string.Empty);

        var inboundRows = await _context.InventoryBatches
            .AsNoTracking()
            .Select(b => new { b.WarehouseId, b.MaterialForm, b.QualityStatus, b.InboundSource, b.InboundDate, b.InitialWeight })
            .ToListAsync();

        var outboundRows = await _context.OutboundRecords
            .AsNoTracking()
            .Join(_context.InventoryBatches.AsNoTracking(),
                r => r.InventoryBatchId,
                b => b.Id,
                (r, b) => new { b.WarehouseId, b.MaterialForm, b.QualityStatus, r.OutboundType, r.OutboundDate, r.OutboundWeight })
            .ToListAsync();

        // ===== 2. 按 (库房, 形态, 质量等级) 归行聚合 =====
        var rows = new Dictionary<string, MonthlyStockRowDto>(StringComparer.OrdinalIgnoreCase);

        MonthlyStockRowDto GetOrAdd(int warehouseId, MaterialForm? form, QualityStatus? quality)
        {
            var key = warehouseId + "|" + (form?.ToString() ?? "-") + "|" + (quality?.ToString() ?? "-");
            if (!rows.TryGetValue(key, out var row))
            {
                row = new MonthlyStockRowDto
                {
                    WarehouseName = warehouseNames.TryGetValue(warehouseId, out var name) ? name : string.Empty,
                    MaterialForm = form,
                    QualityStatus = quality,
                    Months = Enumerable.Range(0, 12).Select(_ => new MonthlyStockMonthValueDto()).ToList()
                };
                rows[key] = row;
            }
            return row;
        }

        // 期初 = 截至上年末的入−出
        foreach (var r in inboundRows.Where(r => r.InboundDate < start))
            GetOrAdd(r.WarehouseId, r.MaterialForm, r.QualityStatus).OpeningWeight += r.InitialWeight;
        foreach (var r in outboundRows.Where(r => r.OutboundDate < start))
            GetOrAdd(r.WarehouseId, r.MaterialForm, r.QualityStatus).OpeningWeight -= r.OutboundWeight;

        // 本年各月入/出
        foreach (var r in inboundRows.Where(r => r.InboundDate >= start))
            GetOrAdd(r.WarehouseId, r.MaterialForm, r.QualityStatus).Months[r.InboundDate.Month - 1].In += r.InitialWeight;
        foreach (var r in outboundRows.Where(r => r.OutboundDate >= start))
            GetOrAdd(r.WarehouseId, r.MaterialForm, r.QualityStatus).Months[r.OutboundDate.Month - 1].Out += r.OutboundWeight;

        // ===== 3. 逐月递推真实结存 + 全年合计 + 整行全 0 隐藏 =====
        var result = new List<MonthlyStockRowDto>();
        foreach (var row in rows.Values)
        {
            decimal closing = row.OpeningWeight;
            for (var i = 0; i < 12; i++)
            {
                var mv = row.Months[i];
                closing += mv.In - mv.Out;
                mv.Closing = closing;
                row.TotalIn += mv.In;
                row.TotalOut += mv.Out;
            }
            row.ClosingWeight = closing;
            if (row.OpeningWeight == 0m && row.TotalIn == 0m && row.TotalOut == 0m) continue;
            result.Add(row);
        }

        // ===== 4. 排序：库房固定顺序（原料库→成品库→余料库→成品不合格区）+ 形态固定顺序 + 质量等级固定顺序 =====
        result = result
            .OrderBy(r => GetWarehouseOrder(r.WarehouseName))
            .ThenBy(r => r.WarehouseName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => GetFormOrder(r.MaterialForm))
            .ThenBy(r => GetQualityOrder(r.QualityStatus))
            .ToList();

        // ===== 5. 入库报表粒度行：库房×形态×质量等级×入库来源（仅本年入，来源固定顺序，全 0 隐藏）=====
        var sourceRows = new Dictionary<string, MonthlyStockRowDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in inboundRows.Where(r => r.InboundDate >= start))
        {
            var key = r.WarehouseId + "|" + r.MaterialForm.ToString() + "|" + (r.QualityStatus?.ToString() ?? "-")
                + "|" + Norm(r.InboundSource);
            if (!sourceRows.TryGetValue(key, out var row))
            {
                row = new MonthlyStockRowDto
                {
                    WarehouseName = warehouseNames.TryGetValue(r.WarehouseId, out var name) ? name : string.Empty,
                    MaterialForm = r.MaterialForm,
                    QualityStatus = r.QualityStatus,
                    InboundSource = Norm(r.InboundSource),
                    Months = Enumerable.Range(0, 12).Select(_ => new MonthlyStockMonthValueDto()).ToList()
                };
                sourceRows[key] = row;
            }
            row.Months[r.InboundDate.Month - 1].In += r.InitialWeight;
        }
        var inboundSourceResult = new List<MonthlyStockRowDto>();
        foreach (var row in sourceRows.Values)
        {
            for (var i = 0; i < 12; i++) row.TotalIn += row.Months[i].In;
            if (row.TotalIn == 0m) continue;
            inboundSourceResult.Add(row);
        }
        inboundSourceResult = inboundSourceResult
            .OrderBy(r => GetWarehouseOrder(r.WarehouseName))
            .ThenBy(r => r.WarehouseName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => GetFormOrder(r.MaterialForm))
            .ThenBy(r => GetQualityOrder(r.QualityStatus))
            .ThenBy(r => GetInboundSourceOrder(r.InboundSource))
            .ThenBy(r => r.InboundSource, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // ===== 6. 出库报表粒度行：库房×形态×质量等级×出库类型（仅本年出，类型固定顺序，全 0 隐藏）=====
        var typeRows = new Dictionary<string, MonthlyStockRowDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in outboundRows.Where(r => r.OutboundDate >= start))
        {
            var key = r.WarehouseId + "|" + r.MaterialForm.ToString() + "|" + (r.QualityStatus?.ToString() ?? "-")
                + "|" + r.OutboundType.ToString();
            if (!typeRows.TryGetValue(key, out var row))
            {
                row = new MonthlyStockRowDto
                {
                    WarehouseName = warehouseNames.TryGetValue(r.WarehouseId, out var name) ? name : string.Empty,
                    MaterialForm = r.MaterialForm,
                    QualityStatus = r.QualityStatus,
                    OutboundType = r.OutboundType.ToString(),
                    Months = Enumerable.Range(0, 12).Select(_ => new MonthlyStockMonthValueDto()).ToList()
                };
                typeRows[key] = row;
            }
            row.Months[r.OutboundDate.Month - 1].Out += r.OutboundWeight;
        }
        var outboundTypeResult = new List<MonthlyStockRowDto>();
        foreach (var row in typeRows.Values)
        {
            for (var i = 0; i < 12; i++) row.TotalOut += row.Months[i].Out;
            if (row.TotalOut == 0m) continue;
            outboundTypeResult.Add(row);
        }
        outboundTypeResult = outboundTypeResult
            .OrderBy(r => GetWarehouseOrder(r.WarehouseName))
            .ThenBy(r => r.WarehouseName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => GetFormOrder(r.MaterialForm))
            .ThenBy(r => GetQualityOrder(r.QualityStatus))
            .ThenBy(r => GetOutboundTypeOrder(r.OutboundType))
            .ThenBy(r => r.OutboundType, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new MonthlyStockSummaryResultDto
        {
            Year = year,
            MonthLabels = Enumerable.Range(1, 12).Select(m => new DateTime(year, m, 1).ToString("yyyy-MM")).ToList(),
            Rows = result,
            InboundSourceRows = inboundSourceResult,
            OutboundTypeRows = outboundTypeResult
        };
    }

    private static int GetWarehouseOrder(string name)
        => WarehouseDisplayOrder.TryGetValue(name, out var o) ? o : int.MaxValue;

    private static int GetFormOrder(MaterialForm? form)
        => form.HasValue && FormDisplayOrder.TryGetValue(form.Value, out var o) ? o : int.MaxValue;

    private static int GetQualityOrder(QualityStatus? quality)
        => quality.HasValue && QualityDisplayOrder.TryGetValue(quality.Value, out var o) ? o : int.MaxValue;

    private static int GetInboundSourceOrder(string? source)
        => InboundSourceDisplayOrder.TryGetValue(Norm(source), out var o) ? o : int.MaxValue;

    private static int GetOutboundTypeOrder(string? type)
        => OutboundTypeDisplayOrder.TryGetValue(Norm(type), out var o) ? o : int.MaxValue;

    private static string Norm(string? s) => string.IsNullOrEmpty(s) ? string.Empty : s;
}
