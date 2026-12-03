using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Order;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Order;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;

namespace MES.Services.Order;

/// <summary>
/// 订单进度树查询服务（只读）。聚合口径全部复用既有计算：
/// 1) 工单枚举 / 完结判定(ScheduleStage==1) / 原料锁定备注 / 头部签订交货延期等字段：取 WorkOrderExecutionSummary 快照
///    （该表需经工单执行页「即时更新」刷新，故属快照口径）；
/// 1b) 产检执行块（2026-12 由「生产执行 + 成品检验」合并）：
///    头部 7 项指标取 WorkOrderExecutionSummary 快照（生产关注/投料总批/投料总重/产检成支/产检成重/现次成支/现次成重）；
///    折叠 = 该工单下**非完结**批次按 CurrentGroupName（生产模式 Key）分组，顺序取配置 DisplayOrder、「成检」恒置末，
///    未投产（CurrentGroupName 为空）批次单列首折「未产」；不再有在途概念，已完结批次不显示；
///    注意头部快照与折叠实时口径会长期分叉（有意为之）；
/// 2) 工单头的标准牌号/产品标准与整单含项次数：实时 join OrderItem（按 OrderItemIds=Sequence 逗号分隔），规格/长度/交货/支数/重量仍取快照；
/// 3) 订单成品入库 3 档：实时读 InventoryBatch(成品+合格+带工单号 = 可交付成品；2026-11-16 阶段 6 起
///    库存只剩三维，原「临界成品」已无法区分、并入此档) + OutboundRecords(OutboundType=SalesOut)，口径同 OrderService 成品数据聚合；
/// 5) 完结工单补充分支（用户拍板「投料+产出」两维度）：「投料」= Σ 该工单生产批次的工艺卡领料重
///    InputWeight，排除「委外成检/对外加工」两种生产类型（`Subcontract`/`ExternalProcessing`，不限制造物品），批次自身带订单号+工单号（零 join）；
///    「产出」全部按仓库实收 —— 余料入库(余料库 WIP 切割余料 Surplus)/次品入库(全库 形态×质量 非合格料：
///    次品/报废)/备料成品(成品库 FG 备料成品 Finished)，三者经 InventoryBatch.ProductionBatchNo 反查
///    ProductionBatch 取订单号+工单号后聚合 InitialWeight（这些入库行自身不带订单号）；次品叶另附同叶退货出库量
///    （成品不合格区 OutboundType=ReturnOut）。
/// </summary>
public class OrderProgressQueryService : IOrderProgressQueryService
{
    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefinitionService;

    public OrderProgressQueryService(AppDbContext context, IProcessDefinitionService processDefinitionService)
    {
        _context = context;
        _processDefinitionService = processDefinitionService;
    }

    public async Task<OrderProgressTreeDto?> GetTreeAsync(string salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
            return null;

        // 1. 工单枚举源：该订单下的全部工单执行快照行（每工单一行，含完结工单）
        var rows = await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => e.SalesOrderNo == salesOrderNo)
            .ToListAsync();

        if (rows.Count == 0)
            return null;

        // 2. 生产模式配置（启用项）：生产关注显示名映射 + 折叠排序（成检恒置末）
        var processes = await _processDefinitionService.GetEnabledProcessesAsync();

        // 2b. 产检执行实时源：该订单各工单下的**非完结**批次，按当前生产模式分桶
        var productionInspectionByWorkOrder = await BuildProductionInspectionByWorkOrderAsync(
            rows.Select(r => r.WorkOrderNo));

        // 3. 非正规入库出库源（备料成品区 FG_STOCK / 外来成品待检区 EXTERNAL_FG 直接销售出库），按工单预分桶
        var nonFormalSalesOut = await BuildNonFormalSalesOutByWorkOrderAsync(salesOrderNo);

        // 3a. 成品入库实时源（FG 合格成品 → 订单成品/临界成品 + 非正规入库 + 出库/库存），按工单预分桶
        var warehousing = await BuildWarehousingByWorkOrderAsync(salesOrderNo, nonFormalSalesOut);

        // 3b. 完结工单「投料」：该工单生产批次工艺卡的领料重 Σ InputWeight（排除委外成检/对外加工）
        var inputByWorkOrder = await BuildInputByWorkOrderAsync(salesOrderNo);

        // 3c. 完结工单「非批次投料」：委外制成品-生产侧实发重 + 备料成品区直接发货的销售出库（复用 nonFormalSalesOut）
        var nonBatchInputByWorkOrder = await BuildNonBatchInputByWorkOrderAsync(salesOrderNo, nonFormalSalesOut);

        // 3d. 完结工单「余次备产」：全库（排除订单成品区 FG）有生产批号的入库，按合格/非合格两档
        var otherInbound = await BuildOtherInboundByWorkOrderAsync(salesOrderNo);

        // 4. 项次实时源：工单→(标准牌号,产品标准) + 整单去重项次数（WES 快照不含牌号/标准，须 join OrderItem）
        var itemInfo = await BuildOrderItemInfoAsync(salesOrderNo);

        var header = rows[0];
        var tree = new OrderProgressTreeDto
        {
            SalesOrderNo = salesOrderNo,
            CustomerShortName = header.CustomerShortName,
            Salesman = header.Salesman,
            SignDate = header.SignDate,
            DeliveryDate = rows.Max(r => r.DeliveryDate),
            DelayPenalty = rows.Any(r => r.DelayPenalty),
            OrderTotalWeightKg = rows.Sum(r => r.TotalWeight),
            ItemCount = itemInfo.ItemCount,
        };

