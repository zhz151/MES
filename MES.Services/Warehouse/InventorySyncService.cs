using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Materials;
using MES.Services.Helpers;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Warehouse;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Warehouse;

public class InventorySyncService : IInventorySyncService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly ILogger<InventorySyncService> _logger;
    private readonly IMemoryCache _cache;
    private readonly ISubcontractFinishedOrderService _subcontractFinishedOrderService;

    public InventorySyncService(
        AppDbContext context,
        IConfigParameterService configService,
        IWorkOrderExecutionService workOrderExecutionService,
        ILogger<InventorySyncService> logger,
        IMemoryCache cache,
        ISubcontractFinishedOrderService subcontractFinishedOrderService)
    {
        _context = context;
        _configService = configService;
        _workOrderExecutionService = workOrderExecutionService;
        _logger = logger;
        _cache = cache;
        _subcontractFinishedOrderService = subcontractFinishedOrderService;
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

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        var cacheKey = $"InventoryService:ConfigMap:{category}";
        var map = await _cache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            return await _configService.GetConfigMapAsync(category);
        });
        return map?.GetValueOrDefault(key, defaultValue) ?? defaultValue;
    }

    public async Task<SourceOrderValidationResult> ValidateSourceOrderAsync(string sourceOrderNo, string inboundSource, int? sourceOrderSequence = null)
    {
        var result = new SourceOrderValidationResult { IsValid = true };

        if (string.IsNullOrEmpty(sourceOrderNo))
        {
            result.Warnings.Add("来源单号为空");
            result.IsValid = false;
            return result;
        }

        if (inboundSource == InboundSourceKeys.Purchase)
        {
            var order = await _context.PurchaseOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.OrderNo == sourceOrderNo);

            if (order == null)
            {
                result.Warnings.Add($"来源单号「{sourceOrderNo}」在采购订单中不存在");
                result.IsValid = false;
            }
            else
            {
                if (!string.IsNullOrEmpty(order.SourceWorkOrderNo))
                    result.ExpectedWorkOrderNo = order.SourceWorkOrderNo;
                result.MaterialCategory = order.MaterialCategory;
                result.PlantGrade = order.PlantGrade;
                result.Specification = order.Specification;
                if (order.SupplierId > 0)
                {
                    var supplier = await _context.SupplierProfiles
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.Id == order.SupplierId);
                    result.SupplierName = supplier?.SupplierName ?? supplier?.SupplierFullName;
                }
            }
        }
        else if (inboundSource == InboundSourceKeys.Subcontract)
        {
            var order = await _context.SubcontractOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.OrderNo == sourceOrderNo);

            if (order == null)
            {
                result.Warnings.Add($"来源单号「{sourceOrderNo}」在委外订单中不存在");
                result.IsValid = false;
            }
            else if (sourceOrderSequence.HasValue)
            {
                var item = await _context.SubcontractReturnItems
                    .AsNoTracking()
                    .FirstOrDefaultAsync(i => i.SubcontractOrderId == order.Id && i.Sequence == sourceOrderSequence.Value);

                if (item == null)
                {
                    result.Warnings.Add($"委外单「{sourceOrderNo}」中未找到序号 {sourceOrderSequence.Value} 的明细");
                    result.IsValid = false;
                }
                else
                {
                    result.MaterialCategory = item.MaterialCategory;
                    result.PlantGrade = item.PlantGrade;
                    result.Specification = item.ProcessSpecification;
                    if (!string.IsNullOrEmpty(item.SourceWorkOrderNo))
                        result.ExpectedWorkOrderNo = item.SourceWorkOrderNo;
                    if (order.SupplierId > 0)
                    {
                        var supplier = await _context.SupplierProfiles
                            .AsNoTracking()
                            .FirstOrDefaultAsync(s => s.Id == order.SupplierId);
                        result.SupplierName = supplier?.SupplierName ?? supplier?.SupplierFullName;
                    }
                }
            }
            else
            {
                // 未加工原料退回（无序号）：形态/牌号/规格以「实际发出批」为准，
                // 单头字段为人工选择、可能录错（真库 WW261207001 单头 RoughTube、实际发 RoundBar）。
                var actualBatch = await ResolveActualOutBatchAsync(order.OrderNo);
                result.MaterialCategory = actualBatch?.MaterialForm ?? order.OutMaterialCategory;
                result.PlantGrade = actualBatch?.PlantGrade ?? order.OutPlantGrade;
                result.Specification = actualBatch?.Specification ?? order.OutSpecification;
                if (order.SupplierId > 0)
                {
                    var supplier = await _context.SupplierProfiles
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.Id == order.SupplierId);
                    result.SupplierName = supplier?.SupplierName ?? supplier?.SupplierFullName;
                }
            }
        }

        else if (inboundSource == InboundSourceKeys.SubcontractManufacturing)
        {
            var order = await _context.SubcontractFinishedOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.OrderNo == sourceOrderNo);

            if (order == null)
            {
                result.Warnings.Add($"来源单号「{sourceOrderNo}」在委外制成品单中不存在");
                result.IsValid = false;
            }
            else
            {
                result.PlantGrade = order.OutPlantGrade;
                // 入库为加工后成品：规格取「回收目标规格」，未填回退「发出规格」
                result.Specification = string.IsNullOrWhiteSpace(order.TargetSpecification)
                    ? order.OutSpecification
                    : order.TargetSpecification;
                if (!string.IsNullOrEmpty(order.WorkOrderNo))
                    result.ExpectedWorkOrderNo = order.WorkOrderNo;

                if (order.SupplierId > 0)
                {
                    var supplier = await _context.SupplierProfiles
                        .AsNoTracking()
                        .FirstOrDefaultAsync(s => s.Id == order.SupplierId);
                    result.SupplierName = supplier?.SupplierName ?? supplier?.SupplierFullName;
                }
                // 档案缺失时回退单据快照
                if (string.IsNullOrEmpty(result.SupplierName) && !string.IsNullOrWhiteSpace(order.SupplierName))
                    result.SupplierName = order.SupplierName;
            }
        }

        // 来源工单解析出后，回填权威「订单号」用于自动填充（与定尺核查口径一致）
        if (!string.IsNullOrEmpty(result.ExpectedWorkOrderNo))
        {
            var sourceWo = await _context.WorkOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.WorkOrderNo == result.ExpectedWorkOrderNo);
            if (sourceWo != null)
            {
                result.SalesOrderNo = sourceWo.SalesOrderNo;
            }
        }

        return result;
    }

    /// <summary>
    /// 取委外单实际发出批（委外穿孔出库 → 原批，按出库日期取最近一条）。
    /// 用于「未加工原料退回」按实际发出形态带出，避免采信可能录错的单头字段（2026-12-07）。
    /// </summary>
    private async Task<InventoryBatch?> ResolveActualOutBatchAsync(string orderNo)
    {
        var outRows = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractOut && r.InventoryBatchNo != null)
            .Select(r => new { r.SourceOrderNo, r.InventoryBatchNo, r.OutboundDate, r.Id })
            .ToListAsync();
        var target = outRows
            .Where(r => string.Equals(r.SourceOrderNo, orderNo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.OutboundDate)
            .ThenByDescending(r => r.Id)
            .FirstOrDefault();
        if (target == null) return null;

        return await _context.InventoryBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.InventoryBatchNo == target.InventoryBatchNo);
    }

    public async Task<SourceOrderValidationResult> ValidateProductionBatchAsync(string productionBatchNo)
    {
        var result = new SourceOrderValidationResult { IsValid = true };

        if (string.IsNullOrEmpty(productionBatchNo))
        {
            result.Warnings.Add("生产批号为空");
            result.IsValid = false;
            return result;
        }

        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == productionBatchNo);

        if (batch == null)
        {
            result.Warnings.Add($"生产批号「{productionBatchNo}」不存在");
            result.IsValid = false;
            return result;
        }

        if (!string.IsNullOrEmpty(batch.WorkOrderNo))
        {
            result.ExpectedWorkOrderNo = batch.WorkOrderNo;
            // 批次已不再冗余项次（OrderItemIds 于 2026-10-14 删除）→ 经工单取其项次序号
            var wo = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => w.WorkOrderNo == batch.WorkOrderNo)
                .Select(w => new { w.OrderItemIds })
                .FirstOrDefaultAsync();
            result.OrderItemIds = wo?.OrderItemIds;
        }
        result.MaterialCategory = batch.SourceMaterialType;
        result.PlantGrade = batch.PlantGrade;
        result.Specification = batch.Specification;
        result.SalesOrderNo = batch.SalesOrderNo;
        result.HeatNo = batch.SourceHeatNo;
        result.ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(batch.ManufacturingStatus);
        result.SupplierName = batch.SourceName;
        result.ProductionType = batch.ProductionType;
        return result;
    }

    /// <summary>
    /// 按入库批次来源（采购单号/委外单号+序号/生产批号）解析应关联的工单号+订单号。
    /// 用于入库更正页点击「关联工单=是」时即时回填；来源单未关联工单时 IsValid 仍为 true 但 ExpectedWorkOrderNo 为空。
    /// </summary>
    public async Task<SourceOrderValidationResult> ResolveLinkedWorkOrderAsync(int inventoryBatchId)
    {
        var batch = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.Id == inventoryBatchId)
            .Select(b => new { b.InboundSource, b.SourceOrderNo, b.SourceOrderSequence, b.ProductionBatchNo, b.PackagingNo })
            .FirstOrDefaultAsync();

        if (batch == null)
            return new SourceOrderValidationResult { IsValid = false, Warnings = { "入库批次不存在" } };

        // 外购 → 采购单号；委外 → 委外单号+序号；检验/生产入库 → 生产批号
        if (batch.InboundSource == InboundSourceKeys.Purchase)
        {
            if (string.IsNullOrEmpty(batch.SourceOrderNo))
                return new SourceOrderValidationResult { IsValid = false, Warnings = { "批次未填写来源单号，无法匹配采购订单" } };
            return await ValidateSourceOrderAsync(batch.SourceOrderNo, batch.InboundSource, batch.SourceOrderSequence);
        }

        if (batch.InboundSource == InboundSourceKeys.Subcontract)
        {
            if (string.IsNullOrEmpty(batch.SourceOrderNo) || !batch.SourceOrderSequence.HasValue)
                return new SourceOrderValidationResult { IsValid = false, Warnings = { "批次未填写委外单号或序号，无法匹配圆棒穿孔" } };
            return await ValidateSourceOrderAsync(batch.SourceOrderNo, batch.InboundSource, batch.SourceOrderSequence);
        }

        if (batch.InboundSource == InboundSourceKeys.SubcontractManufacturing)
        {
            if (string.IsNullOrEmpty(batch.SourceOrderNo))
                return new SourceOrderValidationResult { IsValid = false, Warnings = { "批次未填写委外制成品单号，无法匹配来源单" } };
            return await ValidateSourceOrderAsync(batch.SourceOrderNo, batch.InboundSource);
        }

        if (batch.InboundSource == InboundSourceKeys.InspectionInbound
            || batch.InboundSource == InboundSourceKeys.ProductionInbound)
        {
            // 订单成品区借料：包装记录快照指定的归属工单优先于生产批次工单（2026-11-24）。
            // 生产批号仍属 A 工单，包装时指定的 B 工单才是这笔入库的归属。
            if (!string.IsNullOrWhiteSpace(batch.PackagingNo))
            {
                var packagingWorkOrderNo = await _context.FinishedPackagingRecords.AsNoTracking()
                    .Where(r => r.PackagingNo == batch.PackagingNo)
                    .Select(r => r.WorkOrderNo)
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrWhiteSpace(packagingWorkOrderNo))
                    return new SourceOrderValidationResult { IsValid = true, ExpectedWorkOrderNo = packagingWorkOrderNo };
            }

            if (string.IsNullOrEmpty(batch.ProductionBatchNo))
                return new SourceOrderValidationResult { IsValid = false, Warnings = { "批次未填写生产批号，无法匹配生产批次" } };
            return await ValidateProductionBatchAsync(batch.ProductionBatchNo);
        }

        // 转库入库 / 客户退货 / 对外加工 / 其它：仓库自身行为，无上游来源单可解析
        // → 不视为失败（IsValid 保持 true），仅提示由用户直接填写工单号
        return new SourceOrderValidationResult
        {
            IsValid = true,
            Warnings = { $"入库来源「{InboundSourceKeys.ToChinese(batch.InboundSource) ?? batch.InboundSource}」无上游来源单，请直接填写工单号" }
        };
    }

    public async Task<List<InventoryBatchWorkOrderMismatchDto>> GetMismatchedWorkOrderBatchesAsync(int? warehouseId = null)
    {
        var query = _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.WorkOrderNo != null
                     && b.WorkOrderNo != string.Empty
                     && b.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder);

        if (warehouseId.HasValue)
            query = query.Where(b => b.WarehouseId == warehouseId.Value);

        var batchWorkOrders = await query
            .Select(b => new { b.Id, b.InventoryBatchNo, WorkOrderNo = b.WorkOrderNo ?? string.Empty })
            .ToListAsync();

        if (batchWorkOrders.Count == 0)
            return new List<InventoryBatchWorkOrderMismatchDto>();

        var workOrderNos = batchWorkOrders.Select(b => b.WorkOrderNo).Distinct().ToList();
        var existingNos = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => workOrderNos.Contains(w.WorkOrderNo))
            .Select(w => w.WorkOrderNo)
            .ToListAsync();

        var existingSet = existingNos.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return batchWorkOrders
            .Where(b => !existingSet.Contains(b.WorkOrderNo))
            .Select(b => new InventoryBatchWorkOrderMismatchDto
            {
                InventoryBatchId = b.Id,
                InventoryBatchNo = b.InventoryBatchNo,
                WorkOrderNo = b.WorkOrderNo
            })
            .ToList();
    }

    public async Task<List<SourceOrderChangedBatchDto>> GetSourceOrderChangedBatchesAsync(int? warehouseId = null)
    {
        // 仅「采购 / 委外」两类来源存在「上游来源单工单号被修改」的比对语义
        // （与 InventoryBatchWriteService.IsSourceOrderBoundInbound 同口径）；
        // 转库入库 / 客户退货 / 对外加工 / 其它 均属仓库自身行为、无上游来源单 → 不参与比对，
        // 防止来源单号误填时被当作采购/委外单而误报「来源单已不存在」。
        // 批次工单号为空/未填也纳入比对（来源单当前有工单号时提示同步填写）；
        // 仅排除明确标记「非工单」的哨兵值。
        var query = _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.SourceOrderNo != null
                     && b.SourceOrderNo != string.Empty
                     && (b.InboundSource == InboundSourceKeys.Purchase
                         || b.InboundSource == InboundSourceKeys.Subcontract)
                     && (b.WorkOrderNo == null || b.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder));

        if (warehouseId.HasValue)
            query = query.Where(b => b.WarehouseId == warehouseId.Value);

        var batches = await query
            .Select(b => new
            {
                b.Id,
                b.InventoryBatchNo,
                SourceOrderNo = b.SourceOrderNo ?? string.Empty,
                b.SourceOrderSequence,
                WorkOrderNo = b.WorkOrderNo ?? string.Empty,
                // 2026-11-16 阶段 6：库存批物料由「形态 + 质量等级」二维描述，形态直接用于比对
                b.MaterialForm,
                b.QualityStatus
            })
            .ToListAsync();

        if (batches.Count == 0)
            return new List<SourceOrderChangedBatchDto>();

        var sourceOrderNos = batches.Select(b => b.SourceOrderNo).Distinct().ToList();

        // 采购单：OrderNo → 当前关联工单号 + 物料类别（含空工单号，用于识别「来源单已清空工单号=已取消」）
        var purchaseMap = (await _context.PurchaseOrders
                .AsNoTracking()
                .Where(p => sourceOrderNos.Contains(p.OrderNo))
                .Select(p => new { p.OrderNo, p.SourceWorkOrderNo, p.MaterialCategory })
                .ToListAsync())
            .ToDictionary(x => x.OrderNo,
                x => (WorkOrderNo: x.SourceWorkOrderNo ?? string.Empty, MaterialCategory: (MaterialForm?)x.MaterialCategory),
                StringComparer.OrdinalIgnoreCase);

        // 委外单：OrderNo → 主表 Id
        var subOrders = await _context.SubcontractOrders
            .AsNoTracking()
            .Where(s => sourceOrderNos.Contains(s.OrderNo))
            .Select(s => new { s.Id, s.OrderNo })
            .ToListAsync();
        var subOrderIdByNo = subOrders.ToDictionary(x => x.OrderNo, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var subOrderIds = subOrders.Select(s => s.Id).ToList();

        // 委外明细：(主表Id, 序号) → 当前关联工单号 + 物料类别（含空工单号，用于识别「明细已清空工单号=已取消」）
        var subItemMap = new Dictionary<(int SubOrderId, int Sequence), (string WorkOrderNo, MaterialForm? MaterialCategory)>();
        if (subOrderIds.Count > 0)
        {
            var items = await _context.SubcontractReturnItems
                .AsNoTracking()
                .Where(i => subOrderIds.Contains(i.SubcontractOrderId))
                .Select(i => new { i.SubcontractOrderId, i.Sequence, i.SourceWorkOrderNo, i.MaterialCategory })
                .ToListAsync();
            foreach (var it in items)
                subItemMap[(it.SubcontractOrderId, it.Sequence)] =
                    (it.SourceWorkOrderNo ?? string.Empty, it.MaterialCategory);
        }

        // 工单存在集：批次冗余工单号与来源单当前工单号中，仍存在于工单管理（未被删除=未取消）的工单号
        var candidateWorkOrderNos = batches
            .Select(b => b.WorkOrderNo)
            .Concat(purchaseMap.Values.Select(v => v.WorkOrderNo))
            .Concat(subItemMap.Values.Select(v => v.WorkOrderNo))
            .Where(w => !string.IsNullOrEmpty(w))
            .Distinct()
            .ToList();
        var existingWorkOrderNos = candidateWorkOrderNos.Count == 0
            ? new List<string>()
            : await _context.WorkOrders
                .AsNoTracking()
                .Where(w => candidateWorkOrderNos.Contains(w.WorkOrderNo))
                .Select(w => w.WorkOrderNo)
                .ToListAsync();
        var existingWorkOrderSet = existingWorkOrderNos.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = new List<SourceOrderChangedBatchDto>();
        foreach (var b in batches)
        {
            var batchWo = b.WorkOrderNo;
            var batchForm = b.MaterialForm;

            // 场景零：来源单在物料管理中已不存在（采购单/委外单被删除）→ 孤儿入库批
            var sourceOrderExists = purchaseMap.ContainsKey(b.SourceOrderNo)
                || subOrderIdByNo.ContainsKey(b.SourceOrderNo);
            if (!sourceOrderExists)
            {
                result.Add(new SourceOrderChangedBatchDto
                {
                    BatchId = b.Id,
                    InventoryBatchNo = b.InventoryBatchNo,
                    SourceOrderNo = b.SourceOrderNo,
                    SourceOrderSequence = b.SourceOrderSequence,
                    ExpectedWorkOrderNo = batchWo,
                    IsSourceOrderMissing = true,
                    ActualMaterialCategory = batchForm
                });
                continue;
            }

            string? expected = null;
            MaterialForm? expectedMaterial = null;

            // 委外来源（带序号）：以委外明细工单号/物料类别为准
            if (b.SourceOrderSequence.HasValue
                && subOrderIdByNo.TryGetValue(b.SourceOrderNo, out var subId)
                && subItemMap.TryGetValue((subId, b.SourceOrderSequence.Value), out var subItem))
            {
                expected = subItem.WorkOrderNo;
                expectedMaterial = subItem.MaterialCategory;
            }

            // 采购来源（或无序号委外）：以采购单工单号/物料类别为准
            if (purchaseMap.TryGetValue(b.SourceOrderNo, out var po))
            {
                expected ??= po.WorkOrderNo;
                expectedMaterial ??= po.MaterialCategory;
            }

            // 场景一：来源单当前无工单号（已清空）→ 批次残留工单号
            //   该工单仍存在于工单管理 = 仅「来源单未关联工单」，不是取消；工单已不存在 = 「已取消」
            if (string.IsNullOrEmpty(expected))
            {
                if (!string.IsNullOrEmpty(batchWo))
                {
                    var workOrderStillExists = existingWorkOrderSet.Contains(batchWo);
                    result.Add(new SourceOrderChangedBatchDto
                    {
                        BatchId = b.Id,
                        InventoryBatchNo = b.InventoryBatchNo,
                        SourceOrderNo = b.SourceOrderNo,
                        SourceOrderSequence = b.SourceOrderSequence,
                        ExpectedWorkOrderNo = batchWo,
                        IsCancelled = !workOrderStillExists,
                        IsWorkOrderNotLinkedInSource = workOrderStillExists
                    });
                }
            }
            // 场景二：来源单当前工单号 ≠ 批次冗余工单号 → 「已变更」（含批次未填工单号需同步填写）
            else if (!string.Equals(batchWo, expected, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new SourceOrderChangedBatchDto
                {
                    BatchId = b.Id,
                    InventoryBatchNo = b.InventoryBatchNo,
                    SourceOrderNo = b.SourceOrderNo,
                    SourceOrderSequence = b.SourceOrderSequence,
                    ExpectedWorkOrderNo = expected
                });
            }
            // 场景三：批次与来源单一致，但来源单指向的工单已被删除（取消）→ 「已取消」
            else if (!existingWorkOrderSet.Contains(expected))
            {
                result.Add(new SourceOrderChangedBatchDto
                {
                    BatchId = b.Id,
                    InventoryBatchNo = b.InventoryBatchNo,
                    SourceOrderNo = b.SourceOrderNo,
                    SourceOrderSequence = b.SourceOrderSequence,
                    ExpectedWorkOrderNo = expected,
                    IsCancelled = true
                });
            }

            // 场景四：物料形态与来源单不一致（2026-11-16 阶段 6：库存批只有形态一维可直接比对）
            if (expectedMaterial.HasValue && batchForm != expectedMaterial.Value)
            {
                result.Add(new SourceOrderChangedBatchDto
                {
                    BatchId = b.Id,
                    InventoryBatchNo = b.InventoryBatchNo,
                    SourceOrderNo = b.SourceOrderNo,
                    SourceOrderSequence = b.SourceOrderSequence,
                    ExpectedWorkOrderNo = expected ?? batchWo,
                    IsMaterialCategoryMismatch = true,
                    ExpectedMaterialCategory = expectedMaterial,
                    ActualMaterialCategory = batchForm
                });
            }
        }

        return result;
    }

    public async Task<List<string>> GetDistinctWorkOrderNosByWarehouseAsync(int warehouseId)
    {
        return await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.WarehouseId == warehouseId
                     && b.WorkOrderNo != null
                     && b.WorkOrderNo != string.Empty
                     && b.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder)
            .Select(b => b.WorkOrderNo!)
            .Distinct()
            .ToListAsync();
    }

    public async Task SyncSourceOrdersAsync(List<string> sourceOrderNos)
    {
        if (sourceOrderNos.Count == 0) return;

        var changed = false;

        var purchaseOrders = await _context.PurchaseOrders
            .Where(p => sourceOrderNos.Contains(p.OrderNo))
            .ToListAsync();
        if (purchaseOrders.Count > 0)
        {
            // 状态口径与 PurchaseOrderService（编辑 / 强制完成切换 / 数据修复）统一：净到货重量
            var purchaseCompleteRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteRatio", 0.965m);
            var purchaseCompleteDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseCompleteDeviation", 200m);
            var purchaseOverRatio = await GetConfigAsync("PurchaseThreshold", "PurchaseOverRatio", 1.05m);
            var purchaseOverDeviation = await GetConfigAsync("PurchaseThreshold", "PurchaseOverDeviation", 100m);
            var purchaseReturnSummary = await PurchaseOrderStatusHelper.GetReturnSummaryByOrderNoAsync(
                _context, purchaseOrders.Select(o => o.OrderNo).ToList());

            var allBatchData = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.SourceOrderNo != null && sourceOrderNos.Contains(b.SourceOrderNo))
                .GroupBy(b => b.SourceOrderNo)
                .Select(g => new
                {
                    OrderNo = g.Key!,
                    TotalQty = g.Sum(b => b.InitialQuantity),
                    TotalWt = g.Sum(b => b.InitialWeight),
                    MaxDate = g.Max(b => (DateTime?)b.InboundDate)
                })
                .ToListAsync();

            var batchDict = allBatchData.ToDictionary(x => x.OrderNo, x => x, StringComparer.OrdinalIgnoreCase);
            foreach (var order in purchaseOrders)
            {
                // 关联批次可能已删光（无匹配）→ 到货字段回退为 0，避免残留快照
                var receivedQty = 0;
                var receivedWt = 0m;
                DateTime? maxDate = null;
                if (batchDict.TryGetValue(order.OrderNo, out var data))
                {
                    receivedQty = data.TotalQty;
                    receivedWt = data.TotalWt;
                    maxDate = data.MaxDate;
                }

                order.ReceivedQuantity = receivedQty;
                order.ReceivedWeight = receivedWt;
                order.LastArrivalDate = maxDate;

                if (!order.IsForceCompleted)
                {
                    var returnWeight = purchaseReturnSummary.GetValueOrDefault(order.OrderNo).Weight;
                    PurchaseOrderStatusHelper.Recalc(order, purchaseCompleteRatio, purchaseCompleteDeviation,
                        purchaseOverRatio, purchaseOverDeviation, returnWeight);
                }
                changed = true;
            }
        }

        var subcontractOrders = await _context.SubcontractOrders
            .Include(s => s.ReturnItems)
            .Where(s => sourceOrderNos.Contains(s.OrderNo))
            .ToListAsync();
        if (subcontractOrders.Count > 0)
        {
            // 订单级完成线 = 实发重量 × 订单自身「要求回收率」（与编辑/数据修复路径统一）；
            // 实发按仓库实际出库（OutboundType=SubcontractOut）批量汇总，供循环内取用
            var subcontractOutWeights = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.SubcontractOut
                         && o.SourceOrderNo != null
                         && sourceOrderNos.Contains(o.SourceOrderNo))
                .GroupBy(o => o.SourceOrderNo!)
                .Select(g => new { OrderNo = g.Key, Weight = g.Sum(o => (decimal?)o.OutboundWeight) ?? 0m })
                .ToListAsync();
            var subcontractOutWeightMap = subcontractOutWeights
                .ToDictionary(x => x.OrderNo, x => x.Weight, StringComparer.OrdinalIgnoreCase);
            var subcontractOverRatio = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverRatio", 1.05m);
            var subcontractOverDeviation = await GetConfigAsync("SubcontractThreshold", "SubcontractPiercingOverDeviation", 100m);
            var allBatches = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.SourceOrderNo != null && sourceOrderNos.Contains(b.SourceOrderNo))
                .ToListAsync();

            // 退货量（序号级）：状态判定按「净回收 = 回收 - 退货」；聚合口径与 SubcontractOrderService 一致
            var subcontractBatchNos = allBatches.Where(b => !string.IsNullOrEmpty(b.InventoryBatchNo)).Select(b => b.InventoryBatchNo!).ToList();
            var returnOutbounds = new List<OutboundRecord>();
            foreach (var chunk in subcontractBatchNos.Chunk(1000))
            {
                returnOutbounds.AddRange(await _context.OutboundRecords.AsNoTracking()
                    .Where(o => o.OutboundType == OutboundType.ReturnOut
                             && o.ReturnSourceInventoryBatchNo != null
                             && chunk.Contains(o.ReturnSourceInventoryBatchNo))
                    .ToListAsync());
            }
            var bySeqMap = SubcontractHelper.AggregateReturnsBySequence(
                returnOutbounds,
                allBatches.Select(b => (b.InventoryBatchNo, b.SourceOrderNo, b.SourceOrderSequence)));

            foreach (var order in subcontractOrders)
            {
                // SQL 查询后内存过滤须忽略大小写（SQL 排序规则不区分大小写，C# 默认 == 区分，委外单号手输可能大小写不一）
                var orderBatches = allBatches.Where(b => string.Equals(b.SourceOrderNo, order.OrderNo, StringComparison.OrdinalIgnoreCase)).ToList();
                order.InQuantity = orderBatches.Sum(b => b.InitialQuantity);
                order.InWeight = orderBatches.Sum(b => b.InitialWeight);

                var returnBySequence = bySeqMap.TryGetValue(order.OrderNo, out var rs) ? rs : null;
                var orderReturnWeight = returnBySequence?.Values.Sum(x => x.Weight) ?? 0m;

                foreach (var item in order.ReturnItems)
                    SubcontractHelper.SyncReturnItemFromBatches(item, orderBatches, subcontractOverRatio, subcontractOverDeviation, returnBySequence);

                if (order.IsForceCompleted)
                {
                    order.Status = SubcontractOrderStatus.Completed;
                    foreach (var item in order.ReturnItems)
                    {
                        item.IsForceCompleted = true;
                        item.ProcessStatus = SubcontractOrderStatus.Completed.ToString();
                    }
                }
                else
                {
                    SubcontractHelper.RecalcOrderStatus(order, orderReturnWeight,
                        subcontractOutWeightMap.GetValueOrDefault(order.OrderNo));
                }
                changed = true;
            }
        }

        // 委外制成品单（WZ*）：回收量按入库批汇总、实发量按出库记录汇总，完成判定 = 净回收 ≥ 实发 × 要求回收率（2026-11-23）
        // 汇总与判定统一由 SubcontractFinishedOrderService.SyncRecoveryAsync 承担，避免两处口径漂移
        var finishedNos = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(s => sourceOrderNos.Contains(s.OrderNo))
            .Select(s => s.OrderNo)
            .ToListAsync();
        foreach (var no in finishedNos)
            await _subcontractFinishedOrderService.SyncRecoveryAsync(no);

        if (changed)
        {
            await _context.SaveChangesAsync();

            // 刷新采购单关联的工单执行状况
            foreach (var woNo in purchaseOrders.Where(o => !string.IsNullOrWhiteSpace(o.SourceWorkOrderNo))
                                     .Select(o => o.SourceWorkOrderNo)
                                     .Distinct(StringComparer.OrdinalIgnoreCase))
                await TryRefreshExecutionSummaryAsync(woNo!);

            // 刷新委外单关联的工单执行状况
            foreach (var order in subcontractOrders)
                foreach (var item in order.ReturnItems)
                    await TryRefreshExecutionSummaryAsync(item.SourceWorkOrderNo);
        }
    }

}
