using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;
using MES.Core.Helpers;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Warehouse;
using MES.Services.Helpers;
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
    private readonly IConfigParameterService? _configService;
    private readonly INumberingRuleConfigService? _numberingRuleService;
    private readonly IOperationLogService? _operationLogService;
    private static readonly SemaphoreSlim _batchNoLock = new(1, 1);

    private static InventoryBatchDto BatchToDto(
        InventoryBatch b,
        OrderMatch? orderMatch = null,
        string? standardGrade = null,
        string? salesOrderNo = null,
        string? orderItemIds = null) => new()
    {
        Id = b.Id,
        InventoryBatchNo = b.InventoryBatchNo,
        WarehouseId = b.WarehouseId,
        MaterialForm = b.MaterialForm,
        QualityStatus = b.QualityStatus,
        OrderMatch = orderMatch,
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
        ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
        ManufacturingStatusAppendix = b.ManufacturingStatusAppendix,
        LocationArea = b.LocationArea,
        LocationRack = b.LocationRack,
        Remark = b.Remark,
        WorkOrderNo = b.WorkOrderNo,
        SalesOrderNo = salesOrderNo,
        OrderItemIds = orderItemIds,
        SourceOrderNo = b.SourceOrderNo,
        SourceOrderSequence = b.SourceOrderSequence,
        CreatedBy = b.CreatedBy,
        CreatedTime = b.CreatedTime,
        UpdatedBy = b.UpdatedBy,
        UpdatedTime = b.UpdatedTime
    };

    /// <summary>
    /// 按批次所属工单取快照：成品归属（非成品管 → null 显示「-」；无工单/工单不存在 → 备料）
    /// + 标准牌号（只要有工单号就取工单快照，不限成品）
    /// + 订单号/项次（由工单号实时派生，不落库）。
    /// </summary>
    private async Task<(OrderMatch? Match, string? StandardGrade, string? SalesOrderNo, string? OrderItemIds)>
        ResolveWorkOrderSnapshotAsync(InventoryBatch b)
    {
        DeliveryState? woState = null;
        string? woAppendix = null;
        string? standardGrade = null;
        string? salesOrderNo = null;
        string? orderItemIds = null;
        if (!string.IsNullOrWhiteSpace(b.WorkOrderNo))
        {
            var wo = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => w.WorkOrderNo == b.WorkOrderNo)
                .Select(w => new { w.DeliveryState, w.DeliveryStateAppendix, w.StandardGrade, w.SalesOrderNo, w.OrderItemIds })
                .FirstOrDefaultAsync();
            if (wo != null)
            {
                woState = wo.DeliveryState;
                woAppendix = wo.DeliveryStateAppendix;
                standardGrade = wo.StandardGrade;
                salesOrderNo = wo.SalesOrderNo;
                orderItemIds = wo.OrderItemIds;
            }
        }

        var match = OrderMatchHelper.Resolve(
            b.MaterialForm,
            b.WorkOrderNo,
            EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
            b.ManufacturingStatusAppendix,
            woState,
            woAppendix);

        return (match, standardGrade, salesOrderNo, orderItemIds);
    }

    // ========== 定尺切割长度匹配标识 ==========

    /// <summary>
    /// 订单类成品（2026-11-16 阶段 6：MaterialType 已删除，由三维 + 工单号判定）。
    /// 等价于旧 MaterialType ∈ {OrderFinished, CriticalFinished}：成品管且合格且已绑定工单。
    /// 注意：备料成品（无工单号）即使定尺也不参与核查，故此处要求工单号非空。
    /// </summary>
    private static bool IsOrderFinished(MaterialForm? form, QualityStatus? quality, string? workOrderNo)
        => form == MaterialForm.Finished
           && quality == QualityStatus.Qualified
           && !string.IsNullOrEmpty(workOrderNo);

    /// <summary>是否成品库（订单成品区 FG 或备料成品区 FG_STOCK）—— 入库长度值校验适用</summary>
    private static bool IsFinishedWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.FinishedGoods, StringComparison.OrdinalIgnoreCase)
           || string.Equals(warehouseCode, WarehouseCodes.FinishedStock, StringComparison.OrdinalIgnoreCase);

    /// <summary>是否订单成品区 FG（定尺切割长度核查仅对订单成品区生效）</summary>
    private static bool IsFgWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.FinishedGoods, StringComparison.OrdinalIgnoreCase);

    /// <summary>是否成品备料库 FG_STOCK（备料成品，不绑定工单）</summary>
    private static bool IsFinishedStockWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.FinishedStock, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 定尺切割长度匹配标识计算（纯判定，ToList 后内存比较）。
    /// 适用条件：成品库(FG) + 订单类成品 + 定尺 + 关联可解析 + 长度映射存在；命中本工单号定尺集合 → 完全匹配；否则 null。
    /// 其他库房（成品备料库 / 余料库 / 成品不合格区等）即使有生产批号关联的入库也不核查（库房维度为准，与前端列显隐一致）；备料成品（无工单）亦不核查。
    /// </summary>
    private static string? ComputeCutLengthMatch(string? warehouseCode, MaterialForm? form, QualityStatus? quality,
        string? lengthStatus, decimal? minLength, FixedLengthLengthMaps? maps, string? workOrderNo)
    {
        if (!IsFgWarehouseCode(warehouseCode)) return null;
        if (!IsOrderFinished(form, quality, workOrderNo)) return null;
        if (!lengthStatus.IsFixedFamily()) return null;
        if (string.IsNullOrEmpty(workOrderNo) || maps == null) return null;

        var woLengths = maps.ByWorkOrderNo.GetValueOrDefault(workOrderNo, new HashSet<decimal>());
        return CutLengthMatchHelper.Match(woLengths, minLength)?.ToString();
    }

    /// <summary>
    /// 解析入库批次的归属工单：工单号为主 → 工单；生产批号兜底 → 生产批次。
    /// <para>2026-11-19 借料：生产批号仍属 A 工单，但入库 / 发货按归属工单 B；
    /// 归属工单号解析不到（如「非工单」哨兵）时回落生产批次工单。</para>
    /// 支持传入预载字典避免 N+1；未传则逐条查询。返回 null 表示两者皆不可解析。
    /// </summary>
    private async Task<string?> ResolveAssociationAsync(InventoryBatch entity,
        Dictionary<string, ProductionBatch>? batchDict = null, Dictionary<string, WoEntity>? workOrderDict = null)
    {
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

        return null;
    }

    /// <summary>
    /// 订单成品的归属工单必须真实存在（2026-11-19 借料）。
    /// <para>否则库存列表按 <c>OrderMatchHelper.Resolve</c> 判「备料」、入库侧按 <see cref="IsOrderFinished"/> 判「订单成品」，
    /// 两种口径打架；且悬空工单的定尺集合为空，任何长度都入不了库。</para>
    /// <para>仅对订单成品（成品+合格+工单号非空）校验，荒管/外购等其它路径不受影响。</para>
    /// </summary>
    private async Task EnsureOrderFinishedWorkOrderExistsAsync(InventoryBatch entity, string? rowPrefix = null)
    {
        if (!IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo)) return;
        var exists = await _context.WorkOrders.AsNoTracking()
            .AnyAsync(w => w.WorkOrderNo == entity.WorkOrderNo);
        if (!exists)
            throw new BusinessException($"{rowPrefix}归属工单「{entity.WorkOrderNo}」不存在，请核对工单号后重试");
    }

    /// <summary>
    /// 订单成品区（FG）入库的归属工单号：一律由服务端按权威源覆写，不采信请求值（2026-11-24）。
    /// <para>
    /// 权威源优先级：成品包装记录快照 → 生产批次工单。
    /// 包装记录优先是为了不破坏「借料」—— 生产批号仍属 A 工单，而包装时指定的归属工单 B
    /// 才是这笔入库的归属（2026-11-19 借料模型）。
    /// 两者均解析不到时返回 null，工单号保持为空（按备料口径处理）。
    /// </para>
    /// </summary>
    private async Task<string?> ResolveFgWorkOrderNoAsync(
        string? packagingNo, string? productionBatchNo,
        Dictionary<string, ProductionBatch>? batchDict = null,
        Dictionary<string, string?>? packagingWorkOrderDict = null)
    {
        if (!string.IsNullOrWhiteSpace(packagingNo))
        {
            string? packagingWorkOrderNo = null;
            if (packagingWorkOrderDict != null)
            {
                packagingWorkOrderDict.TryGetValue(packagingNo!, out packagingWorkOrderNo);
            }
            else
            {
                packagingWorkOrderNo = await _context.FinishedPackagingRecords.AsNoTracking()
                    .Where(r => r.PackagingNo == packagingNo)
                    .Select(r => r.WorkOrderNo)
                    .FirstOrDefaultAsync();
            }

            var fromPackaging = NormalizeWorkOrderNo(packagingWorkOrderNo);
            if (fromPackaging != null) return fromPackaging;
        }

        if (!string.IsNullOrWhiteSpace(productionBatchNo))
        {
            ProductionBatch? batch = null;
            if (batchDict != null)
                batchDict.TryGetValue(productionBatchNo!, out batch);
            else
                batch = await _context.ProductionBatches.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.ProductionBatchNo == productionBatchNo);

            return NormalizeWorkOrderNo(batch?.WorkOrderNo);
        }

        return null;
    }

    /// <summary>
    /// 定尺切割长度匹配硬校验（新建/批量入库统一口径，不依赖前端传参）：
    /// FG 订单成品区 + 订单类成品（成品 + 合格 + 工单号非空）+ 定尺族 + 生产批号非空 + 工单号可解析，
    /// 入库长度必须命中该工单号的定尺长度集合，否则抛 BusinessException 禁止入库。
    /// 备料成品（无工单）/ 非 FG 库不校验。
    /// </summary>
    private static void EnforceCutLengthMatch(string? warehouseCode, InventoryBatch entity,
        string? workOrderNo, FixedLengthLengthMaps? lengthMaps, int rowNumber = 0)
    {
        if (!IsFgWarehouseCode(warehouseCode)) return;
        if (!entity.LengthStatus.IsFixedFamily()) return;
        if (!IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo)) return;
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
        IWorkOrderListSummaryRefreshService? listSummaryService = null,
        IConfigParameterService? configService = null,
        INumberingRuleConfigService? numberingRuleService = null,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _workOrderExecutionService = workOrderExecutionService;
        _productionRecordService = productionRecordService;
        _syncService = syncService;
        _notificationService = notificationService;
        _fixedLengthWorkOrderService = fixedLengthWorkOrderService;
        _logger = logger;
        _listSummaryService = listSummaryService;
        _configService = configService;
        _numberingRuleService = numberingRuleService;
        _operationLogService = operationLogService;
    }

    /// <summary>写操作日志（失败不影响业务，仅记警告）</summary>
    private async Task LogOperationAsync(int entityId, string operationType, string? detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try
        {
            await _operationLogService.AddLogAsync("InventoryBatch", entityId, operationType, detail, entityNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作日志失败（InventoryBatch, {OperationType}, {EntityId}）", operationType, entityId);
        }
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
            // 2026-11-16 阶段 6：ProductionBatch.ManufacturingItem 改为 OrderMatch（备料/订单/临界成品，均属成品），
            // 入库批只有形态一维可比——非成品形态即与生产批次的制造物品不一致，直接跳过。
            if (entity.MaterialForm != MaterialForm.Finished)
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
    /// 仅成品库（FG 订单成品区 / FG_STOCK 备料成品区）生效，其它仓库一律忽略（2026-11-19 由 FG 放宽）。
    /// </summary>
    private static string? BuildAdditionalBatchEntries(
        List<AdditionalBatchEntryDto>? entries,
        string warehouseCode,
        string? mainProductionBatchNo,
        int totalQuantity,
        int? rowNumber)
    {
        if (entries == null || entries.Count == 0) return null;

        if (!IsFinishedWarehouseCode(warehouseCode)) return null;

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
    /// 包装编号归一：仅成品库（FG / FG_STOCK）生效，其它仓库一律忽略（2026-11-19 由 FG 放宽）。
    /// </summary>
    private static string? NormalizePackagingNo(string? packagingNo, string warehouseCode)
        => IsFinishedWarehouseCode(warehouseCode)
           && !string.IsNullOrWhiteSpace(packagingNo)
            ? packagingNo.Trim()
            : null;

    /// <summary>
    /// 写入侧校验并落物料维度（2026-11-16 阶段 6：形态 + 质量等级为必填）。
    /// 入库来源单独由 <c>InboundSource</c> 承载（字典 InboundSourceKey），不再派生产生方式。
    /// 2026-11-17：补仓库维度白名单校验（<see cref="WarehouseMaterialDimensions.IsAllowedDimension"/>），
    /// 与入库页前端同口径，避免绕开页面直调 API 写入不符合仓库维度的数据。
    /// 2026-11-19：维度扩展为「形态 / 质量等级 / 入库来源」三维（7 库互斥划分）。
    /// </summary>
    private static void ApplyMaterialDimensions(InventoryBatch entity,
        MaterialForm? form, QualityStatus? quality, string warehouseCode, string? rowPrefix = null)
    {
        if (!form.HasValue || !quality.HasValue)
        {
            var missing = !form.HasValue ? "物料形态" : "质量等级";
            throw new BusinessException($"{rowPrefix}{missing}不能为空");
        }

        // 2026-11-19：以「形态 / 质量等级 / 入库来源」三维判定仓库归属
        if (!WarehouseMaterialDimensions.IsAllowedDimension(warehouseCode, form, quality, entity.InboundSource))
            throw new BusinessException(
                $"{rowPrefix}物料维度（形态 / 质量等级 / 入库来源）不符合当前仓库（{warehouseCode}）的要求");

        entity.MaterialForm = form.Value;
        entity.QualityStatus = quality;
    }

    /// <summary>
    /// 普通入库拦截：生产批号若命中「对外加工批次」（<c>ProcessingOrderNo</c> 非空），
    /// 其成品入库应走 <c>EntrustedInventoryService</c> 的对外加工库台账，禁止落入公司库存台账（2026-11-29）。
    /// 生产批号为空或不存在对应批次时不作判定。
    /// </summary>
    private async Task EnsureNotEntrustedProcessingBatchAsync(string? productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo)) return;
        var no = productionBatchNo.Trim();
        var batch = await _context.ProductionBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == no);
        if (batch != null && WarehouseCompletionHelper.IsEntrustedProcessing(batch))
            throw new BusinessException(
                $"生产批号 {no} 为对外加工批次，成品入库请在「对外加工库-成品区入库」录入，不能走普通入库");
    }

    /// <summary>
    /// 全仓库通用：入库来源为「生产」/「检验」时，生产批号必填（2026-11-17）。
    /// 与新建入库页前端同口径，避免绕开页面直调 API 写入无生产批号的生产/检验入库。
    /// </summary>
    private static void EnsureProductionBatchNoForSource(InventoryBatch entity, string? rowPrefix = null)
    {
        var requires = string.Equals(entity.InboundSource, InboundSourceKeys.ProductionInbound, StringComparison.OrdinalIgnoreCase)
                       || string.Equals(entity.InboundSource, InboundSourceKeys.InspectionInbound, StringComparison.OrdinalIgnoreCase);
        if (!requires || !string.IsNullOrWhiteSpace(entity.ProductionBatchNo)) return;

        var sourceText = DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, entity.InboundSource)
                         ?? entity.InboundSource;
        throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，生产批号必填");
    }

    /// <summary>
    /// 六库通用：入库来源为「外购」/「委外穿孔」/「委外制成品」时，来源单号必填（2026-11-18；委外制成品 2026-11-23 补）。
    /// 与新建入库页前端同口径，避免绕开页面直调 API 写入无来源单号的入库。
    /// </summary>
    private static void EnsureSourceOrderNoForSource(InventoryBatch entity, string? rowPrefix = null)
    {
        var requires = InboundSourceKeys.IsSourceOrderBound(entity.InboundSource)
                       || string.Equals(entity.InboundSource, InboundSourceKeys.SubcontractManufacturing, StringComparison.OrdinalIgnoreCase);
        if (!requires) return;
        if (!string.IsNullOrWhiteSpace(entity.SourceOrderNo)) return;

        var sourceText = DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, entity.InboundSource)
                         ?? entity.InboundSource;
        throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，来源单号必填");
    }

    /// <summary>
    /// 全仓库通用：入库来源与「来源单号 / 生产批号」互斥（2026-11-19）。
    /// <para>
    /// 外购 / 委外穿孔 / 委外制成品 → 只准填来源单号，禁填生产批号；
    /// 生产 / 检验 → 只准填生产批号，禁填来源单号；
    /// 其它 → 两者皆禁，且「来源备注」必填（防止瞎填真实单号撞号污染采购 / 委外到货量）。
    /// </para>
    /// </summary>
    private static void EnsureSourceFieldExclusivityAndRemark(InventoryBatch entity, string? rowPrefix = null)
    {
        var sourceText = DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, entity.InboundSource)
                         ?? entity.InboundSource;
        var hasSourceOrder = !string.IsNullOrWhiteSpace(entity.SourceOrderNo);
        var hasProductionBatch = !string.IsNullOrWhiteSpace(entity.ProductionBatchNo);

        if (InboundSourceKeys.IsSourceOrderBound(entity.InboundSource)
            || string.Equals(entity.InboundSource, InboundSourceKeys.SubcontractManufacturing, StringComparison.OrdinalIgnoreCase))
        {
            if (hasProductionBatch)
                throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，不允许填写生产批号");
            return;
        }

        var productionLike = string.Equals(entity.InboundSource, InboundSourceKeys.ProductionInbound, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(entity.InboundSource, InboundSourceKeys.InspectionInbound, StringComparison.OrdinalIgnoreCase);
        if (productionLike)
        {
            if (hasSourceOrder)
                throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，不允许填写来源单号");
            return;
        }

        if (string.Equals(entity.InboundSource, InboundSourceKeys.Other, StringComparison.OrdinalIgnoreCase))
        {
            if (hasSourceOrder)
                throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，不允许填写来源单号");
            if (hasProductionBatch)
                throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，不允许填写生产批号");
            if (string.IsNullOrWhiteSpace(entity.SourceRemark))
                throw new BusinessException($"{rowPrefix}来源为「{sourceText}」时，来源备注必填");
        }
    }

    // ========== 成品包装「入库向」一包一库校验（2026-11-19） ==========

    /// <summary>预载包装编号 → 入库向（仅成品库生效；非成品库返回空字典）。</summary>
    private async Task<Dictionary<string, PackagingDestination>> LoadPackagingDestinationsAsync(
        IEnumerable<string?> packagingNos, string? warehouseCode)
    {
        var result = new Dictionary<string, PackagingDestination>(StringComparer.OrdinalIgnoreCase);
        if (!IsFinishedWarehouseCode(warehouseCode)) return result;

        var nos = packagingNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (nos.Count == 0) return result;

        var rows = await _context.FinishedPackagingRecords.AsNoTracking()
            .Where(r => nos.Contains(r.PackagingNo))
            .Select(r => new { r.PackagingNo, r.PackagingDestination })
            .ToListAsync();
        foreach (var r in rows) result[r.PackagingNo] = r.PackagingDestination;
        return result;
    }

    /// <summary>
    /// 校验包装编号的入库向与目标仓库一致：成品库只收「成品库」去向，备料库只收「备料库」去向。
    /// <para>非成品库 / 包装编号为空 / 包装记录不存在（手工录入历史包装号）时跳过。</para>
    /// </summary>
    private static void EnsurePackagingDestinationMatches(
        string? packagingNo, string? warehouseCode,
        IReadOnlyDictionary<string, PackagingDestination> destinations,
        string? rowPrefix = null)
    {
        if (!IsFinishedWarehouseCode(warehouseCode) || string.IsNullOrWhiteSpace(packagingNo)) return;
        if (!destinations.TryGetValue(packagingNo, out var actual)) return;

        var expected = IsFgWarehouseCode(warehouseCode)
            ? PackagingDestination.FinishedGoods
            : PackagingDestination.FinishedStock;
        if (actual == expected) return;

        var actualText = EnumHelper.GetDisplayName(actual);
        var warehouseText = EnumHelper.GetDisplayName(expected);
        throw new BusinessException(
            $"{rowPrefix}包装编号「{packagingNo}」的入库向为「{actualText}」，不能入「{warehouseText}」");
    }

    /// <summary>包装入库重量容差(kg)：读 PackagingThreshold/WeightTolerance，与候选查询同口径（默认 0.05）。</summary>
    private async Task<decimal> ResolvePackagingWeightToleranceAsync()
    {
        if (_configService == null) return PackagingThresholdKeys.WeightToleranceDefault;
        var map = await _configService.GetConfigMapAsync(PackagingThresholdKeys.Category);
        return PackagingThresholdKeys.ResolveWeightTolerance(
            map.TryGetValue(PackagingThresholdKeys.WeightToleranceKey, out var v) ? v : null);
    }

    /// <summary>
    /// 包装入库容量校验（2026-11-19）：同一包装编号累计入库量不得超过包装记录的量。
    /// <para>定尺族按「包装编号 + 长度」逐长度校验，另做整包总量兜底；非定尺按整包校验。</para>
    /// <para>非成品库 / 包装编号为空 / 包装记录不存在（手工录入历史包装号）时跳过。</para>
    /// <para>调用方须保证传入的是「尚未保存」的本次提交量：EF 查询看不到未 SaveChanges 的实体，
    /// 故不会把本次提交重复计入。</para>
    /// </summary>
    private async Task EnsurePackagingInboundCapacityAsync(
        IReadOnlyList<(string? PackagingNo, decimal? MinLength, decimal? MaxLength, int Quantity, decimal Weight)> items,
        string? warehouseCode)
    {
        if (!IsFinishedWarehouseCode(warehouseCode)) return;

        var normalized = items
            .Where(i => !string.IsNullOrWhiteSpace(i.PackagingNo))
            .Select(i => (PackagingNo: i.PackagingNo!.Trim(), i.MinLength, i.MaxLength, i.Quantity, i.Weight))
            .ToList();
        if (normalized.Count == 0) return;

        var weightTolerance = await ResolvePackagingWeightToleranceAsync();

        var nos = normalized.Select(i => i.PackagingNo)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var records = await _context.FinishedPackagingRecords.AsNoTracking()
            .Where(r => nos.Contains(r.PackagingNo))
            .Select(r => new { r.Id, r.PackagingNo, r.Quantity, r.Weight })
            .ToListAsync();
        if (records.Count == 0) return;

        var recordMap = records.ToDictionary(r => r.PackagingNo, StringComparer.OrdinalIgnoreCase);

        var recordIds = records.Select(r => r.Id).ToList();
        var cutLines = await _context.FinishedPackagingCutLines.AsNoTracking()
            .Where(c => recordIds.Contains(c.FinishedPackagingRecordId))
            .Select(c => new { c.FinishedPackagingRecordId, c.Length, c.Quantity })
            .ToListAsync();
        var cutLinesByRecord = cutLines
            .GroupBy(c => c.FinishedPackagingRecordId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 已入库：整包
        var inboundTotals = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.PackagingNo != null && nos.Contains(b.PackagingNo))
            .GroupBy(b => b.PackagingNo!)
            .Select(g => new
            {
                PackagingNo = g.Key,
                Quantity = g.Sum(x => x.InitialQuantity),
                Weight = g.Sum(x => x.InitialWeight)
            })
            .ToListAsync();
        var inboundTotalMap = inboundTotals.ToDictionary(x => x.PackagingNo, StringComparer.OrdinalIgnoreCase);

        // 已入库：按「包装编号 + 长度」（定尺入库行 MinLength == MaxLength）
        var inboundLineTotals = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.PackagingNo != null && nos.Contains(b.PackagingNo)
                        && b.MinLength != null && b.MaxLength != null && b.MinLength == b.MaxLength)
            .GroupBy(b => new { b.PackagingNo, b.MinLength })
            .Select(g => new
            {
                g.Key.PackagingNo,
                g.Key.MinLength,
                Quantity = g.Sum(x => x.InitialQuantity),
                Weight = g.Sum(x => x.InitialWeight)
            })
            .ToListAsync();
        var inboundLineMap = new Dictionary<(string No, decimal Length), (int Quantity, decimal Weight)>();
        foreach (var s in inboundLineTotals)
        {
            if (string.IsNullOrWhiteSpace(s.PackagingNo) || s.MinLength is null) continue;
            inboundLineMap[(s.PackagingNo.Trim().ToUpperInvariant(), s.MinLength.Value)] = (s.Quantity, s.Weight);
        }

        foreach (var group in normalized.GroupBy(i => i.PackagingNo, StringComparer.OrdinalIgnoreCase))
        {
            // 包装记录不存在（手工录入历史包装号）：不做容量校验
            if (!recordMap.TryGetValue(group.Key, out var record)) continue;
            var keyUpper = group.Key.ToUpperInvariant();

            // 定尺族：逐长度校验
            if (cutLinesByRecord.TryGetValue(record.Id, out var lines) && lines.Count > 0)
            {
                var lineLookup = lines.ToDictionary(l => l.Length);
                var byLength = group
                    .Where(i => i.MinLength.HasValue && i.MaxLength.HasValue && i.MinLength.Value == i.MaxLength.Value)
                    .GroupBy(i => i.MinLength!.Value);
                foreach (var lengthGroup in byLength)
                {
                    // 长度不属于该包装：交给下面的整包校验兜底
                    if (!lineLookup.TryGetValue(lengthGroup.Key, out var cutLine)) continue;

                    var submitted = lengthGroup.Sum(i => i.Quantity);
                    var already = inboundLineMap.TryGetValue((keyUpper, lengthGroup.Key), out var stat)
                        ? stat.Quantity
                        : 0;
                    if (already + submitted > cutLine.Quantity)
                        throw new BusinessException(
                            $"包装编号「{group.Key}」长度 {lengthGroup.Key:G29}mm 已入库 {already} 支，本次 {submitted} 支，超出包装支数 {cutLine.Quantity} 支");
                }
            }

            // 整包兜底（定尺与非定尺）：有支数按支数，否则按重量
            if (record.Quantity.HasValue)
            {
                var submittedQty = group.Sum(i => i.Quantity);
                var alreadyQty = inboundTotalMap.TryGetValue(group.Key, out var t) ? t.Quantity : 0;
                if (alreadyQty + submittedQty > record.Quantity.Value)
                    throw new BusinessException(
                        $"包装编号「{group.Key}」已入库 {alreadyQty} 支，本次 {submittedQty} 支，超出包装支数 {record.Quantity.Value} 支");
            }

            var submittedWeight = group.Sum(i => i.Weight);
            var alreadyWeight = inboundTotalMap.TryGetValue(group.Key, out var tw) ? tw.Weight : 0m;
            if (alreadyWeight + submittedWeight > record.Weight + weightTolerance)
                throw new BusinessException(
                    $"包装编号「{group.Key}」已入库 {alreadyWeight:G29} kg，本次 {submittedWeight:G29} kg，超出包装重量 {record.Weight:G29} kg");
        }
    }

    public async Task<InventoryBatchDto> GetByIdAsync(int id)
    {
        var entity = await _context.InventoryBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException("批次不存在");

        var snapshot = await ResolveWorkOrderSnapshotAsync(entity);
        return BatchToDto(entity, snapshot.Match, snapshot.StandardGrade, snapshot.SalesOrderNo, snapshot.OrderItemIds);
    }

    public async Task<InventoryBatchDto> InboundAsync(CreateInboundRequest request)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId);

        if (warehouse == null)
            throw new BusinessException("仓库不存在");

        // 免检转入确认（2026-12-05）：只能由待确认的免检转出记录发起，来源/工单号以转出记录为准
        OutboundRecord? exemptSource = null;
        if (request.SourceOutboundRecordId.HasValue)
        {
            exemptSource = await _context.OutboundRecords
                .FirstOrDefaultAsync(r => r.Id == request.SourceOutboundRecordId.Value);
            if (exemptSource == null)
                throw new BusinessException("免检转出记录不存在");
            if (exemptSource.OutboundType != OutboundType.ExemptTransferOut)
                throw new BusinessException("源记录不是免检转出");
            if (exemptSource.TargetWarehouseId != request.WarehouseId)
                throw new BusinessException("目标仓库与免检转出记录不一致");
            if (exemptSource.TargetInboundBatchId.HasValue)
                throw new BusinessException("该免检转出已确认转入，不能重复确认");

            request.InboundSource = InboundSourceKeys.ExemptTransferIn;
            // 转入订单成品区：归属工单取免检转出记录工单号；
            // 转入备料成品区：备料区不绑定工单，目标批工单号清空（2026-12-06）
            request.WorkOrderNo = IsFinishedStockWarehouseCode(warehouse.Code) ? null : exemptSource.WorkOrderNo;
        }
        else if (string.Equals(request.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessException("免检转入须由待确认的免检转出记录发起确认，不能直接新建");
        }

        var batchNo = await GenerateBatchNoAsync();

        var additionalBatchEntries = BuildAdditionalBatchEntries(
            request.AdditionalBatchEntries, warehouse.Code, request.ProductionBatchNo, request.InitialQuantity, null);

        var entity = new InventoryBatch
        {
            InventoryBatchNo = batchNo,
            WarehouseId = request.WarehouseId,
            PlantGrade = request.PlantGrade,
            Specification = request.Specification,
            InboundSource = request.InboundSource,
            SourceName = request.SourceName,
            SourceRemark = request.SourceRemark,
            ProductionType = request.ProductionType,
            InboundDate = request.InboundDate,
            HeatNo = request.HeatNo,
            ProductionBatchNo = request.ProductionBatchNo,
            AdditionalBatchEntries = additionalBatchEntries,
            PackagingNo = NormalizePackagingNo(request.PackagingNo, warehouse.Code),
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
            WorkOrderNo = request.WorkOrderNo,
            SourceOrderNo = request.SourceOrderNo,
            SourceOrderSequence = request.SourceOrderSequence
        };

        EnsureProductionBatchNoForSource(entity);
        EnsureSourceOrderNoForSource(entity);
        EnsureSourceFieldExclusivityAndRemark(entity);

        // 对外加工批次的成品入库走对外加工库台账（EntrustedInventoryBatch），禁止落入公司库存台账
        await EnsureNotEntrustedProcessingBatchAsync(entity.ProductionBatchNo);

        // 来源单硬校验：工单号必须一致 + 物料类型必须与来源单物料类别一致
        var (sourceFound, expectedWorkOrderNo, expectedMaterialCategory) = await ResolveExpectedWorkOrderNoAsync(
            request.InboundSource, request.SourceOrderNo, request.SourceOrderSequence, request.MaterialForm);

        // 委外制成品：WZ 单号必须真实存在
        await EnsureSubcontractFinishedOrderExistsAsync(request.InboundSource, request.SourceOrderNo);

        // 2026-11-19：库归属改由「形态 / 质量 / 入库来源」三维白名单判定（见 ApplyMaterialDimensions），
        // 原「FG 只收有工单号来源单 / FG_STOCK 只收备料来源单」互斥校验已删除。
        ApplyMaterialDimensions(entity, request.MaterialForm, request.QualityStatus, warehouse.Code);

        // 订单成品区：归属工单号不采信手工指定，按包装记录 / 生产批次权威源覆写（2026-11-24）
        // 免检转入例外：工单号以源免检转出记录为准（转入备料成品区时源记录工单号为空）
        if (IsFgWarehouseCode(warehouse.Code) && exemptSource == null)
            entity.WorkOrderNo = await ResolveFgWorkOrderNoAsync(entity.PackagingNo, entity.ProductionBatchNo);

        await EnsureOrderFinishedWorkOrderExistsAsync(entity);

        if (exemptSource == null)
        {
            // 「一包一库」：包装编号的入库向必须与目标仓库一致
            var packagingDestinations = await LoadPackagingDestinationsAsync(new[] { entity.PackagingNo }, warehouse.Code);
            EnsurePackagingDestinationMatches(entity.PackagingNo, warehouse.Code, packagingDestinations);

            // 包装入库容量：累计入库量不得超过包装量（定尺按长度逐条 + 整包兜底）
            // 免检转入属库间转移，不计入包装入库容量（否则会重复占用包装量）
            await EnsurePackagingInboundCapacityAsync(
                new[] { (entity.PackagingNo, entity.MinLength, entity.MaxLength, entity.InitialQuantity, entity.InitialWeight) },
                warehouse.Code);
        }

        if (sourceFound)
        {
            EnsureInboundWorkOrderNoMatches(request.SourceOrderNo!, expectedWorkOrderNo, request.WorkOrderNo);
            EnsureInboundMaterialTypeMatches(request.SourceOrderNo!, expectedMaterialCategory, entity.MaterialForm);
        }

        // 定尺切割长度匹配标识（生产批号为主 + 工单号兜底解析关联，长度映射一次取全表；仅成品库 FG 核查）
        var assoc = await ResolveAssociationAsync(entity);
        var lengthMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();
        entity.CutLengthMatchType = ComputeCutLengthMatch(warehouse.Code, entity.MaterialForm, entity.QualityStatus,
            entity.LengthStatus, entity.MinLength, lengthMaps, assoc);

        // 定尺切割长度匹配硬校验（FG 订单成品 + 定尺族 + 有工单：长度必须命中工单定尺集合）
        EnforceCutLengthMatch(warehouse.Code, entity, assoc, lengthMaps);

        if (exemptSource != null)
        {
            // 免检转入确认：入库批与「回写源转出的目标入库批」在同一事务内，且条件更新防重复确认（2026-12-05）
            using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                _context.InventoryBatches.Add(entity);
                await _context.SaveChangesAsync();

                var linked = await _context.OutboundRecords
                    .Where(r => r.Id == exemptSource.Id && r.TargetInboundBatchId == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.TargetInboundBatchId, entity.Id));
                if (linked != 1)
                    throw new BusinessException("该免检转出已确认转入，不能重复确认");

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
        else
        {
            _context.InventoryBatches.Add(entity);
            await _context.SaveChangesAsync();
        }

        await LogOperationAsync(entity.Id, "创建",
            $"入库号={entity.InventoryBatchNo}, 仓库={warehouse.Name}, 来源={entity.InboundSource}, 牌号={entity.PlantGrade}, 规格={entity.Specification}, 生产批号={entity.ProductionBatchNo}, 入库数量={entity.InitialQuantity}, 入库重量={entity.InitialWeight:G29}kg",
            entity.InventoryBatchNo);

        // 订单类成品入库 → 定尺联通视图 G5 成品入库聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo))
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 入库一致性通知（仅提醒）
        await CheckInboundConsistencyAndNotifyAsync(entity);

        await TrySyncSourceOrderAsync(entity.SourceOrderNo);
        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);

        // 新增入库同样要重判关联生产批次完成状态（与更正/删除同口径；此前仅创建路径漏刷，批次会停在在产/成检）
        await TryRefreshBatchTrackingForBatchNosAsync(CollectRelatedBatchNos(entity));

        var snapshot = await ResolveWorkOrderSnapshotAsync(entity);
        return BatchToDto(entity, snapshot.Match, snapshot.StandardGrade, snapshot.SalesOrderNo, snapshot.OrderItemIds);
    }

    // ========== 来源单工单号硬校验（2026-11-10） ==========
    // 规则（用户拍板，仅「采购 / 委外」两种来源生效）：
    //   ① 来源单有工单号 → 入库批的工单号必须与之完全一致；
    //   ② 来源单无工单号（备料）→ 入库批的工单号必须为空。
    // 采购取 PurchaseOrder.SourceWorkOrderNo；委外按（来源单号 + 序号）取 SubcontractReturnItem.SourceWorkOrderNo。
    // 来源单查不到时不在此拦截（沿用既有的「来源单不存在」告警）。

    private static bool IsSourceOrderBoundInbound(string? source)
        => InboundSourceKeys.IsSourceOrderBound(source);

    /// <summary>
    /// 是否为「委外制成品」入库来源（绑委外制成品单 WZ*，2026-11-23）。
    /// 与采购 / 委外穿孔不同：只校验来源单存在，不派生工单号、不校验物料形态。
    /// </summary>
    private static bool IsSubcontractFinishedInbound(string? source)
        => string.Equals(source, InboundSourceKeys.SubcontractManufacturing, StringComparison.OrdinalIgnoreCase);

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

    /// <summary>
    /// 物料形态硬校验：入库批的物料形态必须与来源单（采购单 / 委外明细）的物料形态一致。
    /// 2026-11-16 阶段 6：两侧均已是 <see cref="MaterialForm"/>，无需归一（旧枚举的订单/临界/备料成品区分已合并）。
    /// </summary>
    private static void EnsureInboundMaterialTypeMatches(
        string sourceOrderNo, MaterialForm? expectedMaterialForm, MaterialForm? actualMaterialForm, string? rowPrefix = null)
    {
        if (!expectedMaterialForm.HasValue || !actualMaterialForm.HasValue) return;
        if (expectedMaterialForm.Value == actualMaterialForm.Value) return;

        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";
        throw new BusinessException(
            $"{prefix}入库批的物料形态「{EnumHelper.GetDisplayName(actualMaterialForm.Value)}」与来源单「{sourceOrderNo}」的物料形态「{EnumHelper.GetDisplayName(expectedMaterialForm.Value)}」不一致，必须一致");
    }

    /// <summary>
    /// 单条路径：查来源单解析期望工单号与物料类别。
    /// 仅「非采购/委外」或来源单号为空时不校验；采购/委外单号一旦填写必须真实存在，
    /// 委外还必须填写序号且明细存在——否则抛 BusinessException（防止乱填来源单号绕过校验）。
    /// 例外：委外无序号且入库形态 = 单头发出形态 → 「未加工原料退回」（如圆棒退回圆棒库），
    /// 不涉及子项、不挂工单，跳过工单号/形态校验（2026-12-07）。
    /// </summary>
    private async Task<(bool Found, string? ExpectedWorkOrderNo, MaterialForm? ExpectedMaterialCategory)> ResolveExpectedWorkOrderNoAsync(
        string? source, string? sourceOrderNo, int? sourceOrderSequence, MaterialForm? actualMaterialForm = null)
    {
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo))
            return (false, null, null);

        var no = sourceOrderNo.Trim();

        if (source == InboundSourceKeys.Purchase)
        {
            var po = await _context.PurchaseOrders.AsNoTracking()
                .Where(p => p.OrderNo == no)
                .Select(p => new { p.SourceWorkOrderNo, p.MaterialCategory })
                .FirstOrDefaultAsync();
            if (po == null)
                throw new BusinessException($"采购单「{no}」不存在，不能作为入库来源单");
            return (true, po.SourceWorkOrderNo, po.MaterialCategory);
        }

        var subHead = await _context.SubcontractOrders.AsNoTracking()
            .Where(o => o.OrderNo == no)
            .Select(o => new { o.Id, o.OutMaterialCategory })
            .FirstOrDefaultAsync();
        if (subHead == null)
            throw new BusinessException($"委外单「{no}」不存在，不能作为入库来源单");

        // 委外：工单号/物料类别挂在明细行（序号）上，缺序号无法判定。
        // 例外：入库形态 = 该单实际发出批形态 → 未加工原料退回（不涉及子项），跳过校验。
        // ⚠️ 优先按「出库记录 → 原批 MaterialForm」判定实际发出形态；无出库记录才回落单头字段
        //    （单头 OutMaterialCategory 为人工选择，可能与实际发出形态不一致，2026-12-07）。
        if (!sourceOrderSequence.HasValue)
        {
            if (actualMaterialForm.HasValue
                && await IsUnprocessedSubcontractReturnAsync(no, subHead.OutMaterialCategory, actualMaterialForm.Value))
                return (false, null, null);
            throw new BusinessException($"委外入库必须填写委外序号：来源单「{no}」的工单号与物料类别按序号挂在明细行上");
        }

        var item = await _context.SubcontractReturnItems.AsNoTracking()
            .Where(ri => ri.SubcontractOrderId == subHead.Id && ri.Sequence == sourceOrderSequence.Value)
            .Select(ri => new { ri.SourceWorkOrderNo, ri.MaterialCategory })
            .FirstOrDefaultAsync();
        if (item == null)
            throw new BusinessException($"委外单「{no}」中不存在序号 {sourceOrderSequence.Value} 的明细");
        return (true, item.SourceWorkOrderNo, item.MaterialCategory);
    }

    /// <summary>
    /// 单条路径：「未加工原料退回」判定 —— 入库形态 = 该委外单实际发出批形态。
    /// 实际发出形态取「委外穿孔出库 → 原批 MaterialForm」；无出库记录时回落单头发出形态。
    /// （单头字段为人工选择、可能录错，故优先用实际发出批，2026-12-07）
    /// </summary>
    private async Task<bool> IsUnprocessedSubcontractReturnAsync(
        string orderNo, MaterialForm headerOutForm, MaterialForm actualForm)
    {
        var outRows = await (
            from r in _context.OutboundRecords.AsNoTracking()
            where r.OutboundType == OutboundType.SubcontractOut
                  && r.SourceOrderNo != null
                  && r.InventoryBatchNo != null
            join b in _context.InventoryBatches.AsNoTracking()
                on r.InventoryBatchNo! equals b.InventoryBatchNo
            select new { r.SourceOrderNo, b.MaterialForm })
            .ToListAsync();

        var forms = outRows
            .Where(x => string.Equals(x.SourceOrderNo, orderNo, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.MaterialForm)
            .ToHashSet();

        if (forms.Count == 0) return actualForm == headerOutForm;
        return forms.Contains(actualForm);
    }

    /// <summary>单条路径：来源为「委外制成品」时，WZ 单号必须真实存在（2026-11-23）。</summary>
    private async Task EnsureSubcontractFinishedOrderExistsAsync(
        string? source, string? sourceOrderNo, string? rowPrefix = null)
    {
        if (!IsSubcontractFinishedInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;

        var no = sourceOrderNo.Trim();
        var exists = await _context.SubcontractFinishedOrders.AsNoTracking()
            .AnyAsync(s => s.OrderNo == no);
        if (!exists)
            throw new BusinessException($"{rowPrefix}委外制成品单「{no}」不存在，不能作为入库来源单");
    }

    /// <summary>批量路径预载结果：映射表 + 「已存在的采购单号 / 委外单号 / 委外明细键」用于识别乱填。</summary>
    private sealed class SourceOrderLookup
    {
        public Dictionary<string, (string? WorkOrderNo, MaterialForm? MaterialForm)> Map { get; } =
            new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PurchaseNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SubcontractNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SubcontractItemKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SubcontractFinishedNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>委外单号 → 实际发出批形态集合（出库记录→原批形态；无出库时回落单头；识别「未加工原料退回」）</summary>
        public Dictionary<string, HashSet<MaterialForm>> SubcontractOutForms { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>批量路径：一次预载「来源单（+序号）→ 期望工单号 + 物料类别」，避免逐行 N+1 查询。</summary>
    private async Task<SourceOrderLookup> BuildExpectedWorkOrderLookupAsync(
        IEnumerable<(string? Source, string? SourceOrderNo, int? SourceOrderSequence)> items)
    {
        var lookup = new SourceOrderLookup();
        var list = items
            .Where(i => (IsSourceOrderBoundInbound(i.Source) || IsSubcontractFinishedInbound(i.Source))
                        && !string.IsNullOrWhiteSpace(i.SourceOrderNo))
            .ToList();
        if (list.Count == 0) return lookup;

        // 委外制成品：只预载「已存在的 WZ 单号」，用于识别乱填
        var finishedNos = list.Where(i => IsSubcontractFinishedInbound(i.Source))
            .Select(i => i.SourceOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (finishedNos.Count > 0)
        {
            var found = await _context.SubcontractFinishedOrders.AsNoTracking()
                .Where(s => finishedNos.Contains(s.OrderNo))
                .Select(s => s.OrderNo)
                .ToListAsync();
            foreach (var no in found)
                lookup.SubcontractFinishedNos.Add(no);
        }

        var purchaseNos = list.Where(i => i.Source == InboundSourceKeys.Purchase)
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
        var subNos = list.Where(i => i.Source == InboundSourceKeys.Subcontract)
            .Select(i => i.SourceOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (subNos.Count > 0)
        {
            var subs = await _context.SubcontractOrders.AsNoTracking()
                .Where(o => subNos.Contains(o.OrderNo))
                .Select(o => new { o.Id, o.OrderNo, o.OutMaterialCategory })
                .ToListAsync();
            if (subs.Count > 0)
            {
                var subIds = subs.Select(s => s.Id).ToList();
                var subItems = await _context.SubcontractReturnItems.AsNoTracking()
                    .Where(ri => subIds.Contains(ri.SubcontractOrderId))
                    .Select(ri => new { ri.SubcontractOrderId, ri.Sequence, ri.SourceWorkOrderNo, ri.MaterialCategory })
                    .ToListAsync();
                var itemsBySub = subItems.ToLookup(x => x.SubcontractOrderId);

                // 实际发出批形态（委外穿孔出库 → 原批 MaterialForm）；无出库记录时回落单头字段
                var outFormRows = await (
                    from r in _context.OutboundRecords.AsNoTracking()
                    where r.OutboundType == OutboundType.SubcontractOut && r.InventoryBatchNo != null
                    join b in _context.InventoryBatches.AsNoTracking()
                        on r.InventoryBatchNo! equals b.InventoryBatchNo
                    select new { r.SourceOrderNo, b.MaterialForm })
                    .ToListAsync();
                var outFormsByNo = outFormRows
                    .Where(x => x.SourceOrderNo != null)
                    .GroupBy(x => x.SourceOrderNo!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(x => x.MaterialForm).ToHashSet(),
                        StringComparer.OrdinalIgnoreCase);

                foreach (var sub in subs)
                {
                    lookup.SubcontractNos.Add(sub.OrderNo);
                    lookup.SubcontractOutForms[sub.OrderNo] =
                        outFormsByNo.TryGetValue(sub.OrderNo, out var outForms) && outForms.Count > 0
                            ? outForms
                            : new HashSet<MaterialForm> { sub.OutMaterialCategory };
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
    private static (string? WorkOrderNo, MaterialForm? MaterialForm) ResolveExpectedFromLookup(
        SourceOrderLookup lookup,
        string? source, string? sourceOrderNo, int? sourceOrderSequence,
        MaterialForm? actualMaterialForm = null, string? rowPrefix = null)
    {
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return default;

        var no = sourceOrderNo.Trim();
        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";

        if (source == InboundSourceKeys.Purchase)
        {
            if (!lookup.PurchaseNos.Contains(no))
                throw new BusinessException($"{prefix}采购单「{no}」不存在，不能作为入库来源单");
            return lookup.Map[BuildSourceOrderKey(no, null)];
        }

        if (!lookup.SubcontractNos.Contains(no))
            throw new BusinessException($"{prefix}委外单「{no}」不存在，不能作为入库来源单");

        // 未加工原料退回（无序号 + 形态 = 发出形态）：不涉及子项，跳过校验（2026-12-07）
        if (!sourceOrderSequence.HasValue)
        {
            if (IsUnprocessedSubcontractReturn(lookup, source, sourceOrderNo, sourceOrderSequence, actualMaterialForm))
                return default;
            throw new BusinessException($"{prefix}委外入库必须填写委外序号：来源单「{no}」的工单号与物料类别按序号挂在明细行上");
        }

        var key = BuildSourceOrderKey(no, sourceOrderSequence);
        if (!lookup.SubcontractItemKeys.Contains(key))
            throw new BusinessException($"{prefix}委外单「{no}」中不存在序号 {sourceOrderSequence.Value} 的明细");
        return lookup.Map[key];
    }

    /// <summary>
    /// 未加工原料退回（如委外穿孔单的圆棒退回圆棒库）：委外来源 + 无委外序号 + 入库形态 = 该单实际发出批形态。
    /// 实际发出形态取「出库记录 → 原批 MaterialForm」，无出库记录回落单头字段（2026-12-07）。
    /// 此类退回不涉及子项，不挂工单，跳过工单号与形态校验。
    /// </summary>
    private static bool IsUnprocessedSubcontractReturn(
        SourceOrderLookup lookup, string? source, string? sourceOrderNo, int? sourceOrderSequence,
        MaterialForm? actualMaterialForm)
    {
        if (!string.Equals(source, InboundSourceKeys.Subcontract, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(sourceOrderNo) || sourceOrderSequence.HasValue || !actualMaterialForm.HasValue)
            return false;
        return lookup.SubcontractOutForms.TryGetValue(sourceOrderNo.Trim(), out var outForms)
               && outForms.Contains(actualMaterialForm.Value);
    }

    /// <summary>批量路径：来源为「委外制成品」时，WZ 单号必须真实存在（2026-11-23）。</summary>
    private static void EnsureSubcontractFinishedOrderExistsFromLookup(
        SourceOrderLookup lookup, string? source, string? sourceOrderNo, string? rowPrefix = null)
    {
        if (!IsSubcontractFinishedInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;

        var no = sourceOrderNo.Trim();
        if (lookup.SubcontractFinishedNos.Contains(no)) return;

        var prefix = string.IsNullOrEmpty(rowPrefix) ? string.Empty : $"{rowPrefix}：";
        throw new BusinessException($"{prefix}委外制成品单「{no}」不存在，不能作为入库来源单");
    }

    private static void EnsureInboundWorkOrderNoMatchesFromLookup(
        SourceOrderLookup lookup,
        string? source, string? sourceOrderNo, int? sourceOrderSequence,
        string? actualWorkOrderNo, MaterialForm? actualMaterialForm, string? rowPrefix = null)
    {
        if (IsUnprocessedSubcontractReturn(lookup, source, sourceOrderNo, sourceOrderSequence, actualMaterialForm)) return;
        var expected = ResolveExpectedFromLookup(lookup, source, sourceOrderNo, sourceOrderSequence, actualMaterialForm, rowPrefix);
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;
        EnsureInboundWorkOrderNoMatches(sourceOrderNo!.Trim(), expected.WorkOrderNo, actualWorkOrderNo, rowPrefix);
    }

    private static void EnsureInboundMaterialTypeMatchesFromLookup(
        SourceOrderLookup lookup,
        string? source, string? sourceOrderNo, int? sourceOrderSequence,
        MaterialForm? actualMaterialForm, string? rowPrefix = null)
    {
        if (IsUnprocessedSubcontractReturn(lookup, source, sourceOrderNo, sourceOrderSequence, actualMaterialForm)) return;
        var expected = ResolveExpectedFromLookup(lookup, source, sourceOrderNo, sourceOrderSequence, actualMaterialForm, rowPrefix);
        if (!IsSourceOrderBoundInbound(source) || string.IsNullOrWhiteSpace(sourceOrderNo)) return;
        EnsureInboundMaterialTypeMatches(sourceOrderNo!.Trim(), expected.MaterialForm, actualMaterialForm, rowPrefix);
    }

    public async Task<BatchInboundResult> BatchInboundAsync(BatchInboundRequest request)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == request.WarehouseId);

        if (warehouse == null)
            throw new BusinessException("仓库不存在");

        // 免检转入须逐笔确认（绑定源免检转出记录），不支持批量入库（2026-12-05）
        if (string.Equals(request.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase)
            || request.Rows.Any(r => string.Equals(
                r.InboundSource ?? request.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase)))
            throw new BusinessException("免检转入须在待确认转出记录中逐笔确认，不支持批量入库");

        var results = new List<string>();
        var createdEntities = new List<InventoryBatch>();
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
                        .ToDictionaryAsync(w => w.WorkOrderNo, w => w, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, WoEntity>(StringComparer.OrdinalIgnoreCase);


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

                // 对外加工批次的成品入库走对外加工库台账，禁止落入公司库存台账（2026-11-29 用户拍板：明确拦截）
                var entrustedHit = productionBatches.Values.FirstOrDefault(WarehouseCompletionHelper.IsEntrustedProcessing);
                if (entrustedHit != null)
                    throw new BusinessException(
                        $"生产批号 {entrustedHit.ProductionBatchNo} 为对外加工批次，成品入库请在「对外加工库-成品区入库」录入，不能走普通入库");

                // 订单成品区归属工单权威源：包装编号 → 包装记录快照（借料归属）一次预载（2026-11-24）
                var distinctPackagingNos = request.Rows
                    .Select(r => r.PackagingNo ?? request.PackagingNo)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Select(n => n!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var packagingWorkOrders = distinctPackagingNos.Count > 0
                    ? await _context.FinishedPackagingRecords.AsNoTracking()
                        .Where(r => distinctPackagingNos.Contains(r.PackagingNo))
                        .Select(r => new { r.PackagingNo, r.WorkOrderNo })
                        .ToDictionaryAsync(x => x.PackagingNo, x => x.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

                var lengthMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();

                // 来源单工单号硬校验：一次预载「来源单（+序号）→ 期望工单号」
                var expectedWorkOrderLookup = await BuildExpectedWorkOrderLookupAsync(request.Rows.Select(r =>
                    (r.InboundSource ?? request.InboundSource,
                     r.SourceOrderNo ?? request.SourceOrderNo,
                     r.SourceOrderSequence ?? request.SourceOrderSequence)));

                // 「一包一库」：一次预载全部行的包装编号去向
                var packagingDestinations = await LoadPackagingDestinationsAsync(
                    request.Rows.Select(r => r.PackagingNo ?? request.PackagingNo), warehouse.Code);

                for (int i = 0; i < request.Rows.Count; i++)
                {
                    var row = request.Rows[i];
                    var batchNo = batchNos[i];

                    var rowMainBatchNo = row.ProductionBatchNo ?? request.ProductionBatchNo;
                    var rowAdditionalEntries = BuildAdditionalBatchEntries(
                        row.AdditionalBatchEntries, warehouse.Code, rowMainBatchNo, row.InitialQuantity, i + 1);

                    var rowForm = row.MaterialForm ?? request.MaterialForm;
                    var rowQuality = row.QualityStatus ?? request.QualityStatus;

                    var entity = new InventoryBatch
                    {
                        InventoryBatchNo = batchNo,
                        WarehouseId = request.WarehouseId,
                        PlantGrade = row.PlantGrade ?? request.PlantGrade ?? string.Empty,
                        Specification = row.Specification ?? request.Specification ?? string.Empty,
                        InboundSource = row.InboundSource ?? request.InboundSource ?? string.Empty,
                        SourceName = row.SourceName ?? request.SourceName ?? string.Empty,
                        SourceRemark = row.SourceRemark ?? request.SourceRemark,
                        ProductionType = row.ProductionType ?? request.ProductionType,
                        InboundDate = request.InboundDate ?? DateTime.Today,
                        HeatNo = row.HeatNo ?? request.HeatNo,
                        ProductionBatchNo = rowMainBatchNo,
                        AdditionalBatchEntries = rowAdditionalEntries,
                        PackagingNo = NormalizePackagingNo(row.PackagingNo ?? request.PackagingNo, warehouse.Code),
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
                        WorkOrderNo = row.WorkOrderNo,
                        SourceOrderNo = row.SourceOrderNo ?? request.SourceOrderNo,
                        SourceOrderSequence = row.SourceOrderSequence ?? request.SourceOrderSequence
                    };

                    EnsureProductionBatchNoForSource(entity, $"第 {i + 1} 行：");
                    EnsureSourceOrderNoForSource(entity, $"第 {i + 1} 行：");
                    EnsureSourceFieldExclusivityAndRemark(entity, $"第 {i + 1} 行：");

                    // 委外制成品：WZ 单号必须真实存在
                    EnsureSubcontractFinishedOrderExistsFromLookup(expectedWorkOrderLookup,
                        entity.InboundSource, entity.SourceOrderNo, $"第 {i + 1} 行");

                    // 2026-11-19：库归属改由「形态 / 质量 / 入库来源」三维白名单判定，原 FG/FG_STOCK 互斥校验已删除。
                    ApplyMaterialDimensions(entity, rowForm, rowQuality, warehouse.Code, $"第 {i + 1} 行：");

                    // 订单成品区：归属工单号不采信手工指定，按包装记录 / 生产批次权威源覆写（2026-11-24）
                    if (IsFgWarehouseCode(warehouse.Code))
                        entity.WorkOrderNo = await ResolveFgWorkOrderNoAsync(
                            entity.PackagingNo, entity.ProductionBatchNo, productionBatches, packagingWorkOrders);

                    // 2026-11-19 借料：订单成品的归属工单必须真实存在（字典已在循环外预载）
                    if (IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo)
                        && !workOrders.ContainsKey(entity.WorkOrderNo!)
                        && !await _context.WorkOrders.AsNoTracking().AnyAsync(w => w.WorkOrderNo == entity.WorkOrderNo))
                        throw new BusinessException($"第 {i + 1} 行：归属工单「{entity.WorkOrderNo}」不存在，请核对工单号后重试");

                    // 「一包一库」：包装编号的入库向必须与目标仓库一致
                    EnsurePackagingDestinationMatches(entity.PackagingNo, warehouse.Code, packagingDestinations, $"第 {i + 1} 行：");

                    // 来源单工单号硬校验：来源单有工单号 → 必须一致；无工单号（备料）→ 必须为空
                    EnsureInboundWorkOrderNoMatchesFromLookup(expectedWorkOrderLookup,
                        row.InboundSource ?? request.InboundSource,
                        row.SourceOrderNo ?? request.SourceOrderNo,
                        row.SourceOrderSequence ?? request.SourceOrderSequence,
                        entity.WorkOrderNo, entity.MaterialForm, $"第 {i + 1} 行");

                    // 物料类型硬校验：必须与来源单物料类别一致
                    EnsureInboundMaterialTypeMatchesFromLookup(expectedWorkOrderLookup,
                        row.InboundSource ?? request.InboundSource,
                        row.SourceOrderNo ?? request.SourceOrderNo,
                        row.SourceOrderSequence ?? request.SourceOrderSequence,
                        entity.MaterialForm,
                        $"第 {i + 1} 行");

                    // 定尺切割长度匹配标识（生产批号为主 + 工单号兜底；仅成品库 FG 核查）
                    var rowAssoc = await ResolveAssociationAsync(entity, productionBatches, workOrders);
                    entity.CutLengthMatchType = ComputeCutLengthMatch(warehouse.Code, entity.MaterialForm, entity.QualityStatus,
                        entity.LengthStatus, entity.MinLength, lengthMaps, rowAssoc);

                    // 定尺切割长度匹配硬校验（FG 订单成品 + 定尺族 + 有工单：长度必须命中工单定尺集合）
                    EnforceCutLengthMatch(warehouse.Code, entity, rowAssoc, lengthMaps, rowNumber: i + 1);

                    _context.InventoryBatches.Add(entity);
                    createdEntities.Add(entity);
                    results.Add(batchNo);
                    workOrderNos.Add(row.WorkOrderNo);
                }

                // 包装入库容量：本次提交按「包装编号」与「包装编号 + 长度」聚合后校验
                // （实体尚未 SaveChanges，EF 查询不会看到它们 → 不会重复计入）
                await EnsurePackagingInboundCapacityAsync(
                    createdEntities
                        .Select(e => (e.PackagingNo, e.MinLength, e.MaxLength, e.InitialQuantity, e.InitialWeight))
                        .ToList(),
                    warehouse.Code);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // 操作日志：批量入库合并为 1 条摘要（避免展开 N 条）
        if (createdEntities.Count > 0)
        {
            var first = createdEntities[0];
            var batchNos = string.Join("、", createdEntities.Select(e => e.InventoryBatchNo));
            await LogOperationAsync(first.Id, "创建",
                $"批量入库 {createdEntities.Count} 条, 仓库={warehouse.Name}, 入库号={batchNos}",
                first.InventoryBatchNo);
        }

        // 订单类成品批量入库 → 定尺联通视图 G5 成品入库聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (createdEntities.Any(e => IsOrderFinished(e.MaterialForm, e.QualityStatus, e.WorkOrderNo)))
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 入库一致性通知（仅提醒）
        foreach (var created in createdEntities)
            await CheckInboundConsistencyAndNotifyAsync(created);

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

        // 新增入库同样要重判关联生产批次完成状态（与更正/删除同口径；此前仅创建路径漏刷）
        await TryRefreshBatchTrackingForBatchNosAsync(
            createdEntities.SelectMany(CollectRelatedBatchNos).Distinct(StringComparer.OrdinalIgnoreCase));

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
        // 变更检测基准值（覆写前捕获）
        var oldBatchNo = entity.InventoryBatchNo;
        var oldInboundDate = entity.InboundDate;
        var oldHeatNo = entity.HeatNo;
        var oldLengthStatus = entity.LengthStatus;
        var oldMinLength = entity.MinLength;
        var oldMaxLength = entity.MaxLength;
        var oldUnitWeight = entity.UnitWeight;
        var oldManufacturingStatus = entity.ManufacturingStatus;
        var oldManufacturingStatusAppendix = entity.ManufacturingStatusAppendix;
        var oldLocationArea = entity.LocationArea;
        var oldLocationRack = entity.LocationRack;
        var oldRemark = entity.Remark;
        var oldMaterialForm = entity.MaterialForm;
        var oldQualityStatus = entity.QualityStatus;
        var oldAdditionalBatchEntries = entity.AdditionalBatchEntries;
        // 变更前是否订单类成品（参与定尺联通视图 G5 聚合），物料三维可在此翻转（2026-09-08 缓存新鲜度治理）
        var wasAffectsFixedLengthView = IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo);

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
        // ⚠️ 仅成品仓储（FG / FG_STOCK）强制（2026-11-18 用户判定保留成品备料库该规则）；
        //    其它仓库（原料/在制/次品）不强制最小/最大长度，避免「原料库选定尺保存时报必填」的错误拦截（2026-11-09）
        // ⚠️ 定尺判定统一走 LengthStatusExtensions.IsFixedFamily（含 MultiFixed），勿回退为 == "Fixed" 字符串比较（2026-11-09）
        var lsText = request.LengthStatus?.ToString() ?? entity.LengthStatus;
        LengthStatus? ls = Enum.TryParse<LengthStatus>(lsText, true, out var parsedLs) ? parsedLs : null;
        if (ls.HasValue && IsFinishedWarehouseCode(updWhCode))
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

        // 附加生产批号（仅成品库 FG / FG_STOCK 生效，其它仓库忽略；2026-11-19 由 FG 放宽）：
        // null = 不修改；空串 = 清空；其余宽松解析（全角归一/逗号分号等价）→ 严格校验格式与语义 → 归一为持久化串
        if (request.AdditionalBatchEntries != null && IsFinishedWarehouseCode(updWhCode))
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

        // 工单号变更：「关联工单」操作重新解析来源工单后回写。null = 不变；空串 = 清空；其余覆盖。
        // 快照旧工单号：工单号变更后旧、新工单的入库数据均须重算。
        var oldLinkedWorkOrderNo = entity.WorkOrderNo;
        if (request.WorkOrderNo != null)
            entity.WorkOrderNo = request.WorkOrderNo.Length == 0 ? null : request.WorkOrderNo;

        await EnsureOrderFinishedWorkOrderExistsAsync(entity);

        // 物料维度（2026-11-16 阶段 6）：显式传入才覆盖，未传的维度保持不变
        if (request.MaterialForm.HasValue) entity.MaterialForm = request.MaterialForm.Value;
        if (request.QualityStatus.HasValue) entity.QualityStatus = request.QualityStatus;

        // 来源单硬校验：工单号必须一致 + 物料类型必须与来源单物料类别一致
        var (updSourceFound, updExpectedWorkOrderNo, updExpectedMaterialCategory) = await ResolveExpectedWorkOrderNoAsync(
            entity.InboundSource, entity.SourceOrderNo, entity.SourceOrderSequence, entity.MaterialForm);
        if (updSourceFound)
        {
            EnsureInboundWorkOrderNoMatches(entity.SourceOrderNo!, updExpectedWorkOrderNo, entity.WorkOrderNo);
            EnsureInboundMaterialTypeMatches(entity.SourceOrderNo!, updExpectedMaterialCategory, entity.MaterialForm);
        }

        // 定尺切割长度匹配核查（内联编辑核查条件：生产批次 + 工单号 都非空 才核查；否则标识清空）
        var updAssoc = await ResolveAssociationAsync(entity);
        var updMaps = await _fixedLengthWorkOrderService.GetLengthMapsAsync();
        var hasBothLinks = !string.IsNullOrEmpty(entity.ProductionBatchNo) && !string.IsNullOrEmpty(entity.WorkOrderNo);
        if (hasBothLinks
            && IsFgWarehouseCode(updWhCode)
            && entity.LengthStatus.IsFixedFamily()
            && IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo)
            && !string.IsNullOrEmpty(updAssoc) && entity.MinLength.HasValue && entity.MinLength.Value > 0)
        {
            var woLengths = updMaps.ByWorkOrderNo.GetValueOrDefault(updAssoc, new HashSet<decimal>());
            if (!woLengths.Contains(entity.MinLength.Value))
                throw new BusinessException($"定尺长度 {entity.MinLength.Value:G29}mm 不在工单号（{updAssoc}）的定尺长度要求内，无法保存");
        }

        await _context.SaveChangesAsync();

        // 操作日志：汇总本次实际变更的字段
        var batchUpdateChanges = new List<string>();
        if (!string.Equals(oldBatchNo, entity.InventoryBatchNo, StringComparison.Ordinal))
            batchUpdateChanges.Add($"入库号: {oldBatchNo} → {entity.InventoryBatchNo}");
        if (oldInboundDate != entity.InboundDate)
            batchUpdateChanges.Add($"入库日期: {oldInboundDate:yyyy-MM-dd} → {entity.InboundDate:yyyy-MM-dd}");
        if (!string.Equals(oldHeatNo, entity.HeatNo, StringComparison.Ordinal))
            batchUpdateChanges.Add($"炉号: {oldHeatNo} → {entity.HeatNo}");
        if (!string.Equals(oldLengthStatus, entity.LengthStatus, StringComparison.Ordinal))
            batchUpdateChanges.Add($"长度状态: {oldLengthStatus} → {entity.LengthStatus}");
        if (oldMinLength != entity.MinLength)
            batchUpdateChanges.Add($"最小长度: {oldMinLength?.ToString("G29") ?? "-"} → {entity.MinLength?.ToString("G29") ?? "-"}");
        if (oldMaxLength != entity.MaxLength)
            batchUpdateChanges.Add($"最大长度: {oldMaxLength?.ToString("G29") ?? "-"} → {entity.MaxLength?.ToString("G29") ?? "-"}");
        if (oldUnitWeight != entity.UnitWeight)
            batchUpdateChanges.Add($"单重: {oldUnitWeight?.ToString("G29") ?? "-"} → {entity.UnitWeight?.ToString("G29") ?? "-"}");
        if (oldQuantity != entity.InitialQuantity)
            batchUpdateChanges.Add($"入库数量: {oldQuantity} → {entity.InitialQuantity}");
        if (oldWeight != entity.InitialWeight)
            batchUpdateChanges.Add($"入库重量: {oldWeight:G29} → {entity.InitialWeight:G29}kg");
        if (oldMeters != entity.Meters)
            batchUpdateChanges.Add($"米数: {oldMeters?.ToString("G29") ?? "-"} → {entity.Meters?.ToString("G29") ?? "-"}");
        if (!string.Equals(oldManufacturingStatus, entity.ManufacturingStatus, StringComparison.Ordinal))
            batchUpdateChanges.Add($"制造状态: {oldManufacturingStatus} → {entity.ManufacturingStatus}");
        if (!string.Equals(oldManufacturingStatusAppendix, entity.ManufacturingStatusAppendix, StringComparison.Ordinal))
            batchUpdateChanges.Add($"制态附录: {oldManufacturingStatusAppendix} → {entity.ManufacturingStatusAppendix}");
        if (!string.Equals(oldLocationArea, entity.LocationArea, StringComparison.Ordinal))
            batchUpdateChanges.Add($"库区: {oldLocationArea} → {entity.LocationArea}");
        if (!string.Equals(oldLocationRack, entity.LocationRack, StringComparison.Ordinal))
            batchUpdateChanges.Add($"库位: {oldLocationRack} → {entity.LocationRack}");
        if (!string.Equals(oldRemark, entity.Remark, StringComparison.Ordinal))
            batchUpdateChanges.Add($"备注: {oldRemark} → {entity.Remark}");
        if (oldMaterialForm != entity.MaterialForm)
            batchUpdateChanges.Add($"物料类型: {oldMaterialForm} → {entity.MaterialForm}");
        if (oldQualityStatus != entity.QualityStatus)
            batchUpdateChanges.Add($"质量状态: {oldQualityStatus} → {entity.QualityStatus}");
        if (!string.Equals(oldAdditionalBatchEntries, entity.AdditionalBatchEntries, StringComparison.Ordinal))
            batchUpdateChanges.Add($"附加生产批号: {oldAdditionalBatchEntries} → {entity.AdditionalBatchEntries}");
        if (!string.Equals(oldLinkedWorkOrderNo, entity.WorkOrderNo, StringComparison.Ordinal))
            batchUpdateChanges.Add($"工单号: {oldLinkedWorkOrderNo} → {entity.WorkOrderNo}");
        if (batchUpdateChanges.Count > 0)
            await LogOperationAsync(entity.Id, "变更",
                $"入库号={entity.InventoryBatchNo}, 生产批号={entity.ProductionBatchNo}, " + string.Join("; ", batchUpdateChanges),
                entity.InventoryBatchNo);

        // 定尺切割长度匹配标识重算（长度状态/最小长度可能已变更；仅成品库 FG 核查；生产批次+工单号任一缺失 → 清空）
        var matchValue = hasBothLinks
            ? ComputeCutLengthMatch(updWhCode, entity.MaterialForm, entity.QualityStatus, entity.LengthStatus,
                entity.MinLength, updMaps, updAssoc)
            : null;
        if (entity.CutLengthMatchType != matchValue)
        {
            entity.CutLengthMatchType = matchValue;
            await _context.SaveChangesAsync();
        }

        // 订单类成品入库信息变更（物料类型翻转/工单关联断连/数量长度改动任一路径）→ 定尺联通视图 G5 聚合源变化，主动失效（2026-09-08 缓存新鲜度治理）
        var nowAffectsFixedLengthView = IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo);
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

        var snapshot = await ResolveWorkOrderSnapshotAsync(entity);
        return BatchToDto(entity, snapshot.Match, snapshot.StandardGrade, snapshot.SalesOrderNo, snapshot.OrderItemIds);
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
        // 删除前是否订单类成品（参与定尺联通视图 G5 成品入库聚合），删除后须主动失效（2026-09-08 缓存新鲜度治理）
        var wasAffectsFixedLengthView = IsOrderFinished(entity.MaterialForm, entity.QualityStatus, entity.WorkOrderNo);

        // 本批是「免检转入」确认生成的目标入库批 → 删除后源免检转出回退为「待转入」（2026-12-05）
        var linkedTransfers = await _context.OutboundRecords
            .Where(r => r.OutboundType == OutboundType.ExemptTransferOut && r.TargetInboundBatchId == id)
            .ToListAsync();
        foreach (var transfer in linkedTransfers)
            transfer.TargetInboundBatchId = null;

        _context.InventoryBatches.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(id, "删除",
            $"入库号={entity.InventoryBatchNo}, 生产批号={entity.ProductionBatchNo}, 牌号={entity.PlantGrade}, 规格={entity.Specification}, 入库数量={entity.InitialQuantity}, 入库重量={entity.InitialWeight:G29}kg",
            entity.InventoryBatchNo);

        if (wasAffectsFixedLengthView)
            _fixedLengthWorkOrderService.InvalidateCaches();

        await TryRefreshExecutionSummaryAsync(workOrderNo);
        await TrySyncSourceOrderAsync(sourceOrderNo);

        // 回退批次状态/跟踪字段：与入库创建 / 编辑同口径 —— 对「主批号 ∪ 全部附加批号」逐一重判。
        // 仅按主批号重算会漏掉「挂在附加批号上的批次」（多批合并/捆入库，或主批号为空、仅附加批号挂批次时，
        // 这些批次被本次入库置为完成，删除后若不重算会残留「完成」）。
        // RefreshBatchTrackingFieldsAsync 幂等，无条件调用更安全。
        await TryRefreshBatchTrackingForBatchNosAsync(CollectRelatedBatchNos(entity));
    }

    private async Task<string> GenerateBatchNoAsync()
    {
        await _batchNoLock.WaitAsync();
        try
        {
            var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.WarehouseInbound);
            var prefix = rule.BuildPrefix(DateTime.Now);
            var seqDigits = rule.SeqDigits;

            var existingNos = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.InventoryBatchNo.StartsWith(prefix))
                .Select(b => b.InventoryBatchNo)
                .ToListAsync();

            var maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);

            return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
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
            var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.WarehouseInbound);
            var prefix = rule.BuildPrefix(DateTime.Now);
            var seqDigits = rule.SeqDigits;

            var existingNos = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.InventoryBatchNo.StartsWith(prefix))
                .Select(b => b.InventoryBatchNo)
                .ToListAsync();

            var maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);
            var sequence = maxSeq + 1;

            var results = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                results.Add(DocumentNumberHelper.FormatSequence(prefix, sequence + i, seqDigits));
            }
            return results;
        }
        finally
        {
            _batchNoLock.Release();
        }
    }
}