        foreach (var group in rows.GroupBy(r => r.WorkOrderNo))
        {
            var items = group.ToList();
            var rep = items[0]; // 工单级字段（ScheduleStage/RawMaterialLockRemark/UrgencyLevel/关注生产模式）组内一致
            var completed = rep.ScheduleStage == 1;
            var specInfo = itemInfo.ByWorkOrder.GetValueOrDefault(group.Key);

            var node = new OrderWorkOrderProgressDto
            {
                WorkOrderNo = group.Key,
                ScheduleStage = rep.ScheduleStage,
                UrgencyLevel = MostUrgent(items),
                StandardGrade = specInfo.StandardGrade,
                ProductStandard = specInfo.ProductStandard,
                Specification = rep.Specification,
                LengthStatus = rep.LengthStatus,
                DeliveryState = rep.DeliveryState,
                QuantitySum = items.Sum(r => r.TotalQuantity),
                EstimatedCompletionDate = items.Max(r => r.EstimatedProcessCompletionDate),
                TotalWeightKg = items.Sum(r => r.TotalWeight),
            };

            // 三块恒显（用户 2026-12 拍板）：每个工单固定展示「原料锁定 + 产检执行 + 工单完成」，完结工单亦三块全出。
            // 原料锁定：头部 = 原锁类型/原锁缺口/总料状态/总料满足率；折叠 = 已投 / 待投 两组。
            node.RawMaterialLock = BuildLockBranch(items, rep.RawMaterialLockRemark, rep.ScheduleStage);

            // 产检执行：头部 7 项工单快照指标恒出；生产模式折叠仅非完结工单构建（完结工单只出头部历史汇总）
            node.ProductionInspection = BuildProductionInspectionBranch(
                rep, processes, completed ? null : productionInspectionByWorkOrder.GetValueOrDefault(group.Key));

            // 工单完成块：完结工单并入「生产投料 / 余次备产」；订单成品入库（Warehousing）所有工单均挂入（非完结可为部分入库）
            if (completed)
            {
                var batchInput = inputByWorkOrder.GetValueOrDefault(group.Key);
                node.ProductionInput = BuildInputBranch(
                    batchInput.Weight, batchInput.TypeText, nonBatchInputByWorkOrder.GetValueOrDefault(group.Key));
                node.OtherInbound = BuildOtherInboundBranch(otherInbound, group.Key);
            }

            node.Warehousing = BuildWarehousingBranch(warehousing, group.Key);

            tree.WorkOrders.Add(node);
        }

        // 排序：一律按工单号升序（工单号 = {订单号}:{合项次}，同单内按合项次字典序）
        tree.WorkOrders = tree.WorkOrders
            .OrderBy(n => n.WorkOrderNo, StringComparer.Ordinal)
            .ToList();

