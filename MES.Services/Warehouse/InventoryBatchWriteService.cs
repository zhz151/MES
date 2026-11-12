using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Helpers;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Warehouse;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Services.Warehouse;

public class InventoryBatchWriteService : IInventoryBatchWriteService
{
    private readonly AppDbContext _context;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IProductionRecordService _productionRecordService;
    private readonly ILogger<InventoryBatchWriteService> _logger;
    private readonly IInventorySyncService _syncService;
    private readonly INotificationService _notificationService;
    private readonly IFixedLengthWorkOrderService _fixedLengthWorkOrderService;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private static readonly SemaphoreSlim _batchNoLock = new(1, 1);

    private static InventoryBatchDto BatchToDto(InventoryBatch b) => new()
    {
        Id = b.Id,
        InventoryBatchNo = b.InventoryBatchNo,
        WarehouseId = b.WarehouseId,
        MaterialType = !string.IsNullOrEmpty(b.MaterialType) ? EnumHelper.TryParse<MaterialType>(b.MaterialType) ?? default : default,
        PlantGrade = b.PlantGrade,
        Specification = b.Specification,
        InboundSource = !string.IsNullOrEmpty(b.InboundSource) ? EnumHelper.TryParse<InboundSource>(b.InboundSource) ?? default : default,
        SourceName = b.SourceName,
        InboundDate = b.InboundDate,
        HeatNo = b.HeatNo,
        ProductionBatchNo = b.ProductionBatchNo,
        AdditionalBatchEntries = b.AdditionalBatchEntries,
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
        ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
        ManufacturingStatusAppendix = b.ManufacturingStatusAppendix,
        LocationArea = b.LocationArea,
        LocationRack = b.LocationRack,
        Remark = b.Remark,
        DefectReason = b.DefectReason,
        LiabilityType = b.LiabilityType,
        OriginalSupplier = b.OriginalSupplier,
        TagNo = b.TagNo,
        DefectRemark = b.DefectRemark,
        IsLinkedToWorkOrder = b.IsLinkedToWorkOrder,
        WorkOrderNo = b.WorkOrderNo,
        SalesOrderNo = b.SalesOrderNo,
        OrderItemIds = b.OrderItemIds,
        SourceOrderNo = b.SourceOrderNo,
        SourceOrderSequence = b.SourceOrderSequence,
        CreatedBy = b.CreatedBy,
        CreatedTime = b.CreatedTime,
        UpdatedBy = b.UpdatedBy,
        UpdatedTime = b.UpdatedTime
    };

    // ========== 定尺切割长度匹配标识 ==========

