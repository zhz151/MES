using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Data;
using System.Linq.Expressions;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities.Warehouse;

namespace MES.Services.Warehouse;

public class OutboundWriteService : IOutboundWriteService
{
    private readonly AppDbContext _context;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly ILogger<OutboundWriteService> _logger;
    private readonly IInventorySyncService? _syncService;
    private readonly IOperationLogService? _operationLogService;

    private static readonly Expression<Func<OutboundRecord, OutboundRecordDto>> OutboundToDtoExpr = r => new OutboundRecordDto
    {
        Id = r.Id,
        InventoryBatchId = r.InventoryBatchId,
        InventoryBatchNo = r.InventoryBatchNo,
        OutboundType = r.OutboundType,
        WorkOrderNo = r.WorkOrderNo,
        UsageDestination = r.UsageDestination,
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
    private static readonly Func<OutboundRecord, OutboundRecordDto> OutboundToDto = OutboundToDtoExpr.Compile();

    /// <summary>
    /// 解析领用去向：仅生产领料出库有意义；未显式指定时按「出库工单号 ?= 入库批工单号」推导。
    /// </summary>
    private static OutboundUsageDestination? ResolveUsageDestination(
        OutboundType outboundType, string? workOrderNo, string? batchWorkOrderNo)
    {
        if (outboundType != OutboundType.ProductionPick) return null;
        if (string.IsNullOrWhiteSpace(workOrderNo)) return OutboundUsageDestination.NotWorkOrder;
        return string.Equals(workOrderNo, batchWorkOrderNo, StringComparison.OrdinalIgnoreCase)
            ? OutboundUsageDestination.SelfWorkOrder
            : OutboundUsageDestination.OtherWorkOrder;
    }

    /// <summary>是否订单成品区（FG）</summary>
    private static bool IsFgWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.FinishedGoods, StringComparison.OrdinalIgnoreCase);