        return tree;
    }

    // ===================== 订单成品入库（实时） =====================
    private async Task<Dictionary<string, WarehousingBucket>> BuildWarehousingByWorkOrderAsync(
        string salesOrderNo, Dictionary<string, (decimal FgStock, decimal ExternalFg)> nonFormalSalesOut)
    {
        var result = new Dictionary<string, WarehousingBucket>(StringComparer.OrdinalIgnoreCase);

        // 非正规入库：备料成品区（FG_STOCK）/ 外来成品待检区（EXTERNAL_FG）直接销售出库（依据出库反查，未走 FG 正规入库）
        foreach (var (wo, v) in nonFormalSalesOut)
        {
            var nf = v.FgStock + v.ExternalFg;
            if (nf > 0m)
                WarehouseBucket(result, wo).NonFormal += nf;
        }

        // 2026-11-20：「订单成品入库」只认订单成品区（FG）；外来成品待检区（EXTERNAL_FG）走「非正规入库」。
        // 订单号已不落库存批，按工单号反查该订单下的工单集合。
        var orderWorkOrderNos = await _context.WorkOrders.AsNoTracking()
            .Where(w => w.SalesOrderNo == salesOrderNo)
            .Select(w => w.WorkOrderNo)
            .ToListAsync();
        if (orderWorkOrderNos.Count == 0)
            return result;

        // 2026-11-24：FG 合格成品按 OrderMatchHelper 拆「订单成品 / 临界成品」——
        // 库存批制造状态+制态附录与工单交货状态+交态附录完全一致=订单成品，否则=临界成品。两叶之和=拆分前的入库合计。
        var finished = await (from ib in _context.InventoryBatches.AsNoTracking()
                              join w in _context.WorkOrders.AsNoTracking() on ib.WorkOrderNo equals w.WorkOrderNo
                              where ib.WorkOrderNo != null
                                  && orderWorkOrderNos.Contains(ib.WorkOrderNo)
                                  && ib.MaterialForm == MaterialForm.Finished
                                  && ib.QualityStatus == QualityStatus.Qualified
                                  && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                              select new
                              {
                                  ib.Id,
                                  ib.WorkOrderNo,
                                  ib.ManufacturingStatus,
                                  ib.ManufacturingStatusAppendix,
                                  WoDeliveryState = (DeliveryState?)w.DeliveryState,
                                  w.DeliveryStateAppendix,
                                  ib.InitialWeight,
                                  ib.RemainingWeight,
                              })
                              .ToListAsync();

        var workOrderByBatchId = new Dictionary<int, string>(finished.Count);
        foreach (var f in finished)
        {
            var key = f.WorkOrderNo ?? "";
            workOrderByBatchId[f.Id] = key;
            var bucket = WarehouseBucket(result, key);
            var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(f.ManufacturingStatus);
            var match = OrderMatchHelper.Resolve(
                MaterialForm.Finished, f.WorkOrderNo, manufacturingStatus, f.ManufacturingStatusAppendix,
                f.WoDeliveryState, f.DeliveryStateAppendix);
            if (match == OrderMatch.Order)
                bucket.OrderFinished += f.InitialWeight;
            else
                bucket.CriticalFinished += f.InitialWeight;
            bucket.Stock += f.RemainingWeight;
        }

        // 成品出库：仅销售出库（SalesOut），按工单聚合
        if (finished.Count > 0)
        {
            var ids = finished.Select(f => f.Id).ToList();
            var outRows = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.SalesOut && ids.Contains(o.InventoryBatchId))
                .Select(o => new { o.InventoryBatchId, o.OutboundWeight })
                .ToListAsync();

            foreach (var o in outRows)
            {
                if (!workOrderByBatchId.TryGetValue(o.InventoryBatchId, out var workOrder))
                    continue;
                WarehouseBucket(result, workOrder).Outbound += o.OutboundWeight;
            }
        }

        return result;
    }

    private static ProgressBranchDto? BuildWarehousingBranch(
        Dictionary<string, WarehousingBucket> byWorkOrder, string workOrderNo)
    {
        if (!byWorkOrder.TryGetValue(workOrderNo, out var w))
            return null;

        var leaves = new List<ProgressLeafDto>();
        if (w.OrderFinished > 0m)
            leaves.Add(new ProgressLeafDto { Key = "OrderFinished", Text = "订单成品", WeightKg = w.OrderFinished });
        if (w.CriticalFinished > 0m)
            leaves.Add(new ProgressLeafDto { Key = "CriticalFinished", Text = "临界成品", WeightKg = w.CriticalFinished });
        if (w.NonFormal > 0m)
            leaves.Add(new ProgressLeafDto { Key = "NonFormalInbound", Text = "非正规入库", WeightKg = w.NonFormal });
        if (w.Outbound > 0m)
            leaves.Add(new ProgressLeafDto { Key = "Outbound", Text = "出库", WeightKg = w.Outbound });
        if (w.Stock > 0m)
            leaves.Add(new ProgressLeafDto { Key = "Stock", Text = "库存", WeightKg = w.Stock });
        return leaves.Count > 0
            ? new ProgressBranchDto { Key = "Warehousing", Title = "订单成品入库", Leaves = leaves }
            : null;
    }

    /// <summary>按工单取（无则建）成品入库分桶</summary>
    private static WarehousingBucket WarehouseBucket(Dictionary<string, WarehousingBucket> byWorkOrder, string workOrderNo)
    {
        if (!byWorkOrder.TryGetValue(workOrderNo, out var bucket))
        {
            bucket = new WarehousingBucket();
            byWorkOrder[workOrderNo] = bucket;
        }
        return bucket;
    }

    /// <summary>成品入库分桶（订单成品 / 临界成品 / 非正规入库 / 库存 / 出库）</summary>
    private sealed class WarehousingBucket
    {
        public decimal OrderFinished { get; set; }
        public decimal CriticalFinished { get; set; }
        public decimal NonFormal { get; set; }
        public decimal Stock { get; set; }
        public decimal Outbound { get; set; }
    }

    // ===================== 非正规入库出库源（FG_STOCK / EXTERNAL_FG 直接销售出库） =====================

    /// <summary>
    /// 备料成品区（FG_STOCK）/ 外来成品待检区（EXTERNAL_FG）直接销售出库重，按工单聚合（回退库存批工单号）。
    /// 此类成品未走订单成品区（FG）正规入库流程；同一数据两处消费：
    /// ① 并入「订单成品入库」的「非正规入库」叶（两库合计）；
    /// ② 其中备料成品区部分计入「投料」分支的「非批次投料」叶。
    /// </summary>
    private async Task<Dictionary<string, (decimal FgStock, decimal ExternalFg)>> BuildNonFormalSalesOutByWorkOrderAsync(string salesOrderNo)
    {
        var rows = await (from o in _context.OutboundRecords.AsNoTracking()
                          join ib in _context.InventoryBatches.AsNoTracking() on o.InventoryBatchId equals ib.Id
                          join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
                          join w in _context.WorkOrders.AsNoTracking() on (o.WorkOrderNo ?? ib.WorkOrderNo) equals w.WorkOrderNo
                          where o.OutboundType == OutboundType.SalesOut
                              && (wh.Code == WarehouseCodes.FinishedStock || wh.Code == WarehouseCodes.ExternalFinished)
                              && ib.MaterialForm == MaterialForm.Finished
                              && ib.QualityStatus == QualityStatus.Qualified
                              && w.SalesOrderNo == salesOrderNo
                          select new { wh.Code, w.WorkOrderNo, o.OutboundWeight })
                          .ToListAsync();

        var result = new Dictionary<string, (decimal FgStock, decimal ExternalFg)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var cur = result.GetValueOrDefault(r.WorkOrderNo);
            result[r.WorkOrderNo] = r.Code == WarehouseCodes.FinishedStock
                ? (cur.FgStock + r.OutboundWeight, cur.ExternalFg)
                : (cur.FgStock, cur.ExternalFg + r.OutboundWeight);
        }
        return result;
    }

    // ===================== 完结工单补充（非批次投料：委外制成品-生产侧 + 备料成品直接发货） =====================

    /// <summary>
    /// 完结工单「非批次投料」取数（用户拍板，两种）：
    /// ① 委外制成品-生产侧：目标规格 ≠ 发出规格的委外制成品单（<see cref="SpecificationComparer.AreEquivalent"/> 返 false），
    ///    取其实发重量 Σ SubcontractManufacturingOut（口径同工单执行 SubProdRawWeight），按委外单工单号归属；
    /// ② 备料成品直接发货：备料成品区（FG_STOCK）直接销售出库重（复用 <paramref name="nonFormalSalesOut"/> 的 FgStock 部分）。
    /// </summary>
    private async Task<Dictionary<string, decimal>> BuildNonBatchInputByWorkOrderAsync(
        string salesOrderNo, Dictionary<string, (decimal FgStock, decimal ExternalFg)> nonFormalSalesOut)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        // ② 备料成品直接发货（FG_STOCK SalesOut）
        foreach (var (wo, v) in nonFormalSalesOut)
            if (v.FgStock > 0m)
                result[wo] = result.GetValueOrDefault(wo) + v.FgStock;

        // ① 委外制成品-生产侧实发重
        var orderWorkOrderNos = await _context.WorkOrders.AsNoTracking()
            .Where(w => w.SalesOrderNo == salesOrderNo)
            .Select(w => w.WorkOrderNo)
            .ToListAsync();
        if (orderWorkOrderNos.Count == 0)
            return result;

        var wzOrders = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(o => o.WorkOrderNo != null && orderWorkOrderNos.Contains(o.WorkOrderNo))
            .Select(o => new { o.OrderNo, o.WorkOrderNo, o.TargetSpecification, o.OutSpecification })
            .ToListAsync();

        // 生产侧 = 目标规格 <> 发出规格；无法判定（null）不计入（同 WorkOrderExecutionService）
        var prodSide = wzOrders
            .Where(o => SpecificationComparer.AreEquivalent(o.TargetSpecification, o.OutSpecification) == false)
            .ToList();
        if (prodSide.Count == 0)
            return result;

        var orderNos = prodSide.Select(o => o.OrderNo).ToList();
        var outRows = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                && r.SourceOrderNo != null
                && orderNos.Contains(r.SourceOrderNo))
            .Select(r => new { r.SourceOrderNo, r.OutboundWeight })
            .ToListAsync();
        var outMap = outRows
            .GroupBy(r => r.SourceOrderNo!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.OutboundWeight), StringComparer.OrdinalIgnoreCase);

        foreach (var o in prodSide)
        {
            if (outMap.TryGetValue(o.OrderNo, out var weight) && weight > 0m)
            {
                var wo = o.WorkOrderNo!;
                result[wo] = result.GetValueOrDefault(wo) + weight;
            }
        }
        return result;
    }

    // ===================== 完结工单补充（投料：生产批次工艺卡 InputWeight） =====================

    /// <summary>
    /// 完结工单「生产投料」取数：Σ 该工单生产批次的工艺卡领料重 InputWeight。
    /// 用户拍板口径——排除「委外成检/对外加工」两种生产类型，其余类型全收（不限制造物品）；
    /// 同时返回同批次的 ProductionType 去重串，供分支标题后缀（如「生产投料[荒管生产+库料改制+外购成检]」）。
    /// 批次自身带订单号+工单号，零 join。
    /// </summary>
    private async Task<Dictionary<string, (decimal Weight, string? TypeText)>> BuildInputByWorkOrderAsync(string salesOrderNo)
    {
        var rows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.SalesOrderNo == salesOrderNo
                && (b.ProductionType == null
                    || (b.ProductionType != ProductionTypeKeys.Subcontract
                        && b.ProductionType != ProductionTypeKeys.ExternalProcessing)))
            .Select(b => new { b.WorkOrderNo, b.ProductionType, b.InputWeight })
            .ToListAsync();

        var result = new Dictionary<string, (decimal Weight, string? TypeText)>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in rows.GroupBy(r => r.WorkOrderNo ?? ""))
        {
            var weight = group.Sum(r => r.InputWeight ?? 0m);
            var typeText = string.Join("+", group
                .Select(r => r.ProductionType)
                .Where(t => t != null)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(k =>
                {
                    var idx = Array.IndexOf(ProductionTypeKeys.All, k!);
                    return idx < 0 ? int.MaxValue : idx;
                })
                .Select(k => ProductionTypeText(k!)));

            result[group.Key] = (weight, typeText.Length > 0 ? typeText : null);
        }
        return result;
    }

    /// <summary>
    /// 生产投料分支（完结工单）：两叶。
    /// 叶1「投料」= 生产批次工艺卡领料重（标题后缀该工单涉及的生产类型）；
    /// 叶2「非批次投料」= 委外制成品-生产侧实发重 + 备料成品区直接发货（用户拍板，无生产批次亦属投料）。
    /// 两叶均为 0 时不建分支。
    /// </summary>
    private static ProgressBranchDto? BuildInputBranch(decimal weight, string? typeText, decimal nonBatchWeight)
    {
        var leaves = new List<ProgressLeafDto>();
        if (weight > 0m)
            leaves.Add(new ProgressLeafDto { Key = "Input", Text = "投料", WeightKg = weight });
        if (nonBatchWeight > 0m)
            leaves.Add(new ProgressLeafDto { Key = "NonBatchInput", Text = "非批次投料", WeightKg = nonBatchWeight });

        return leaves.Count > 0
            ? new ProgressBranchDto
            {
                Key = "ProductionInput",
                Title = string.IsNullOrEmpty(typeText) ? "生产投料" : $"生产投料[{typeText}]",
                Leaves = leaves,
            }
            : null;
    }

    /// <summary>生产类型 Key → 中文（未知 Key 原样返回）</summary>
    private static string ProductionTypeText(string key)
        => Enum.TryParse<ProductionType>(key, out var parsed) ? EnumHelper.GetDisplayName(parsed) : key;

    // ===================== 完结工单补充（余次备产：全库有生产批号入库，合格/非合格两档） =====================

    /// <summary>余次备产分桶：合格入库重 / 非合格入库重 / 非合格退货出库重</summary>
    private sealed class OtherInboundBucket
    {
        public decimal Qualified { get; set; }
        public decimal NonQualified { get; set; }
        public decimal Return { get; set; }
    }

    /// <summary>
    /// 完结工单「余次备产」取数（用户拍板）：全库（排除订单成品区 FG）**有生产批号**的入库重，
    /// 经 InventoryBatch.ProductionBatchNo 反查 ProductionBatch 归属，按工单聚合。
    /// 「有生产批号」= 真正经过生产检验过程的产出；外来成品待检区（EXTERNAL_FG）无生产批号者天然不计入。
    /// 按质量状态拆「合格 / 非合格」两档（QualityStatus=合格入合格桶，其余入非合格桶）；
    /// 非合格桶另归集同批次退货出库重（OutboundType=ReturnOut）。订单成品区（FG）合格成品归「订单成品入库」分支，此处排除避免重复。
    /// </summary>
    private async Task<Dictionary<string, OtherInboundBucket>> BuildOtherInboundByWorkOrderAsync(string salesOrderNo)
    {
        var rows = await (from ib in _context.InventoryBatches.AsNoTracking()
                          join pb in _context.ProductionBatches.AsNoTracking() on ib.ProductionBatchNo equals pb.ProductionBatchNo
                          join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
                          where ib.ProductionBatchNo != null
                              && wh.Code != WarehouseCodes.FinishedGoods
                              && pb.SalesOrderNo == salesOrderNo
                          select new { ib.Id, pb.WorkOrderNo, ib.QualityStatus, ib.InitialWeight })
                          .ToListAsync();

        var result = new Dictionary<string, OtherInboundBucket>(StringComparer.OrdinalIgnoreCase);
        var workOrderByBatchId = new Dictionary<int, (string WorkOrder, bool Qualified)>(rows.Count);
        foreach (var r in rows)
        {
            var workOrder = r.WorkOrderNo ?? "";
            var qualified = r.QualityStatus == QualityStatus.Qualified;
            workOrderByBatchId[r.Id] = (workOrder, qualified);
            var bucket = OtherInboundBucketOf(result, workOrder);
            if (qualified)
                bucket.Qualified += r.InitialWeight;
            else
                bucket.NonQualified += r.InitialWeight;
        }

        if (rows.Count > 0)
        {
            var ids = rows.Select(r => r.Id).ToList();
            var outRows = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ReturnOut && ids.Contains(o.InventoryBatchId))
                .Select(o => new { o.InventoryBatchId, o.OutboundWeight })
                .ToListAsync();

            foreach (var o in outRows)
            {
                if (!workOrderByBatchId.TryGetValue(o.InventoryBatchId, out var owner))
                    continue;
                // 退货出库只对非合格档有意义（合格料退货不入非合格叶）
                if (!owner.Qualified)
                    OtherInboundBucketOf(result, owner.WorkOrder).Return += o.OutboundWeight;
            }
        }

        return result;
    }

    /// <summary>按工单取（无则建）余次备产分桶</summary>
    private static OtherInboundBucket OtherInboundBucketOf(
        Dictionary<string, OtherInboundBucket> byWorkOrder, string workOrderNo)
    {
        if (!byWorkOrder.TryGetValue(workOrderNo, out var bucket))
        {
            bucket = new OtherInboundBucket();
            byWorkOrder[workOrderNo] = bucket;
        }
        return bucket;
    }

    /// <summary>余次备产分支：两叶「合格 / 非合格」，非合格叶附退货出库重；两叶均 0 不建分支</summary>
    private static ProgressBranchDto? BuildOtherInboundBranch(
        Dictionary<string, OtherInboundBucket> byWorkOrder, string workOrderNo)
    {
        if (!byWorkOrder.TryGetValue(workOrderNo, out var b))
            return null;

        var leaves = new List<ProgressLeafDto>();
        if (b.Qualified > 0m)
            leaves.Add(new ProgressLeafDto { Key = "Qualified", Text = "合格", WeightKg = b.Qualified });
        if (b.NonQualified > 0m || b.Return > 0m)
            leaves.Add(new ProgressLeafDto
            {
                Key = "NonQualified",
                Text = "非合格",
                WeightKg = b.NonQualified,
                ReturnWeightKg = b.Return,
            });
        return leaves.Count > 0
            ? new ProgressBranchDto { Key = "OtherInbound", Title = "余次备产", Leaves = leaves }
            : null;
    }

    // ===================== 产检执行（头部快照 + 生产模式折叠实时） =====================

    /// <summary>非完结批次行（生产模式折叠的原始数据）</summary>
    private sealed record ActiveBatchRow(int BatchId, string ProductionBatchNo, string? GroupKey, decimal Weight);

    /// <summary>单个生产模式折叠：模式显示名 + 该模式在产批次名单</summary>
    private sealed record ProductionFold(string Key, string Label, List<LeafBatchItemDto> Batches);

    /// <summary>
    /// 按工单分桶「非完结批次」（Status != Completed，含暂停/成检在产），带当前生产模式 Key。
    /// 不加载 ProcessGroups（不再做节点待量计算，仅按 CurrentGroupName 归组）。
    /// </summary>
    private async Task<Dictionary<string, List<ActiveBatchRow>>> BuildProductionInspectionByWorkOrderAsync(
        IEnumerable<string> workOrderNos)
    {
        var result = new Dictionary<string, List<ActiveBatchRow>>(StringComparer.OrdinalIgnoreCase);
        var wos = workOrderNos
            .Where(no => !string.IsNullOrEmpty(no))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (wos.Count == 0)
            return result;

        var rows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => wos.Contains(b.WorkOrderNo!) && b.Status != BatchStatus.Completed)
            .Select(b => new { b.Id, b.ProductionBatchNo, b.WorkOrderNo, b.CurrentGroupName, b.CurrentValidWeight })
            .ToListAsync();

        foreach (var group in rows.GroupBy(r => r.WorkOrderNo ?? "", StringComparer.OrdinalIgnoreCase))
            result[group.Key] = group
                .Select(r => new ActiveBatchRow(r.Id, r.ProductionBatchNo, r.CurrentGroupName, r.CurrentValidWeight ?? 0m))
                .ToList();

        return result;
    }

    /// <summary>
    /// 产检执行分支：头部 7 项工单快照指标恒出；
    /// 折叠按配置 DisplayOrder 排（「成检」恒置末），未投产批次单列首折「未产」。
    /// <paramref name="activeBatches"/> 为 null/空 = 无折叠（已完结工单只出头部历史汇总）。
    /// </summary>
    private static ProgressBranchDto BuildProductionInspectionBranch(
        WorkOrderExecutionSummary rep,
        IReadOnlyList<ProcessInfoDto> processes,
        List<ActiveBatchRow>? activeBatches)
    {
        var nameMap = processes
            .Where(p => !string.IsNullOrEmpty(p.ProcessKey))
            .GroupBy(p => p.ProcessKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var header = new List<ProgressHeaderItemDto>
        {
            new() { Label = "生产关注", Value = FormatProcessName(rep.ProductionAttentionProcess, nameMap) },
            new() { Label = "投料总批", Value = $"{rep.TotalBatchCount} 批" },
            new() { Label = "投料总重", Value = $"{FormatKg(rep.InputWeight)} kg" },
            new() { Label = "产检成支", Value = $"{FormatQty(rep.ValidOutputQty)} 支" },
            new() { Label = "产检成重", Value = $"{FormatKg(rep.ValidOutputWeight)} kg" },
            new()
            {
                Label = "现次成支",
                Value = rep.ConvertedFinishedDefectQty.HasValue ? $"{FormatQty(rep.ConvertedFinishedDefectQty.Value)} 支" : "-",
                Highlight = rep.ConvertedFinishedDefectQty > 0m,
            },
            new()
            {
                Label = "现次成重",
                Value = rep.ConvertedFinishedDefectWeight.HasValue ? $"{FormatKg(rep.ConvertedFinishedDefectWeight.Value)} kg" : "-",
                Highlight = rep.ConvertedFinishedDefectWeight > 0m,
            },
        };

        if (activeBatches is not { Count: > 0 })
            return new ProgressBranchDto { Key = "ProductionInspection", Title = "产检执行", Header = header };

        // 已投产批次按生产模式 Key 归组
        var byKey = activeBatches
            .Where(b => !string.IsNullOrEmpty(b.GroupKey))
            .GroupBy(b => b.GroupKey!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 折叠顺序：未产 → 配置顺序（成检除外）→ 未配置模式 → 成检恒末
        var folds = new List<ProductionFold>();
        var notStarted = activeBatches.Where(b => string.IsNullOrEmpty(b.GroupKey)).ToList();
        if (notStarted.Count > 0)
            folds.Add(new ProductionFold("NotStarted", "未产", ToBatchItems(notStarted)));

        var orderedKeys = processes
            .Where(p => !string.IsNullOrEmpty(p.ProcessKey) && byKey.ContainsKey(p.ProcessKey) && !IsFinalInspectionKey(p.ProcessKey))
            .OrderBy(p => p.DisplayOrder)
            .Select(p => p.ProcessKey)
            .ToList();
        foreach (var key in byKey.Keys
                     .Where(k => !IsFinalInspectionKey(k)
                                 && !orderedKeys.Contains(k, StringComparer.OrdinalIgnoreCase))
                     .OrderBy(k => k, StringComparer.Ordinal))
            orderedKeys.Add(key);
        var finalKey = byKey.Keys.FirstOrDefault(IsFinalInspectionKey);
        if (finalKey != null)
            orderedKeys.Add(finalKey);

        foreach (var key in orderedKeys)
            folds.Add(new ProductionFold(key, FormatProcessName(key, nameMap), ToBatchItems(byKey[key])));

        var leaves = folds.Select(f =>
        {
            var weight = f.Batches.Sum(b => b.WeightKg);
            return new ProgressLeafDto
            {
                Key = f.Key,
                Text = f.Label,
                WeightKg = weight,
                BatchCount = f.Batches.Count,
                BatchSegments =
                [
                    new LeafBatchSegmentDto
                    {
                        Key = "InProduction",
                        Label = "在产",
                        WeightKg = weight,
                        BatchCount = f.Batches.Count,
                        Batches = f.Batches,
                    }
                ],
            };
        }).ToList();

        return new ProgressBranchDto { Key = "ProductionInspection", Title = "产检执行", Header = header, Leaves = leaves };
    }

    /// <summary>批次行 → 名单项（按生产批号 Ordinal 升序，稳定可测）</summary>
    private static List<LeafBatchItemDto> ToBatchItems(IEnumerable<ActiveBatchRow> rows)
        => rows
            .OrderBy(r => r.ProductionBatchNo, StringComparer.Ordinal)
            .Select(r => new LeafBatchItemDto { BatchId = r.BatchId, ProductionBatchNo = r.ProductionBatchNo, WeightKg = r.Weight })
            .ToList();

    /// <summary>是否为「成检」生产模式（Key 判定）</summary>
    private static bool IsFinalInspectionKey(string? key)
        => string.Equals(key, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase);

    /// <summary>生产模式 Key → 配置显示名（兜底 ProcessKeys 中文，再兜底原值）</summary>
    private static string FormatProcessName(string? key, IReadOnlyDictionary<string, ProcessInfoDto> nameMap)
    {
        if (string.IsNullOrEmpty(key))
            return "-";
        return nameMap.TryGetValue(key, out var p) && !string.IsNullOrEmpty(p.ProcessName)
            ? p.ProcessName
            : ProcessKeys.ToChinese(key) ?? key;
    }

    /// <summary>重量文本（整数截断，与前端 FmtKg 同口径）</summary>
    private static string FormatKg(decimal kg) => decimal.Truncate(kg).ToString("0");

    /// <summary>支数文本（整数截断）</summary>
    private static string FormatQty(decimal qty) => decimal.Truncate(qty).ToString("0");

    // ===================== 原料锁定（快照：13 字段「投料执行实况」拆 3 子组 + 原锁类型） =====================
    /// <summary>
    /// 原料锁定分支（2026-12 改版，全部工单恒出）：
    /// 分支头部内联摘要 = 原锁类型（仅档2且备注为四类之一）+ 原锁缺口（ComputeMissing &gt;0 才出）
    ///   + 总料状态（恒出，枚举显示名）+ 总料满足率（&gt;0 才出）；
    /// 叶子两组折叠：已投（已投料总量 / 已投料流转比 / 已投量-非批次 / 已投量-有批次非计划 / 已投量-有批次计划内）/
    /// 待投（待投料总量 / 待投料流转比 / 待投料-非计划料 / 计划料未购量 / 计划料已购未至 / 计划料已至未投）。
    /// 其中「总量 / 流转比」四叶由前端作为**组标签后的摘要**展示（不进折叠明细），
    /// 因组内明细叶互相包含（总量 ⊇ 各明细），按叶重求和会重复计重。
    /// 口径与「工单用料页·投料执行实况」同源（<see cref="MaterialPlanExecutionExpressions"/> 编译委托，杜绝两套公式）。
    /// 零值省略：重量/比率叶仅 &gt;0 才入列。子组无叶则前端不出该子组标题。
    /// </summary>
    private static ProgressBranchDto BuildLockBranch(
        List<WorkOrderExecutionSummary> items, string? remark, int scheduleStage)
    {
        var leaves = new List<ProgressLeafDto>();
        var rep = items[0];
        var header = new List<ProgressHeaderItemDto>();

        // 头部 · 原锁类型（仅档2且备注为四类之一）
        if (scheduleStage == 2 && remark != null && RawMaterialLockRemarkKeys.IsKey(remark))
        {
            header.Add(new ProgressHeaderItemDto
            {
                Label = "原锁类型",
                Value = RawMaterialLockRemarkKeys.ToChinese(remark) ?? remark,
            });
        }

        // 头部 · 原锁缺口（超容差才计，>0 才出）
        var missingSum = items.Sum(r => ComputeMissing(r));
        if (missingSum > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "原锁缺口", Value = $"{FormatKg(missingSum)} kg" });

        // 头部 · 总料状态（恒出）+ 总料满足率（>0 才出）
        header.Add(new ProgressHeaderItemDto
        {
            Label = "总料状态",
            Value = EnumHelper.GetDisplayName((MaterialPlanStatus)rep.EstimatedInputStatus),
        });
        var estRatio = MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(rep);
        if (estRatio > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "总料满足率", Value = FormatRate(estRatio) });

        // 重量口径跨行求和（正常每工单一行，求和以防多行静默漏算）
        decimal WeightSum(Func<WorkOrderExecutionSummary, decimal> f) => items.Sum(f);

        // 已投
        var totalInput = WeightSum(MaterialPlanExecutionExpressions.TotalInputWeightFunc);
        if (totalInput > 0m)
            leaves.Add(new ProgressLeafDto { Key = "InputTotal", GroupKey = "Input", GroupName = "已投", Text = "已投料总量", WeightKg = totalInput });
        var inputFlow = MaterialPlanExecutionExpressions.InputFlowRatioFunc(rep);
        if (inputFlow > 0m)
            leaves.Add(new ProgressLeafDto { Key = "InputFlowRatio", GroupKey = "Input", GroupName = "已投", Text = "已投料流转比", ValueText = FormatRate(inputFlow) });
        var nonBatch = WeightSum(MaterialPlanExecutionExpressions.NonBatchInputWeightFunc);
        if (nonBatch > 0m)
            leaves.Add(new ProgressLeafDto { Key = "NonBatchInput", GroupKey = "Input", GroupName = "已投", Text = "已投量-非批次", WeightKg = nonBatch });
        var unplannedUsed = WeightSum(MaterialPlanExecutionExpressions.UnplannedUsedWeightFunc);
        if (unplannedUsed > 0m)
            leaves.Add(new ProgressLeafDto { Key = "UnplannedUsed", GroupKey = "Input", GroupName = "已投", Text = "已投量-有批次非计划", WeightKg = unplannedUsed });
        var planInput = WeightSum(MaterialPlanExecutionExpressions.PlanMaterialInputWeightFunc);
        if (planInput > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanMaterialInput", GroupKey = "Input", GroupName = "已投", Text = "已投量-有批次计划内", WeightKg = planInput });

        // 待投
        var pendingTotal = WeightSum(MaterialPlanExecutionExpressions.PendingInputTotalWeightFunc);
        if (pendingTotal > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PendingTotal", GroupKey = "Pending", GroupName = "待投", Text = "待投料总量", WeightKg = pendingTotal });
        var pendingFlow = MaterialPlanExecutionExpressions.PendingFlowRatioFunc(rep);
        if (pendingFlow > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PendingFlowRatio", GroupKey = "Pending", GroupName = "待投", Text = "待投料流转比", ValueText = FormatRate(pendingFlow) });
        var unplannedPending = WeightSum(MaterialPlanExecutionExpressions.UnplannedPendingWeightFunc);
        if (unplannedPending > 0m)
            leaves.Add(new ProgressLeafDto { Key = "UnplannedPending", GroupKey = "Pending", GroupName = "待投", Text = "待投料-非计划料", WeightKg = unplannedPending });
        var planUnpurchased = WeightSum(MaterialPlanExecutionExpressions.PlanUnpurchasedWeightFunc);
        if (planUnpurchased > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanUnpurchased", GroupKey = "Pending", GroupName = "待投", Text = "待投料-计划料未购量", WeightKg = planUnpurchased });
        var orderedPending = WeightSum(MaterialPlanExecutionExpressions.OrderedPendingWeightFunc);
        if (orderedPending > 0m)
            leaves.Add(new ProgressLeafDto { Key = "OrderedPending", GroupKey = "Pending", GroupName = "待投", Text = "待投料-计划料已购未至", WeightKg = orderedPending });
        var arrivedPending = WeightSum(MaterialPlanExecutionExpressions.ArrivedPendingBatchWeightFunc);
        if (arrivedPending > 0m)
            leaves.Add(new ProgressLeafDto { Key = "ArrivedPending", GroupKey = "Pending", GroupName = "待投", Text = "待投料-计划料已至未投", WeightKg = arrivedPending });

        return new ProgressBranchDto { Key = "RawMaterialLock", Title = "原料锁定", Header = header, Leaves = leaves };
    }

    /// <summary>比率 → 百分比一位小数（如 120.5 → "120.5%"，四舍五入 AwayFromZero）</summary>
    private static string FormatRate(decimal ratio)
        => Math.Round(ratio, 1, MidpointRounding.AwayFromZero).ToString("0.0") + "%";

    private static decimal ComputeMissing(WorkOrderExecutionSummary r)
    {
        var plan = r.PiercingPlanWeight + r.SemiPlanWeight + r.FinishPlanWeight;
        var available = r.PiercingSubInWeight + r.SemiInWeight + r.FinishInWeight;

        var missing = plan - available;
        if (missing <= 0m)
            return 0m;
        // 口径 = WorkOrderExecutionSummaryDto.TotalMissingWeight：缺口 > 计划×3% 或 > 200kg 才计（两忽略条件取且）
        return MaterialPlanToleranceProvider.IsSignificantGap(missing, plan) ? missing : 0m;
    }

    // ===================== 项次规格信息（实时 join OrderItem） =====================
    /// <summary>实时取该订单被工单引用的 OrderItem：工单→(标准牌号,产品标准) + 整单去重项次数</summary>
    private async Task<OrderItemSpecInfo> BuildOrderItemInfoAsync(string salesOrderNo)
    {
        var salesOrder = await _context.SalesOrders.AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);

        if (salesOrder == null)
            return new OrderItemSpecInfo(new Dictionary<string, (string? StandardGrade, string? ProductStandard)>(StringComparer.Ordinal), 0);

        // 收集该订单下各工单合并的项次 Sequence（逗号分隔，真库实测如 "27,29,30"）
        var woRows = await _context.WorkOrders.AsNoTracking()
            .Where(wo => wo.SalesOrderNo == salesOrderNo)
            .Select(wo => new { wo.WorkOrderNo, wo.OrderItemIds })
            .ToListAsync();

        var seqSet = new HashSet<int>();
        foreach (var wo in woRows)
            foreach (var part in wo.OrderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part, out var seq))
                    seqSet.Add(seq);

        // 分片查项次防 SQL 参数上限；Sequence 订单内唯一，按 SalesOrderId 过滤避免跨单冲突（同 WorkOrderService）
        var itemsBySeq = new Dictionary<int, (string StandardGrade, string? StandardNo)>();
        if (seqSet.Count > 0)
        {
            foreach (var chunk in seqSet.ToList().Chunk(1000))
            {
                var seqs = chunk.ToList();
                var rows = await _context.OrderItems.AsNoTracking()
                    .Where(oi => oi.SalesOrderId == salesOrder.Id && seqs.Contains(oi.Sequence))
                    .Select(oi => new { oi.Sequence, oi.StandardGrade, oi.StandardNo })
                    .ToListAsync();
                foreach (var r in rows)
                    itemsBySeq.TryAdd(r.Sequence, (r.StandardGrade, r.StandardNo));
            }
        }

        // 工单取该工单下首个被引用项次的牌号/标准（同工单一般同一规格，取首个即代表）
        var byWorkOrder = new Dictionary<string, (string? StandardGrade, string? ProductStandard)>(StringComparer.Ordinal);
        foreach (var wo in woRows)
        {
            string? grade = null;
            string? standard = null;
            foreach (var part in wo.OrderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part, out var seq) || !itemsBySeq.TryGetValue(seq, out var info))
                    continue;
                grade ??= info.StandardGrade;
                standard ??= info.StandardNo;
                if (grade != null && standard != null)
                    break;
            }
            byWorkOrder.TryAdd(wo.WorkOrderNo, (grade, standard));
        }

        return new OrderItemSpecInfo(byWorkOrder, itemsBySeq.Count);
    }

    /// <summary>项次规格信息：工单→牌号/标准 映射 + 整单去重项次数</summary>
    private sealed record OrderItemSpecInfo(
        Dictionary<string, (string? StandardGrade, string? ProductStandard)> ByWorkOrder,
        int ItemCount);

    // ===================== 通用 =====================
    /// <summary>取组内最紧急的 UrgencyLevel（英文 Key；按 UrgencyLevelKeys.All 顺序 A+ > A > … > E）</summary>
    private static string? MostUrgent(List<WorkOrderExecutionSummary> items)
        => items
            .Select(i => UrgencyLevelKeys.ToKey(i.UrgencyLevel))
            .Where(k => k != null)
            .OrderBy(k => UrgencyRank(k))
            .Select(k => k!)
            .FirstOrDefault();

    private static int UrgencyRank(string? urgency)
    {
        var key = UrgencyLevelKeys.ToKey(urgency);
        return key == null ? int.MaxValue : Array.IndexOf(UrgencyLevelKeys.All, key);
    }
}
