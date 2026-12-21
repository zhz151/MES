using System.Text;
using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Order;
using MES.Data.Entities.StandardRegister;
using MES.Services.Extensions;
using MES.Services.Materials;
using Microsoft.Extensions.Logging;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using WhEntity = MES.Data.Entities.Warehouse.Warehouse;

namespace MES.Services.DataFix;

/// <summary>
/// 数据修复服务 — 一键修复所有系统计算字段
/// </summary>
public class DataFixService : IDataFixService
{
    private readonly AppDbContext _context;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IPurchaseOrderService _purchaseOrderService;
    private readonly ISubcontractOrderService _subcontractOrderService;
    private readonly ILogger<DataFixService> _logger;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    public DataFixService(
        AppDbContext context,
        IProductionRecordService productionRecordService,
        IPurchaseOrderService purchaseOrderService,
        ISubcontractOrderService subcontractOrderService,
        ILogger<DataFixService> logger,
        IConfigParameterService configService,
        IWorkOrderExecutionService workOrderExecutionService,
        IWorkOrderListSummaryRefreshService? listSummaryService = null)
    {
        _context = context;
        _productionRecordService = productionRecordService;
        _purchaseOrderService = purchaseOrderService;
        _subcontractOrderService = subcontractOrderService;
        _logger = logger;
        _configService = configService;
        _workOrderExecutionService = workOrderExecutionService;
        _listSummaryService = listSummaryService;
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

    public async Task<DataFixReport> FixAllAsync()
    {
        var report = new DataFixReport();

        // 数据修复在单个事务中执行：任一步骤失败则全部回滚。
        // 读模型全量刷新（FixWorkOrderSummariesAsync）必须放在事务提交之后：
        // WorkOrderExecutionService.RefreshAllAsync 内部经 IServiceScopeFactory 新建作用域/连接，
        // 外层事务未提交时新连接读不到本事务写入（RCSI 下为旧数据、非 RCSI 下阻塞），
        // 且该刷新写入读模型不受外层事务原子保护 → 提交后全量刷新可覆盖事务内步骤的增量刷新。
        await using var transaction = await _context.Database.BeginTransactionAsync();

        try
        {
            report.ProcessGroupSectionNumbersFixed = await FixProcessGroupSectionNumbersAsync();
            report.SequenceNumbersFixed = await FixSequenceNumbersAsync();
            report.OutsourceStatusFixed = await FixSectionOutsourceStatusAsync();
            report.BatchTrackingFixed = await FixBatchTrackingAsync();
            await FixPurchaseOrdersAsync();
            await FixSubcontractOrdersAsync();
            report.EquipmentFixed = await FixEquipmentTrackingAsync();
            report.SalesOrderSnapshotFixed = await FixSalesOrderSnapshotsAsync();
            report.OrderItemDerivedFixed = await FixOrderItemDerivedFieldsAsync();
            report.WorkOrderDerivedFixed = await FixWorkOrderDerivedFieldsAsync();
            report.SubcontractFinishedStatusFixed = await FixSubcontractFinishedOrderStatusAsync();
            report.InventoryCutLengthMatchFixed = await FixInventoryCutLengthMatchAsync();
            report.MaterialPlanDerivedFixed = await FixMaterialPlanDerivedFieldsAsync();
            report.EntrustedInventoryFixed = await FixEntrustedInventoryDerivedFieldsAsync();

            await transaction.CommitAsync();
            _logger.LogInformation("数据修复已提交，总计 {Total} 条", report.Total);
        }
        catch
        {
            await transaction.RollbackAsync();
            _logger.LogError("全字段修复失败，已回滚");
            throw;
        }

        // 数据已提交后再全量刷新读模型
        await FixWorkOrderSummariesAsync();

        return report;
    }

    // ==================== 1. 修复组内序号 ====================

    private async Task<int> FixSequenceNumbersAsync()
    {
        var processGroups = await _context.Set<ProcessGroup>()
            .Include(pg => pg.ProductionBatch)
            .ToListAsync();

        var pgLookup = new Dictionary<string, ProcessGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var pg in processGroups)
        {
            var key = $"{pg.ProductionBatch.ProductionBatchNo}|{pg.ProcessName}|{pg.ManufacturingSpec ?? ""}";
            if (!pgLookup.ContainsKey(key))
                pgLookup[key] = pg;
        }

        int totalFixed = 0;

        // ProductionRecord
        var records = await _context.Set<ProductionRecord>()
            .Include(r => r.ProductionBatch)
            .ToListAsync();
        foreach (var rec in records)
        {
            // 孤儿记录（批次外键指向已删/不存在的批次，导入禁 FK 约束时可能产生）跳过，避免 NRE
            if (rec.ProductionBatch == null) continue;

            var key = $"{rec.ProductionBatch.ProductionBatchNo}|{rec.ProcessName}|{rec.ManufacturingSpec ?? ""}";
            if (pgLookup.TryGetValue(key, out var pg))
            {
                bool changed = false;

                // 修正 SequenceNumber（检验项存量名先归一，如 VisualInspection → Inspection）
                var newSeq = pg.GetSectionSequence(InspectionItemDefs.ToSectionKey(rec.SectionName));
                if (newSeq.HasValue && rec.SequenceNumber != newSeq.Value)
                {
                    rec.SequenceNumber = newSeq.Value;
                    changed = true;
                }

                // 修正 ProcessGroupId（旧版导入可能指向了错误的生产模式）
                if (rec.ProcessGroupId != pg.Id)
                {
                    rec.ProcessGroupId = pg.Id;
                    changed = true;
                }

                if (changed) totalFixed++;
            }
        }

        // 检验记录（2026-10-18 起并入 QualityInspectionRecord，按 SectionName 识别）；
        // 序号修复须覆盖过程 + 成品全部记录
        var inspections = await _context.QualityInspectionRecords
            .Include(r => r.ProductionBatch)
            .ToListAsync();
        foreach (var insp in inspections)
        {
            // 孤儿记录跳过，避免 NRE
            if (insp.ProductionBatch == null) continue;

            var key = $"{insp.ProductionBatch.ProductionBatchNo}|{insp.ProcessName}|{insp.ManufacturingSpec ?? ""}";
            if (pgLookup.TryGetValue(key, out var pg))
            {
                bool changed = false;

                var newSeq = pg.GetSectionSequence(InspectionItemDefs.ToSectionKey(insp.SectionName));
                if (newSeq.HasValue && insp.SequenceNumber != newSeq.Value)
                {
                    insp.SequenceNumber = newSeq.Value;
                    changed = true;
                }

                if (insp.ProcessGroupId != pg.Id)
                {
                    insp.ProcessGroupId = pg.Id;
                    changed = true;
                }

                if (changed) totalFixed++;
            }
        }

        // SectionOutsource
        var outsources = await _context.Set<SectionOutsource>()
            .Include(r => r.ProductionBatch)
            .ToListAsync();
        foreach (var os in outsources)
        {
            // 孤儿记录跳过，避免 NRE
            if (os.ProductionBatch == null) continue;

            var key = $"{os.ProductionBatch.ProductionBatchNo}|{os.ProcessName}|{os.ManufacturingSpec ?? ""}";
            if (pgLookup.TryGetValue(key, out var pg))
            {
                bool changed = false;

                var newSeq = pg.GetSectionSequence(InspectionItemDefs.ToSectionKey(os.SectionName));
                if (newSeq.HasValue && os.SequenceNumber != newSeq.Value)
                {
                    os.SequenceNumber = newSeq.Value;
                    changed = true;
                }

                if (os.ProcessGroupId != pg.Id)
                {
                    os.ProcessGroupId = pg.Id;
                    changed = true;
                }

                // 截止加工位置（多工段）：按「批次+截止生产模式+规格」定位并对齐 End 三字段
                var endProcessName = string.IsNullOrEmpty(os.EndProcessName) ? os.ProcessName : os.EndProcessName;
                var endSectionName = string.IsNullOrEmpty(os.EndSectionName) ? os.SectionName : os.EndSectionName;
                var endKey = $"{os.ProductionBatch.ProductionBatchNo}|{endProcessName}|{os.ManufacturingSpec ?? ""}";
                if (pgLookup.TryGetValue(endKey, out var endPg))
                {
                    var endSeq = endPg.GetSectionSequence(InspectionItemDefs.ToSectionKey(endSectionName));
                    if (endSeq.HasValue && os.EndSequenceNumber != endSeq.Value)
                    {
                        os.EndSequenceNumber = endSeq.Value;
                        changed = true;
                    }

                    if (os.EndProcessGroupId != endPg.Id)
                    {
                        os.EndProcessGroupId = endPg.Id;
                        changed = true;
                    }
                }

                if (changed) totalFixed++;
            }
        }

        // 去油/酸洗行（2026-10-18 已并入 ProductionRecord）：按 ProcessGroupId 直接定位生产模式对齐序号
        // （语义A：序号=工段步骤号）。上方 ProductionRecord 循环已按「批次+生产模式+规格」修过一遍，
        // 此处补「批次导航缺失但 ProcessGroupId 有效」的行。
        var picklingPgMap = processGroups.ToDictionary(pg => pg.Id);
        foreach (var pr in records.Where(r => r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle))
        {
            if (pr.ProcessGroupId > 0 && picklingPgMap.TryGetValue(pr.ProcessGroupId, out var pg))
            {
                var newSeq = pg.GetSectionSequence(pr.SectionName);
                if (newSeq.HasValue && pr.SequenceNumber != newSeq.Value)
                {
                    pr.SequenceNumber = newSeq.Value;
                    totalFixed++;
                }
            }
        }

        await _context.SaveChangesAsync();
        _logger.LogInformation("组内序号修复完成: {Count} 条", totalFixed);
        return totalFixed;
    }