    /// <summary>是否外来成品待检区（EXTERNAL_FG）</summary>
    private static bool IsExternalFinishedWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.ExternalFinished, StringComparison.OrdinalIgnoreCase);

    /// <summary>是否备料成品区（FG_STOCK）</summary>
    private static bool IsFinishedStockWarehouseCode(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.FinishedStock, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 销售出库受「订单成品」约束的仓库（2026-12-05 收窄为仅订单成品区）：
    /// 外来成品待检区 / 备料成品区已不允许销售出库，历史记录编辑路径仍可能命中，故不删除旧分支判定。
    /// </summary>
    private static bool IsSalesOutFinishedWarehouseCode(string? warehouseCode)
        => IsFgWarehouseCode(warehouseCode)
           || IsExternalFinishedWarehouseCode(warehouseCode)
           || IsFinishedStockWarehouseCode(warehouseCode);

    /// <summary>
    /// 销售出库的归属工单号（2026-11-24）：
    /// <para>订单成品区（FG）与外来成品待检区（EXTERNAL_FG）的库存专属某个订单，不采信手填，一律取库存批自身工单
    /// （不允许改工单借发）；</para>
    /// <para>备料成品区（FG_STOCK）库存批工单为空，保留手填，用于指认发货订单。</para>
    /// </summary>
    private static string? ResolveSalesOutWorkOrderNo(
        OutboundType outboundType, string? requestedWorkOrderNo, string? batchWorkOrderNo,
        string? warehouseCode, string rowPrefix = "")
    {
        if (outboundType != OutboundType.SalesOut)
            return requestedWorkOrderNo;

        // 只有订单成品区 / 外来成品待检区锁定为库存批工单；备料成品区保留手填
        if (!IsFgWarehouseCode(warehouseCode) && !IsExternalFinishedWarehouseCode(warehouseCode))
            return requestedWorkOrderNo;

        if (string.IsNullOrWhiteSpace(batchWorkOrderNo)
            || string.Equals(batchWorkOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
        {
            var area = IsFgWarehouseCode(warehouseCode) ? "订单成品区" : "外来成品待检区";
            throw new BusinessException($"{rowPrefix}{area}销售出库按库存批关联工单归属，当前库存批无关联工单，无法出库");
        }

        return batchWorkOrderNo;
    }

    public OutboundWriteService(
        AppDbContext context,
        IWorkOrderExecutionService workOrderExecutionService,
        ILogger<OutboundWriteService> logger,
        IInventorySyncService? syncService = null,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _workOrderExecutionService = workOrderExecutionService;
        _logger = logger;
        _syncService = syncService;
        _operationLogService = operationLogService;
    }

    /// <summary>写操作日志（失败不影响业务，仅记警告）</summary>
    private async Task LogOperationAsync(int entityId, string operationType, string? detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try
        {
            await _operationLogService.AddLogAsync("OutboundRecord", entityId, operationType, detail, entityNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作日志失败（OutboundRecord, {OperationType}, {EntityId}）", operationType, entityId);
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

    /// <summary>
    /// 退货出库（ReturnOut）新增/删除后重算来源单（采购净到货、委外净回收 → 状态）。
    /// ⚠️ 退货出库以「退货-原入库号」（ReturnSourceInventoryBatchNo）反查原入库批的 SourceOrderNo，
    ///    出库记录自身的 SourceOrderNo 通常为空，不作为主依据，仅作兜底（2026-11-09）。
    /// </summary>
    private async Task TrySyncReturnSourceOrdersAsync(IReadOnlyCollection<OutboundRecord> records)
    {
        if (_syncService == null || records.Count == 0) return;

        var returnRecords = records.Where(r => r.OutboundType == OutboundType.ReturnOut).ToList();
        if (returnRecords.Count == 0) return;

        var orderNos = new List<string>();

        var returnBatchNos = returnRecords
            .Select(r => r.ReturnSourceInventoryBatchNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (returnBatchNos.Count > 0)
        {
            var sourceOrders = await _context.InventoryBatches.AsNoTracking()
                .Where(b => returnBatchNos.Contains(b.InventoryBatchNo) && b.SourceOrderNo != null)
                .Select(b => b.SourceOrderNo)
                .ToListAsync();
            orderNos.AddRange(sourceOrders
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!));
        }

        // 兜底：出库记录自身填了来源单号（部分历史/导入数据）
        orderNos.AddRange(returnRecords
            .Select(r => r.SourceOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!));

        foreach (var orderNo in orderNos.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await _syncService.SyncSourceOrdersAsync(new List<string> { orderNo });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "来源单同步失败（不影响主流程）: SourceOrderNo={SourceOrderNo}", orderNo);
            }
        }
    }

    /// <summary>
    /// 委外制成品出库新增/删除/修改后重算委外制成品单的实发量与完成状态（2026-11-23）。
    /// </summary>
    private async Task TrySyncSubcontractManufacturingOrdersAsync(IReadOnlyCollection<OutboundRecord> records)
    {
        if (_syncService == null || records.Count == 0) return;

        var orderNos = records
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut)
            .Select(r => r.SourceOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (orderNos.Count == 0) return;

        try
        {
            await _syncService.SyncSourceOrdersAsync(orderNos);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "委外制成品单同步失败（不影响主流程）");
        }
    }

    /// <summary>委外制成品出库：WZ 单号必填且必须真实存在（2026-11-23）。</summary>
    private async Task ValidateSubcontractManufacturingOutAsync(string? sourceOrderNo, string rowPrefix = "")
    {
        if (string.IsNullOrWhiteSpace(sourceOrderNo))
            throw new BusinessException($"{rowPrefix}出库类型为委外制成品时，委外制成品单号(WZ)必填");

        var no = sourceOrderNo.Trim();
        var exists = await _context.SubcontractFinishedOrders.AsNoTracking()
            .AnyAsync(s => s.OrderNo == no);
        if (!exists)
            throw new BusinessException($"{rowPrefix}委外制成品单「{no}」不存在");
    }

    /// <summary>
    /// 出库类型白名单校验（2026-11-27）：按库存批所属仓库限定可用的出库类型。
    /// 未知仓库不校验。单条 / 批量 / 更新三路径共用。
    /// <para>2026-12-05：更新路径传 <paramref name="originalType"/>，历史记录类型未变更时跳过白名单
    /// （外来成品待检区 / 备料成品区的历史销售出库记录仍可编辑，仅禁止新建）。</para>
    /// </summary>
    private static void EnsureOutboundTypeAllowed(
        string? warehouseCode, OutboundType outboundType, string rowPrefix = "",
        OutboundType? originalType = null)
    {
        if (originalType.HasValue && originalType.Value == outboundType) return;
        if (string.IsNullOrEmpty(warehouseCode)) return;
        if (WarehouseAllowedOutboundTypes.IsAllowed(warehouseCode, outboundType)) return;

        var allowed = string.Join("、", WarehouseAllowedOutboundTypes.GetAllowed(warehouseCode)
            .Select(EnumHelper.GetDisplayName));
        throw new BusinessException(
            $"{rowPrefix}该仓库不允许「{EnumHelper.GetDisplayName(outboundType)}」，可选：{allowed}");
    }

    /// <summary>
    /// 出库单一致性校验（2026-11-24，单条 / 批量 / 更新三路径共用）：
    /// 目标单位必填（免检转出改用「目标仓库」，不校验目标单位）；销售出库工单号必填；
    /// 委外两类单号必填且必须真实存在；生产领料的去向与工单号匹配。
    /// </summary>
    private async Task ValidateOutboundRulesAsync(
        OutboundType outboundType,
        string? workOrderNo,
        string? batchWorkOrderNo,
        OutboundUsageDestination? usageDestination,
        string? sourceOrderNo,
        string? targetCompany,
        string rowPrefix = "")
    {
        if (outboundType != OutboundType.ExemptTransferOut && string.IsNullOrWhiteSpace(targetCompany))
            throw new BusinessException($"{rowPrefix}目标单位必填");

        // 「非工单」哨兵不是真实工单号，视为未填
        var hasWorkOrder = !string.IsNullOrWhiteSpace(workOrderNo)
            && !string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal);

        if (outboundType == OutboundType.SalesOut && !hasWorkOrder)
            throw new BusinessException($"{rowPrefix}出库类型为销售出库时，出库工单号必填");

        if (outboundType == OutboundType.SubcontractOut)
        {
            if (string.IsNullOrWhiteSpace(sourceOrderNo))
                throw new BusinessException($"{rowPrefix}出库类型为委外穿孔时，委外单号必填");
            var no = sourceOrderNo.Trim();
            var exists = await _context.SubcontractOrders.AsNoTracking()
                .AnyAsync(o => o.OrderNo == no);
            if (!exists)
                throw new BusinessException($"{rowPrefix}委外-穿孔号「{no}」不存在");
        }
        else if (outboundType == OutboundType.SubcontractManufacturingOut)
        {
            await ValidateSubcontractManufacturingOutAsync(sourceOrderNo, rowPrefix);
        }

        if (outboundType == OutboundType.ProductionPick)
        {
            if (usageDestination == OutboundUsageDestination.OtherWorkOrder && !hasWorkOrder)
                throw new BusinessException($"{rowPrefix}领用去向为「其它工单」时，出库工单号必填");
            if (usageDestination == OutboundUsageDestination.SelfWorkOrder && string.IsNullOrWhiteSpace(batchWorkOrderNo))
                throw new BusinessException($"{rowPrefix}入库批无关联工单，不能选择「本工单」");
        }
    }

    /// <summary>免检转出的目标仓库解析结果。</summary>
    private sealed record ExemptTransferTarget(int WarehouseId, string Name);

    /// <summary>
    /// 免检转出校验（2026-12-05 建；2026-12-06 口径修正）：
    /// <para>① 必须指定目标仓库，且只能是订单成品区 / 备料成品区，不能与来源仓库相同；</para>
    /// <para>② 转入订单成品区（FG）→ 出库工单号必填且真实存在，库存批须为成品、已填制造状态，
    ///    该工单已设交货状态（按制造状态/制态附录 vs 交货状态/交态附录可判为订单成品或临界成品，两档均允许）；</para>
    /// <para>③ 转入备料成品区（FG_STOCK）→ 不要求工单号（备料区不绑定工单，目标批工单号由入库存侧清空）。</para>
    /// 非免检转出返回 null。单条 / 批量两路径共用（更新路径不允许编辑免检转出）。
    /// <para>来源库存批自身有无工单不作限制：备料成品区 / 外来成品待检区的批本就无归属工单，
    /// 转出到订单成品区的归属以「出库工单号」为准（用户 2026-12-06 拍板）。</para>
    /// </summary>
    private async Task<ExemptTransferTarget?> ValidateAndResolveExemptTransferAsync(
        OutboundType outboundType,
        int? targetWarehouseId,
        string? sourceWarehouseCode,
        InventoryBatch batch,
        string? resolvedWorkOrderNo,
        string rowPrefix = "")
    {
        if (outboundType != OutboundType.ExemptTransferOut) return null;

        if (!targetWarehouseId.HasValue)
            throw new BusinessException($"{rowPrefix}免检转出必须指定目标仓库（订单成品区 / 备料成品区）");

        var target = await _context.Warehouses.AsNoTracking()
            .Where(w => w.Id == targetWarehouseId.Value)
            .Select(w => new { w.Id, w.Code, w.Name })
            .FirstOrDefaultAsync();
        if (target == null)
            throw new BusinessException($"{rowPrefix}目标仓库不存在");

        var targetIsFg = IsFgWarehouseCode(target.Code);
        var targetIsStock = IsFinishedStockWarehouseCode(target.Code);
        if (!targetIsFg && !targetIsStock)
            throw new BusinessException($"{rowPrefix}免检转出目标仓库只能是订单成品区或备料成品区");

        if (!string.IsNullOrEmpty(sourceWarehouseCode)
            && string.Equals(target.Code, sourceWarehouseCode, StringComparison.OrdinalIgnoreCase))
            throw new BusinessException($"{rowPrefix}目标仓库不能与来源仓库相同");

        // 转入订单成品区：出库工单号必填，且物料须满足该工单的订单成品/临界成品条件
        if (targetIsFg)
        {
            var hasWorkOrder = !string.IsNullOrWhiteSpace(resolvedWorkOrderNo)
                && !string.Equals(resolvedWorkOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal);
            if (!hasWorkOrder)
                throw new BusinessException($"{rowPrefix}转入订单成品区的免检转出必须填写出库工单号");

            await ValidateExemptTransferFinishedAsync(resolvedWorkOrderNo!, batch, rowPrefix);
        }

        return new ExemptTransferTarget(target.Id, target.Name ?? string.Empty);
    }

    /// <summary>
    /// 免检转出物料与出库工单的成品归属校验（2026-12-06）：
    /// 物料须为成品、已填制造状态、工单须真实存在。
    /// 满足即能按「制造状态/制态附录 vs 交货状态/交态附录」判为订单成品（完全一致）
    /// 或临界成品（部分一致），两档均允许转入订单成品区。
    /// </summary>
    private async Task ValidateExemptTransferFinishedAsync(
        string workOrderNo, InventoryBatch batch, string rowPrefix)
    {
        if (batch.MaterialForm != MaterialForm.Finished)
            throw new BusinessException($"{rowPrefix}免检转出仅适用于成品，当前库存批不是成品");

        var workOrderExists = await _context.WorkOrders.AsNoTracking()
            .AnyAsync(w => w.WorkOrderNo == workOrderNo);
        if (!workOrderExists)
            throw new BusinessException($"{rowPrefix}免检转出出库工单号「{workOrderNo}」不存在");

        if (!EnumHelper.TryParse<DeliveryState>(batch.ManufacturingStatus).HasValue)
            throw new BusinessException($"{rowPrefix}库存批未填写制造状态，无法判定订单成品/临界成品");
    }

    /// <summary>
    /// 销售出库「订单成品」校验（2026-11-24）：
    /// 成品三区（订单成品区 / 备料成品区 / 外来成品待检区）销售出库时，库存批的「制造状态 + 制态附录」
    /// 必须与归属工单的「交货状态 + 交态附录」完全一致（成品归属 = 订单成品）；仅部分一致的「临界成品」
    /// 还不是正式交付态，不得销售出库。备料成品区的归属工单取手填值（见 <see cref="ResolveSalesOutWorkOrderNo"/>）。
    /// </summary>
    private async Task ValidateSalesOutFinishedMatchAsync(
        OutboundType outboundType, string? workOrderNo, InventoryBatch batch,
        string? warehouseCode, string rowPrefix = "")
    {
        if (outboundType != OutboundType.SalesOut || !IsSalesOutFinishedWarehouseCode(warehouseCode))
            return;

        // 工单号必填已在 ValidateOutboundRulesAsync 校验，这里只在有真实工单号时核对交付条件
        if (string.IsNullOrWhiteSpace(workOrderNo)
            || string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.Ordinal))
            return;

        var workOrder = await _context.WorkOrders.AsNoTracking()
            .Where(w => w.WorkOrderNo == workOrderNo)
            .Select(w => new { w.DeliveryState, w.DeliveryStateAppendix })
            .FirstOrDefaultAsync();
        if (workOrder == null)
            throw new BusinessException($"{rowPrefix}销售出库归属工单「{workOrderNo}」不存在，无法核对订单成品交付条件");

        var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(batch.ManufacturingStatus);
        if (!manufacturingStatus.HasValue)
            throw new BusinessException($"{rowPrefix}库存批未填写制造状态，不满足订单成品交付条件，不能销售出库");

        var match = OrderMatchHelper.ResolveByDelivery(
            manufacturingStatus.Value, batch.ManufacturingStatusAppendix,
            workOrder.DeliveryState, workOrder.DeliveryStateAppendix);
        if (match != OrderMatch.Order)
            throw new BusinessException(
                $"{rowPrefix}库存批为「临界成品」（制造状态/制态附录与工单交货状态/交态附录不一致），不满足订单成品交付条件，不能销售出库");
    }

    /// <summary>
    /// 退货出库校验（2026-11-25，单条 / 批量 / 更新三路径共用）：
    /// <para>① 必须指定「退货-原入库号」，且该入库批为外购/委外来料并带来源单号；</para>
    /// <para>② 退货批形态必须与来料（原入库批）形态一致 —— 原材料厂家不接受加工过的料退货，
    ///    形态不一致（如荒管采购却退成品）只能走「其它」出库；只比形态，不比工厂牌号/规格（牌号可能录错）；</para>
    /// <para>③ 累计退货量（含本次）不得超过该来源单累计到货量（采购按整单、委外按单号+序号子项）。</para>
    /// 返回本次退货归属的（来源单号, 序号），供批量路径在内存中累加（未保存记录进不了数据库查询）。
    /// </summary>
    private async Task<(string OrderNo, int? Sequence)?> ValidateReturnOutAsync(
        OutboundType outboundType,
        InventoryBatch returnedBatch,
        string? returnSourceInventoryBatchNo,
        decimal outboundQuantity,
        decimal outboundWeight,
        IReadOnlyDictionary<(string OrderNo, int? Sequence), (decimal Quantity, decimal Weight)>? inBatchReturns = null,
        long? excludeRecordId = null,
        string rowPrefix = "")
    {
        if (outboundType != OutboundType.ReturnOut) return null;

        if (string.IsNullOrWhiteSpace(returnSourceInventoryBatchNo))
            throw new BusinessException($"{rowPrefix}退货出库必须指定「退货-原入库号」");

        var no = returnSourceInventoryBatchNo.Trim();
        var sourceBatch = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.InventoryBatchNo == no)
            .Select(b => new { b.InboundSource, b.MaterialForm, b.SourceOrderNo, b.SourceOrderSequence })
            .FirstOrDefaultAsync();
        if (sourceBatch == null)
            throw new BusinessException($"{rowPrefix}退货-原入库号「{no}」不存在");

        if (!InboundSourceKeys.IsSourceOrderBound(sourceBatch.InboundSource))
            throw new BusinessException($"{rowPrefix}退货-原入库号「{no}」不是外购/委外来料，不能走退货出库");
        if (string.IsNullOrWhiteSpace(sourceBatch.SourceOrderNo))
            throw new BusinessException($"{rowPrefix}退货-原入库号「{no}」未关联采购/委外单号，不能走退货出库");

        // 只比形态，不比工厂牌号 / 规格（牌号可能录错）
        if (returnedBatch.MaterialForm != sourceBatch.MaterialForm)
            throw new BusinessException(
                $"{rowPrefix}退货形态（{EnumHelper.GetDisplayName(returnedBatch.MaterialForm)}）与来料形态（{EnumHelper.GetDisplayName(sourceBatch.MaterialForm)}）不一致，" +
                "原材料厂家不接受加工过的料退货，请改选「其它」出库");

        var orderNo = sourceBatch.SourceOrderNo!;
        var sequence = sourceBatch.SourceOrderSequence;
        var inBatch = inBatchReturns != null && inBatchReturns.TryGetValue((orderNo, sequence), out var acc)
            ? acc
            : (Quantity: 0m, Weight: 0m);

        await ValidateReturnCapAsync(
            sourceBatch.InboundSource!, orderNo, sequence,
            outboundQuantity, outboundWeight, inBatch.Quantity, inBatch.Weight, excludeRecordId, rowPrefix);

        return (orderNo, sequence);
    }

    /// <summary>
    /// 退货量上限：累计退货（数据库已有 + 本批内存累计 + 本次）≤ 该来源单累计到货。
    /// 到货量未跟踪（=0）时不做限制。采购按整单汇总；委外按「委外单号 + 序号」子项汇总（序号为空则按整单）。
    /// </summary>
    private async Task ValidateReturnCapAsync(
        string inboundSource,
        string sourceOrderNo,
        int? sourceOrderSequence,
        decimal outboundQuantity,
        decimal outboundWeight,
        decimal inBatchQuantity,
        decimal inBatchWeight,
        long? excludeRecordId,
        string rowPrefix)
    {
        // 该来源单（+序号）下所有来源入库批号
        var sourceBatchNos = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo == sourceOrderNo
                        && (sourceOrderSequence == null || b.SourceOrderSequence == sourceOrderSequence))
            .Select(b => b.InventoryBatchNo)
            .ToListAsync();
        if (sourceBatchNos.Count == 0) return;

        var excludeId = excludeRecordId ?? 0L;
        var returnQuery = _context.OutboundRecords.AsNoTracking()
            .Where(o => o.OutboundType == OutboundType.ReturnOut
                        && o.ReturnSourceInventoryBatchNo != null
                        && sourceBatchNos.Contains(o.ReturnSourceInventoryBatchNo)
                        && (excludeId == 0 || o.Id != excludeId));
        var existingQty = await returnQuery.SumAsync(o => (int?)o.OutboundQuantity) ?? 0;
        var existingWt = await returnQuery.SumAsync(o => (decimal?)o.OutboundWeight) ?? 0m;

        var totalReturnQty = existingQty + inBatchQuantity + outboundQuantity;
        var totalReturnWt = existingWt + inBatchWeight + outboundWeight;

        decimal receivedQty;
        decimal receivedWt;
        if (inboundSource == InboundSourceKeys.Subcontract)
        {
            var items = _context.SubcontractReturnItems.AsNoTracking()
                .Where(r => r.OrderNo == sourceOrderNo
                            && (sourceOrderSequence == null || r.Sequence == sourceOrderSequence));
            receivedQty = await items.SumAsync(r => (int?)r.ReturnedQuantity) ?? 0;
            receivedWt = await items.SumAsync(r => (decimal?)r.ReturnedWeight) ?? 0m;
        }
        else
        {
            var po = await _context.PurchaseOrders.AsNoTracking()
                .Where(p => p.OrderNo == sourceOrderNo)
                .Select(p => new { p.ReceivedQuantity, p.ReceivedWeight })
                .FirstOrDefaultAsync();
            if (po == null) return;
            receivedQty = po.ReceivedQuantity;
            receivedWt = po.ReceivedWeight;
        }

        if (receivedQty > 0 && totalReturnQty > receivedQty)
            throw new BusinessException(
                $"{rowPrefix}退货支数超限：累计退货 {totalReturnQty} 支 > 该单累计到货 {receivedQty} 支");
        if (receivedWt > 0 && totalReturnWt > receivedWt)
            throw new BusinessException(
                $"{rowPrefix}退货重量超限：累计退货 {totalReturnWt:G29}kg > 该单累计到货 {receivedWt:G29}kg");
    }

    public async Task<OutboundRecordDto> OutboundAsync(CreateOutboundRequest request)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        try
        {
            var batch = await _context.InventoryBatches
                .FirstOrDefaultAsync(b => b.Id == request.InventoryBatchId);

            if (batch == null)
                throw new BusinessException("批次不存在");

            var warehouseCode = await _context.Warehouses.AsNoTracking()
                .Where(w => w.Id == batch.WarehouseId)
                .Select(w => w.Code)
                .FirstOrDefaultAsync();

            // 出库类型白名单校验（2026-11-27）
            EnsureOutboundTypeAllowed(warehouseCode, request.OutboundType);

            // 出库工单号：免检转出/销售出库手填优先，未填回落库存批工单（2026-12-06）
            var resolvedWorkOrderNo = ResolveSalesOutWorkOrderNo(
                request.OutboundType, request.WorkOrderNo ?? batch.WorkOrderNo, batch.WorkOrderNo, warehouseCode);

            // 免检转出：解析目标仓库，转入订单成品区时按出库工单号校验成品归属（2026-12-06）
            var exemptTarget = await ValidateAndResolveExemptTransferAsync(
                request.OutboundType, request.TargetWarehouseId, warehouseCode, batch, resolvedWorkOrderNo);

            var resolvedUsageDestination = ResolveUsageDestination(
                request.OutboundType, resolvedWorkOrderNo, batch.WorkOrderNo);
            await ValidateOutboundRulesAsync(
                request.OutboundType, resolvedWorkOrderNo, batch.WorkOrderNo,
                request.UsageDestination ?? resolvedUsageDestination,
                request.SourceOrderNo, request.TargetCompany);
            // 成品三区销售出库：必须为订单成品（临界成品不得出库，2026-11-24）
            await ValidateSalesOutFinishedMatchAsync(
                request.OutboundType, resolvedWorkOrderNo, batch, warehouseCode);
            // 退货出库：原入库批形态一致 + 退货量 ≤ 累计到货（2026-11-25）
            await ValidateReturnOutAsync(
                request.OutboundType, batch, request.ReturnSourceInventoryBatchNo,
                request.OutboundQuantity, request.OutboundWeight);

            if (batch.RemainingQuantity < request.OutboundQuantity)
                throw new BusinessException($"剩余支数不足（剩余{batch.RemainingQuantity}，出库{request.OutboundQuantity}）");

            if (batch.RemainingWeight < request.OutboundWeight)
                throw new BusinessException($"剩余重量不足（剩余{batch.RemainingWeight:G29}kg，出库{request.OutboundWeight:G29}kg）");

            if (request.OutboundMeters.HasValue && batch.RemainingMeters.HasValue
                && batch.RemainingMeters.Value < request.OutboundMeters.Value)
                throw new BusinessException($"剩余米数不足（剩余{batch.RemainingMeters:G29}m，出库{request.OutboundMeters:G29}m）");

            batch.RemainingQuantity -= request.OutboundQuantity;
            batch.RemainingWeight -= request.OutboundWeight;
            if (request.OutboundMeters.HasValue && batch.RemainingMeters.HasValue)
                batch.RemainingMeters -= request.OutboundMeters.Value;

            var record = new OutboundRecord
            {
                InventoryBatchId = request.InventoryBatchId,
                InventoryBatchNo = batch.InventoryBatchNo,
                OutboundType = request.OutboundType,
                WorkOrderNo = resolvedWorkOrderNo,
                UsageDestination = request.UsageDestination ?? resolvedUsageDestination,
                ReturnSourceInventoryBatchNo = request.ReturnSourceInventoryBatchNo,
                SourceOrderNo = request.SourceOrderNo,
                TargetCompany = request.TargetCompany,
                TargetWarehouseId = exemptTarget?.WarehouseId,
                OutboundQuantity = request.OutboundQuantity,
                OutboundWeight = request.OutboundWeight,
                OutboundMeters = request.OutboundMeters,
                OutboundDate = request.OutboundDate,
                Remark = request.Remark,
            };

            _context.OutboundRecords.Add(record);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await LogOperationAsync((int)record.Id, "创建",
                $"出库类型={EnumHelper.GetDisplayName(record.OutboundType)}, 入库号={record.InventoryBatchNo}, 出库工单号={record.WorkOrderNo}, 出库数量={record.OutboundQuantity}, 出库重量={record.OutboundWeight:G29}kg, 出库日期={record.OutboundDate:yyyy-MM-dd}, 备注={record.Remark}",
                record.InventoryBatchNo);

            // 刷新出库记录实际写入的出库工单号（而非批次原工单号），保证计划所属工单读模型同步
            await TryRefreshExecutionSummaryAsync(record.WorkOrderNo);

            // 退货出库新增 → 退货量增加 → 采购净到货/委外净回收变化 → 重算来源单数量与状态（2026-11-09）
            await TrySyncReturnSourceOrdersAsync(new[] { record });
            // 委外制成品出库 → 实发量变化 → 重算委外制成品单完成状态（2026-11-23）
            await TrySyncSubcontractManufacturingOrdersAsync(new[] { record });

            var dto = OutboundToDto(record);
            dto.TargetWarehouseName = exemptTarget?.Name;
            return dto;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<BatchOutboundResult> BatchOutboundAsync(BatchOutboundRequest request)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var batchIds = request.Items.Select(i => i.InventoryBatchId).Distinct().ToList();
            var batches = await _context.InventoryBatches
                .Where(b => batchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id);

            var warehouseIds = batches.Values.Select(b => b.WarehouseId).Distinct().ToList();
            var warehouseCodes = await _context.Warehouses.AsNoTracking()
                .Where(w => warehouseIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => w.Code);

            var results = new List<OutboundRecordDto>();
            var createdRecords = new List<OutboundRecord>();
            // 退货量上限在批量路径需内存累计（同批未保存的退货记录进不了数据库查询）
            var inBatchReturns = new Dictionary<(string OrderNo, int? Sequence), (decimal Quantity, decimal Weight)>();

            foreach (var item in request.Items)
            {
                if (!batches.TryGetValue(item.InventoryBatchId, out var batch))
                    throw new BusinessException($"批次ID={item.InventoryBatchId}不存在");

                var resolvedOutboundType = item.OutboundType ?? request.OutboundType;
                var resolvedSourceOrderNo = item.SourceOrderNo ?? request.SourceOrderNo;
                // 出库类型白名单校验（2026-11-27）
                EnsureOutboundTypeAllowed(
                    warehouseCodes.GetValueOrDefault(batch.WarehouseId), resolvedOutboundType,
                    $"批次{batch.InventoryBatchNo}：");
                // 出库工单号：免检转出/销售出库手填优先，未填回落库存批工单（2026-12-06）
                var resolvedWorkOrderNo = ResolveSalesOutWorkOrderNo(
                    resolvedOutboundType, item.WorkOrderNo ?? request.WorkOrderNo ?? batch.WorkOrderNo,
                    batch.WorkOrderNo, warehouseCodes.GetValueOrDefault(batch.WarehouseId),
                    $"批次{batch.InventoryBatchNo}：");
                // 免检转出：解析目标仓库，转入订单成品区时按出库工单号校验成品归属（2026-12-06）
                var exemptTarget = await ValidateAndResolveExemptTransferAsync(
                    resolvedOutboundType, item.TargetWarehouseId ?? request.TargetWarehouseId,
                    warehouseCodes.GetValueOrDefault(batch.WarehouseId), batch, resolvedWorkOrderNo,
                    $"批次{batch.InventoryBatchNo}：");
                var resolvedTargetCompany = item.TargetCompany ?? request.TargetCompany;
                var resolvedUsageDestination = item.UsageDestination ?? request.UsageDestination
                    ?? ResolveUsageDestination(resolvedOutboundType, resolvedWorkOrderNo, batch.WorkOrderNo);

                await ValidateOutboundRulesAsync(
                    resolvedOutboundType, resolvedWorkOrderNo, batch.WorkOrderNo,
                    resolvedUsageDestination, resolvedSourceOrderNo, resolvedTargetCompany,
                    $"批次{batch.InventoryBatchNo}：");
                // 成品三区销售出库：必须为订单成品（临界成品不得出库，2026-11-24）
                await ValidateSalesOutFinishedMatchAsync(
                    resolvedOutboundType, resolvedWorkOrderNo, batch,
                    warehouseCodes.GetValueOrDefault(batch.WarehouseId), $"批次{batch.InventoryBatchNo}：");
                // 退货出库：原入库批形态一致 + 退货量 ≤ 累计到货（2026-11-25）
                var returnKey = await ValidateReturnOutAsync(
                    resolvedOutboundType, batch,
                    item.ReturnSourceInventoryBatchNo ?? request.ReturnSourceInventoryBatchNo,
                    item.OutboundQuantity, item.OutboundWeight,
                    inBatchReturns, null, $"批次{batch.InventoryBatchNo}：");
                if (returnKey is { } rk)
                {
                    var acc = inBatchReturns.GetValueOrDefault(rk);
                    inBatchReturns[rk] = (acc.Quantity + item.OutboundQuantity, acc.Weight + item.OutboundWeight);
                }

                if (batch.RemainingQuantity < item.OutboundQuantity)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余支数不足（剩余{batch.RemainingQuantity}，出库{item.OutboundQuantity}）");

                if (batch.RemainingWeight < item.OutboundWeight)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余重量不足（剩余{batch.RemainingWeight:G29}kg，出库{item.OutboundWeight:G29}kg）");

                if (item.OutboundMeters.HasValue && batch.RemainingMeters.HasValue
                    && batch.RemainingMeters.Value < item.OutboundMeters.Value)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余米数不足（剩余{batch.RemainingMeters:G29}m，出库{item.OutboundMeters:G29}m）");

                batch.RemainingQuantity -= item.OutboundQuantity;
                batch.RemainingWeight -= item.OutboundWeight;
                if (item.OutboundMeters.HasValue && batch.RemainingMeters.HasValue)
                    batch.RemainingMeters -= item.OutboundMeters.Value;

                var record = new OutboundRecord
                {
                    InventoryBatchId = item.InventoryBatchId,
                    InventoryBatchNo = batch.InventoryBatchNo,
                    OutboundType = resolvedOutboundType,
                    WorkOrderNo = resolvedWorkOrderNo,
                    UsageDestination = resolvedUsageDestination,
                    ReturnSourceInventoryBatchNo = item.ReturnSourceInventoryBatchNo ?? request.ReturnSourceInventoryBatchNo,
                    SourceOrderNo = resolvedSourceOrderNo,
                    TargetCompany = resolvedTargetCompany,
                    TargetWarehouseId = exemptTarget?.WarehouseId,
                    OutboundQuantity = item.OutboundQuantity,
                    OutboundWeight = item.OutboundWeight,
                    OutboundMeters = item.OutboundMeters,
                    OutboundDate = request.OutboundDate,
                    Remark = item.Remark ?? request.Remark,
                };

                _context.OutboundRecords.Add(record);
                createdRecords.Add(record);

                var dto = OutboundToDto(record);
                dto.TargetWarehouseName = exemptTarget?.Name;
                results.Add(dto);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            // 操作日志：批量出库合并为 1 条摘要（避免展开 N 条）
            if (createdRecords.Count > 0)
            {
                var first = createdRecords[0];
                var batchNos = string.Join("、", createdRecords.Select(r => r.InventoryBatchNo).Distinct());
                await LogOperationAsync((int)first.Id, "创建",
                    $"批量出库 {createdRecords.Count} 条, 入库号={batchNos}",
                    first.InventoryBatchNo);
            }

            // 刷新出库记录实际写入的出库工单号（而非批次原工单号），保证计划所属工单读模型同步
            var woNos = results
                .Where(r => !string.IsNullOrWhiteSpace(r.WorkOrderNo))
                .Select(r => r.WorkOrderNo!)
                .Distinct()
                .ToList();
            foreach (var woNo in woNos)
                await TryRefreshExecutionSummaryAsync(woNo);

            // 退货出库新增 → 退货量增加 → 重算来源单数量与状态（2026-11-09）
            await TrySyncReturnSourceOrdersAsync(createdRecords);
            // 委外制成品出库 → 实发量变化 → 重算委外制成品单完成状态（2026-11-23）
            await TrySyncSubcontractManufacturingOrdersAsync(createdRecords);

            return new BatchOutboundResult
            {
                SuccessCount = results.Count,
                Records = results
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<OutboundRecordDto> UpdateOutboundRecordAsync(long id, UpdateOutboundRecordRequest request)
    {
        using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        try
        {
            var entity = await _context.OutboundRecords
                .FirstOrDefaultAsync(r => r.Id == id);

            if (entity == null)
                throw new BusinessException("出库记录不存在");

            // 免检转出记录不允许编辑：已确认链路改写会失配，未确认如需调整请删除后重出（2026-12-05）
            if (entity.OutboundType == OutboundType.ExemptTransferOut)
                throw new BusinessException("免检转出记录不支持编辑，如需调整请删除后重新出库");

            // 其它类型不能改成免检转出（须走创建路径以生成目标仓库待确认提醒，2026-12-05）
            if (request.OutboundType.HasValue
                && request.OutboundType.Value == OutboundType.ExemptTransferOut
                && entity.OutboundType != OutboundType.ExemptTransferOut)
                throw new BusinessException("免检转出只能通过出库创建，不能由其它出库类型修改而来");

            var oldQty = entity.OutboundQuantity;
            var oldWt = entity.OutboundWeight;
            var oldOutboundMeters = entity.OutboundMeters;
            var oldWorkOrderNo = entity.WorkOrderNo;
            var oldOutboundType = entity.OutboundType;
            var oldReturnSourceInventoryBatchNo = entity.ReturnSourceInventoryBatchNo;
            var oldSourceOrderNo = entity.SourceOrderNo;
            // 变更检测基准值（覆写前捕获）
            var oldOutboundDate = entity.OutboundDate;
            var oldTargetCompany = entity.TargetCompany;
            var oldRemark = entity.Remark;
            var oldUsageDestination = entity.UsageDestination;

            entity.OutboundType = request.OutboundType ?? entity.OutboundType;
            entity.WorkOrderNo = request.WorkOrderNo ?? entity.WorkOrderNo;
            entity.ReturnSourceInventoryBatchNo = request.ReturnSourceInventoryBatchNo ?? entity.ReturnSourceInventoryBatchNo;
            // 原漏赋值：委外单号可编辑（校验「委外两类必填」依赖本行，2026-11-24 补）
            entity.SourceOrderNo = request.SourceOrderNo ?? entity.SourceOrderNo;
            entity.TargetCompany = request.TargetCompany ?? entity.TargetCompany;
            if (request.OutboundQuantity.HasValue) entity.OutboundQuantity = request.OutboundQuantity.Value;
            if (request.OutboundWeight.HasValue) entity.OutboundWeight = request.OutboundWeight.Value;
            if (request.OutboundMeters.HasValue) entity.OutboundMeters = request.OutboundMeters.Value;
            if (request.OutboundDate.HasValue) entity.OutboundDate = request.OutboundDate.Value;
            entity.Remark = request.Remark ?? entity.Remark;

            var batch = await _context.InventoryBatches
                .FirstOrDefaultAsync(b => b.Id == entity.InventoryBatchId);

            string? warehouseCode = null;
            if (batch != null)
            {
                warehouseCode = await _context.Warehouses.AsNoTracking()
                    .Where(w => w.Id == batch.WarehouseId)
                    .Select(w => w.Code)
                    .FirstOrDefaultAsync();
                // 订单成品区 / 外来成品待检区销售出库：归属工单号一律取库存批自身工单，不采信手填（2026-11-24）
                entity.WorkOrderNo = ResolveSalesOutWorkOrderNo(
                    entity.OutboundType, entity.WorkOrderNo, batch.WorkOrderNo, warehouseCode);
                // 出库类型白名单校验（2026-11-27）；历史记录类型未变更时放行（2026-12-05）
                EnsureOutboundTypeAllowed(warehouseCode, entity.OutboundType, originalType: oldOutboundType);
            }

            // 领用去向：显式传入优先；否则按「出库类型 + 出库工单号 ?= 入库批工单号」重推导
            if (request.UsageDestination.HasValue)
                entity.UsageDestination = request.UsageDestination.Value;
            else if (batch != null)
                entity.UsageDestination = ResolveUsageDestination(entity.OutboundType, entity.WorkOrderNo, batch.WorkOrderNo);

            await ValidateOutboundRulesAsync(
                entity.OutboundType, entity.WorkOrderNo, batch?.WorkOrderNo,
                entity.UsageDestination, entity.SourceOrderNo, entity.TargetCompany);
            // 成品三区销售出库：必须为订单成品（临界成品不得出库，2026-11-24）
            if (batch != null)
                await ValidateSalesOutFinishedMatchAsync(
                    entity.OutboundType, entity.WorkOrderNo, batch, warehouseCode);
            // 退货出库：原入库批形态一致 + 退货量 ≤ 累计到货（更新时排除自身旧值，2026-11-25）
            if (batch != null)
                await ValidateReturnOutAsync(
                    entity.OutboundType, batch, entity.ReturnSourceInventoryBatchNo,
                    entity.OutboundQuantity, entity.OutboundWeight,
                    excludeRecordId: id);

            var deltaQty = entity.OutboundQuantity - oldQty;
            var deltaWt = entity.OutboundWeight - oldWt;
            var deltaMeters = (entity.OutboundMeters ?? 0m) - (oldOutboundMeters ?? 0m);
            if (deltaQty != 0 || deltaWt != 0 || deltaMeters != 0)
            {
                if (batch == null)
                    throw new BusinessException("关联的库存批次不存在");
                if (batch.RemainingQuantity < deltaQty)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余支数不足（剩余{batch.RemainingQuantity}，调整差额{deltaQty}）");
                if (batch.RemainingWeight < deltaWt)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余重量不足（剩余{batch.RemainingWeight:G29}kg，调整差额{deltaWt:G29}kg）");
                if (deltaMeters > 0 && batch.RemainingMeters.HasValue && batch.RemainingMeters.Value < deltaMeters)
                    throw new BusinessException($"批次{batch.InventoryBatchNo}剩余米数不足（剩余{batch.RemainingMeters:G29}m，调整差额{deltaMeters:G29}m）");

                batch.RemainingQuantity -= deltaQty;
                batch.RemainingWeight -= deltaWt;
                if (deltaMeters != 0 && batch.RemainingMeters.HasValue)
                    batch.RemainingMeters -= deltaMeters;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            // 操作日志：汇总本次实际变更的字段
            var outboundChanges = new List<string>();
            if (oldOutboundType != entity.OutboundType)
                outboundChanges.Add($"出库类型: {EnumHelper.GetDisplayName(oldOutboundType)} → {EnumHelper.GetDisplayName(entity.OutboundType)}");
            if (!string.Equals(oldWorkOrderNo, entity.WorkOrderNo, StringComparison.Ordinal))
                outboundChanges.Add($"出库工单号: {oldWorkOrderNo} → {entity.WorkOrderNo}");
            if (!string.Equals(oldReturnSourceInventoryBatchNo, entity.ReturnSourceInventoryBatchNo, StringComparison.Ordinal))
                outboundChanges.Add($"退货-原入库号: {oldReturnSourceInventoryBatchNo} → {entity.ReturnSourceInventoryBatchNo}");
            if (!string.Equals(oldSourceOrderNo, entity.SourceOrderNo, StringComparison.Ordinal))
                outboundChanges.Add($"来源单号: {oldSourceOrderNo} → {entity.SourceOrderNo}");
            if (!string.Equals(oldTargetCompany, entity.TargetCompany, StringComparison.Ordinal))
                outboundChanges.Add($"目标单位: {oldTargetCompany} → {entity.TargetCompany}");
            if (oldQty != entity.OutboundQuantity)
                outboundChanges.Add($"出库数量: {oldQty} → {entity.OutboundQuantity}");
            if (oldWt != entity.OutboundWeight)
                outboundChanges.Add($"出库重量: {oldWt:G29} → {entity.OutboundWeight:G29}kg");
            if (oldOutboundMeters != entity.OutboundMeters)
                outboundChanges.Add($"出库米数: {oldOutboundMeters?.ToString("G29") ?? "-"} → {entity.OutboundMeters?.ToString("G29") ?? "-"}");
            if (oldOutboundDate != entity.OutboundDate)
                outboundChanges.Add($"出库日期: {oldOutboundDate:yyyy-MM-dd} → {entity.OutboundDate:yyyy-MM-dd}");
            if (!string.Equals(oldRemark, entity.Remark, StringComparison.Ordinal))
                outboundChanges.Add($"备注: {oldRemark} → {entity.Remark}");
            if (oldUsageDestination != entity.UsageDestination)
                outboundChanges.Add($"领用去向: {oldUsageDestination} → {entity.UsageDestination}");
            if (outboundChanges.Count > 0)
                await LogOperationAsync((int)entity.Id, "变更",
                    $"入库号={entity.InventoryBatchNo}, " + string.Join("; ", outboundChanges),
                    entity.InventoryBatchNo);

            // 刷新出库记录实际工单号（可能被本次修改）；若工单号被变更，旧工单号也需重算（此前计入的出库量消失）
            await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
            if (!string.IsNullOrWhiteSpace(oldWorkOrderNo)
                && !string.Equals(oldWorkOrderNo, entity.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                await TryRefreshExecutionSummaryAsync(oldWorkOrderNo);

            // 委外制成品出库修改 → 实发量变化 → 重算委外制成品单完成状态（2026-11-23）
            await TrySyncSubcontractManufacturingOrdersAsync(new[] { entity });

            // 退货出库修改 → 退货量变化 → 重算来源单（2026-11-25 补：原更新路径漏同步）
            // 若来源单/类型被改动，旧来源单也需重算（此前计入的退货量消失）
            if (oldOutboundType == OutboundType.ReturnOut || entity.OutboundType == OutboundType.ReturnOut)
            {
                var recordsToSync = new List<OutboundRecord> { entity };
                if (oldOutboundType == OutboundType.ReturnOut)
                    recordsToSync.Add(new OutboundRecord
                    {
                        OutboundType = oldOutboundType,
                        ReturnSourceInventoryBatchNo = oldReturnSourceInventoryBatchNo,
                        SourceOrderNo = oldSourceOrderNo
                    });
                await TrySyncReturnSourceOrdersAsync(recordsToSync);
            }

            var dto = OutboundToDto(entity);
            return dto;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task HardDeleteOutboundRecordAsync(long id)
    {
        var entity = await _context.OutboundRecords
            .FirstOrDefaultAsync(r => r.Id == id);

        if (entity == null)
            throw new BusinessException("出库记录不存在");

        // 已被生产批次合并投料/领料引用（ProductionBatchInventory.OutboundRecordId）→ 禁止删除，避免破坏领料追溯
        var referenced = await _context.ProductionBatchInventories
            .AnyAsync(x => x.OutboundRecordId == id);
        if (referenced)
            throw new BusinessException("该出库记录已被生产批次合并投料领用，不可删除");

        // 免检转出已确认转入 → 删除会破坏目标入库批的来源链路（2026-12-05）；未确认的允许删除（撤销待转入）
        if (entity.OutboundType == OutboundType.ExemptTransferOut && entity.TargetInboundBatchId.HasValue)
            throw new BusinessException("该免检转出已确认转入，不可删除；如需调整请先处理目标入库批");

        using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        try
        {
            var batch = await _context.InventoryBatches
                .FirstOrDefaultAsync(b => b.Id == entity.InventoryBatchId);
            if (batch != null)
            {
                batch.RemainingQuantity += entity.OutboundQuantity;
                batch.RemainingWeight += entity.OutboundWeight;
                if (entity.OutboundMeters.HasValue && batch.RemainingMeters.HasValue)
                    batch.RemainingMeters += entity.OutboundMeters.Value;
            }

            var workOrderNo = entity.WorkOrderNo;
            _context.OutboundRecords.Remove(entity);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await LogOperationAsync((int)entity.Id, "删除",
                $"出库类型={EnumHelper.GetDisplayName(entity.OutboundType)}, 入库号={entity.InventoryBatchNo}, 出库工单号={entity.WorkOrderNo}, 出库数量={entity.OutboundQuantity}, 出库重量={entity.OutboundWeight:G29}kg, 出库日期={entity.OutboundDate:yyyy-MM-dd}",
                entity.InventoryBatchNo);

            // 刷新出库记录实际工单号（删除后该工单出库量减少）
            await TryRefreshExecutionSummaryAsync(workOrderNo);

            // 退货出库删除后退货量减少 → 净到货/净回收变化，需重算来源单（采购/委外）到货字段与状态
            // ⚠️ 按「退货-原入库号」反查来源单（出库记录自身 SourceOrderNo 通常为空，原写法对退货单恒为空操作，2026-11-09 修正）
            await TrySyncReturnSourceOrdersAsync(new[] { entity });
            // 委外制成品出库删除 → 实发量减少 → 重算委外制成品单完成状态（2026-11-23）
            await TrySyncSubcontractManufacturingOrdersAsync(new[] { entity });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}
