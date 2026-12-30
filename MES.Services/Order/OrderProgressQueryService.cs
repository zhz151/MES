using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;

namespace MES.Services.Order;

/// <summary>
/// 订单进度树查询服务（只读）。聚合口径全部复用既有计算：
/// 1) 工单枚举 / 完结判定(ScheduleStage==1) / 原料锁定备注 / 头部签订交货延期等字段：取 WorkOrderExecutionSummary 快照
///    （该表需经工单执行页「即时更新」刷新，故属快照口径）；
/// 1b) 产检执行块（2026-12 由「生产执行 + 成品检验」合并）：
///    头部指标取 WorkOrderExecutionSummary 快照（投料总批/投料总重/产检成支/产检成重/现次成支/现次成重，无数据整项不出；
///    「生产关注」已按用户要求删除）；
///    折叠 = 该工单下**非完结**批次按 CurrentGroupName（生产模式 Key）分组，顺序取配置 DisplayOrder、「成检」恒置末，
///    未投产（CurrentGroupName 为空）批次单列首折「未产」；不再有在途概念，已完结批次不显示；
///    注意头部快照与折叠实时口径会长期分叉（有意为之）；
/// 1c) 委外制成品块（2026-12 拍板，**仅未完结工单**）：生产侧在产检执行上方、检验侧在下方；
///    取 WorkOrderExecutionSummary 快照 G19/G20（口径同 WorkOrderExecutionService），无该侧委外单不出块；
/// 2) 工单头的标准牌号/产品标准与整单含项次数：实时 join OrderItem（按 OrderItemIds=Sequence 逗号分隔），
///   交态附录取 WorkOrder 实时值；规格/长度(最小·最大)/交货/支数/重量/原锁类型仍取快照；
/// 3) 成品入库块（2026-12 六点拍板，**所有工单实时显示** A~F；2026-12-06 A/B 组均按入库来源拆分）：
///    A 临界成品（FG 合格成品，OrderMatch 非 Order；同一来源二分：检验入库=来源≠免检转入，免检转入入库=来源=免检转入）/
///    B 订单成品（检验入库=FG 且来源≠免检转入且 OrderMatch=Order；免检转入入库=FG 且来源=免检转入且 OrderMatch=Order）/
///    C 备料成品（FG_STOCK 成品合格）/ D 余料（WIP 余料合格，不含次品报废）/
///    E 次品·报废（形态×质量 8 叶，不限库，来源限生产/检验/委外成品，排除圆棒、无生产批号不计）/
///    F 已完工但无订单成品/临界成品入库的生产批次（批号在 FG_STOCK=入备料区，否则=失联）；
///    C/D/E 归属一律按「库存批生产批号 → ProductionBatch 工单号」，QualityStatus=null 不计；
/// 4) 两处「生产投料产出」汇总行（仅完结工单计算）：
///    投料 = Σ「荒管生产 + 半成品生产 + 库料改制」三类生产批次的 InputWeight（不扣除源批来自成品区/余料库部分）；
///    产出 = 库存批主批号（或附加批号）命中三类生产批次的整包重量，归命中批次所属工单；
///    成品（订单成品区合格成品，OrderMatch=Order → 订，否则 → 临）/ 备料（备料成品区合格成品）/
///    余料（余料库合格）/ 次品与报废（荒管/半成品/余料/成品四库 Defect/Scrap 4 叶 × 2 质量）。
/// 4b) 「批次开卡投料」行（工单级 / 订单级恒显，**不等完结**）：该工单下全部生产批次 InputWeight 合计
///    并按生产类型分 7 类（荒产/半产/改产/库检/购检/委检/其它，其它含对外加工与空/未知类型）。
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

    /// <summary>首页订单进度查询候选搜索的最小关键字长度</summary>
    private const int SearchMinKeywordLength = 2;

    public async Task<List<OrderProgressSearchItemDto>> SearchAsync(string keyword, int limit = 20)
    {
        var kw = keyword?.Trim();
        if (string.IsNullOrEmpty(kw) || kw.Length < SearchMinKeywordLength)
            return new List<OrderProgressSearchItemDto>();
        if (limit <= 0) limit = 20;

        // 取读模型快照：一条 SQL 出订单号/客户简称/业务员/交期/执行关注，不构建进度树。
        // SQL Server 默认 CI collation，Contains（LIKE '%kw%'）对订单号大小写不敏感。
        return await _context.Set<OrderListSummary>().AsNoTracking()
            .Where(s => s.OrderNumber.Contains(kw)
                        || s.CustomerShortName.Contains(kw)
                        || s.Salesman.Contains(kw))
            .OrderByDescending(s => s.OrderNumber == kw)
            .ThenByDescending(s => s.DeliveryEnd)
            .ThenByDescending(s => s.SignDate)
            .Take(limit)
            .Select(s => new OrderProgressSearchItemDto
            {
                OrderNumber = s.OrderNumber,
                CustomerShortName = s.CustomerShortName,
                Salesman = s.Salesman,
                DeliveryEnd = s.DeliveryEnd,
                ScheduleStage = s.ScheduleStage,
                IsExactMatch = s.OrderNumber == kw,
            })
            .ToListAsync();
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

        // 3. 成品入库 A~F（A临界 / B订单检验入库+免检转入入库 / C备料成品 / D余料 / E次品报废8叶 / F已完工未入成品），按工单预分桶
        var finishedGoods = await BuildFinishedGoodsByWorkOrderAsync(salesOrderNo);

        // 3b. 完结工单「生产投料产出」（仅三类生产批次：荒管生产/半成品生产/库料改制）
        var orderWorkOrderNos = rows
            .Select(r => r.WorkOrderNo)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var inputByWorkOrder = await BuildInputByWorkOrderAsync(orderWorkOrderNos);
        var outputByWorkOrder = await BuildProductionOutputByWorkOrderAsync(orderWorkOrderNos);
        // 3c. 全部工单「批次开卡投料」（不限类型、不等完结）
        var batchOpenInputByWorkOrder = await BuildBatchOpenInputByWorkOrderAsync(orderWorkOrderNos);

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

        var orderFinishedGoods = new OrderFinishedGoodsStatsDto();
        foreach (var group in rows.GroupBy(r => r.WorkOrderNo))
        {
            var items = group.ToList();
            var rep = items[0]; // 工单级字段（ScheduleStage/RawMaterialLockRemark/UrgencyLevel/关注生产模式）组内一致
            var completed = rep.ScheduleStage == 1;
            var specInfo = itemInfo.ByWorkOrder.GetValueOrDefault(group.Key) ?? WorkOrderItemInfo.Empty;

            var node = new OrderWorkOrderProgressDto
            {
                WorkOrderNo = group.Key,
                ScheduleStage = rep.ScheduleStage,
                UrgencyLevel = MostUrgent(items),
                StandardGrade = specInfo.StandardGrade,
                ProductStandard = specInfo.ProductStandard,
                WallThicknessType = specInfo.WallThicknessType,
                DeliveryDate = rep.DeliveryDate == default ? null : rep.DeliveryDate,
                ItemDetails = specInfo.ItemDetails,
                Specification = rep.Specification,
                LengthStatus = rep.LengthStatus,
                MinLength = rep.MinLength,
                MaxLength = rep.MaxLength,
                DeliveryState = rep.DeliveryState,
                DeliveryStateAppendix = specInfo.DeliveryStateAppendix,
                RawMaterialLockRemark = rep.RawMaterialLockRemark,
                QuantitySum = items.Sum(r => r.TotalQuantity),
                EstimatedCompletionDate = items.Max(r => r.EstimatedProcessCompletionDate),
                TotalWeightKg = items.Sum(r => r.TotalWeight),
            };

            // 三块恒显（用户 2026-12 拍板）：每个工单固定展示「原料锁定 + 产检执行 + 成品入库」，完结工单亦三块全出。
            // 原料锁定：头部 = 原锁类型/估算用料状态/估算投料总比；折叠 = 已投 / 待投 / 计划料被挪用 三组。
            node.RawMaterialLock = BuildLockBranch(items, rep.RawMaterialLockRemark, rep.ScheduleStage);

            // 产检执行：头部工单快照指标有值才出；生产模式折叠仅非完结工单构建（完结工单只出头部历史汇总）
            node.ProductionInspection = BuildProductionInspectionBranch(
                rep, processes, completed ? null : productionInspectionByWorkOrder.GetValueOrDefault(group.Key));

            // 委外制成品（用户 2026-12 拍板）：仅未完结工单显示；生产侧块在「产检执行」上方、检验侧在下方
            // （块序由前端 BlocksOf 控制）。取 WorkOrderExecutionSummary 快照 G19/G20，无该侧委外单 = null
            if (!completed)
            {
                node.SubcontractProduction = BuildSubcontractBranch(rep, isProductionSide: true);
                node.SubcontractInspection = BuildSubcontractBranch(rep, isProductionSide: false);
            }

            // 成品入库块（A~F）：所有工单实时显示（非完结工单可为部分入库）
            var fg = finishedGoods.GetValueOrDefault(group.Key);
            node.FinishedGoods = BuildFinishedGoodsBranch(fg);
            // 工单级订单成品收发存（已入库/现库存/已出库），并合并进订单级汇总
            node.OrderFinishedGoods = BuildOrderFinishedGoodsStats(fg);
            MergeOrderFinishedGoodsStats(orderFinishedGoods, node.OrderFinishedGoods);

            // 「批次开卡投料」（所有工单均填，不等完结）
            var openInput = batchOpenInputByWorkOrder.GetValueOrDefault(group.Key);
            if (openInput != null)
            {
                node.BatchOpenInputWeightKg = openInput.Total;
                node.BatchOpenInputRoughWeightKg = openInput.Rough;
                node.BatchOpenInputSemiFinishedWeightKg = openInput.SemiFinished;
                node.BatchOpenInputInProcessWeightKg = openInput.InProcess;
                node.BatchOpenInputInventoryWeightKg = openInput.Inventory;
                node.BatchOpenInputOutsourcedPurchasedWeightKg = openInput.OutsourcedPurchased;
                node.BatchOpenInputSubcontractWeightKg = openInput.Subcontract;
                node.BatchOpenInputOtherWeightKg = openInput.Other;
            }

            // 两处「生产投料产出」汇总行标量：仅完结工单计算（非完结保持 0，前端不渲染）
            if (completed)
            {
                var input = inputByWorkOrder.GetValueOrDefault(group.Key);
                node.InputWeightKg = input.Total;
                node.InputRoughTubeWeightKg = input.RoughTube;
                node.InputSemiFinishedWeightKg = input.SemiFinished;
                node.InputInProcessWeightKg = input.InProcess;

                var output = outputByWorkOrder.GetValueOrDefault(group.Key);
                if (output != null)
                {
                    node.FinishedOrderWeightKg = output.FinishedOrderWeight;
                    node.FinishedCriticalWeightKg = output.FinishedCriticalWeight;
                    node.StockWeightKg = output.StockWeight;
                    node.SurplusWeightKg = output.SurplusWeight;
                    node.DefectRawWeightKg = output.DefectRawWeight;
                    node.DefectSemiFinishedWeightKg = output.DefectSemiFinishedWeight;
                    node.DefectWipWeightKg = output.DefectWipWeight;
                    node.DefectFinishedWeightKg = output.DefectFinishedWeight;
                    node.ScrapRawWeightKg = output.ScrapRawWeight;
                    node.ScrapSemiFinishedWeightKg = output.ScrapSemiFinishedWeight;
                    node.ScrapWipWeightKg = output.ScrapWipWeight;
                    node.ScrapFinishedWeightKg = output.ScrapFinishedWeight;
                }
            }

            tree.WorkOrders.Add(node);
        }

        // 排序：一律按工单号升序（工单号 = {订单号}:{合项次}，同单内按合项次字典序）
        tree.WorkOrders = tree.WorkOrders
            .OrderBy(n => n.WorkOrderNo, StringComparer.Ordinal)
            .ToList();

        tree.OrderFinishedGoods = orderFinishedGoods;

        return tree;
    }

    // ===================== 订单成品收发存（已入库/现库存/已出库） =====================

    private static OrderFinishedGoodsStatsDto BuildOrderFinishedGoodsStats(FinishedGoodsBucket? bucket)
    {
        if (bucket == null)
            return new OrderFinishedGoodsStatsDto();
        return new OrderFinishedGoodsStatsDto
        {
            InboundWeightKg = bucket.OrderWeight + bucket.ExemptTransferWeight,
            FirstInboundDate = bucket.FirstInboundDate,
            LastInboundDate = bucket.LastInboundDate,
            StockWeightKg = bucket.OrderStockWeight,
            OutboundWeightKg = bucket.OrderOutboundWeight,
            FirstOutboundDate = bucket.FirstOutboundDate,
            LastOutboundDate = bucket.LastOutboundDate,
        };
    }

    private static void MergeOrderFinishedGoodsStats(OrderFinishedGoodsStatsDto target, OrderFinishedGoodsStatsDto source)
    {
        target.InboundWeightKg += source.InboundWeightKg;
        target.StockWeightKg += source.StockWeightKg;
        target.OutboundWeightKg += source.OutboundWeightKg;
        target.FirstInboundDate = MinDate(target.FirstInboundDate, source.FirstInboundDate);
        target.LastInboundDate = MaxDate(target.LastInboundDate, source.LastInboundDate);
        target.FirstOutboundDate = MinDate(target.FirstOutboundDate, source.FirstOutboundDate);
        target.LastOutboundDate = MaxDate(target.LastOutboundDate, source.LastOutboundDate);
    }

    private static DateTime? MinDate(DateTime? a, DateTime? b)
    {
        if (!a.HasValue) return b;
        if (!b.HasValue) return a;
        return a.Value <= b.Value ? a : b;
    }

    private static DateTime? MaxDate(DateTime? a, DateTime? b)
    {
        if (!a.HasValue) return b;
        if (!b.HasValue) return a;
        return a.Value >= b.Value ? a : b;
    }

    // ===================== 成品入库（A~F，实时） =====================

    /// <summary>
    /// 成品入库分桶（按工单）。A 临界成品（检验入库+免检转入入库）/ B 订单成品（检验入库+免检转入入库）/
    /// C 备料成品 / D 余料 / E 次品·报废（形态×质量 8 叶）/ F 已完工未入成品（入备料区/转余料/转次品报废/失联）。
    /// </summary>
    private sealed class FinishedGoodsBucket
    {
        /// <summary>A 检验入库：订单成品区（FG）中来源非「免检转入」且 OrderMatch=Critical 的成品批</summary>
        public decimal CriticalWeight { get; set; }
        public int CriticalQty { get; set; }

        /// <summary>A 免检转入入库：订单成品区（FG）中来源=「免检转入」且 OrderMatch=Critical 的成品批</summary>
        public decimal CriticalExemptTransferWeight { get; set; }
        public int CriticalExemptTransferQty { get; set; }

        /// <summary>B 检验入库：订单成品区（FG）中来源非「免检转入」且 OrderMatch=Order 的成品批</summary>
        public decimal OrderWeight { get; set; }
        public int OrderQty { get; set; }

        /// <summary>B 免检转入入库：订单成品区（FG）中来源=「免检转入」且 OrderMatch=Order 的成品批</summary>
        public decimal ExemptTransferWeight { get; set; }
        public int ExemptTransferQty { get; set; }

        // 订单成品收发存（只计 OrderMatch=Order 的 B 订单成品：检验入库 + 免检转入入库；临界不计）
        /// <summary>现库存 = Σ 订单成品批 RemainingWeight</summary>
        public decimal OrderStockWeight { get; set; }
        public DateTime? FirstInboundDate { get; set; }
        public DateTime? LastInboundDate { get; set; }
        /// <summary>已出库 = Σ 订单成品批的 FG 正规销售出库（OutboundType.SalesOut）</summary>
        public decimal OrderOutboundWeight { get; set; }
        public DateTime? FirstOutboundDate { get; set; }
        public DateTime? LastOutboundDate { get; set; }

        public decimal StockWeight { get; set; }
        public int StockQty { get; set; }
        public decimal SurplusWeight { get; set; }
        public int SurplusQty { get; set; }

        /// <summary>次品/报废：形态Key|质量Key → (重量, 支数)</summary>
        public Dictionary<string, (decimal Weight, int Qty)> Defect { get; } = new(StringComparer.Ordinal);

        /// <summary>次品/报废合计重（供 Z 汇总标量）</summary>
        public decimal DefectWeight => Defect.Values.Sum(v => v.Weight);

        /// <summary>A/B 明细批次名单（主批号+附加批号去重后映射，按生产批号排序，重量留空仅供 tooltip）</summary>
        public List<LeafBatchItemDto> CriticalBatches { get; } = new();
        public List<LeafBatchItemDto> CriticalExemptTransferBatches { get; } = new();
        public List<LeafBatchItemDto> OrderBatches { get; } = new();
        public List<LeafBatchItemDto> ExemptTransferBatches { get; } = new();

        // 内部去重集合（F 判定同时依赖）
        public HashSet<string> CriticalBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> CriticalExemptTransferBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> OrderBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExemptTransferBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>已进入备料成品区（FG_STOCK）的生产批号集合（用于 F 分类「入备料区」）</summary>
        public HashSet<string> StockBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>已进入余料库（WIP · 余料 · 合格，D）的生产批号集合（用于 F 分类，避免误报失联）</summary>
        public HashSet<string> SurplusBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>已作为次品/报废入库（E）的生产批号集合（用于 F 分类，避免误报失联）</summary>
        public HashSet<string> DefectBatchNos { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>F：该工单已完工但未入订单成品/临界成品的生产批次</summary>
        public List<LeafBatchItemDto> CompletedWithoutOutput { get; } = new();
    }

    private static FinishedGoodsBucket FgBucket(Dictionary<string, FinishedGoodsBucket> byWorkOrder, string? workOrderNo)
    {
        var key = workOrderNo ?? "";
        if (!byWorkOrder.TryGetValue(key, out var bucket))
        {
            bucket = new FinishedGoodsBucket();
            byWorkOrder[key] = bucket;
        }
        return bucket;
    }

    /// <summary>
    /// 构建成品入库按工单分桶（用户 2026-12 六点拍板；2026-12-06 A/B 组按入库来源拆分）：
    /// A 临界成品（FG 判 Critical，检验入库/免检转入入库二分）/
    /// B 订单成品（检验入库=FG 来源非免检转入；免检转入入库=FG 来源=免检转入；两者均要求 OrderMatch=Order）/
    /// C 备料成品（FG_STOCK 成品合格）/ D 余料（WIP 余料合格，不含次品报废）/
    /// E 次品·报废 8 叶（形态×质量，不限库，来源限生产/检验/委外成品，排除圆棒、无生产批号不计）/
    /// F 已完工但无订单成品/临界成品入库的生产批次，按入库去向分段：FG_STOCK=入备料区 /
    /// WIP 余料=转余料 / 次品报废=转次品报废 / 其余=失联（真无任何入库记录）。
    /// 归属一律按「库存批生产批号 → ProductionBatch 工单号」；F 取该工单已完工生产批次。
    /// </summary>
    private async Task<Dictionary<string, FinishedGoodsBucket>> BuildFinishedGoodsByWorkOrderAsync(string salesOrderNo)
    {
        var result = new Dictionary<string, FinishedGoodsBucket>(StringComparer.OrdinalIgnoreCase);

        // 订单工单集合（含零入库工单，保证 F 能发现「全无产出」的完结批次）
        var orderWorkOrderNos = await _context.WorkOrders.AsNoTracking()
            .Where(w => w.SalesOrderNo == salesOrderNo)
            .Select(w => w.WorkOrderNo)
            .ToListAsync();
        if (orderWorkOrderNos.Count == 0)
            return result;

        foreach (var wo in orderWorkOrderNos)
            FgBucket(result, wo);

        // 生产批次（全订单）：批号→Id 映射（A/B/F 点击用）+ 已完工状态（F 判定用）
        var pbRows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.SalesOrderNo == salesOrderNo)
            .Select(b => new { b.Id, b.ProductionBatchNo, b.WorkOrderNo, b.Status })
            .ToListAsync();
        var pbIdByNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var pb in pbRows)
        {
            if (!string.IsNullOrEmpty(pb.ProductionBatchNo))
                pbIdByNo.TryAdd(pb.ProductionBatchNo, pb.Id);
        }

        // A/B：订单成品区（FG）合格成品按 OrderMatchHelper 拆分（非 Order 一律临界）；
        // Order 的再按入库来源互斥二分：免检转入 = B 免检转入入库，其余 = B 检验入库（2026-12-06）
        var finished = await (from ib in _context.InventoryBatches.AsNoTracking()
                              join w in _context.WorkOrders.AsNoTracking() on ib.WorkOrderNo equals w.WorkOrderNo
                              where ib.WorkOrderNo != null
                                  && orderWorkOrderNos.Contains(ib.WorkOrderNo)
                                  && ib.MaterialForm == MaterialForm.Finished
                                  && ib.QualityStatus == QualityStatus.Qualified
                                  && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                              select new
                              {
                                  ib.WorkOrderNo,
                                  ib.ProductionBatchNo,
                                  ib.AdditionalBatchEntries,
                                  ib.ManufacturingStatus,
                                  ib.ManufacturingStatusAppendix,
                                  ib.InboundSource,
                                  WoDeliveryState = (DeliveryState?)w.DeliveryState,
                                  w.DeliveryStateAppendix,
                                  ib.Id,
                                  ib.InitialWeight,
                                  ib.InitialQuantity,
                                  ib.RemainingWeight,
                                  ib.InboundDate,
                              })
                              .ToListAsync();

        // 订单成品批 → 所属工单（供 SalesOut 出库按工单归集）
        var orderBatchWorkOrders = new Dictionary<int, string>();
        foreach (var f in finished)
        {
            var bucket = FgBucket(result, f.WorkOrderNo);
            var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(f.ManufacturingStatus);
            var match = OrderMatchHelper.Resolve(
                MaterialForm.Finished, f.WorkOrderNo, manufacturingStatus, f.ManufacturingStatusAppendix,
                f.WoDeliveryState, f.DeliveryStateAppendix);
            var nos = BatchNosOf(f.ProductionBatchNo, f.AdditionalBatchEntries);
            if (match == OrderMatch.Order)
            {
                // 订单成品收发存：本批计入已入库（含检验+免检转入）、现库存、入/出库日期区间
                bucket.OrderStockWeight += f.RemainingWeight;
                orderBatchWorkOrders[f.Id] = f.WorkOrderNo!;
                if (!bucket.FirstInboundDate.HasValue || f.InboundDate < bucket.FirstInboundDate.Value)
                    bucket.FirstInboundDate = f.InboundDate;
                if (!bucket.LastInboundDate.HasValue || f.InboundDate > bucket.LastInboundDate.Value)
                    bucket.LastInboundDate = f.InboundDate;

                // B 订单成品按入库来源互斥二分：免检转入 vs 检验入库
                if (string.Equals(f.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase))
                {
                    bucket.ExemptTransferWeight += f.InitialWeight;
                    bucket.ExemptTransferQty += f.InitialQuantity;
                    foreach (var no in nos)
                        bucket.ExemptTransferBatchNos.Add(no);
                }
                else
                {
                    bucket.OrderWeight += f.InitialWeight;
                    bucket.OrderQty += f.InitialQuantity;
                    foreach (var no in nos)
                        bucket.OrderBatchNos.Add(no);
                }
            }
            else
            {
                // A 临界成品同样按入库来源互斥二分：免检转入 vs 检验入库
                if (string.Equals(f.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase))
                {
                    bucket.CriticalExemptTransferWeight += f.InitialWeight;
                    bucket.CriticalExemptTransferQty += f.InitialQuantity;
                    foreach (var no in nos)
                        bucket.CriticalExemptTransferBatchNos.Add(no);
                }
                else
                {
                    bucket.CriticalWeight += f.InitialWeight;
                    bucket.CriticalQty += f.InitialQuantity;
                    foreach (var no in nos)
                        bucket.CriticalBatchNos.Add(no);
                }
            }
        }

        // 订单成品已出库：上述订单成品批次上的 FG 正规销售出库（OutboundType.SalesOut），按库存批归属工单
        if (orderBatchWorkOrders.Count > 0)
        {
            foreach (var chunk in orderBatchWorkOrders.Keys.Chunk(1000))
            {
                var chunkIds = chunk.ToList();
                var outRows = await _context.OutboundRecords.AsNoTracking()
                    .Where(r => r.OutboundType == OutboundType.SalesOut && chunkIds.Contains(r.InventoryBatchId))
                    .Select(r => new { r.InventoryBatchId, r.OutboundWeight, r.OutboundDate })
                    .ToListAsync();
                foreach (var r in outRows)
                {
                    if (!orderBatchWorkOrders.TryGetValue(r.InventoryBatchId, out var woNo))
                        continue;
                    var bucket = FgBucket(result, woNo);
                    bucket.OrderOutboundWeight += r.OutboundWeight;
                    if (!bucket.FirstOutboundDate.HasValue || r.OutboundDate < bucket.FirstOutboundDate.Value)
                        bucket.FirstOutboundDate = r.OutboundDate;
                    if (!bucket.LastOutboundDate.HasValue || r.OutboundDate > bucket.LastOutboundDate.Value)
                        bucket.LastOutboundDate = r.OutboundDate;
                }
            }
        }

        // C/D/E：全库有生产批号的入库行，经生产批号反查工单归属
        var inbound = await (from ib in _context.InventoryBatches.AsNoTracking()
                             join pb in _context.ProductionBatches.AsNoTracking() on ib.ProductionBatchNo equals pb.ProductionBatchNo
                             join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
                             where ib.ProductionBatchNo != null && pb.SalesOrderNo == salesOrderNo
                             select new
                             {
                                 pb.WorkOrderNo,
                                 ib.ProductionBatchNo,
                                 wh.Code,
                                 ib.MaterialForm,
                                 ib.QualityStatus,
                                 ib.InboundSource,
                                 ib.InitialWeight,
                                 ib.InitialQuantity,
                             })
                             .ToListAsync();

        foreach (var r in inbound)
        {
            var bucket = FgBucket(result, r.WorkOrderNo);

            // C 备料成品：备料成品区 · 成品 · 合格
            if (r.Code == WarehouseCodes.FinishedStock
                && r.MaterialForm == MaterialForm.Finished
                && r.QualityStatus == QualityStatus.Qualified)
            {
                bucket.StockWeight += r.InitialWeight;
                bucket.StockQty += r.InitialQuantity;
                if (!string.IsNullOrEmpty(r.ProductionBatchNo))
                    bucket.StockBatchNos.Add(r.ProductionBatchNo);
                continue;
            }

            // D 余料：余料库 · 余料 · 合格（次品/报废余料归 E，D 不重复计）
            if (r.Code == WarehouseCodes.WorkInProgress
                && r.MaterialForm == MaterialForm.Surplus
                && r.QualityStatus == QualityStatus.Qualified)
            {
                bucket.SurplusWeight += r.InitialWeight;
                bucket.SurplusQty += r.InitialQuantity;
                if (!string.IsNullOrEmpty(r.ProductionBatchNo))
                    bucket.SurplusBatchNos.Add(r.ProductionBatchNo);
                continue;
            }

            // E 次品/报废：形态×质量 8 叶（不限库，仅生产/检验/委外成品来源，排除圆棒）
            if (r.QualityStatus is QualityStatus.Defect or QualityStatus.Scrap
                && IsDefectInboundSource(r.InboundSource)
                && TryDefectFormKey(r.MaterialForm, out var formKey))
            {
                var qualityKey = r.QualityStatus == QualityStatus.Defect ? "Defect" : "Scrap";
                var key = $"{formKey}|{qualityKey}";
                var cur = bucket.Defect.GetValueOrDefault(key, (0m, 0));
                bucket.Defect[key] = (cur.Item1 + r.InitialWeight, cur.Item2 + r.InitialQuantity);
                if (!string.IsNullOrEmpty(r.ProductionBatchNo))
                    bucket.DefectBatchNos.Add(r.ProductionBatchNo);
            }
        }

        // F：已完工但批号未出现在 A/B 明细 → 按去向分段（入备料区/转余料/转次品报废/失联，见 BuildFinishedGoodsBranch）
        foreach (var pb in pbRows)
        {
            if (pb.Status != BatchStatus.Completed || string.IsNullOrEmpty(pb.ProductionBatchNo))
                continue;

            var bucket = FgBucket(result, pb.WorkOrderNo);
            if (bucket.OrderBatchNos.Contains(pb.ProductionBatchNo)
                || bucket.CriticalBatchNos.Contains(pb.ProductionBatchNo)
                || bucket.CriticalExemptTransferBatchNos.Contains(pb.ProductionBatchNo)
                || bucket.ExemptTransferBatchNos.Contains(pb.ProductionBatchNo))
                continue;

            bucket.CompletedWithoutOutput.Add(new LeafBatchItemDto
            {
                BatchId = pb.Id,
                ProductionBatchNo = pb.ProductionBatchNo,
                WeightKg = 0m,
            });
        }

        // A/B 明细批号 → 名单项（映射生产批次 Id，重量留空）
        foreach (var bucket in result.Values)
        {
            bucket.CriticalBatches.AddRange(BatchItemsFrom(bucket.CriticalBatchNos, pbIdByNo));
            bucket.CriticalExemptTransferBatches.AddRange(BatchItemsFrom(bucket.CriticalExemptTransferBatchNos, pbIdByNo));
            bucket.OrderBatches.AddRange(BatchItemsFrom(bucket.OrderBatchNos, pbIdByNo));
            bucket.ExemptTransferBatches.AddRange(BatchItemsFrom(bucket.ExemptTransferBatchNos, pbIdByNo));
        }

        return result;
    }

    /// <summary>
    /// 成品入库分支：单分支 + GroupName 子分组（A 临界成品〔检验入库+免检转入入库〕/ B 订单成品〔同上〕/
    /// C 备料成品 / D 余料 / E 次品·报废 / F 已完工未入成品）。块 Key=Warehousing（复用现有绿色样式）；
    /// 所有工单恒出，无数据时返回空分支（前端显示「（无）」）。
    /// </summary>
    private static ProgressBranchDto BuildFinishedGoodsBranch(FinishedGoodsBucket? bucket)
    {
        var leaves = new List<ProgressLeafDto>();

        if (bucket != null)
        {
            // A 临界成品：检验入库 + 免检转入入库（按入库来源互斥二分）
            if (bucket.CriticalWeight > 0m || bucket.CriticalQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "CriticalFinished",
                    GroupKey = "Critical",
                    GroupName = "临界成品",
                    Text = "检验入库",
                    ValueText = QtyWeightText(bucket.CriticalQty, bucket.CriticalWeight),
                    BatchCount = bucket.CriticalBatches.Count,
                    BatchSegments = BatchSegments("批次", bucket.CriticalBatches),
                });
            }
            if (bucket.CriticalExemptTransferWeight > 0m || bucket.CriticalExemptTransferQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "CriticalExemptTransfer",
                    GroupKey = "Critical",
                    GroupName = "临界成品",
                    Text = "免检转入入库",
                    ValueText = QtyWeightText(bucket.CriticalExemptTransferQty, bucket.CriticalExemptTransferWeight),
                    BatchCount = bucket.CriticalExemptTransferBatches.Count,
                    BatchSegments = BatchSegments("批次", bucket.CriticalExemptTransferBatches),
                });
            }

            // B 订单成品：检验入库 + 免检转入入库（按入库来源互斥二分）
            if (bucket.OrderWeight > 0m || bucket.OrderQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "OrderFinished",
                    GroupKey = "Order",
                    GroupName = "订单成品",
                    Text = "检验入库",
                    ValueText = QtyWeightText(bucket.OrderQty, bucket.OrderWeight),
                    BatchCount = bucket.OrderBatches.Count,
                    BatchSegments = BatchSegments("批次", bucket.OrderBatches),
                });
            }
            if (bucket.ExemptTransferWeight > 0m || bucket.ExemptTransferQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "OrderExemptTransfer",
                    GroupKey = "Order",
                    GroupName = "订单成品",
                    Text = "免检转入入库",
                    ValueText = QtyWeightText(bucket.ExemptTransferQty, bucket.ExemptTransferWeight),
                    BatchCount = bucket.ExemptTransferBatches.Count,
                    BatchSegments = BatchSegments("批次", bucket.ExemptTransferBatches),
                });
            }

            // C 备料成品
            if (bucket.StockWeight > 0m || bucket.StockQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "StockFinished",
                    GroupKey = "Stock",
                    GroupName = "备料成品",
                    Text = "入库量",
                    ValueText = QtyWeightText(bucket.StockQty, bucket.StockWeight),
                });
            }

            // D 余料
            if (bucket.SurplusWeight > 0m || bucket.SurplusQty > 0)
            {
                leaves.Add(new ProgressLeafDto
                {
                    Key = "Surplus",
                    GroupKey = "Surplus",
                    GroupName = "余料",
                    Text = "入库量",
                    ValueText = QtyWeightText(bucket.SurplusQty, bucket.SurplusWeight),
                });
            }

            // E 次品/报废 8 叶（固定序：荒管/半成品/成品/余料 × 次品/报废）
            foreach (var (formKey, formText) in DefectForms)
            {
                foreach (var (qualityKey, qualityText) in DefectQualities)
                {
                    var key = $"{formKey}|{qualityKey}";
                    if (!bucket.Defect.TryGetValue(key, out var v) || (v.Weight <= 0m && v.Qty <= 0))
                        continue;
                    leaves.Add(new ProgressLeafDto
                    {
                        Key = $"Defect{formKey}{qualityKey}",
                        GroupKey = "Defect",
                        GroupName = "次品/报废",
                        Text = $"{qualityText}{formText}",
                        ValueText = QtyWeightText(v.Qty, v.Weight),
                    });
                }
            }

            // F 已完工未入成品（按去向分段：入备料区 / 转余料 / 转次品报废 / 失联）
            if (bucket.CompletedWithoutOutput.Count > 0)
            {
                var all = bucket.CompletedWithoutOutput
                    .OrderBy(b => b.ProductionBatchNo, StringComparer.Ordinal)
                    .ToList();
                // 分类优先级：入备料区(C) > 转余料(D) > 转次品报废(E) > 失联（真无任何入库记录）
                var inStock = new List<LeafBatchItemDto>();
                var toSurplus = new List<LeafBatchItemDto>();
                var toDefect = new List<LeafBatchItemDto>();
                var lost = new List<LeafBatchItemDto>();
                foreach (var b in all)
                {
                    if (bucket.StockBatchNos.Contains(b.ProductionBatchNo)) inStock.Add(b);
                    else if (bucket.SurplusBatchNos.Contains(b.ProductionBatchNo)) toSurplus.Add(b);
                    else if (bucket.DefectBatchNos.Contains(b.ProductionBatchNo)) toDefect.Add(b);
                    else lost.Add(b);
                }
                var segments = new List<LeafBatchSegmentDto>();
                if (inStock.Count > 0) segments.Add(Segment("InStock", "入备料区", inStock));
                if (toSurplus.Count > 0) segments.Add(Segment("ToSurplus", "转余料", toSurplus));
                if (toDefect.Count > 0) segments.Add(Segment("ToDefect", "转次品/报废", toDefect));
                if (lost.Count > 0) segments.Add(Segment("Lost", "失联", lost));
                leaves.Add(new ProgressLeafDto
                {
                    Key = "CompletedWithoutOutput",
                    GroupKey = "NoOutput",
                    GroupName = "已完工未入成品",
                    Text = "批次",
                    BatchCount = all.Count,
                    BatchSegments = segments,
                });
            }
        }

        return new ProgressBranchDto { Key = "Warehousing", Title = "成品入库", Leaves = leaves };
    }

    /// <summary>E 形态×质量 8 叶的固定顺序（形态：荒管/半成品/成品/余料；质量：次品/报废）</summary>
    private static readonly (string Key, string Text)[] DefectForms =
    [
        ("RoughTube", "荒管"),
        ("SemiFinished", "半成品"),
        ("Finished", "成品"),
        ("Surplus", "余料"),
    ];

    private static readonly (string Key, string Text)[] DefectQualities =
    [
        ("Defect", "次品"),
        ("Scrap", "报废"),
    ];

    /// <summary>E 次品/报废归属的入库来源：生产 / 检验 / 委外成品</summary>
    private static bool IsDefectInboundSource(string? source)
        => source == InboundSourceKeys.ProductionInbound
            || source == InboundSourceKeys.InspectionInbound
            || source == InboundSourceKeys.SubcontractManufacturing;

    /// <summary>形态 → E 叶 Key（圆棒不参与，返 false）</summary>
    private static bool TryDefectFormKey(MaterialForm form, out string key)
    {
        key = form switch
        {
            MaterialForm.RoughTube => "RoughTube",
            MaterialForm.SemiFinished => "SemiFinished",
            MaterialForm.Finished => "Finished",
            MaterialForm.Surplus => "Surplus",
            _ => "",
        };
        return key.Length > 0;
    }

    /// <summary>主生产批号 + 附加批号（去重按 Ordinal，保持插入序）</summary>
    private static IEnumerable<string> BatchNosOf(string? main, string? additional)
    {
        if (!string.IsNullOrWhiteSpace(main))
            yield return main.Trim();
        foreach (var e in BatchEntryHelper.Parse(additional))
            if (!string.IsNullOrWhiteSpace(e.ProductionBatchNo))
                yield return e.ProductionBatchNo.Trim();
    }

    /// <summary>批号集合 → 名单项（映射生产批次 Id；无映射 BatchId=0，重量留空）</summary>
    private static List<LeafBatchItemDto> BatchItemsFrom(
        IEnumerable<string> batchNos, IReadOnlyDictionary<string, int> pbIdByNo)
        => batchNos
            .Where(no => !string.IsNullOrWhiteSpace(no))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(no => no, StringComparer.Ordinal)
            .Select(no => new LeafBatchItemDto
            {
                BatchId = pbIdByNo.TryGetValue(no, out var id) ? id : 0,
                ProductionBatchNo = no,
                WeightKg = 0m,
            })
            .ToList();

    /// <summary>单段批次名单（空集合返空列表，前端不出折叠控件）</summary>
    private static List<LeafBatchSegmentDto> BatchSegments(string label, List<LeafBatchItemDto> batches)
        => batches.Count == 0 ? new() : [Segment("Batches", label, batches)];

    /// <summary>批次名单分段（重量合计与批次数由集合推出）</summary>
    private static LeafBatchSegmentDto Segment(string key, string label, List<LeafBatchItemDto> batches)
        => new()
        {
            Key = key,
            Label = label,
            WeightKg = batches.Sum(b => b.WeightKg),
            BatchCount = batches.Count,
            Batches = batches,
        };

    /// <summary>「支 · kg」文本（任一 &gt;0 才出；无数据返 null）</summary>
    private static string? QtyWeightText(int qty, decimal weight)
    {
        var parts = new List<string>(2);
        if (qty > 0) parts.Add($"{FormatQty(qty)} 支");
        if (weight > 0m) parts.Add($"{FormatKg(weight)} kg");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    // ===================== 完结工单「生产投料产出」（仅三类生产批次） =====================

    /// <summary>「批次开卡投料」分桶：全部生产批次 InputWeight 合计（不限类型）</summary>
    private sealed class BatchOpenInputBucket
    {
        public decimal Total { get; set; }
        public decimal Rough { get; set; }
        public decimal SemiFinished { get; set; }
        public decimal InProcess { get; set; }
        public decimal Inventory { get; set; }
        public decimal OutsourcedPurchased { get; set; }
        public decimal Subcontract { get; set; }
        public decimal Other { get; set; }
    }

    /// <summary>
    /// 「批次开卡投料」（所有工单，不等完结）：按工单汇总全部生产批次的 InputWeight（null 计 0），
    /// 分 7 类：荒产 RoughTube / 半产 SemiFinished / 改产 InProcess / 库检 Inventory /
    /// 购检 OutsourcedPurchased / 委检 Subcontract / 其它（对外加工 + 空/未知类型）。
    /// </summary>
    private async Task<Dictionary<string, BatchOpenInputBucket>> BuildBatchOpenInputByWorkOrderAsync(List<string> workOrderNos)
    {
        var result = new Dictionary<string, BatchOpenInputBucket>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count == 0)
            return result;

        var rows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.WorkOrderNo != null && workOrderNos.Contains(b.WorkOrderNo))
            .Select(b => new { b.WorkOrderNo, b.ProductionType, b.InputWeight })
            .ToListAsync();

        foreach (var group in rows.GroupBy(r => r.WorkOrderNo!, StringComparer.OrdinalIgnoreCase))
        {
            var bucket = new BatchOpenInputBucket();
            foreach (var r in group)
            {
                var weight = r.InputWeight ?? 0m;
                bucket.Total += weight;
                switch (r.ProductionType)
                {
                    case ProductionTypeKeys.RoughTube: bucket.Rough += weight; break;
                    case ProductionTypeKeys.SemiFinished: bucket.SemiFinished += weight; break;
                    case ProductionTypeKeys.InProcess: bucket.InProcess += weight; break;
                    case ProductionTypeKeys.Inventory: bucket.Inventory += weight; break;
                    case ProductionTypeKeys.OutsourcedPurchased: bucket.OutsourcedPurchased += weight; break;
                    case ProductionTypeKeys.Subcontract: bucket.Subcontract += weight; break;
                    default: bucket.Other += weight; break;
                }
            }
            result[group.Key] = bucket;
        }
        return result;
    }

    private readonly record struct ProductionInputBucket(
        decimal Total, decimal RoughTube, decimal SemiFinished, decimal InProcess);

    /// <summary>
    /// 完结工单「投料量」：仅统计「荒管生产 / 半成品生产 / 库料改制」三类生产批次的
    /// 批次侧领料重 InputWeight（null 与其它生产类型一律排除；不扣除源批来自成品区/余料库部分）。
    /// </summary>
    private async Task<Dictionary<string, ProductionInputBucket>> BuildInputByWorkOrderAsync(List<string> workOrderNos)
    {
        var result = new Dictionary<string, ProductionInputBucket>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count == 0)
            return result;

        var rows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.WorkOrderNo != null
                && workOrderNos.Contains(b.WorkOrderNo)
                && (b.ProductionType == ProductionTypeKeys.RoughTube
                    || b.ProductionType == ProductionTypeKeys.SemiFinished
                    || b.ProductionType == ProductionTypeKeys.InProcess))
            .Select(b => new { b.WorkOrderNo, b.ProductionType, b.InputWeight })
            .ToListAsync();

        foreach (var group in rows.GroupBy(r => r.WorkOrderNo!, StringComparer.OrdinalIgnoreCase))
        {
            decimal rough = 0m, semi = 0m, inProcess = 0m;
            foreach (var r in group)
            {
                var weight = r.InputWeight ?? 0m;
                switch (r.ProductionType)
                {
                    case ProductionTypeKeys.RoughTube: rough += weight; break;
                    case ProductionTypeKeys.SemiFinished: semi += weight; break;
                    case ProductionTypeKeys.InProcess: inProcess += weight; break;
                }
            }
            result[group.Key] = new ProductionInputBucket(rough + semi + inProcess, rough, semi, inProcess);
        }
        return result;
    }

    private sealed class ProductionOutputBucket
    {
        public decimal FinishedOrderWeight { get; set; }
        public decimal FinishedCriticalWeight { get; set; }
        public decimal StockWeight { get; set; }
        public decimal SurplusWeight { get; set; }
        public decimal DefectRawWeight { get; set; }
        public decimal DefectSemiFinishedWeight { get; set; }
        public decimal DefectWipWeight { get; set; }
        public decimal DefectFinishedWeight { get; set; }
        public decimal ScrapRawWeight { get; set; }
        public decimal ScrapSemiFinishedWeight { get; set; }
        public decimal ScrapWipWeight { get; set; }
        public decimal ScrapFinishedWeight { get; set; }
    }

    /// <summary>
    /// 完结工单「产出」分桶（用户 2026-12 简化口径，仅三类生产批次的产出）：
    /// 归属 = 库存批主批号（或附加批号集合）命中三类生产批次 → 整包归所命中批次工单，均不命中则排除；
    /// 成品（订单成品区 FG 合格成品：OrderMatch=Order → 订，否则 → 临）/
    /// 备料（备料成品区 FG_STOCK 合格成品）/ 余料（余料库 WIP 合格）/
    /// 次品与报废（RAW→荒、SEMI→半、WIP→余、其余成品库 FG/FG_STOCK/DEFECT→成，× Defect/Scrap）。
    /// </summary>
    private async Task<Dictionary<string, ProductionOutputBucket>> BuildProductionOutputByWorkOrderAsync(List<string> workOrderNos)
    {
        var result = new Dictionary<string, ProductionOutputBucket>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count == 0)
            return result;

        // 三类生产批次 批号 → 工单 映射（产出归属锚点）
        var inputBatches = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.WorkOrderNo != null
                && workOrderNos.Contains(b.WorkOrderNo)
                && (b.ProductionType == ProductionTypeKeys.RoughTube
                    || b.ProductionType == ProductionTypeKeys.SemiFinished
                    || b.ProductionType == ProductionTypeKeys.InProcess)
                && b.ProductionBatchNo != null)
            .Select(b => new { b.ProductionBatchNo, b.WorkOrderNo })
            .ToListAsync();

        var ownerByBatchNo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in inputBatches)
        {
            if (!string.IsNullOrWhiteSpace(b.ProductionBatchNo))
                ownerByBatchNo.TryAdd(b.ProductionBatchNo.Trim(), b.WorkOrderNo!);
        }
        if (ownerByBatchNo.Count == 0)
            return result;

        // 工单交货状态 / 交态附录（成品 OrderMatch 推导用）
        var workOrders = await _context.WorkOrders.AsNoTracking()
            .Where(w => workOrderNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.WorkOrderNo, w.DeliveryState, w.DeliveryStateAppendix })
            .ToListAsync();
        var woByNo = new Dictionary<string, (DeliveryState DeliveryState, string? Appendix)>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in workOrders)
            woByNo[w.WorkOrderNo] = (w.DeliveryState, w.DeliveryStateAppendix);

        string[] outputWarehouses =
        [
            WarehouseCodes.FinishedGoods,
            WarehouseCodes.FinishedStock,
            WarehouseCodes.Defect,
            WarehouseCodes.Raw,
            WarehouseCodes.SemiFinished,
            WarehouseCodes.WorkInProgress,
        ];

        var inventoryRows = await (from ib in _context.InventoryBatches.AsNoTracking()
                                   join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
                                   where outputWarehouses.Contains(wh.Code)
                                       && ib.QualityStatus != null
                                       && (ib.ProductionBatchNo != null || ib.AdditionalBatchEntries != null)
                                   select new
                                   {
                                       ib.Id,
                                       WhCode = wh.Code,
                                       ib.MaterialForm,
                                       ib.QualityStatus,
                                       ib.ProductionBatchNo,
                                       ib.AdditionalBatchEntries,
                                       ib.ManufacturingStatus,
                                       ib.ManufacturingStatusAppendix,
                                       ib.InitialWeight,
                                   })
                                   .ToListAsync();

        var seen = new HashSet<int>();
        foreach (var r in inventoryRows)
        {
            if (!seen.Add(r.Id))
                continue;

            var weight = r.InitialWeight;
            if (weight <= 0m)
                continue;

            var owner = ResolveProductionOutputOwner(r.ProductionBatchNo, r.AdditionalBatchEntries, ownerByBatchNo);
            if (owner == null)
                continue;

            if (!result.TryGetValue(owner, out var bucket))
            {
                bucket = new ProductionOutputBucket();
                result[owner] = bucket;
            }

            if (r.QualityStatus == QualityStatus.Qualified)
            {
                if (r.WhCode == WarehouseCodes.FinishedGoods && r.MaterialForm == MaterialForm.Finished)
                {
                    var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(r.ManufacturingStatus);
                    var match = woByNo.TryGetValue(owner, out var wo)
                        ? OrderMatchHelper.Resolve(
                            MaterialForm.Finished, owner, manufacturingStatus, r.ManufacturingStatusAppendix,
                            wo.DeliveryState, wo.Appendix)
                        : (OrderMatch?)null;
                    if (match == OrderMatch.Order)
                        bucket.FinishedOrderWeight += weight;
                    else
                        bucket.FinishedCriticalWeight += weight;
                }
                else if (r.WhCode == WarehouseCodes.FinishedStock && r.MaterialForm == MaterialForm.Finished)
                {
                    bucket.StockWeight += weight;
                }
                else if (r.WhCode == WarehouseCodes.WorkInProgress)
                {
                    bucket.SurplusWeight += weight;
                }
                continue;
            }

            if (r.QualityStatus is QualityStatus.Defect or QualityStatus.Scrap)
            {
                var isDefect = r.QualityStatus == QualityStatus.Defect;
                switch (r.WhCode)
                {
                    case WarehouseCodes.Raw:
                        if (isDefect) bucket.DefectRawWeight += weight; else bucket.ScrapRawWeight += weight;
                        break;
                    case WarehouseCodes.SemiFinished:
                        if (isDefect) bucket.DefectSemiFinishedWeight += weight; else bucket.ScrapSemiFinishedWeight += weight;
                        break;
                    case WarehouseCodes.WorkInProgress:
                        if (isDefect) bucket.DefectWipWeight += weight; else bucket.ScrapWipWeight += weight;
                        break;
                    default:
                        if (isDefect) bucket.DefectFinishedWeight += weight; else bucket.ScrapFinishedWeight += weight;
                        break;
                }
            }
        }

        return result;
    }

    /// <summary>产出归属（简单版）：主批号命中优先 → 附加批号逐个命中取首个；均不命中返 null。</summary>
    private static string? ResolveProductionOutputOwner(
        string? mainBatchNo,
        string? additionalBatchEntries,
        IReadOnlyDictionary<string, string> ownerByBatchNo)
    {
        if (!string.IsNullOrWhiteSpace(mainBatchNo)
            && ownerByBatchNo.TryGetValue(mainBatchNo.Trim(), out var mainOwner))
            return mainOwner;

        foreach (var entry in BatchEntryHelper.Parse(additionalBatchEntries))
        {
            if (string.IsNullOrWhiteSpace(entry.ProductionBatchNo))
                continue;
            if (ownerByBatchNo.TryGetValue(entry.ProductionBatchNo.Trim(), out var addOwner))
                return addOwner;
        }
        return null;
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
    /// 产检执行分支：头部工单快照指标**有数据才出**（0 / "-" / 空整项不显示）；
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

        // 生产模式归一键：批次 CurrentGroupName 存量存配置显示名（如「LG60」「拉机」）与英文 Key 混存，
        // 须归一为稳定 ProcessKey 才能对上配置 DisplayOrder（直比显示名会退化成字符串序，LG30 排到 LG60 前）。
        var displayToKey = processes
            .Where(p => !string.IsNullOrEmpty(p.ProcessKey) && !string.IsNullOrEmpty(p.ProcessName))
            .GroupBy(p => p.ProcessName.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ProcessKey, StringComparer.OrdinalIgnoreCase);
        string NormalizeGroupKey(string raw)
        {
            var t = raw.Trim();
            if (nameMap.TryGetValue(t, out var byKeyDef)) return byKeyDef.ProcessKey;
            if (displayToKey.TryGetValue(t, out var key)) return key;
            return ProcessKeys.ToKey(t) ?? raw;
        }

        // 头部指标：无数据（0 / "-" / 空）的整项不显示（2026-12 用户拍板；「生产关注」已按用户要求删除）
        var header = new List<ProgressHeaderItemDto>();
        if (rep.TotalBatchCount > 0)
            header.Add(new ProgressHeaderItemDto { Label = "投料总批", Value = $"{rep.TotalBatchCount} 批" });
        if (rep.InputWeight > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "投料总重", Value = $"{FormatKg(rep.InputWeight)} kg" });
        if (rep.ValidOutputQty > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "产检成支", Value = $"{FormatQty(rep.ValidOutputQty)} 支" });
        if (rep.ValidOutputWeight > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "产检成重", Value = $"{FormatKg(rep.ValidOutputWeight)} kg" });
        if (rep.ConvertedFinishedDefectQty is > 0m)
            header.Add(new ProgressHeaderItemDto
            {
                Label = "现次成支",
                Value = $"{FormatQty(rep.ConvertedFinishedDefectQty.Value)} 支",
                Highlight = true,
            });
        if (rep.ConvertedFinishedDefectWeight is > 0m)
            header.Add(new ProgressHeaderItemDto
            {
                Label = "现次成重",
                Value = $"{FormatKg(rep.ConvertedFinishedDefectWeight.Value)} kg",
                Highlight = true,
            });

        if (activeBatches is not { Count: > 0 })
            return new ProgressBranchDto { Key = "ProductionInspection", Title = "产检执行", Header = header };

        // 已投产批次按归一后的生产模式 Key 归组（显示名/Key 混存的同模式合并为一折）
        var byKey = activeBatches
            .Where(b => !string.IsNullOrEmpty(b.GroupKey))
            .GroupBy(b => NormalizeGroupKey(b.GroupKey!), StringComparer.OrdinalIgnoreCase)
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

    /// <summary>是否为「成检」生产模式（Key 判定，兼容配置显示名）</summary>
    private static bool IsFinalInspectionKey(string? key)
        => ProcessKeys.IsMode(key, ProcessKeys.AdditionalFinalInspection);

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

    // ===================== 委外制成品（仅未完结工单；读模型快照 G19 生产侧 / G20 检验侧） =====================

    /// <summary>
    /// 委外制成品分支（用户 2026-12 拍板）：按侧取 <see cref="WorkOrderExecutionSummary"/> 快照
    /// （G19 SubProd*=生产侧、G20 SubInsp*=检验侧，聚合口径见 WorkOrderExecutionService）。
    /// 头部 = 回收状态 / 制成比 / 委外起始 / 要求回收 / 回收截止；
    /// 叶 = 发出原料 / 目标成品 / 已回收（均「支 · kg」对照）。
    /// 该侧无委外单（快照字段全空）→ null，前端不出块。
    /// </summary>
    private static ProgressBranchDto? BuildSubcontractBranch(WorkOrderExecutionSummary rep, bool isProductionSide)
    {
        var rawQty = isProductionSide ? rep.SubProdRawQty : rep.SubInspRawQty;
        var rawWeight = isProductionSide ? rep.SubProdRawWeight : rep.SubInspRawWeight;
        var targetQty = isProductionSide ? rep.SubProdTargetQty : rep.SubInspTargetQty;
        var targetWeight = isProductionSide ? rep.SubProdTargetWeight : rep.SubInspTargetWeight;
        var recoveredQty = isProductionSide ? rep.SubProdRecoveredQty : rep.SubInspRecoveredQty;
        var recoveredWeight = isProductionSide ? rep.SubProdRecoveredWeight : rep.SubInspRecoveredWeight;
        var status = isProductionSide ? rep.SubProdRecoveryStatus : rep.SubInspRecoveryStatus;
        var madeRatio = isProductionSide ? rep.SubProdMadeRatio : rep.SubInspMadeRatio;
        var startDate = isProductionSide ? rep.SubProdStartDate : rep.SubInspStartDate;
        var requireRecoveryDate = isProductionSide ? rep.SubProdRequireRecoveryDate : rep.SubInspRequireRecoveryDate;
        var recoveryDeadline = isProductionSide ? rep.SubProdRecoveryDeadline : rep.SubInspRecoveryDeadline;

        // 该侧无委外单：Aggregate 根本不写该组，字段全 null
        if (!status.HasValue
            && !(rawQty is > 0) && !(rawWeight is > 0m)
            && !(targetQty is > 0) && !(targetWeight is > 0m))
            return null;

        var header = new List<ProgressHeaderItemDto>();
        if (status.HasValue)
            header.Add(new ProgressHeaderItemDto { Label = "回收状态", Value = EnumHelper.GetDisplayName(status.Value) });
        if (madeRatio is > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "制成比", Value = FormatRate(madeRatio.Value) });
        if (startDate.HasValue)
            header.Add(new ProgressHeaderItemDto { Label = "委外起始", Value = startDate.Value.ToString("yyyy-MM-dd") });
        if (requireRecoveryDate.HasValue)
            header.Add(new ProgressHeaderItemDto { Label = "要求回收", Value = requireRecoveryDate.Value.ToString("yyyy-MM-dd") });
        if (recoveryDeadline.HasValue)
            header.Add(new ProgressHeaderItemDto { Label = "回收截止", Value = recoveryDeadline.Value.ToString("yyyy-MM-dd") });

        var leaves = new List<ProgressLeafDto>();
        AddQtyWeightLeaf(leaves, "Raw", "发出原料", rawQty, rawWeight);
        AddQtyWeightLeaf(leaves, "Target", "目标成品", targetQty, targetWeight);
        AddQtyWeightLeaf(leaves, "Recovered", "已回收", recoveredQty, recoveredWeight);

        var key = isProductionSide ? "SubcontractProduction" : "SubcontractInspection";
        return new ProgressBranchDto
        {
            Key = key,
            Title = isProductionSide ? "委外制成品（生产侧）" : "委外制成品（检验侧）",
            Header = header,
            Leaves = leaves,
        };
    }

    /// <summary>「支数 · 重量」叶：任一 &gt; 0 才入列（文本走 ValueText，前端替代重量渲染）</summary>
    private static void AddQtyWeightLeaf(
        List<ProgressLeafDto> leaves, string key, string text, int? qty, decimal? weight)
    {
        var parts = new List<string>(2);
        if (qty is > 0) parts.Add($"{FormatQty(qty.Value)} 支");
        if (weight is > 0m) parts.Add($"{FormatKg(weight.Value)} kg");
        if (parts.Count == 0)
            return;
        leaves.Add(new ProgressLeafDto { Key = key, Text = text, ValueText = string.Join(" · ", parts) });
    }

    // ===================== 原料锁定（快照：13 字段「投料执行实况」拆 3 子组 + 原锁类型） =====================
    /// <summary>
    /// 原料锁定分支（2026-12 改版，全部工单恒出）：
    /// 分支头部内联摘要 = 原锁类型（仅档2且备注为四类之一）
    ///   + 估算用料状态（恒出，枚举显示名）+ 估算投料总比（&gt;0 才出）；
    /// 叶子三组折叠：已投（已投料总量 / 已投料流转比 / 计划料批次投料 / 非计划料批次投料 / 委外已发原料 / 免检转入）/
    /// 待投（待投料总量 / 待投料流转比 / 计划料未购量 / 计划料已购未至 / 计划料已至在库 / 计划料已出库未开卡 / 非计划料）/
    /// 计划料被挪用（未开卡 / 已开卡，本工单计划内的到料被其它工单领走，既非已投也非待投）。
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

        // 头部 · 估算用料状态（恒出）+ 估算投料总比（>0 才出）
        // ⚠️ 2026-12：名称统一为「估算投料总比 / 估算用料状态」，避免与「计划用料成品比」
        //   （PlanRateCalculator，成品侧可交付÷需求）同词不同义。
        header.Add(new ProgressHeaderItemDto
        {
            Label = "估算用料状态",
            Value = EnumHelper.GetDisplayName((MaterialPlanStatus)rep.EstimatedInputStatus),
        });
        var estRatio = MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(rep);
        if (estRatio > 0m)
            header.Add(new ProgressHeaderItemDto { Label = "估算投料总比", Value = FormatRate(estRatio) });

        // 重量口径跨行求和（正常每工单一行，求和以防多行静默漏算）
        decimal WeightSum(Func<WorkOrderExecutionSummary, decimal> f) => items.Sum(f);

        // 已投
        var totalInput = WeightSum(MaterialPlanExecutionExpressions.TotalInputWeightFunc);
        if (totalInput > 0m)
            leaves.Add(new ProgressLeafDto { Key = "InputTotal", GroupKey = "Input", GroupName = "已投", Text = "已投料总量", WeightKg = totalInput });
        var inputFlow = MaterialPlanExecutionExpressions.InputFlowRatioFunc(rep);
        if (inputFlow > 0m)
            leaves.Add(new ProgressLeafDto { Key = "InputFlowRatio", GroupKey = "Input", GroupName = "已投", Text = "已投料流转比", ValueText = FormatRate(inputFlow) });
        // 明细四档（用户 2026-12 拍板）：计划料批次 → 非计划料批次 → 委外已发原料 → 免检转入
        var planInput = WeightSum(MaterialPlanExecutionExpressions.PlanMaterialInputWeightFunc);
        if (planInput > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanMaterialInput", GroupKey = "Input", GroupName = "已投", Text = "计划料批次投料", WeightKg = planInput });
        var unplannedUsed = WeightSum(MaterialPlanExecutionExpressions.UnplannedUsedWeightFunc);
        if (unplannedUsed > 0m)
            leaves.Add(new ProgressLeafDto { Key = "UnplannedUsed", GroupKey = "Input", GroupName = "已投", Text = "非计划料批次投料", WeightKg = unplannedUsed });
        var subMfgRaw = WeightSum(x => x.PiercingSubMfgRawWeight + x.SemiSubMfgRawWeight + x.FinishSubMfgRawWeight);
        if (subMfgRaw > 0m)
            leaves.Add(new ProgressLeafDto { Key = "SubMfgRawInput", GroupKey = "Input", GroupName = "已投", Text = "委外已发原料", WeightKg = subMfgRaw });
        var exemptTransfer = WeightSum(x => x.OrderExemptTransferWeight);
        if (exemptTransfer > 0m)
            leaves.Add(new ProgressLeafDto { Key = "ExemptTransferInput", GroupKey = "Input", GroupName = "已投", Text = "免检转入", WeightKg = exemptTransfer });

        // 待投
        var pendingTotal = WeightSum(MaterialPlanExecutionExpressions.PendingInputTotalWeightFunc);
        if (pendingTotal > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PendingTotal", GroupKey = "Pending", GroupName = "待投", Text = "待投料总量", WeightKg = pendingTotal });
        var pendingFlow = MaterialPlanExecutionExpressions.PendingFlowRatioFunc(rep);
        if (pendingFlow > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PendingFlowRatio", GroupKey = "Pending", GroupName = "待投", Text = "待投料流转比", ValueText = FormatRate(pendingFlow) });
        // 明细按物料流转阶段：未购 → 已购未至 → 已至在库 → 已出库未开卡 → 非计划料
        var planUnpurchased = WeightSum(MaterialPlanExecutionExpressions.PlanUnpurchasedWeightFunc);
        if (planUnpurchased > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanUnpurchased", GroupKey = "Pending", GroupName = "待投", Text = "计划料未购量", WeightKg = planUnpurchased });
        var orderedPending = WeightSum(MaterialPlanExecutionExpressions.OrderedPendingWeightFunc);
        if (orderedPending > 0m)
            leaves.Add(new ProgressLeafDto { Key = "OrderedPending", GroupKey = "Pending", GroupName = "待投", Text = "计划料已购未至", WeightKg = orderedPending });
        var arrivedInStock = WeightSum(MaterialPlanExecutionExpressions.ArrivedPendingOutWeightFunc);
        if (arrivedInStock > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanArrivedInStock", GroupKey = "Pending", GroupName = "待投", Text = "计划料已至在库", WeightKg = arrivedInStock });
        var issuedUnopened = WeightSum(MaterialPlanExecutionExpressions.OutSelfUnopenedTotalWeightFunc);
        if (issuedUnopened > 0m)
            leaves.Add(new ProgressLeafDto { Key = "PlanIssuedUnopened", GroupKey = "Pending", GroupName = "待投", Text = "计划料已出库未开卡", WeightKg = issuedUnopened });
        var unplannedPending = WeightSum(MaterialPlanExecutionExpressions.UnplannedPendingWeightFunc);
        if (unplannedPending > 0m)
            leaves.Add(new ProgressLeafDto { Key = "UnplannedPending", GroupKey = "Pending", GroupName = "待投", Text = "非计划料", WeightKg = unplannedPending });

        // 计划料被挪用（本工单计划内的到料被其它工单领走，既非本工单已投也非待投）
        var divertedUnopened = WeightSum(MaterialPlanExecutionExpressions.OutOtherUnopenedTotalWeightFunc);
        if (divertedUnopened > 0m)
            leaves.Add(new ProgressLeafDto { Key = "DivertedUnopened", GroupKey = "Diverted", GroupName = "计划料被挪用", Text = "未开卡", WeightKg = divertedUnopened });
        var divertedOpened = WeightSum(MaterialPlanExecutionExpressions.OutOtherUsedTotalWeightFunc);
        if (divertedOpened > 0m)
            leaves.Add(new ProgressLeafDto { Key = "DivertedOpened", GroupKey = "Diverted", GroupName = "计划料被挪用", Text = "已开卡", WeightKg = divertedOpened });

        return new ProgressBranchDto { Key = "RawMaterialLock", Title = "原料锁定", Header = header, Leaves = leaves };
    }

    /// <summary>比率 → 百分比一位小数（如 120.5 → "120.5%"，四舍五入 AwayFromZero）</summary>
    private static string FormatRate(decimal ratio)
        => Math.Round(ratio, 1, MidpointRounding.AwayFromZero).ToString("0.0") + "%";

    // ===================== 项次规格信息（实时 join OrderItem） =====================
    /// <summary>实时取该订单被工单引用的 OrderItem：工单→(标准牌号,产品标准)、工单→交态附录 + 整单去重项次数</summary>
    private async Task<OrderItemSpecInfo> BuildOrderItemInfoAsync(string salesOrderNo)
    {
        var salesOrder = await _context.SalesOrders.AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);

        if (salesOrder == null)
            return new OrderItemSpecInfo(new Dictionary<string, WorkOrderItemInfo>(StringComparer.Ordinal), 0);

        // 收集该订单下各工单合并的项次 Sequence（逗号分隔，真库实测如 "27,29,30"）
        var woRows = await _context.WorkOrders.AsNoTracking()
            .Where(wo => wo.SalesOrderNo == salesOrderNo)
            .Select(wo => new { wo.WorkOrderNo, wo.OrderItemIds, wo.DeliveryStateAppendix, wo.WallThicknessType, wo.ItemDetails })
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

        // 工单取该工单下首个被引用项次的牌号/标准（同工单一般同一规格，取首个即代表）；
        // 交态附录不在执行快照内，随本次工单查询一并带出（实时口径）
        var byWorkOrder = new Dictionary<string, WorkOrderItemInfo>(StringComparer.Ordinal);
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
            byWorkOrder.TryAdd(wo.WorkOrderNo,
                new WorkOrderItemInfo(grade, standard, wo.DeliveryStateAppendix, wo.WallThicknessType.ToString(), wo.ItemDetails));
        }

        return new OrderItemSpecInfo(byWorkOrder, itemsBySeq.Count);
    }

    /// <summary>工单头实时信息：标准牌号 / 产品标准 / 交态附录 / 壁厚类型 / 明细（均来自 OrderItem 或 WorkOrder 实时口径）</summary>
    private sealed record WorkOrderItemInfo(
        string? StandardGrade, string? ProductStandard, string? DeliveryStateAppendix, string? WallThicknessType, string? ItemDetails)
    {
        public static readonly WorkOrderItemInfo Empty = new(null, null, null, null, null);
    }

    /// <summary>项次规格信息：工单→(牌号/标准/交态附录) 映射 + 整单去重项次数</summary>
    private sealed record OrderItemSpecInfo(
        Dictionary<string, WorkOrderItemInfo> ByWorkOrder,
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