    // ==================== 1.5 生产模式工段步骤号连续化 ====================

    /// <summary>
    /// 将每个生产模式（ProcessGroup 行）的全部非空工段步骤号重排为 1..N 连续（仅补缺号/去重号，不改变相对执行顺序）。
    /// 2026-10-18 起工段步骤号按生产模式各自从 1 开始（不再跨生产模式连续），故按行逐个重排。
    /// 记录序号 = 该行的工段步骤号（语义A），工段步骤号缺号不连续会直接导致 FlowJudgment 规则2 误报疑问，故先连续化。
    /// </summary>
    private async Task<int> FixProcessGroupSectionNumbersAsync()
    {
        var processGroups = await _context.Set<ProcessGroup>().ToListAsync();

        // 工段定义顺序（同序号冲突时的确定性排序键）
        var sectionOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < SectionKeys.All.Length; i++)
            sectionOrder[SectionKeys.All[i]] = i;

        int totalFixed = 0;

        foreach (var pg in processGroups)
        {
            var sections = pg.GetNonEmptySections();
            if (sections.Count == 0) continue;

            // 按当前步骤号升序稳定排序（保持相对执行顺序），再按工段定义顺序保证确定性
            var ordered = sections
                .OrderBy(s => s.SequenceNumber)
                .ThenBy(s => sectionOrder.GetValueOrDefault(SectionKeys.ToKey(s.SectionName) ?? "", int.MaxValue))
                .ToList();

            // 重新编号 1..N 连续（组内）
            for (int i = 0; i < ordered.Count; i++)
            {
                var (sectionName, currentSeq) = ordered[i];
                var newSeq = i + 1;
                if (currentSeq != newSeq)
                {
                    pg.SetSectionNumber(sectionName, newSeq);
                    totalFixed++;
                }
            }
        }