    /// <summary>
    /// 订单类成品物料集合（含工单号，可核查定尺切割长度匹配）。
    /// 注意：备料成品 Finished 无工单号关联，即使定尺也不参与核查，故排除。
    /// </summary>
    private static readonly HashSet<string> _orderMaterialTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        InventoryMaterialTypes.OrderFinished,
        InventoryMaterialTypes.CriticalFinished
    };

    /// <summary>
    /// 定尺切割长度匹配标识计算（纯判定，ToList 后内存比较）。
    /// 适用条件：成品库(FG) + 订单类成品物料 + 定尺 + 关联可解析 + 长度映射存在；命中本工单号定尺集合 → 完全匹配；否则 null。
    /// 其他库房（次品库等）即使有生产批号关联的入库也不核查（库房维度为准，与前端列显隐一致）；备料成品 Finished 无工单亦不核查。
    /// </summary>
    private static string? ComputeCutLengthMatch(string? warehouseCode, string? materialType, string? lengthStatus, decimal? minLength,
        FixedLengthLengthMaps? maps, string? workOrderNo)
    {
        if (!string.Equals(warehouseCode, "FG", StringComparison.OrdinalIgnoreCase)) return null;
        if (string.IsNullOrEmpty(materialType)) return null;
        if (!_orderMaterialTypes.Contains(materialType)) return null;
        if (!lengthStatus.IsFixedFamily()) return null;
        if (string.IsNullOrEmpty(workOrderNo) || maps == null) return null;

        var woLengths = maps.ByWorkOrderNo.GetValueOrDefault(workOrderNo, new HashSet<decimal>());
        return CutLengthMatchHelper.Match(woLengths, minLength)?.ToString();
    }

    /// <summary>
    /// 解析入库批次的工单号：生产批号为主 → 生产批次；工单号兜底 → 工单。
    /// 支持传入预载字典避免 N+1；未传则逐条查询。返回 null 表示两者皆不可解析。
    /// </summary>
    private async Task<string?> ResolveAssociationAsync(InventoryBatch entity,
        Dictionary<string, ProductionBatch>? batchDict = null, Dictionary<string, WoEntity>? workOrderDict = null)
    {
        if (!string.IsNullOrEmpty(entity.ProductionBatchNo))
        {
            ProductionBatch? pb = null;
            if (batchDict != null)
                batchDict.TryGetValue(entity.ProductionBatchNo, out pb);
            else
                pb = await _context.ProductionBatches.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.ProductionBatchNo == entity.ProductionBatchNo);
            if (pb != null)
                return pb.WorkOrderNo;
        }

        if (!string.IsNullOrEmpty(entity.WorkOrderNo))
        {
            WoEntity? wo = null;
            if (workOrderDict != null)
                workOrderDict.TryGetValue(entity.WorkOrderNo, out wo);
            else
                wo = await _context.WorkOrders.AsNoTracking()
                    .FirstOrDefaultAsync(w => w.WorkOrderNo == entity.WorkOrderNo);
            if (wo != null)
                return wo.WorkOrderNo;
        }

        return null;
    }

    /// <summary>
    /// 定尺切割长度匹配硬校验（新建入库路径）。仅自动填充第2种「检验入库」按生产批号时由前端置 EnforceCutLengthMatch=true，
    /// 且同时满足 FG 成品库 + 订单类成品（排除备料成品 Finished）+ 定尺 + 生产批号非空 + 工单号非空，
    /// 此时入库长度必须命中该工单号的定尺长度集合，否则抛 BusinessException 禁止入库（采购/委外与手动填写不受影响）。
    /// </summary>
    private static void EnforceCutLengthMatch(bool enforce, string? warehouseCode, InventoryBatch entity,
        string? workOrderNo, FixedLengthLengthMaps? lengthMaps, int rowNumber = 0)
    {
        if (!enforce) return;
        if (!string.Equals(warehouseCode, "FG", StringComparison.OrdinalIgnoreCase)) return;
        if (!string.Equals(entity.InboundSource, nameof(InboundSource.InspectionInbound), StringComparison.OrdinalIgnoreCase)) return;
        if (!entity.LengthStatus.IsFixedFamily()) return;
        if (string.IsNullOrEmpty(entity.MaterialType) || !_orderMaterialTypes.Contains(entity.MaterialType)) return;
        if (string.IsNullOrEmpty(entity.ProductionBatchNo) || string.IsNullOrEmpty(entity.WorkOrderNo)) return;
        if (string.IsNullOrEmpty(workOrderNo) || lengthMaps == null || !entity.MinLength.HasValue || entity.MinLength.Value <= 0) return;

        var woLengths = lengthMaps.ByWorkOrderNo.GetValueOrDefault(workOrderNo, new HashSet<decimal>());
        if (!woLengths.Contains(entity.MinLength.Value))
        {
            var prefix = rowNumber > 0 ? $"第{rowNumber}行：" : string.Empty;
            throw new BusinessException($"{prefix}定尺长度 {entity.MinLength.Value:G29}mm 不在工单号（{workOrderNo}）的定尺长度要求内，无法入库");
        }
    }

    public InventoryBatchWriteService(
        AppDbContext context,
        IWorkOrderExecutionService workOrderExecutionService,
        IProductionRecordService productionRecordService,
        IInventorySyncService syncService,
        INotificationService notificationService,
        IFixedLengthWorkOrderService fixedLengthWorkOrderService,
        ILogger<InventoryBatchWriteService> logger,
        IWorkOrderListSummaryRefreshService? listSummaryService = null)
    {
        _context = context;
        _workOrderExecutionService = workOrderExecutionService;
        _productionRecordService = productionRecordService;
        _syncService = syncService;
        _notificationService = notificationService;
        _fixedLengthWorkOrderService = fixedLengthWorkOrderService;
        _logger = logger;
        _listSummaryService = listSummaryService;
    }

    private async Task TryRefreshExecutionSummaryAsync(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return;
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(new List<string> { workOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行状况刷新失败（不影响主流程）: WorkOrderNo={WorkOrderNo}", workOrderNo);
        }
    }

    private async Task TryRefreshListSummaryAsync(string? salesOrderNo)
    {
        if (_listSummaryService == null || string.IsNullOrWhiteSpace(salesOrderNo)) return;
        try
        {
            await _listSummaryService.RefreshBySalesOrderAsync(salesOrderNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "用料计划总览刷新失败（不影响主流程）: SalesOrderNo={SalesOrderNo}", salesOrderNo);
        }
    }

    /// <summary>
    /// 入库一致性校验（仅提醒不阻止）
    /// 触发条件：同生产批号 + 同制造物品匹配，且入库制造状态与生产批次制造状态不一致
    /// 三态一致不发；制造物品与批次本身不一致不发（不同物料类别，状态比较无意义）
    /// 仅入库方显式填写制造状态且双方均非空时比较，避免空值误报
    /// </summary>
    private async Task CheckInboundConsistencyAndNotifyAsync(InventoryBatch entity)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(entity.ProductionBatchNo))
                return;

            var batch = await _context.ProductionBatches
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.ProductionBatchNo == entity.ProductionBatchNo);
            if (batch == null) return;

            // 制造物品与批次本身不一致 → 无需通知
            if (string.IsNullOrEmpty(batch.ManufacturingItem)
                || !string.Equals(entity.MaterialType, batch.ManufacturingItem, StringComparison.OrdinalIgnoreCase))
                return;

            // 制造状态一致（三态一致）或任一方为空 → 无需通知
            if (string.IsNullOrEmpty(entity.ManufacturingStatus)
                || string.IsNullOrEmpty(batch.ManufacturingStatus)
                || string.Equals(entity.ManufacturingStatus, batch.ManufacturingStatus, StringComparison.OrdinalIgnoreCase))
                return;

            // 短时去重：同生产批号30分钟内未读通知不再重复发
            var cutoff = DateTimeOffset.Now.AddMinutes(-30);
            var recent = await _context.Notifications.AnyAsync(n =>
                n.NotificationType == nameof(NotificationType.InboundMismatchAlert)
                && n.Content != null
                && n.Content.Contains(entity.ProductionBatchNo)
                && !n.IsRead
                && n.CreatedTime >= cutoff);
            if (recent) return;

            await _notificationService.CreateAsync(
                nameof(NotificationType.InboundMismatchAlert),
                $"入库制造状态不一致：{entity.ProductionBatchNo}",
                $"入库批次 {entity.InventoryBatchNo}（生产批号 {entity.ProductionBatchNo}）的制造状态「{entity.ManufacturingStatus}」与生产批次制造状态「{batch.ManufacturingStatus}」不一致，请核对。",
                targetId: entity.Id);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "入库一致性通知失败（不影响主流程）: InventoryBatchNo={InventoryBatchNo}", entity.InventoryBatchNo);
        }
    }

    /// <summary>
    /// 生产产出入库时，将批次推进到「完成」
    /// - FG 首笔入库：批次从 InFinalInspection → Completed（成检阶段的成品入库）
    /// - WIP 余库料入库：批次从 InProgress → Completed（不经过成检阶段，入库即最后生产模式）
    /// </summary>
    private async Task TryCompleteProductionBatchAsync(string productionBatchNo)
    {
        try
        {
            var batch = await _context.ProductionBatches
                .FirstOrDefaultAsync(b => b.ProductionBatchNo == productionBatchNo);

            if (batch == null)
            {
                _logger.LogWarning("入库完成推进失败，批次不存在: {ProductionBatchNo}", productionBatchNo);
                return;
            }

            var completed = false;
            if (batch.Status == BatchStatus.InFinalInspection)
            {
                // 首笔入库：成检 → 完成
                // 先刷新跟踪字段（更新当前工段/截止执行日等），再设为完成
                await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);
                await _context.Entry(batch).ReloadAsync();
                batch.Status = BatchStatus.Completed;
                await _context.SaveChangesAsync();
                completed = true;
            }
            else if (batch.Status == BatchStatus.InProgress
                     && batch.ManufacturingItem == MaterialType.Surplus.ToString())
            {
                // 余库料入库：在产 → 完成（不经过成检阶段）
                await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);
                await _context.Entry(batch).ReloadAsync();
                batch.Status = BatchStatus.Completed;
                await _context.SaveChangesAsync();
                completed = true;
            }
            else
            {
                _logger.LogDebug("入库跳过完成推进，批次 {ProductionBatchNo} 状态={Status} 物品={Item}",
                    productionBatchNo, batch.Status, batch.ManufacturingItem);
            }

            if (completed)
            {
                // 批次完成推进后：按生产批次自身工单号/订单号刷新，避免入库批次 WorkOrderNo 缺失导致的漏刷
                await TryRefreshExecutionSummaryAsync(batch.WorkOrderNo);
                await TryRefreshListSummaryAsync(batch.SalesOrderNo);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "入库完成推进失败（不影响主流程）: ProductionBatchNo={ProductionBatchNo}", productionBatchNo);
        }
    }

    private async Task TrySyncSourceOrderAsync(string? sourceOrderNo)
    {
        if (string.IsNullOrWhiteSpace(sourceOrderNo)) return;
        try
        {
            await _syncService.SyncSourceOrdersAsync(new List<string> { sourceOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "来源单同步失败（不影响主流程）: SourceOrderNo={SourceOrderNo}", sourceOrderNo);
        }
    }

    /// <summary>
    /// 收集本库存包涉及的全部生产批号（主批号 + 附加批号），用于完成推进与质量跟踪刷新。
    /// </summary>
    private static IEnumerable<string> CollectRelatedBatchNos(InventoryBatch entity)
    {
        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(entity.ProductionBatchNo))
            result.Add(entity.ProductionBatchNo);

        result.AddRange(BatchEntryHelper.Parse(entity.AdditionalBatchEntries).Select(e => e.ProductionBatchNo));

        return result.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 按生产批号批量重判批次完成状态/跟踪字段（双向：有入库 → 完成；无入库 → 回退在产/成检）。
    /// 仅重判数据库中真实存在的批次，单批失败不影响其它批次与主流程。
    /// </summary>
    private async Task TryRefreshBatchTrackingForBatchNosAsync(IEnumerable<string> productionBatchNos)
    {
        var batchNos = productionBatchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (batchNos.Count == 0) return;

        try
        {
            var batches = await _context.ProductionBatches.AsNoTracking()
                .Where(b => batchNos.Contains(b.ProductionBatchNo))
                .Select(b => new { b.Id, b.SalesOrderNo })
                .ToListAsync();

            foreach (var batch in batches)
            {
                await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);
                // 批次状态/完成档位变化会影响用料计划总览（产能工量依赖 Status==Completed 的批次有效产出）
                await TryRefreshListSummaryAsync(batch.SalesOrderNo);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "批次完成状态重判失败（不影响主流程）: ProductionBatchNos={ProductionBatchNos}",
                string.Join(",", batchNos));
        }
    }

    /// <summary>
    /// 附加生产批号明细：校验并格式化为持久化字符串。
    /// 仅成品库 FG 生效，其它仓库一律忽略。
    /// </summary>
    private static string? BuildAdditionalBatchEntries(
        List<AdditionalBatchEntryDto>? entries,
        string warehouseCode,
        string? mainProductionBatchNo,
        int totalQuantity,
        int? rowNumber)
    {
        if (entries == null || entries.Count == 0) return null;

        if (!string.Equals(warehouseCode, "FG", StringComparison.OrdinalIgnoreCase)) return null;

        var normalized = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.ProductionBatchNo))
            .Select(e => new BatchEntryHelper.BatchEntry(e.ProductionBatchNo.Trim(), e.Quantity))
            .ToList();

        if (normalized.Count == 0) return null;

        var errors = BatchEntryHelper.Validate(normalized, mainProductionBatchNo, totalQuantity);
        if (errors.Count > 0)
        {
            var prefix = rowNumber.HasValue ? $"第 {rowNumber} 行：" : string.Empty;
            throw new BusinessException(prefix + string.Join("；", errors));
        }

        return BatchEntryHelper.Format(normalized);
    }

    /// <summary>
    /// 根据工单号自动填充订单号和项次ID列表
    /// </summary>
    private static void AutoFillWorkOrderInfo(InventoryBatch entity, Dictionary<string, WoEntity> workOrders)
    {
        if (string.IsNullOrEmpty(entity.WorkOrderNo))
        {
            entity.IsLinkedToWorkOrder = false;
            return;
        }

        entity.IsLinkedToWorkOrder = true;
        if (workOrders.TryGetValue(entity.WorkOrderNo, out var workOrder))
        {
            entity.SalesOrderNo = workOrder.SalesOrderNo;
            entity.OrderItemIds = workOrder.OrderItemIds;
        }
    }

    public async Task<InventoryBatchDto> GetByIdAsync(int id)
    {
        var entity = await _context.InventoryBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException("批次不存在");

        return BatchToDto(entity);
    }

    public async Task<InventoryBatchDto> InboundAsync(CreateInboundRequest request)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId);

        if (warehouse == null)
            throw new BusinessException("仓库不存在");

        var batchNo = await GenerateBatchNoAsync();

        var additionalBatchEntries = BuildAdditionalBatchEntries(
            request.AdditionalBatchEntries, warehouse.Code, request.ProductionBatchNo, request.InitialQuantity, null);

        var entity = new InventoryBatch
        {
            InventoryBatchNo = batchNo,
            WarehouseId = request.WarehouseId,
            MaterialType = request.MaterialType.ToString(),
            PlantGrade = request.PlantGrade,
            Specification = request.Specification,
            InboundSource = request.InboundSource.ToString(),
            SourceName = request.SourceName,
            InboundDate = request.InboundDate,
            HeatNo = request.HeatNo,
            ProductionBatchNo = request.ProductionBatchNo,
            AdditionalBatchEntries = additionalBatchEntries,
            LengthStatus = request.LengthStatus?.ToString(),
            MinLength = request.MinLength,
            MaxLength = request.MaxLength,
            InitialQuantity = request.InitialQuantity,
            InitialWeight = request.InitialWeight,
            UnitWeight = request.UnitWeight,
            Meters = request.Meters,
            RemainingMeters = request.Meters,
            RemainingQuantity = request.InitialQuantity,
            RemainingWeight = request.InitialWeight,
            ActualSpecification = request.ActualSpecification,
            ManufacturingStatus = request.ManufacturingStatus?.ToString(),
            ManufacturingStatusAppendix = request.ManufacturingStatusAppendix,
            LocationArea = request.LocationArea,
            LocationRack = request.LocationRack,
            Remark = request.Remark,
            DefectReason = request.DefectReason,
            LiabilityType = request.LiabilityType,
            OriginalSupplier = request.OriginalSupplier,
            TagNo = request.TagNo,
            DefectRemark = request.DefectRemark,
            IsLinkedToWorkOrder = request.IsLinkedToWorkOrder,
            WorkOrderNo = request.WorkOrderNo,
            SalesOrderNo = request.SalesOrderNo,
            OrderItemIds = request.OrderItemIds,
            SourceOrderNo = request.SourceOrderNo,
            SourceOrderSequence = request.SourceOrderSequence
        };

        // 来源单硬校验：工单号必须一致 + 物料类型必须与来源单物料类别一致
        var (sourceFound, expectedWorkOrderNo, expectedMaterialCategory) = await ResolveExpectedWorkOrderNoAsync(
            request.InboundSource, request.SourceOrderNo, request.SourceOrderSequence);
        if (sourceFound)
        {
            EnsureInboundWorkOrderNoMatches(request.SourceOrderNo!, expectedWorkOrderNo, request.WorkOrderNo);
            EnsureInboundMaterialTypeMatches(request.SourceOrderNo!, expectedMaterialCategory, entity.MaterialType);
        }

        if (!string.IsNullOrEmpty(entity.WorkOrderNo))
        {
            entity.IsLinkedToWorkOrder = true;
            var singleWo = await _context.WorkOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.WorkOrderNo == entity.WorkOrderNo);
            if (singleWo != null)
            {
                entity.SalesOrderNo = singleWo.SalesOrderNo;
                entity.OrderItemIds = singleWo.OrderItemIds;
            }
        }
        else
        {
            entity.IsLinkedToWorkOrder = false;
        }

        // 定尺切割长度匹配标识（生产批号为主 + 工单号兜底解析关联，长度映射一次取全表；仅成品库 FG 核查）
        var assoc = await ResolveAssociationAsync(entity);
        var lengthMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();
        entity.CutLengthMatchType = ComputeCutLengthMatch(warehouse.Code, entity.MaterialType, entity.LengthStatus, entity.MinLength, lengthMaps, assoc);

        // 定尺切割长度匹配硬校验（仅自动填充第2种「检验入库」按生产批号时启用，长度必须命中工单号定尺集合）
        EnforceCutLengthMatch(request.EnforceCutLengthMatch, warehouse.Code, entity, assoc, lengthMaps);

        _context.InventoryBatches.Add(entity);
        await _context.SaveChangesAsync();

        // 订单类成品（OrderFinished/CriticalFinished）入库 → 定尺联通视图 G5 成品入库聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (entity.MaterialType == InventoryMaterialTypes.OrderFinished
            || entity.MaterialType == InventoryMaterialTypes.CriticalFinished)
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 入库一致性通知（仅提醒）
        await CheckInboundConsistencyAndNotifyAsync(entity);

        // 入库触发批次完成推进（主生产批号 + 附加生产批号：混合包内每个批号都应视为已入库）
        foreach (var pbn in CollectRelatedBatchNos(entity))
            await TryCompleteProductionBatchAsync(pbn);

        await TrySyncSourceOrderAsync(entity.SourceOrderNo);
        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);

        return BatchToDto(entity);
    }

    // ========== 来源单工单号硬校验（2026-11-10） ==========
    // 规则（用户拍板，仅「采购 / 委外」两种来源生效）：
    //   ① 来源单有工单号 → 入库批的工单号必须与之完全一致；
    //   ② 来源单无工单号（备料）→ 入库批的工单号必须为空。
    // 采购取 PurchaseOrder.SourceWorkOrderNo；委外按（来源单号 + 序号）取 SubcontractReturnItem.SourceWorkOrderNo。
    // 来源单查不到时不在此拦截（沿用既有的「来源单不存在」告警）。

    private static bool IsSourceOrderBoundInbound(InboundSource? source)
        => source is InboundSource.Purchase or InboundSource.Subcontract;

    private static string? NormalizeWorkOrderNo(string? workOrderNo)
        => string.IsNullOrWhiteSpace(workOrderNo) || workOrderNo.Trim() == WorkOrderNoSentinel.NotWorkOrder
            ? null
            : workOrderNo.Trim();

    private static string BuildSourceOrderKey(string sourceOrderNo, int? sequence)
        => sequence.HasValue ? $"{sourceOrderNo}|{sequence.Value}" : sourceOrderNo;

    private static void EnsureInboundWorkOrderNoMatches(
        string sourceOrderNo, string? expectedWorkOrderNo, string? actualWorkOrderNo, string? rowPrefix = null)
    {
        var expected = NormalizeWorkOrderNo(expectedWorkOrderNo);
        var actual = NormalizeWorkOrderNo(actualWorkOrderNo);
        if (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)) return;

        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";
        throw new BusinessException(expected == null
            ? $"{prefix}来源单「{sourceOrderNo}」没有工单号（备料入库），入库批的工单号必须为空，当前为「{actual}」"
            : actual == null
                ? $"{prefix}来源单「{sourceOrderNo}」的工单号为「{expected}」，入库批的工单号不能为空"
                : $"{prefix}入库批的工单号「{actual}」与来源单「{sourceOrderNo}」的工单号「{expected}」不一致，必须完全一致");
    }

    /// <summary>物料类型硬校验：入库批物料类型必须与来源单（采购单 / 委外明细）的物料类别一致。</summary>
    private static void EnsureInboundMaterialTypeMatches(
        string sourceOrderNo, string? expectedMaterialCategory, string? actualMaterialType, string? rowPrefix = null)
    {
        var expected = InventoryMaterialTypes.Normalize(expectedMaterialCategory);
        var actual = InventoryMaterialTypes.Normalize(actualMaterialType);
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(actual)) return;
        if (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)) return;

        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";
        throw new BusinessException(
            $"{prefix}入库批的物料类型「{EnumHelper.GetDisplayName<MaterialType>(actual)}」与来源单「{sourceOrderNo}」的物料类别「{EnumHelper.GetDisplayName<MaterialType>(expected)}」不一致，必须一致");
    }

    /// <summary>
    /// 单条路径：查来源单解析期望工单号与物料类别。
    /// 仅「非采购/委外」或来源单号为空时不校验；采购/委外单号一旦填写必须真实存在，
    /// 委外还必须填写序号且明细存在——否则抛 BusinessException（防止乱填来源单号绕过校验）。
    /// </summary>
    private async Task<(bool Found, string? ExpectedWorkOrderNo, string? ExpectedMaterialCategory)> ResolveExpectedWorkOrderNoAsync(
        InboundSource? source, string? sourceOrderNo, int? sourceOrderSequence)
    {
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo))
            return (false, null, null);

        var no = sourceOrderNo.Trim();

        if (source == InboundSource.Purchase)
        {
            var po = await _context.PurchaseOrders.AsNoTracking()
                .Where(p => p.OrderNo == no)
                .Select(p => new { p.SourceWorkOrderNo, p.MaterialCategory })
                .FirstOrDefaultAsync();
            if (po == null)
                throw new BusinessException($"采购单「{no}」不存在，不能作为入库来源单");
            return (true, po.SourceWorkOrderNo, po.MaterialCategory);
        }

        // 委外：工单号/物料类别挂在明细行（序号）上，缺序号无法判定 → 必须填写
        if (!sourceOrderSequence.HasValue)
            throw new BusinessException($"委外入库必须填写委外序号：来源单「{no}」的工单号与物料类别按序号挂在明细行上");

        var subId = await _context.SubcontractOrders.AsNoTracking()
            .Where(o => o.OrderNo == no)
            .Select(o => (int?)o.Id)
            .FirstOrDefaultAsync();
        if (subId == null)
            throw new BusinessException($"委外单「{no}」不存在，不能作为入库来源单");

        var item = await _context.SubcontractReturnItems.AsNoTracking()
            .Where(ri => ri.SubcontractOrderId == subId.Value && ri.Sequence == sourceOrderSequence.Value)
            .Select(ri => new { ri.SourceWorkOrderNo, ri.MaterialCategory })
            .FirstOrDefaultAsync();
        if (item == null)
            throw new BusinessException($"委外单「{no}」中不存在序号 {sourceOrderSequence.Value} 的明细");
        return (true, item.SourceWorkOrderNo, item.MaterialCategory);
    }

    /// <summary>批量路径预载结果：映射表 + 「已存在的采购单号 / 委外单号 / 委外明细键」用于识别乱填。</summary>
    private sealed class SourceOrderLookup
    {
        public Dictionary<string, (string? WorkOrderNo, string? MaterialCategory)> Map { get; } =
            new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PurchaseNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SubcontractNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SubcontractItemKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>批量路径：一次预载「来源单（+序号）→ 期望工单号 + 物料类别」，避免逐行 N+1 查询。</summary>
    private async Task<SourceOrderLookup> BuildExpectedWorkOrderLookupAsync(
        IEnumerable<(InboundSource? Source, string? SourceOrderNo, int? SourceOrderSequence)> items)
    {
        var lookup = new SourceOrderLookup();
        var list = items
            .Where(i => IsSourceOrderBoundInbound(i.Source) && !string.IsNullOrWhiteSpace(i.SourceOrderNo))
            .ToList();
        if (list.Count == 0) return lookup;

        var purchaseNos = list.Where(i => i.Source == InboundSource.Purchase)
            .Select(i => i.SourceOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (purchaseNos.Count > 0)
        {
            var pos = await _context.PurchaseOrders.AsNoTracking()
                .Where(p => purchaseNos.Contains(p.OrderNo))
                .Select(p => new { p.OrderNo, p.SourceWorkOrderNo, p.MaterialCategory })
                .ToListAsync();
            foreach (var po in pos)
            {
                lookup.PurchaseNos.Add(po.OrderNo);
                lookup.Map[BuildSourceOrderKey(po.OrderNo, null)] = (po.SourceWorkOrderNo, po.MaterialCategory);
            }
        }

        // 委外：收集全部委外单号（含缺序号的），用于区分「单不存在」与「序号不存在」
        var subNos = list.Where(i => i.Source == InboundSource.Subcontract)
            .Select(i => i.SourceOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (subNos.Count > 0)
        {
            var subs = await _context.SubcontractOrders.AsNoTracking()
                .Where(o => subNos.Contains(o.OrderNo))
                .Select(o => new { o.Id, o.OrderNo })
                .ToListAsync();
            if (subs.Count > 0)
            {
                var subIds = subs.Select(s => s.Id).ToList();
                var subItems = await _context.SubcontractReturnItems.AsNoTracking()
                    .Where(ri => subIds.Contains(ri.SubcontractOrderId))
                    .Select(ri => new { ri.SubcontractOrderId, ri.Sequence, ri.SourceWorkOrderNo, ri.MaterialCategory })
                    .ToListAsync();
                var itemsBySub = subItems.ToLookup(x => x.SubcontractOrderId);
                foreach (var sub in subs)
                {
                    lookup.SubcontractNos.Add(sub.OrderNo);
                    foreach (var it in itemsBySub[sub.Id])
                    {
                        var key = BuildSourceOrderKey(sub.OrderNo, it.Sequence);
                        lookup.SubcontractItemKeys.Add(key);
                        lookup.Map[key] = (it.SourceWorkOrderNo, it.MaterialCategory);
                    }
                }
            }
        }

        return lookup;
    }

    /// <summary>
    /// 批量路径解析期望值：来源单号乱填 / 委外缺序号 / 委外序号不存在 → 抛 BusinessException（带行号）。
    /// 仅「非采购/委外」或来源单号为空时返回 default（不校验）。
    /// </summary>
    private static (string? WorkOrderNo, string? MaterialCategory) ResolveExpectedFromLookup(
        SourceOrderLookup lookup,
        InboundSource? source, string? sourceOrderNo, int? sourceOrderSequence,
        string? rowPrefix = null)
    {
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return default;

        var no = sourceOrderNo.Trim();
        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";

        if (source == InboundSource.Purchase)
        {
            if (!lookup.PurchaseNos.Contains(no))
                throw new BusinessException($"{prefix}采购单「{no}」不存在，不能作为入库来源单");
            return lookup.Map[BuildSourceOrderKey(no, null)];
        }

        if (!sourceOrderSequence.HasValue)
            throw new BusinessException($"{prefix}委外入库必须填写委外序号：来源单「{no}」的工单号与物料类别按序号挂在明细行上");
        if (!lookup.SubcontractNos.Contains(no))
            throw new BusinessException($"{prefix}委外单「{no}」不存在，不能作为入库来源单");

        var key = BuildSourceOrderKey(no, sourceOrderSequence);
        if (!lookup.SubcontractItemKeys.Contains(key))
            throw new BusinessException($"{prefix}委外单「{no}」中不存在序号 {sourceOrderSequence.Value} 的明细");
        return lookup.Map[key];
    }

    private static void EnsureInboundWorkOrderNoMatchesFromLookup(
        SourceOrderLookup lookup,
        InboundSource? source, string? sourceOrderNo, int? sourceOrderSequence,
        string? actualWorkOrderNo, string? rowPrefix = null)
    {
        var expected = ResolveExpectedFromLookup(lookup, source, sourceOrderNo, sourceOrderSequence, rowPrefix);
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;
        EnsureInboundWorkOrderNoMatches(sourceOrderNo!.Trim(), expected.WorkOrderNo, actualWorkOrderNo, rowPrefix);
    }

    private static void EnsureInboundMaterialTypeMatchesFromLookup(
        SourceOrderLookup lookup,
        InboundSource? source, string? sourceOrderNo, int? sourceOrderSequence,
        string? actualMaterialType, string? rowPrefix = null)
    {
        var expected = ResolveExpectedFromLookup(lookup, source, sourceOrderNo, sourceOrderSequence, rowPrefix);
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;
        EnsureInboundMaterialTypeMatches(sourceOrderNo!.Trim(), expected.MaterialCategory, actualMaterialType, rowPrefix);
    }

    public async Task<BatchInboundResult> BatchInboundAsync(BatchInboundRequest request)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId);

        if (warehouse == null)
            throw new BusinessException("仓库不存在");

        var results = new List<string>();
        var createdEntities = new List<InventoryBatch>();
        var productionBatchNos = new List<string?>();
        var workOrderNos = new List<string?>();
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                var batchNos = await GenerateBatchNoSequenceAsync(request.Rows.Count);

                var distinctWoNos = request.Rows
                    .Select(r => r.WorkOrderNo ?? request.WorkOrderNo)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Distinct()
                    .ToList();
                var workOrders = distinctWoNos.Count > 0
                    ? await _context.WorkOrders
                        .AsNoTracking()
                        .Where(w => distinctWoNos.Contains(w.WorkOrderNo))
                        .ToDictionaryAsync(w => w.WorkOrderNo, w => w)
                    : new Dictionary<string, WoEntity>();

                // 预载生产批次字典（生产批号为主关联解析）+ 定尺长度映射一次取全表
                var distinctBatchNos = request.Rows
                    .Select(r => r.ProductionBatchNo ?? request.ProductionBatchNo)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .ToList();
                var productionBatches = distinctBatchNos.Count > 0
                    ? await _context.ProductionBatches.AsNoTracking()
                        .Where(b => distinctBatchNos.Contains(b.ProductionBatchNo))
                        .ToDictionaryAsync(b => b.ProductionBatchNo, b => b, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, ProductionBatch>();
                var lengthMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();

                // 来源单工单号硬校验：一次预载「来源单（+序号）→ 期望工单号」
                var expectedWorkOrderLookup = await BuildExpectedWorkOrderLookupAsync(request.Rows.Select(r =>
                    (r.InboundSource ?? request.InboundSource,
                     r.SourceOrderNo ?? request.SourceOrderNo,
                     r.SourceOrderSequence ?? request.SourceOrderSequence)));

                for (int i = 0; i < request.Rows.Count; i++)
                {
                    var row = request.Rows[i];
                    var batchNo = batchNos[i];

                    var rowMainBatchNo = row.ProductionBatchNo ?? request.ProductionBatchNo;
                    var rowAdditionalEntries = BuildAdditionalBatchEntries(
                        row.AdditionalBatchEntries, warehouse.Code, rowMainBatchNo, row.InitialQuantity, i + 1);

                    var entity = new InventoryBatch
                    {
                        InventoryBatchNo = batchNo,
                        WarehouseId = request.WarehouseId,
                        MaterialType = (row.MaterialType ?? request.MaterialType)?.ToString() ?? string.Empty,
                        PlantGrade = row.PlantGrade ?? request.PlantGrade ?? string.Empty,
                        Specification = row.Specification ?? request.Specification ?? string.Empty,
                        InboundSource = (row.InboundSource ?? request.InboundSource).ToString() ?? string.Empty,
                        SourceName = row.SourceName ?? request.SourceName ?? string.Empty,
                        InboundDate = request.InboundDate ?? DateTime.Today,
                        HeatNo = row.HeatNo ?? request.HeatNo,
                        ProductionBatchNo = rowMainBatchNo,
                        AdditionalBatchEntries = rowAdditionalEntries,
                        LengthStatus = (row.LengthStatus ?? request.LengthStatus)?.ToString(),
                        MinLength = row.MinLength ?? request.MinLength,
                        MaxLength = row.MaxLength ?? request.MaxLength,
                        InitialQuantity = row.InitialQuantity,
                        InitialWeight = row.InitialWeight,
                        UnitWeight = row.UnitWeight ?? request.UnitWeight,
                        Meters = row.Meters ?? request.Meters,
                        RemainingMeters = row.Meters ?? request.Meters,
                        RemainingQuantity = row.InitialQuantity,
                        RemainingWeight = row.InitialWeight,
                        ActualSpecification = row.ActualSpecification ?? request.ActualSpecification,
                        ManufacturingStatus = (row.ManufacturingStatus ?? request.ManufacturingStatus)?.ToString(),
                        ManufacturingStatusAppendix = row.ManufacturingStatusAppendix ?? request.ManufacturingStatusAppendix,
                        LocationArea = row.LocationArea ?? request.LocationArea,
                        LocationRack = row.LocationRack ?? request.LocationRack,
                        Remark = row.Remark,
                        DefectReason = row.DefectReason ?? request.DefectReason,
                        LiabilityType = row.LiabilityType ?? request.LiabilityType,
                        OriginalSupplier = row.OriginalSupplier ?? request.OriginalSupplier,
                        TagNo = row.TagNo ?? request.TagNo,
                        DefectRemark = row.DefectRemark ?? request.DefectRemark,
                        IsLinkedToWorkOrder = row.IsLinkedToWorkOrder ?? false,
                        WorkOrderNo = row.WorkOrderNo,
                        SalesOrderNo = row.SalesOrderNo,
                        OrderItemIds = row.OrderItemIds,
                        SourceOrderNo = row.SourceOrderNo ?? request.SourceOrderNo,
                        SourceOrderSequence = row.SourceOrderSequence ?? request.SourceOrderSequence
                    };

                    AutoFillWorkOrderInfo(entity, workOrders);

                    // 来源单工单号硬校验：来源单有工单号 → 必须一致；无工单号（备料）→ 必须为空
                    EnsureInboundWorkOrderNoMatchesFromLookup(expectedWorkOrderLookup,
                        row.InboundSource ?? request.InboundSource,
                        row.SourceOrderNo ?? request.SourceOrderNo,
                        row.SourceOrderSequence ?? request.SourceOrderSequence,
                        entity.WorkOrderNo, $"第 {i + 1} 行");

                    // 物料类型硬校验：必须与来源单物料类别一致
                    EnsureInboundMaterialTypeMatchesFromLookup(expectedWorkOrderLookup,
                        row.InboundSource ?? request.InboundSource,
                        row.SourceOrderNo ?? request.SourceOrderNo,
                        row.SourceOrderSequence ?? request.SourceOrderSequence,
                        entity.MaterialType, $"第 {i + 1} 行");

                    // 定尺切割长度匹配标识（生产批号为主 + 工单号兜底；仅成品库 FG 核查）
                    var rowAssoc = await ResolveAssociationAsync(entity, productionBatches, workOrders);
                    entity.CutLengthMatchType = ComputeCutLengthMatch(warehouse.Code, entity.MaterialType, entity.LengthStatus, entity.MinLength, lengthMaps, rowAssoc);

                    // 定尺切割长度匹配硬校验（仅自动填充第2种「检验入库」按生产批号时启用，长度必须命中工单号定尺集合）
                    EnforceCutLengthMatch(request.EnforceCutLengthMatch, warehouse.Code, entity, rowAssoc, lengthMaps, rowNumber: i + 1);

                    _context.InventoryBatches.Add(entity);
                    createdEntities.Add(entity);
                    results.Add(batchNo);
                    productionBatchNos.Add(rowMainBatchNo);
                    if (rowAdditionalEntries != null)
                        productionBatchNos.AddRange(
                            BatchEntryHelper.Parse(rowAdditionalEntries).Select(e => e.ProductionBatchNo));
                    workOrderNos.Add(row.WorkOrderNo);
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

        // 订单类成品批量入库 → 定尺联通视图 G5 成品入库聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (createdEntities.Any(e => e.MaterialType == InventoryMaterialTypes.OrderFinished
            || e.MaterialType == InventoryMaterialTypes.CriticalFinished))
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 入库一致性通知（仅提醒）
        foreach (var created in createdEntities)
            await CheckInboundConsistencyAndNotifyAsync(created);

        // 入库触发批次完成推进（去重）
        foreach (var pbn in productionBatchNos.Where(n => !string.IsNullOrWhiteSpace(n))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            await TryCompleteProductionBatchAsync(pbn!);

        // 去重同步所有关联的来源单号
        var sourceOrderNos = request.Rows
            .Select(r => r.SourceOrderNo ?? request.SourceOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();
        foreach (var son in sourceOrderNos)
            await TrySyncSourceOrderAsync(son);

        // 去重刷新工单执行状况（按工单号）
        foreach (var won in workOrderNos.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
            await TryRefreshExecutionSummaryAsync(won!);

        return new BatchInboundResult
        {
            SuccessCount = results.Count,
            InventoryBatchNos = results
        };
    }

    public async Task<InventoryBatchDto> UpdateInventoryBatchAsync(int id, UpdateInventoryBatchRequest request)
    {
        var entity = await _context.InventoryBatches
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException("入库批次不存在");

        // 变更前的生产批号集合（主批号 + 附加批号）：附加批号被增删后须对「旧 ∪ 新」一并重判完成状态
        var oldRelatedBatchNos = CollectRelatedBatchNos(entity).ToList();

        // 仓库编码提前取：附加生产批号仅成品库 FG 生效，后续定尺切割长度核查复用
        var updWhCode = await _context.Warehouses.AsNoTracking()
            .Where(w => w.Id == entity.WarehouseId)
            .Select(w => w.Code)
            .FirstOrDefaultAsync();

        var oldQuantity = entity.InitialQuantity;
        var oldWeight = entity.InitialWeight;
        var oldMeters = entity.Meters;
        var oldRemainingMeters = entity.RemainingMeters;
        // 变更前是否订单类成品（OrderFinished/CriticalFinished，参与定尺联通视图 G5 聚合），物料类型可在此翻转（2026-09-08 缓存新鲜度治理）
        var wasAffectsFixedLengthView = entity.MaterialType == InventoryMaterialTypes.OrderFinished
            || entity.MaterialType == InventoryMaterialTypes.CriticalFinished;

        // 仅允许变更 Group 3（手动输入）字段，Group 1（来源信息）和 Group 2（自动填充）只读
        entity.InventoryBatchNo = request.InventoryBatchNo ?? entity.InventoryBatchNo;
        if (request.InboundDate.HasValue) entity.InboundDate = request.InboundDate.Value;
        entity.HeatNo = request.HeatNo ?? entity.HeatNo;
        entity.LengthStatus = request.LengthStatus?.ToString() ?? entity.LengthStatus;
        entity.MinLength = request.MinLength ?? entity.MinLength;
        entity.MaxLength = request.MaxLength ?? entity.MaxLength;
        entity.UnitWeight = request.UnitWeight ?? entity.UnitWeight;
        entity.Meters = request.Meters ?? entity.Meters;
        entity.ManufacturingStatus = request.ManufacturingStatus?.ToString() ?? entity.ManufacturingStatus;
        entity.ManufacturingStatusAppendix = request.ManufacturingStatusAppendix ?? entity.ManufacturingStatusAppendix;
        entity.LocationArea = request.LocationArea ?? entity.LocationArea;
        entity.LocationRack = request.LocationRack ?? entity.LocationRack;
        entity.Remark = request.Remark ?? entity.Remark;

        // 长度值逻辑验证：定尺族（定尺 / 多种定尺）Min==Max>0，范围尺 Max>Min>0
        // ⚠️ 仅成品库 FG 强制（2026-09-08 既有规则，与入库编制页 / 入库历史更正页前端同口径）；
        //    其它仓库（原料/在制/次品）不强制最小/最大长度，避免「原料库选定尺保存时报必填」的错误拦截（2026-11-09）
        // ⚠️ 定尺判定统一走 LengthStatusExtensions.IsFixedFamily（含 MultiFixed），勿回退为 == "Fixed" 字符串比较（2026-11-09）
        var lsText = request.LengthStatus?.ToString() ?? entity.LengthStatus;
        LengthStatus? ls = Enum.TryParse<LengthStatus>(lsText, true, out var parsedLs) ? parsedLs : null;
        if (ls.HasValue && string.Equals(updWhCode, "FG", StringComparison.OrdinalIgnoreCase))
        {
            var minLen = request.MinLength ?? entity.MinLength;
            var maxLen = request.MaxLength ?? entity.MaxLength;
            if (ls.Value.IsFixedFamily())
            {
                if (!minLen.HasValue || !maxLen.HasValue)
                    throw new BusinessException("长度状态为「定尺」时，最小长度和最大长度必填");
                if (minLen.Value <= 0 || maxLen.Value <= 0)
                    throw new BusinessException("长度状态为「定尺」时，最小长度和最大长度必须大于0");
                if (minLen.Value != maxLen.Value)
                    throw new BusinessException("长度状态为「定尺」时，最小长度和最大长度必须相等");
            }
            else if (ls.Value == LengthStatus.Range)
            {
                if (!minLen.HasValue || !maxLen.HasValue)
                    throw new BusinessException("长度状态为「范围尺」时，最小长度和最大长度必填");
                if (minLen.Value <= 0)
                    throw new BusinessException("长度状态为「范围尺」时，最小长度必须大于0");
                if (maxLen.Value <= minLen.Value)
                    throw new BusinessException("长度状态为「范围尺」时，最大长度必须大于最小长度");
            }
        }

        if (request.InitialQuantity.HasValue)
        {
            var outboundTotalQty = entity.InitialQuantity - entity.RemainingQuantity;
            var newRemaining = request.InitialQuantity.Value - outboundTotalQty;
            if (newRemaining < 0)
                throw new BusinessException($"批次{entity.InventoryBatchNo}已出库{outboundTotalQty}支，新入库量{request.InitialQuantity.Value}支不足覆盖（差额{Math.Abs(newRemaining)}支），请先更正出库后再更改入库");
            entity.RemainingQuantity = newRemaining;
            entity.InitialQuantity = request.InitialQuantity.Value;
        }
        if (request.InitialWeight.HasValue)
        {
            var outboundTotalWt = entity.InitialWeight - entity.RemainingWeight;
            var newRemainingWt = request.InitialWeight.Value - outboundTotalWt;
            if (newRemainingWt < 0)
                throw new BusinessException($"批次{entity.InventoryBatchNo}已出库{outboundTotalWt:G29}kg，新入库量{request.InitialWeight.Value:G29}kg不足覆盖（差额{Math.Abs(newRemainingWt):G29}kg），请先更正出库后再更改入库");
            entity.RemainingWeight = newRemainingWt;
            entity.InitialWeight = request.InitialWeight.Value;
        }

        if (request.Meters.HasValue)
        {
            var outboundTotalM = (oldMeters ?? 0m) - (oldRemainingMeters ?? 0m);
            var newRemainingM = request.Meters.Value - outboundTotalM;
            if (newRemainingM < 0)
                throw new BusinessException($"批次{entity.InventoryBatchNo}已出库{outboundTotalM:G29}m，新米数{request.Meters.Value:G29}m不足覆盖（差额{Math.Abs(newRemainingM):G29}m），请先更正出库后再更改入库");
            entity.RemainingMeters = newRemainingM;
        }

        // 附加生产批号（仅成品库 FG 生效，其它仓库忽略）：
        // null = 不修改；空串 = 清空；其余宽松解析（全角归一/逗号分号等价）→ 严格校验格式与语义 → 归一为持久化串
        if (request.AdditionalBatchEntries != null
            && string.Equals(updWhCode, "FG", StringComparison.OrdinalIgnoreCase))
        {
            if (request.AdditionalBatchEntries.Length == 0)
            {
                entity.AdditionalBatchEntries = null;
            }
            else
            {
                var formatErrors = BatchEntryHelper.ValidateFormat(request.AdditionalBatchEntries);
                if (formatErrors.Count > 0)
                    throw new BusinessException(string.Join("；", formatErrors));

                var entries = BatchEntryHelper.Parse(request.AdditionalBatchEntries);
                // 语义校验按本次编辑后的最终值（生产批号只读，入库支数已在上面更新）
                var entryErrors = BatchEntryHelper.Validate(entries, entity.ProductionBatchNo, entity.InitialQuantity);
                if (entryErrors.Count > 0)
                    throw new BusinessException(string.Join("；", entryErrors));

                entity.AdditionalBatchEntries = BatchEntryHelper.Format(entries);
            }
        }

        // IsLinkedToWorkOrder 级联：是→否（前端发送 IsLinkedToWorkOrder=false 触发）
        // 断连前快照旧工单号：清空 WorkOrderNo 后旧工单的入库数据须一并重算
        var oldLinkedWorkOrderNo = entity.WorkOrderNo;
        if (request.IsLinkedToWorkOrder.HasValue && !request.IsLinkedToWorkOrder.Value)
        {
            entity.IsLinkedToWorkOrder = false;
            if (request.WorkOrderNo == "") entity.WorkOrderNo = null;
            if (request.SalesOrderNo == "") entity.SalesOrderNo = null;
            if (request.OrderItemIds == "") entity.OrderItemIds = null;
        }
        // IsLinkedToWorkOrder 级联：否→是（前端发送 IsLinkedToWorkOrder=true + 显式工单号触发）
        // 工单号/订单号以本次显式传入值为准（入库更正页点击「关联工单=是」时按来源匹配回填）
        else if (request.IsLinkedToWorkOrder.HasValue && request.IsLinkedToWorkOrder.Value)
        {
            entity.IsLinkedToWorkOrder = true;
            if (request.WorkOrderNo != null) entity.WorkOrderNo = request.WorkOrderNo.Length == 0 ? null : request.WorkOrderNo;
            if (request.SalesOrderNo != null) entity.SalesOrderNo = request.SalesOrderNo.Length == 0 ? null : request.SalesOrderNo;
            if (request.OrderItemIds != null) entity.OrderItemIds = request.OrderItemIds.Length == 0 ? null : request.OrderItemIds;
        }

        // 前端显式传入 MaterialType 时触发物料变更（FG 级联）
        if (request.MaterialType.HasValue)
        {
            entity.MaterialType = request.MaterialType.Value.ToString();
        }

        // 来源单硬校验：工单号必须一致 + 物料类型必须与来源单物料类别一致
        if (EnumHelper.TryParse<InboundSource>(entity.InboundSource) is { } updInboundSource)
        {
            var (updSourceFound, updExpectedWorkOrderNo, updExpectedMaterialCategory) = await ResolveExpectedWorkOrderNoAsync(
                updInboundSource, entity.SourceOrderNo, entity.SourceOrderSequence);
            if (updSourceFound)
            {
                EnsureInboundWorkOrderNoMatches(entity.SourceOrderNo!, updExpectedWorkOrderNo, entity.WorkOrderNo);
                EnsureInboundMaterialTypeMatches(entity.SourceOrderNo!, updExpectedMaterialCategory, entity.MaterialType);
            }
        }

        // 定尺切割长度匹配核查（内联编辑核查条件：生产批次 + 工单号 都非空 才核查；否则标识清空）
        var updAssoc = await ResolveAssociationAsync(entity);
        var updMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();
        var hasBothLinks = !string.IsNullOrEmpty(entity.ProductionBatchNo) && !string.IsNullOrEmpty(entity.WorkOrderNo);
        if (hasBothLinks
            && string.Equals(updWhCode, "FG", StringComparison.OrdinalIgnoreCase)
            && entity.LengthStatus.IsFixedFamily()
            && !string.IsNullOrEmpty(entity.MaterialType) && _orderMaterialTypes.Contains(entity.MaterialType)
            && !string.IsNullOrEmpty(updAssoc) && entity.MinLength.HasValue && entity.MinLength.Value > 0)
        {
            var woLengths = updMaps.ByWorkOrderNo.GetValueOrDefault(updAssoc, new HashSet<decimal>());
            if (!woLengths.Contains(entity.MinLength.Value))
                throw new BusinessException($"定尺长度 {entity.MinLength.Value:G29}mm 不在工单号（{updAssoc}）的定尺长度要求内，无法保存");
        }

        await _context.SaveChangesAsync();

        // 定尺切割长度匹配标识重算（长度状态/最小长度可能已变更；仅成品库 FG 核查；生产批次+工单号任一缺失 → 清空）
        var matchValue = hasBothLinks
            ? ComputeCutLengthMatch(updWhCode, entity.MaterialType, entity.LengthStatus, entity.MinLength, updMaps, updAssoc)
            : null;
        if (entity.CutLengthMatchType != matchValue)
        {
            entity.CutLengthMatchType = matchValue;
            await _context.SaveChangesAsync();
        }

        // 订单类成品入库信息变更（物料类型翻转/工单关联断连/数量长度改动任一路径）→ 定尺联通视图 G5 聚合源变化，主动失效（2026-09-08 缓存新鲜度治理）
        var nowAffectsFixedLengthView = entity.MaterialType == InventoryMaterialTypes.OrderFinished
            || entity.MaterialType == InventoryMaterialTypes.CriticalFinished;
        if (wasAffectsFixedLengthView || nowAffectsFixedLengthView)
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 入库一致性通知（仅提醒）
        await CheckInboundConsistencyAndNotifyAsync(entity);

        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        // 断开工单关联（WorkOrderNo 被清空）时旧工单的入库数据须一并重算
        if (!string.IsNullOrEmpty(oldLinkedWorkOrderNo)
            && !string.Equals(oldLinkedWorkOrderNo, entity.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
            await TryRefreshExecutionSummaryAsync(oldLinkedWorkOrderNo);
        // 批次完成状态重判：附加生产批号增删会改变「该批号是否已入库」的判定，
        // 故对「旧 ∪ 新」涉及的全部生产批次走权威双向重判（有入库 → 完成；无入库 → 回退在产/成检）
        var relatedBatchNos = CollectRelatedBatchNos(entity).ToList();
        await TryRefreshBatchTrackingForBatchNosAsync(oldRelatedBatchNos.Concat(relatedBatchNos));

        await TrySyncSourceOrderAsync(entity.SourceOrderNo);

        var dto = BatchToDto(entity);
        return dto;
    }

    public async Task HardDeleteInventoryBatchAsync(int id)
    {
        var entity = await _context.InventoryBatches
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException("入库批次不存在");

        var hasOutbounds = await _context.OutboundRecords
            .AnyAsync(r => r.InventoryBatchId == id);
        if (hasOutbounds)
            throw new BusinessException($"批次{entity.InventoryBatchNo}存在出库记录，无法直接删除。请先在出库历史中删除关联的出库记录后重试");

        // 已被生产批次合并投料/领料引用（FK NoAction）→ 禁止删除，避免破坏领料追溯
        var referencedByProduction = await _context.ProductionBatchInventories
            .AnyAsync(x => x.InventoryBatchId == id);
        if (referencedByProduction)
            throw new BusinessException($"批次{entity.InventoryBatchNo}已被生产批次合并投料领用，无法直接删除");

        var sourceOrderNo = entity.SourceOrderNo;
        var workOrderNo = entity.WorkOrderNo;
        var productionBatchNo = entity.ProductionBatchNo;
        // 删除前是否订单类成品（参与定尺联通视图 G5 成品入库聚合），删除后须主动失效（2026-09-08 缓存新鲜度治理）
        var wasAffectsFixedLengthView = entity.MaterialType == InventoryMaterialTypes.OrderFinished
            || entity.MaterialType == InventoryMaterialTypes.CriticalFinished;
        _context.InventoryBatches.Remove(entity);
        await _context.SaveChangesAsync();

        if (wasAffectsFixedLengthView)
            _fixedLengthWorkOrderService.InvalidateCaches();

        await TryRefreshExecutionSummaryAsync(workOrderNo);
        await TrySyncSourceOrderAsync(sourceOrderNo);

        // 回退批次状态/跟踪字段（不限定"最后一条入库"：多条入库删除一条且该条是唯一"匹配制造物品"的入库时，
        // hasWarehouse 也会变化，需重算；RefreshBatchTrackingFieldsAsync 幂等，无条件调用更安全）
        if (!string.IsNullOrEmpty(productionBatchNo))
        {
            var batch = await _context.ProductionBatches
                .FirstOrDefaultAsync(b => b.ProductionBatchNo == productionBatchNo);
            if (batch != null)
            {
                // 按生产批次权威工单号刷新执行摘要（入库批次 WorkOrderNo 可能为空），并在批次状态/完成档位
                // 变化后同步刷新用料计划总览（产能工量依赖 Status==Completed 的批次有效产出）
                await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);
                await TryRefreshListSummaryAsync(batch.SalesOrderNo);
            }
        }
    }

    private async Task<string> GenerateBatchNoAsync()
    {
        await _batchNoLock.WaitAsync();
        try
        {
            var today = DateTime.Now.ToString("yyMMdd");
            var prefix = $"CK{today}";

            var lastBatch = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.InventoryBatchNo.StartsWith(prefix))
                .OrderByDescending(b => b.InventoryBatchNo)
                .FirstOrDefaultAsync();

            int sequence = 1;
            if (lastBatch != null && int.TryParse(lastBatch.InventoryBatchNo[^3..], out var lastSeq))
            {
                sequence = lastSeq + 1;
            }

            return $"{prefix}{sequence:D3}";
        }
        finally
        {
            _batchNoLock.Release();
        }
    }

    private async Task<List<string>> GenerateBatchNoSequenceAsync(int count)
    {
        await _batchNoLock.WaitAsync();
        try
        {
            var today = DateTime.Now.ToString("yyMMdd");
            var prefix = $"CK{today}";

            var lastBatch = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.InventoryBatchNo.StartsWith(prefix))
                .OrderByDescending(b => b.InventoryBatchNo)
                .FirstOrDefaultAsync();

            int sequence = 1;
            if (lastBatch != null && int.TryParse(lastBatch.InventoryBatchNo[^3..], out var lastSeq))
            {
                sequence = lastSeq + 1;
            }

            var results = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                results.Add($"{prefix}{sequence + i:D3}");
            }
            return results;
        }
        finally
        {
            _batchNoLock.Release();
        }
    }
}