        if (totalFixed > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("生产模式工段步骤号连续化完成: {Count} 处", totalFixed);
        return totalFixed;
    }

    // ==================== 2. 修复工段委外状态 ====================

    private async Task<int> FixSectionOutsourceStatusAsync()
    {
        // 用 SQL 聚合查询替代逐条加载
        var recoveryStats = await _context.Set<OutsourceRecovery>()
            .GroupBy(or => or.SectionOutsourceId)
            .Select(g => new
            {
                SectionOutsourceId = g.Key,
                TotalRecoveredWeight = g.Sum(or => (or.RecoveryWeight ?? 0) + (or.UnprocessedWeight ?? 0))
            })
            .ToListAsync();

        var recoveryLookup = recoveryStats.ToDictionary(x => x.SectionOutsourceId, x => x.TotalRecoveredWeight);

        // 完成判定分两档：单工段 OutsourceRecoveryRatio（97%），多工段 MultiSectionRecoveryRatio（90%）
        var singleRatio = await GetConfigAsync("SubcontractThreshold", "OutsourceRecoveryRatio", 0.97m);
        var multiRatio = await GetConfigAsync("SubcontractThreshold", "MultiSectionRecoveryRatio", 0.90m);
        var allOutsources = await _context.Set<SectionOutsource>().ToListAsync();
        int fixedCount = 0;

        foreach (var os in allOutsources)
        {
            var totalRecovered = recoveryLookup.GetValueOrDefault(os.Id, 0m);
            var endSectionName = string.IsNullOrEmpty(os.EndSectionName) ? os.SectionName : os.EndSectionName;
            // 与 SectionOutsourceService.IsMultiSection 同口径：工段名经 SectionKeys.ToKey 归一后再比较
            var isMulti = os.ProcessGroupId != os.EndProcessGroupId
                || !string.Equals(SectionKeys.ToKey(os.SectionName), SectionKeys.ToKey(endSectionName), StringComparison.OrdinalIgnoreCase);
            var ratio = isMulti ? multiRatio : singleRatio;
            var isCompleted = os.SendWeight.HasValue && os.SendWeight.Value > 0
                              && totalRecovered >= os.SendWeight.Value * ratio;
            // 与回收状态机同口径：达阈值→已回收；有回收未达阈值→部分回收（含厂内委外）；无回收→厂内委外(Virtual)/待回收
            var correctStatus = isCompleted
                ? SectionOutsourceStatus.Recovered
                : (totalRecovered > 0
                    ? SectionOutsourceStatus.PartialRecovery
                    : (os.IsInternal ? SectionOutsourceStatus.Virtual : SectionOutsourceStatus.PendingRecovery));

            if (os.Status != correctStatus)
            {
                os.Status = correctStatus;
                fixedCount++;
            }
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("工段委外状态修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 3. 修复批次跟踪字段 ====================

    private async Task<int> FixBatchTrackingAsync()
    {
        var allBatchIds = await _context.Set<ProductionBatch>()
            .Select(b => b.Id)
            .ToListAsync();

        if (allBatchIds.Count == 0) return 0;

        // 全部批次参与跟踪字段刷新（包含已完成/强制完成，确保全工量等字段被计算）
        await _productionRecordService.BatchUpdateBatchTrackingAsync(allBatchIds);

        // 有效投料恒等于领料量（与 BatchService 保存口径一致：CurrentValidQty = InputQuantity，
        // CurrentValidWeight = (int?)InputWeight）。BatchUpdateBatchTrackingAsync 不写这两列，此处补齐。
        var batches = await _context.Set<ProductionBatch>().ToListAsync();
        int validFixed = 0;
        foreach (var batch in batches)
        {
            bool changed = false;
            if (batch.CurrentValidQty != batch.InputQuantity)
            {
                batch.CurrentValidQty = batch.InputQuantity;
                changed = true;
            }

            var inputWeightInt = (int?)batch.InputWeight;
            if (batch.CurrentValidWeight != inputWeightInt)
            {
                batch.CurrentValidWeight = inputWeightInt;
                changed = true;
            }

            if (changed) validFixed++;
        }

        if (validFixed > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("批次跟踪字段修复完成: {Count} 个批次（有效投料同步 {ValidCount} 个）", allBatchIds.Count, validFixed);
        return allBatchIds.Count;
    }

    // ==================== 4. 修复采购订单 ====================

    private async Task FixPurchaseOrdersAsync()
    {
        await _purchaseOrderService.SyncAllAsync();
        _logger.LogInformation("采购订单同步完成");
    }

    // ==================== 5. 修复委外订单 ====================

    private async Task FixSubcontractOrdersAsync()
    {
        await _subcontractOrderService.SyncAllAsync();
        _logger.LogInformation("委外订单同步完成");
    }

    // ==================== 6. 修复设备日期字段 ====================

    private async Task<int> FixEquipmentTrackingAsync()
    {
        var equipments = await _context.Set<MES.Data.Entities.Equipment.Equipment>().ToListAsync();

        // 一次查询所有点检记录的最大日期（按设备分组）
        var maxInsDates = await _context.Set<InspectionRecord>()
            .Where(ir => ir.ActualDate != null)
            .GroupBy(ir => ir.EquipmentId)
            .Select(g => new { EquipmentId = g.Key, MaxDate = g.Max(ir => (DateTime?)ir.ActualDate) })
            .ToDictionaryAsync(x => x.EquipmentId, x => x.MaxDate);

        // 一次查询所有保养记录的最大日期（按设备分组）
        var maxMaintDates = await _context.Set<MaintenanceOrder>()
            .Where(mo => mo.ActualDate != null)
            .GroupBy(mo => mo.EquipmentId)
            .Select(g => new { EquipmentId = g.Key, MaxDate = g.Max(mo => (DateTime?)mo.ActualDate) })
            .ToDictionaryAsync(x => x.EquipmentId, x => x.MaxDate);

        // 一次查询所有维修记录的最大日期（按设备分组）
        var maxRepairDates = await _context.Set<RepairOrder>()
            .Where(ro => ro.RepairEndTime != null)
            .GroupBy(ro => ro.EquipmentId)
            .Select(g => new { EquipmentId = g.Key, MaxDate = g.Max(ro => (DateTime?)ro.RepairEndTime) })
            .ToDictionaryAsync(x => x.EquipmentId, x => x.MaxDate);

        // 未完工维修单（用于重算运行状态，与 EquipmentStatusCalculator 同口径：维修中优先于待维修）
        var openRepairs = await _context.Set<RepairOrder>()
            .Where(ro => ro.RepairEndTime == null)
            .Select(ro => new { ro.EquipmentId, ro.RepairStartTime })
            .ToListAsync();
        var openRepairLookup = openRepairs
            .GroupBy(x => x.EquipmentId)
            .ToDictionary(g => g.Key, g => g.Any(x => x.RepairStartTime != null));

        int fixedCount = 0;
        foreach (var eq in equipments)
        {
            bool changed = false;

            // 三列在库内均为 date 类型（只存日期），写入前统一截断到日零点：
            // 否则来源时间含时分秒（如 RepairEndTime）会与库内回读值恒不相等，导致每次修复都重复命中（非幂等）
            var maxInspectionDate = maxInsDates.GetValueOrDefault(eq.Id)?.Date;
            if (maxInspectionDate != eq.LastInspectionDate)
            {
                eq.LastInspectionDate = maxInspectionDate;
                changed = true;
            }

            var maxMaintDate = maxMaintDates.GetValueOrDefault(eq.Id)?.Date;
            if (maxMaintDate != eq.LastMaintDate)
            {
                eq.LastMaintDate = maxMaintDate;
                changed = true;
            }

            var maxRepairDate = maxRepairDates.GetValueOrDefault(eq.Id)?.Date;
            if (maxRepairDate != eq.LastRepairDate)
            {
                eq.LastRepairDate = maxRepairDate;
                changed = true;
            }

            // 运行状态（isSystem 列）：无未完工维修单 → Normal；有且已开工 → InProgress；仅待修 → Pending
            var hasOpenRepair = openRepairLookup.TryGetValue(eq.Id, out var started);
            var correctRunningStatus = !hasOpenRepair
                ? nameof(RunningStatus.Normal)
                : started
                    ? nameof(RunningStatus.InProgress)
                    : nameof(RunningStatus.Pending);
            if (eq.RunningStatus != correctRunningStatus)
            {
                eq.RunningStatus = correctRunningStatus;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("设备日期/运行状态修复完成: {Count} 台", fixedCount);
        return fixedCount;
    }

    // ==================== 7. 刷新工单汇总读模型（用料计划字段） ====================

    private async Task FixWorkOrderSummariesAsync()
    {
        _logger.LogInformation("开始刷新工单执行状况汇总");
        await _workOrderExecutionService.RefreshAllAsync();

        // exec.RefreshAllAsync 级联 OrderListSummary 但不级联用料计划总览，数据修复改动源数据后需一并兜底重建
        if (_listSummaryService != null)
        {
            try
            {
                await _listSummaryService.RefreshAllAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "用料计划总览全量刷新失败（不影响主流程）");
            }
        }
        _logger.LogInformation("工单执行状况汇总刷新完成");
    }

    // ==================== 8. 修复订单客户快照字段 ====================

    private async Task<int> FixSalesOrderSnapshotsAsync()
    {
        var salesOrders = await _context.SalesOrders
            .Where(so => string.IsNullOrEmpty(so.CustomerShortName) || string.IsNullOrEmpty(so.Salesman))
            .ToListAsync();

        int fixedCount = 0;
        foreach (var so in salesOrders)
        {
            // CustomerId FK 已移除，快照字段已独立维护，此修复脚本保留骨架以备手动处理
            bool changed = false;
            if (string.IsNullOrEmpty(so.CustomerShortName))
            {
                so.CustomerShortName = "未知客户";
                changed = true;
            }

            if (string.IsNullOrEmpty(so.Salesman))
            {
                so.Salesman = "未知";
                changed = true;
            }

            // 仅实际修改的订单才计数，避免报告虚高
            if (changed) fixedCount++;
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("订单客户快照字段修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 9. 修复订单项次系统派生字段 ====================

    /// <summary>
    /// 重算订单项次系统自动计算字段：规格、壁厚类型、工厂牌号、密度、理算重量。
    /// 口径与 OrderItemDerivationHelper / DataImportService.ApplyOrderItemDerivedFields 一致。
    /// 标准牌号未在牌号对照表登记时：工厂牌号以标准牌号兜底，密度/理算重量保持原值。
    /// </summary>
    private async Task<int> FixOrderItemDerivedFieldsAsync()
    {
        var mappings = await _context.StandardGradeMappings.AsNoTracking().ToListAsync();
        var gradeMap = new Dictionary<string, StandardGradeMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.StandardGrade))
                continue;
            gradeMap.TryAdd(mapping.StandardGrade.Trim(), mapping);
        }

        var orderItems = await _context.OrderItems.ToListAsync();
        int fixedCount = 0;

        foreach (var item in orderItems)
        {
            bool changed = false;

            var wallThicknessType = WallThicknessTypeHelper.Compute(
                item.WallThicknessNegative, item.WallThicknessPositive);
            if (item.WallThicknessType != wallThicknessType)
            {
                item.WallThicknessType = wallThicknessType;
                changed = true;
            }

            var specification = OrderItemDerivationHelper.ComputeSpecification(
                item.PipeManufacturingType, item.OuterDiameter, item.WallThickness);
            if (item.Specification != specification)
            {
                item.Specification = specification;
                changed = true;
            }

            // 工厂牌号在实体上为必填：未登记牌号对照表时以标准牌号兜底（同导入路径）
            var plantGrade = item.PlantGrade;
            if (string.IsNullOrWhiteSpace(plantGrade))
                plantGrade = item.StandardGrade ?? "";

            if (!gradeMap.TryGetValue(item.StandardGrade ?? "", out var gradeMapping))
            {
                if (plantGrade != item.PlantGrade)
                {
                    item.PlantGrade = plantGrade;
                    changed = true;
                }

                if (changed) fixedCount++;
                continue;
            }

            plantGrade = gradeMapping.PlantGrade;
            if (item.PlantGrade != plantGrade)
            {
                item.PlantGrade = plantGrade;
                changed = true;
            }

            if (item.Density != gradeMapping.Density)
            {
                item.Density = gradeMapping.Density;
                changed = true;
            }

            var meters = OrderItemDerivationHelper.ComputeMeters(
                item.LengthStatus, item.MaxLength, item.Quantity, item.Meters) ?? 0m;

            // 「圆棒」为实心料，不适用管材理算公式 → 理算重量恒 0
            var theoreticalWeight = item.PipeManufacturingType == PipeManufacturingType.RoundBar
                ? 0m
                : OrderItemDerivationHelper.ComputeTheoreticalWeight(
                    gradeMapping.Density,
                    item.OuterDiameter,
                    item.WallThickness,
                    item.OuterDiameterNegative,
                    item.OuterDiameterPositive,
                    item.WallThicknessNegative,
                    item.WallThicknessPositive,
                    meters);
            if (item.TheoreticalWeight != theoreticalWeight)
            {
                item.TheoreticalWeight = theoreticalWeight;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("订单项次系统派生字段修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 10. 修复工单系统派生字段 ====================

    /// <summary>
    /// 重算工单系统派生字段：壁厚类型、总项次数、项次明细。
    /// 口径与 WorkOrderService 建单/更新分支一致（取项次集合首项；项次数 > 1 才拼明细，
    /// 定尺族「#项次-长度mm,支数支；」、非定尺「#项次,合同重量Kg；」）。
    /// </summary>
    private async Task<int> FixWorkOrderDerivedFieldsAsync()
    {
        var salesOrders = await _context.SalesOrders.AsNoTracking()
            .Select(so => new { so.Id, so.OrderNumber })
            .ToListAsync();
        var orderIdByNo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var so in salesOrders)
        {
            if (!string.IsNullOrWhiteSpace(so.OrderNumber))
                orderIdByNo.TryAdd(so.OrderNumber, so.Id);
        }

        // 「圆棒」只登记不生产，不参与工单项次解析（同 WorkOrderService）
        var orderItems = await _context.OrderItems.AsNoTracking()
            .Where(i => i.PipeManufacturingType != PipeManufacturingType.RoundBar)
            .ToListAsync();
        var itemsByOrderId = new Dictionary<int, Dictionary<int, OrderItem>>();
        foreach (var item in orderItems)
        {
            if (!itemsByOrderId.TryGetValue(item.SalesOrderId, out var sequenceMap))
                itemsByOrderId[item.SalesOrderId] = sequenceMap = new Dictionary<int, OrderItem>();
            sequenceMap.TryAdd(item.Sequence, item);
        }

        var workOrders = await _context.Set<WoEntity>().ToListAsync();
        int fixedCount = 0;

        foreach (var wo in workOrders)
        {
            if (string.IsNullOrEmpty(wo.SalesOrderNo)) continue;
            if (!orderIdByNo.TryGetValue(wo.SalesOrderNo, out var orderId)) continue;
            if (!itemsByOrderId.TryGetValue(orderId, out var itemBySequence)) continue;

            // OrderItemIds 存「项次序号 Sequence」，按序取出（不存在的序号跳过）
            var groupItems = new List<OrderItem>();
            foreach (var idText in (wo.OrderItemIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(idText, out var seq) && itemBySequence.TryGetValue(seq, out var item))
                    groupItems.Add(item);
            }
            if (groupItems.Count == 0) continue;

            var firstItem = groupItems[0];
            bool changed = false;

            if (wo.WallThicknessType != firstItem.WallThicknessType)
            {
                wo.WallThicknessType = firstItem.WallThicknessType;
                changed = true;
            }

            if (wo.TotalItemCount != groupItems.Count)
            {
                wo.TotalItemCount = groupItems.Count;
                changed = true;
            }

            // 与 WorkOrderService.CalculateAggregates 同口径：项次数 > 1 才拼明细（单项次为 null）；
            // 定尺族 #项次-长度mm,支数支；非定尺 #项次,合同重量Kg；
            string? itemDetails = null;
            if (groupItems.Count > 1)
            {
                var sb = new StringBuilder();
                var isFixed = firstItem.LengthStatus.IsFixedFamily();
                foreach (var item in groupItems)
                {
                    if (isFixed)
                    {
                        if (item.Quantity.HasValue && item.Quantity > 0 && item.MaxLength.HasValue && item.MaxLength > 0)
                            sb.Append($"#{item.Sequence}-{item.MaxLength.Value.ToString("G29")}mm,{item.Quantity}支；");
                    }
                    else if (item.ContractWeight > 0)
                    {
                        sb.Append($"#{item.Sequence},{item.ContractWeight.ToString("G29")}Kg；");
                    }
                }

                if (sb.Length > 0) itemDetails = sb.ToString();
            }

            if (wo.ItemDetails != itemDetails)
            {
                wo.ItemDetails = itemDetails;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("工单系统派生字段修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 11. 修复委外制成品单状态 ====================

    /// <summary>
    /// 按出入库记录重算委外制成品单状态。
    /// 口径与 SubcontractFinishedOrderService.SyncRecoveryAsync 一致（回收重量 = 入库批 InitialWeight 合计，
    /// 实发重量 = SubcontractManufacturingOut 出库重量合计）。
    /// </summary>
    private async Task<int> FixSubcontractFinishedOrderStatusAsync()
    {
        var orders = await _context.SubcontractFinishedOrders.ToListAsync();
        if (orders.Count == 0) return 0;

        var inRows = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null)
            .GroupBy(b => b.SourceOrderNo!)
            .Select(g => new { OrderNo = g.Key, Weight = g.Sum(b => b.InitialWeight) })
            .ToListAsync();
        var inWeightByOrder = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in inRows)
            inWeightByOrder[row.OrderNo] = row.Weight;

        var outRows = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut && r.SourceOrderNo != null)
            .GroupBy(r => r.SourceOrderNo!)
            .Select(g => new { OrderNo = g.Key, Weight = g.Sum(r => r.OutboundWeight) })
            .ToListAsync();
        var outWeightByOrder = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in outRows)
            outWeightByOrder[row.OrderNo] = row.Weight;

        int fixedCount = 0;
        foreach (var order in orders)
        {
            var correctStatus = SubcontractFinishedOrderService.ComputeStatus(
                order,
                outWeightByOrder.GetValueOrDefault(order.OrderNo, 0m),
                inWeightByOrder.GetValueOrDefault(order.OrderNo, 0m));
            if (order.Status != correctStatus)
            {
                order.Status = correctStatus;
                fixedCount++;
            }
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("委外制成品单状态修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 12. 修复库存批次定尺切割匹配标识 ====================

    /// <summary>
    /// 重算库存批次「定尺切割长度匹配标识」。
    /// 口径与 InventoryBatchWriteService.ComputeCutLengthMatch / ResolveAssociationAsync 一致。
    /// </summary>
    private async Task<int> FixInventoryCutLengthMatchAsync()
    {
        var warehouseCodeById = await _context.Set<WhEntity>().AsNoTracking()
            .Select(w => new { w.Id, w.Code })
            .ToDictionaryAsync(w => w.Id, w => w.Code);

        var workOrderNos = await _context.Set<WoEntity>().AsNoTracking()
            .Select(w => w.WorkOrderNo)
            .ToListAsync();
        var workOrderNoSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var workOrderNo in workOrderNos)
        {
            if (!string.IsNullOrEmpty(workOrderNo))
                workOrderNoSet.Add(workOrderNo);
        }

        var productionBatchWorkOrders = await _context.Set<ProductionBatch>().AsNoTracking()
            .Select(b => new { b.ProductionBatchNo, b.WorkOrderNo })
            .ToListAsync();
        var batchWorkOrderMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pb in productionBatchWorkOrders)
        {
            if (!string.IsNullOrEmpty(pb.ProductionBatchNo))
                batchWorkOrderMap.TryAdd(pb.ProductionBatchNo, pb.WorkOrderNo);
        }

        // 与 FixedLengthWorkOrderService.GetLengthMapsAsync 同口径
        var fixedLengthRows = await _context.FixedLengthWorkOrders.AsNoTracking()
            .Select(f => new { f.WorkOrderNo, f.Length })
            .ToListAsync();
        var maps = new FixedLengthLengthMaps();
        foreach (var r in fixedLengthRows)
        {
            if (!maps.ByWorkOrderNo.TryGetValue(r.WorkOrderNo, out var lengths))
                maps.ByWorkOrderNo[r.WorkOrderNo] = lengths = new HashSet<decimal>();
            lengths.Add(r.Length);
        }

        var batches = await _context.InventoryBatches.ToListAsync();
        int fixedCount = 0;

        foreach (var batch in batches)
        {
            // 归属工单解析（同 ResolveAssociationAsync）：工单号有效且工单存在 → 取工单；否则回落生产批号的工单号
            string? associatedWorkOrderNo = null;
            if (!string.IsNullOrEmpty(batch.WorkOrderNo) && workOrderNoSet.Contains(batch.WorkOrderNo))
            {
                associatedWorkOrderNo = batch.WorkOrderNo;
            }
            else if (!string.IsNullOrEmpty(batch.ProductionBatchNo)
                     && batchWorkOrderMap.TryGetValue(batch.ProductionBatchNo, out var pbWorkOrderNo))
            {
                associatedWorkOrderNo = pbWorkOrderNo;
            }

            // 适用条件（同 ComputeCutLengthMatch）：订单成品区 FG + 订单类成品 + 定尺 + 关联可解析
            string? correct = null;
            var warehouseCode = warehouseCodeById.GetValueOrDefault(batch.WarehouseId);
            var isFgWarehouse = string.Equals(warehouseCode, WarehouseCodes.FinishedGoods, StringComparison.OrdinalIgnoreCase);
            var isOrderFinished = batch.MaterialForm == MaterialForm.Finished
                                  && batch.QualityStatus == QualityStatus.Qualified
                                  && !string.IsNullOrEmpty(associatedWorkOrderNo);
            if (isFgWarehouse && isOrderFinished && batch.LengthStatus.IsFixedFamily())
            {
                var lengths = maps.ByWorkOrderNo.GetValueOrDefault(associatedWorkOrderNo!, new HashSet<decimal>());
                correct = CutLengthMatchHelper.Match(lengths, batch.MinLength)?.ToString();
            }

            if (batch.CutLengthMatchType != correct)
            {
                batch.CutLengthMatchType = correct;
                fixedCount++;
            }
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("库存批次定尺切割匹配标识修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    // ==================== 13. 修复用料计划系统派生字段 ====================

    /// <summary>
    /// 重算荒管采购计划 + 圆棒穿孔计划的密度/成品单重/原料单重。
    /// 口径与 MaterialPlanService.CalculateInternalAsync 一致；重量值按落库 1 位小数口径比较，保证幂等。
    /// </summary>
    private async Task<int> FixMaterialPlanDerivedFieldsAsync()
    {
        var workOrderMap = await _context.Set<WoEntity>().AsNoTracking().ToDictionaryAsync(w => w.Id);

        // 与 CalculateInternalAsync 同口径：按工单工厂牌号在牌号对照表取密度
        var mappings = await _context.StandardGradeMappings.AsNoTracking().ToListAsync();
        var densityMap = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.PlantGrade)) continue;
            densityMap.TryAdd(mapping.PlantGrade.Trim(), mapping.Density);
        }

        var defaultDensity = await GetConfigAsync("MaterialPlanStatus", "DefaultDensity", 7.93m);
        var pipeLength = await GetConfigAsync("LengthDefault", "PipeLength", 5000m);

        int fixedCount = 0;

        var semiPlans = await _context.PurchaseSemiPlans.ToListAsync();
        foreach (var plan in semiPlans)
        {
            if (!workOrderMap.TryGetValue(plan.WorkOrderId, out var workOrder)) continue;

            var (density, unitWeight, rawUnitWeight) = ComputePlanDerivedFields(
                workOrder, plan.AdjustedWallThickness, plan.YieldRate, plan.InputMultiple,
                densityMap, defaultDensity, pipeLength);

            bool changed = false;
            if (plan.Density != density)
            {
                plan.Density = density;
                changed = true;
            }

            if (plan.UnitWeight != unitWeight)
            {
                plan.UnitWeight = unitWeight;
                changed = true;
            }

            if (plan.RawUnitWeight != rawUnitWeight)
            {
                plan.RawUnitWeight = rawUnitWeight;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        var piercingPlans = await _context.RoundBarPiercingPlans.ToListAsync();
        foreach (var plan in piercingPlans)
        {
            if (!workOrderMap.TryGetValue(plan.WorkOrderId, out var workOrder)) continue;

            var (density, unitWeight, rawUnitWeight) = ComputePlanDerivedFields(
                workOrder, plan.AdjustedWallThickness, plan.YieldRate, plan.InputMultiple,
                densityMap, defaultDensity, pipeLength);

            bool changed = false;
            if (plan.Density != density)
            {
                plan.Density = density;
                changed = true;
            }

            if (plan.UnitWeight != unitWeight)
            {
                plan.UnitWeight = unitWeight;
                changed = true;
            }

            if (plan.RawUnitWeight != rawUnitWeight)
            {
                plan.RawUnitWeight = rawUnitWeight;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("用料计划系统派生字段修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }

    private static (decimal Density, decimal? UnitWeight, decimal? RawUnitWeight) ComputePlanDerivedFields(
        WoEntity workOrder,
        decimal adjustedWallThickness,
        decimal yieldRate,
        int inputMultiple,
        Dictionary<string, decimal> densityMap,
        decimal defaultDensity,
        decimal pipeLength)
    {
        var density = densityMap.TryGetValue(workOrder.PlantGrade ?? "", out var mappedDensity)
            ? mappedDensity
            : defaultDensity;

        // 非定尺：不计算单重
        if (workOrder.LengthStatus == LengthStatus.NonFixed)
            return (density, null, null);

        // 单米重量(kg/m) = π × 密度 × 调整壁厚 × (外径 - 调整壁厚) / 1000
        decimal unitWeightPerMeter = 0m;
        var od = SpecificationParser.ParseOuterDiameter(workOrder.Specification);
        if (od.HasValue)
        {
            unitWeightPerMeter = Math.Round(
                MathConstants.Pi * density * adjustedWallThickness * (od.Value - adjustedWallThickness) / 1000m, 6);
        }

        // 成品单重(kg/支) = 单米重量 × 最大长度(m) / 1000
        var maxLengthM = (workOrder.MaxLength ?? (int)pipeLength) / 1000m;
        var unitWeight3 = Math.Round(unitWeightPerMeter * maxLengthM, 3);

        // 原料单重(kg/支) = 成品单重 ÷ (成材率/100) × 每支产出（基于 3 位成品单重推导，同服务口径）
        decimal? rawUnitWeight = null;
        if (yieldRate > 0)
        {
            var yieldDecimal = yieldRate / 100m;
            rawUnitWeight = WeightRoundingHelper.Round(unitWeight3 / yieldDecimal * inputMultiple);
        }

        // 落库写入侧会把重量列收敛为 1 位小数 → 按落库口径返回值再比较，保证重复执行幂等
        return (density, WeightRoundingHelper.Round(unitWeight3), rawUnitWeight);
    }

    // ==================== 14. 修复受托加工库派生字段 ====================

    /// <summary>
    /// 重新计算受托加工库台账剩余支数/剩余重量（= 入库量 − Σ出库记录），并对齐出库记录的加工单号快照。
    /// 服务端所有出入库入口会同步维护，但 Excel 导入可直接改这两列/插出库记录导致漂移；
    /// 重量值按落库 1 位小数口径比较，保证重复执行幂等。
    /// </summary>
    private async Task<int> FixEntrustedInventoryDerivedFieldsAsync()
    {
        var batches = await _context.Set<MES.Data.Entities.Materials.EntrustedInventoryBatch>().ToListAsync();
        var outboundRecords = await _context.Set<MES.Data.Entities.Materials.EntrustedOutboundRecord>().ToListAsync();

        var sums = outboundRecords
            .GroupBy(r => r.EntrustedInventoryBatchId)
            .ToDictionary(
                g => g.Key,
                g => (Quantity: g.Sum(r => r.OutboundQuantity), Weight: g.Sum(r => r.OutboundWeight)));

        int fixedCount = 0;

        foreach (var batch in batches)
        {
            sums.TryGetValue(batch.Id, out var sum);
            var expectedQuantity = Math.Max(0, batch.InitialQuantity - sum.Quantity);
            var expectedWeight = Math.Max(0m, WeightRoundingHelper.Round(batch.InitialWeight - sum.Weight));

            bool changed = false;
            if (batch.RemainingQuantity != expectedQuantity)
            {
                batch.RemainingQuantity = expectedQuantity;
                changed = true;
            }

            if (batch.RemainingWeight != expectedWeight)
            {
                batch.RemainingWeight = expectedWeight;
                changed = true;
            }

            if (changed) fixedCount++;
        }

        // 出库记录的加工单号是对账冗余快照，统一对齐所属台账的加工单号
        foreach (var record in outboundRecords)
        {
            var batch = batches.FirstOrDefault(b => b.Id == record.EntrustedInventoryBatchId);
            if (batch == null) continue;
            if (!string.Equals(record.OrderNo, batch.OrderNo, StringComparison.Ordinal))
            {
                record.OrderNo = batch.OrderNo;
                fixedCount++;
            }
        }

        if (fixedCount > 0)
            await _context.SaveChangesAsync();

        _logger.LogInformation("受托加工库台账结余修复完成: {Count} 条", fixedCount);
        return fixedCount;
    }
}
