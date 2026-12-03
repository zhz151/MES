using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Core.Helpers;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 订单总况服务 — 聚合各工段产能负荷数据
/// </summary>
public class ProductionOverviewService : IProductionOverviewService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;
    private readonly ISectionParagraphConfigService _paragraphService;
    private readonly IInspectionBoardQueryService _inspectionBoard;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    public ProductionOverviewService(
        AppDbContext context,
        IConfigParameterService configService,
        ISectionParagraphConfigService paragraphService,
        IInspectionBoardQueryService inspectionBoard)
    {
        _context = context;
        _configService = configService;
        _paragraphService = paragraphService;
        _inspectionBoard = inspectionBoard;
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

    public async Task<ProductionOverviewDto> GetOverviewAsync()
    {
        var now = DateTime.Today;
        var bucket1 = (int)await GetConfigAsync("DateBucket", "Bucket1", 7m);
        var bucket2 = (int)await GetConfigAsync("DateBucket", "Bucket2", 15m);
        var bucket3 = (int)await GetConfigAsync("DateBucket", "Bucket3", 30m);
        var bucket4 = (int)await GetConfigAsync("DateBucket", "Bucket4", 45m);
        var bucket5 = (int)await GetConfigAsync("DateBucket", "Bucket5", 60m);
        var buckets = ProductionSummaryHelper.GenerateDateBuckets(now, bucket1, bucket2, bucket3, bucket4, bucket5);
        var rows = new List<OverviewRowDto>();

        // ========== 查询基础数据 ==========
        var summaries = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(s => s.ScheduleStage >= 2)
            .Select(s => new
            {
                s.DeliveryDate,
                s.EstimatedProcessCompletionDate,
                s.TotalWeight,
                s.FinishPlanWeight,
                s.FinishInWeight,
                s.InputWeight,
                s.FlowOutputRatio,
                s.RawMaterialLockRemark,
                s.ScheduleStage,
                s.WorkOrderNo,
                // 「完善档未完整 / 已计划」子档分流用（口径 = 报表待投原料矩阵，2026-09-17）
                s.MaterialPlanStatus,
                // 「单一成品采购」判定所需（与原锁计划待投料口径同步，2026-09-10）
                s.PiercingPlanWeight,
                s.SemiPlanWeight,
                // 「原料未至」四分解量所需（下单量与到位量，2026-09-17 原料锁定三行对齐报表矩阵）
                s.PiercingSubOutWeight,
                s.SemiOrderWeight,
                s.FinishOrderWeight,
                s.PiercingSubInWeight,
                s.SemiInWeight,
            })
            .ToListAsync();

        // ScheduleStage==2（原料锁定）工单：行0 成品在购 / 行1 待投料 与原锁计划同源
        var stage2Summaries = summaries.Where(s => s.ScheduleStage == 2).ToList();

        // ========== 批次数据 ==========
        var batches = await _context.Set<ProductionBatch>()
            .AsNoTracking()
            .Where(b => b.Status == BatchStatus.InProgress || b.Status == BatchStatus.None)
            .Select(b => new
            {
                b.Id,
                b.WorkOrderNo,
                b.CurrentValidWeight,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentSectionCompleted,
                b.DeliveryDate,
                b.Status,
                b.ManufacturingItem,
                b.Specification
            })
            .ToListAsync();

        var batchIds = batches.Select(b => b.Id).ToList();

        // 延期分类行（订单延期-在产/成检）专用批次：覆盖在产/未产/成检，供按工单号关联统计理论成品重量
        var delayBatches = await _context.Set<ProductionBatch>()
            .AsNoTracking()
            .Where(b => b.Status == BatchStatus.InProgress
                        || b.Status == BatchStatus.None
                        || b.Status == BatchStatus.InFinalInspection)
            .Select(b => new
            {
                b.WorkOrderNo,
                b.Status,
                b.TheoreticalOutputWeight
            })
            .ToListAsync();

        var processGroups = await _context.Set<ProcessGroup>()
            .AsNoTracking()
            .Where(pg => batchIds.Contains(pg.ProductionBatchId))
            .OrderBy(pg => pg.ProductionBatchId)
            .ThenBy(pg => pg.SequenceNumber)
            .Select(pg => new ProcessGroupInfo(
                pg.ProductionBatchId,
                pg.SequenceNumber,
                pg.ProcessName,
                pg.ManufacturingSpec,
                pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash, pg.UltrasonicWash, pg.ClothPolish,
                pg.BrightAnnealing, pg.Solution, pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding, pg.SandBlasting,
                pg.ShotBlasting, pg.Inspection, pg.WeldingHead, pg.Welding, pg.Lubrication, pg.Packing,
                pg.Warehouse, pg.Extra1, pg.Extra2,
                pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure, pg.UnderwaterPneumatic,
                pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring))
            .ToListAsync();

        var groupsByBatch = processGroups.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // ========== 原料锁定三行（2026-09-17 用户决策：逐行对齐「原料需求」报表「待投原料」矩阵） ==========
        // 行 1 完善用料-原料类 ≡ 矩阵「完善用料·未完整」格（未计划 + 部分子档）
        // 行 2 执行用料-原料类 ≡ 矩阵「完善用料·已计划」+「执行用料·未购」+「执行用料·在途」三格之和
        // 行 3 执行用料-成购类 ≡ 成购矩阵四行总量（成品未购量 + 成品在途量）
        // ⚠️ 口径实现一律走 RawMaterialPendingHelper（与报表矩阵**同一份实现**，杜绝两路径漂移）；
        //    「质量补料」档**有意不计入**（2026-09-17 用户拍板；「生产返整补足」已于 2026-11-13 删除）。
        // 行 1 为**理论待投料量**口径（含投料倍率、扣已投料），行 2/3 为**到货口径缺口分解**（用户已知情接受混基准）。
        var rawRatio = await GetConfigAsync("ProcessingDiscount", "RawMaterialRatio", 1.1m);
        // 待投料口径（方案 B）：排除「单一成品采购」工单（= 纯成购单），与报表待投原料矩阵完全对齐（2026-09-10）
        var pendingEligibleSummaries = stage2Summaries
            .Where(s => !RawMaterialPendingHelper.IsSingleFinishPurchase(s.FinishPlanWeight, s.PiercingPlanWeight, s.SemiPlanWeight))
            .ToList();
        // 全部待投料口径工单的合计待投料量（「整体完工预计」行的原料待产量基数，与三行展示值无关）
        var allPendingEligibleKg = pendingEligibleSummaries.Sum(s => ProductionSummaryHelper.CalcPending(s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight, s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio));

        // 按工单预计算「原料未至」四分解量（与报表矩阵同源同口径）：
        // 原料侧未购量 = 未购量 − 成品未购量；在途量 = Max(0, 原料未至 − 未购量 − 成品在途量)；
        // 不变式：原料侧未购量 + 在途量 + 成品未购量 + 成品在途量 ≡ 原料未至（行 2 与行 3 互补不重复）
        var rawDecompByWoNo = stage2Summaries.ToDictionary(
            s => s.WorkOrderNo,
            s =>
            {
                var unpurchased = RawMaterialPendingHelper.CalcUnpurchasedWeight(
                    s.PiercingPlanWeight, s.PiercingSubOutWeight, s.SemiPlanWeight, s.SemiOrderWeight,
                    s.FinishPlanWeight, s.FinishOrderWeight);
                var finishUnpurchased = RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(s.FinishPlanWeight, s.FinishOrderWeight);
                var finishInTransit = RawMaterialPendingHelper.CalcFinishInTransitWeight(s.FinishOrderWeight, s.FinishInWeight);
                var inTransit = RawMaterialPendingHelper.CalcInTransitWeight(
                    RawMaterialPendingHelper.CalcPlanWeight(s.PiercingPlanWeight, s.SemiPlanWeight, s.FinishPlanWeight),
                    RawMaterialPendingHelper.CalcAvailableWeight(s.PiercingSubInWeight, s.SemiInWeight, s.FinishInWeight),
                    unpurchased, finishInTransit);
                return (RawUnpurchased: unpurchased - finishUnpurchased,
                        InTransit: inTransit,
                        FinishGap: finishUnpurchased + finishInTransit);
            });

        // —— 行 1: 完善用料-原料类 = 完善档「未完整」（未计划 + 部分）——
        var improveIncompleteSummaries = pendingEligibleSummaries
            .Where(s => RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ImprovePlan
                        && (s.MaterialPlanStatus == (int)MaterialPlanStatus.NotPlanned
                            || s.MaterialPlanStatus == (int)MaterialPlanStatus.Partial))
            .ToList();
        var pendingPlanRemaining = improveIncompleteSummaries.Sum(s => ProductionSummaryHelper.CalcPending(s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight, s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio));
        var row1BucketTons = new List<decimal>();
        foreach (var bucket in buckets)
        {
            var tons = improveIncompleteSummaries
                .Where(s => IsInBucket(s.DeliveryDate, bucket))
                .Sum(s => ProductionSummaryHelper.CalcPending(s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight, s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio));
            row1BucketTons.Add(ConvertToTons(tons));
        }

        rows.Add(new OverviewRowDto
        {
            Seq = 1,
            Category = "原料锁定",
            Section = "完善用料-原料类",
            CategoryNo = 1,
            RowNo = 1,
            PendingPlanTons = ConvertToTons(pendingPlanRemaining),
            InProcurementTons = null,
            // 原「待产量」列（待投料量）数值已删除（2026-08-19 用户决策），该行仅「待计划量」列承载数值
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row1BucketTons
        });

        // ========== 行 2: 执行用料-原料类 = 矩阵「完善·已计划」+「执行·未购」+「执行·在途」三格之和 ==========
        // 三格同取「到货口径」分解（原料侧未购量 + 在途量），工单集排除「单一成品采购」（待投料口径）
        var row2Summaries = pendingEligibleSummaries
            .Where(s => (RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ImprovePlan
                         && (s.MaterialPlanStatus == (int)MaterialPlanStatus.Satisfied
                             || s.MaterialPlanStatus == (int)MaterialPlanStatus.Excess))
                        || RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ExecutePlan)
            .ToList();
        var executePlanRemaining = row2Summaries.Sum(s =>
            rawDecompByWoNo[s.WorkOrderNo].RawUnpurchased + rawDecompByWoNo[s.WorkOrderNo].InTransit);
        var row2BucketTons = new List<decimal>();
        foreach (var bucket in buckets)
        {
            var tons = row2Summaries
                .Where(s => IsInBucket(s.DeliveryDate, bucket))
                .Sum(s => rawDecompByWoNo[s.WorkOrderNo].RawUnpurchased + rawDecompByWoNo[s.WorkOrderNo].InTransit);
            row2BucketTons.Add(ConvertToTons(tons));
        }

        rows.Add(new OverviewRowDto
        {
            Seq = 2,
            Category = "原料锁定",
            Section = "执行用料-原料类",
            CategoryNo = 1,
            RowNo = 2,
            // 2026-09-10 用户决策：本行数值由「待落实量」列承载（计划已定、待执行投料，非「未编制计划」）
            PendingPlanTons = null,
            InProcurementTons = ConvertToTons(executePlanRemaining),
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row2BucketTons
        });

        // ========== 行 3: 执行用料-成购类 = 成购矩阵四行总量（成品未购量 + 成品在途量）==========
        // 工单集 = 执行档（全部） + 完善档「部分采购 / 已计划」两行（与成购矩阵四行严格同集）；
        // ⚠️ 本行**不排除**「单一成品采购」工单——纯成购单正是成购本体（与行 1/2 的待投料口径互补，两行不重复计量）
        var row3Summaries = stage2Summaries
            .Where(s => RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ExecutePlan
                        || (RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ImprovePlan
                            && (s.MaterialPlanStatus == (int)MaterialPlanStatus.Partial
                                || s.MaterialPlanStatus == (int)MaterialPlanStatus.Satisfied
                                || s.MaterialPlanStatus == (int)MaterialPlanStatus.Excess)))
            .ToList();
        var purchaseRemaining = row3Summaries.Sum(s => rawDecompByWoNo[s.WorkOrderNo].FinishGap);
        var row0BucketTons = new List<decimal>();
        foreach (var bucket in buckets)
        {
            var tons = row3Summaries
                .Where(s => IsInBucket(s.DeliveryDate, bucket))
                .Sum(s => rawDecompByWoNo[s.WorkOrderNo].FinishGap);
            row0BucketTons.Add(ConvertToTons(tons));
        }

        rows.Add(new OverviewRowDto
        {
            Seq = 3,
            Category = "原料锁定",
            Section = "执行用料-成购类",
            CategoryNo = 1,
            RowNo = 3,
            InProcurementTons = ConvertToTons(purchaseRemaining),
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row0BucketTons
        });

        // ========== 行 4: 原料汇总（未编制计划=完善用料-原料类、待落实量=执行用料-原料类+执行用料-成购类，日期桶三行求和） ==========
        var row4BucketTons = new List<decimal>();
        for (int i = 0; i < buckets.Count; i++)
        {
            row4BucketTons.Add(rows[0].DateBucketTons[i] + rows[1].DateBucketTons[i] + rows[2].DateBucketTons[i]);
        }

        rows.Add(new OverviewRowDto
        {
            Seq = 4,
            Category = "原料锁定",
            Section = "汇总",
            PendingPlanTons = rows[0].PendingPlanTons,
            InProcurementTons = (rows[1].InProcurementTons ?? 0) + (rows[2].InProcurementTons ?? 0),
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row4BucketTons,
            IsSummary = true
        });

        // ========== 行 5-N: 各生产工段（荒管抛光固定首行 + 冷轧/冷拔按「生产模式」逐行） ==========
        // 数据源统一为「排程-段落日产」(SectionParagraphConfigs)：冷轧/冷拔行 = 启用生产模式逐行、
        // 日产 = 段落 DailyFlowTarget；荒管抛光日产取「工段-荒管抛光」段落的 DailyFlowTarget。
        var paragraphs = await _paragraphService.GetSettingsAsync();
        var coldParagraphs = paragraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Id)
            .ToList();
        var dailyPolish = paragraphs
            .FirstOrDefault(p => p.CategoryType == ParagraphCategoryTypes.Section
                && p.ParagraphKey == SectionKeys.OuterPolish)
            ?.DailyFlowTarget ?? 0m;

        // "[累]" 为投料-在产行固定口径前缀（与行名本体分离）；抛光行走字典配置名，冷轧/冷拔行走段落显示名。
        string RowDisplay(string key) => "[累]" + (DictValueDisplayHelper.GetText(DictValueDefaults.ProductionOverviewRowKey, key) ?? key);

        var sections = new List<(int Seq, int RowNo, string Key, string Section, decimal DailyCapacity, string[] ProcessKeys, string? SubstituteByMode)>
        {
            // 荒管抛光固定首行（不在冷轧/冷拔生产模式体系）
            (Seq: 5, RowNo: 1, Key: ProductionOverviewRowKeys.Polish,
             Section: RowDisplay(ProductionOverviewRowKeys.Polish), DailyCapacity: dailyPolish,
             ProcessKeys: Array.Empty<string>(), SubstituteByMode: null),
        };
        var prodSeq = 6;
        var prodRowNo = 2;
        foreach (var p in coldParagraphs)
        {
            var modeKey = p.ParagraphKey ?? p.ParagraphName;
            sections.Add((prodSeq++, prodRowNo++, modeKey, "[累]" + p.ParagraphName,
                p.DailyFlowTarget ?? 0m, new[] { modeKey }, p.SubstituteByMode));
        }
        // 生产工段行之后的汇总/成检/整体完工/延期行 Seq 起点（动态跟随生产模式行数）
        var nextSeq = 5 + sections.Count;

        // 各生产工段行原始待产数据（第一遍收集；第二遍按有向替代关系合并后算预估天数）
        var sectionPending = new List<(int Seq, int RowNo, string Key, string Section, decimal DailyCapacity,
            string[] ProcessKeys, string? SubstituteByMode, decimal TotalPending, decimal InProgressPending,
            decimal FinishedPending, bool SplitByProductStatus, List<(DateTime DeliveryDate, decimal Weight)> MatchedBatchData)>();

        int maxProdEstDays = 0;

        foreach (var (seq, rowNo, sectionKey, sectionName, dailyCapacity, groupProcessKeys, substituteByMode) in sections)
        {
            decimal totalPending = 0;
            decimal inProgressPending = 0;
            decimal finishedPending = 0;
            var matchedBatchData = new List<(DateTime DeliveryDate, decimal Weight)>();

            // 荒管抛光行按原始口径不拆分产类（无冷轧/冷拔产类逻辑）
            bool splitByProductStatus = sectionKey != ProductionOverviewRowKeys.Polish;

            foreach (var batch in batches)
            {
                if (batch.CurrentValidWeight == null || batch.CurrentValidWeight <= 0) continue;
                if (!groupsByBatch.TryGetValue(batch.Id, out var pgs)) continue;

                // 检查此批次的某个生产模式是否属于当前工段且尚未到达
                for (int i = 0; i < pgs.Count; i++)
                {
                    var pg = pgs[i];

                    if (!ClassifySection(pg, sectionKey, groupProcessKeys)) continue;

                    // 判断是否尚未到达此工段
                    // 荒管抛光使用工段级比较（不依赖 CurrentSectionCompleted）
                    bool isNotReached = sectionKey == ProductionOverviewRowKeys.Polish
                        ? IsNotReachedBySection(
                            batch.CurrentGroupName, batch.CurrentSectionName,
                            pgs, pg, SectionDefs.OuterPolish)
                        : IsNotReached(
                            batch.CurrentGroupName, batch.CurrentSectionName,
                            batch.CurrentSectionCompleted, pgs, pg);

                    if (isNotReached)
                    {
                        var weight = (decimal)batch.CurrentValidWeight;
                        totalPending += weight;
                        if (splitByProductStatus)
                        {
                            // 参考生产记录「产类」逻辑：待执行生产模式的制造规格 == 批次成品规格 且 成品类物品 → 成品，否则在制
                            var productStatus = ClassifyPendingProductStatus(
                                pg, batch.ManufacturingItem, batch.Specification);
                            if (productStatus == ProductStatuses.Finished)
                                finishedPending += weight;
                            else
                                inProgressPending += weight;
                        }
                        matchedBatchData.Add((batch.DeliveryDate, weight));
                        // ⚠️ 不 break：同一批次可含多个匹配本工段行的生产模式（如冷轧50+冷轧60 两道次），
                        // 每道未到达的生产模式各计一次构成「合重量」（逐模式行各计各的）
                    }
                }
            }

            sectionPending.Add((seq, rowNo, sectionKey, sectionName, dailyCapacity,
                groupProcessKeys, substituteByMode, totalPending, inProgressPending, finishedPending,
                splitByProductStatus, matchedBatchData));
        }

        // 第二遍：按有向替代关系合并日均后算预估天数并落行。
        // 替代关系（SubstituteByMode）：低档模式可被高档模式代产（如 60 代 50、30 代 20）。
        // 对被替代的低档行，其负荷与产能并入替代它的高档行，得到「合并池」的消化天数；
        // 其它模式（含替代它的高档行本身）按自身待产/自身日产计算。
        foreach (var sp in sectionPending)
        {
            var effPending = sp.TotalPending;
            var effDaily = sp.DailyCapacity;
            if (!string.IsNullOrEmpty(sp.SubstituteByMode))
            {
                var substitutor = sectionPending.FirstOrDefault(x =>
                    string.Equals(x.Key, sp.SubstituteByMode, StringComparison.OrdinalIgnoreCase));
                if (substitutor.Key != null)
                {
                    effPending += substitutor.TotalPending;
                    effDaily += substitutor.DailyCapacity;
                }
            }

            int estDays = effDaily > 0
                ? (int)Math.Ceiling(effPending / (effDaily * 1000))
                : 0;

            if (estDays > maxProdEstDays) maxProdEstDays = estDays;

            var rowBucketTons = new List<decimal>();
            foreach (var bucket in buckets)
            {
                var tons = sp.MatchedBatchData
                    .Where(d => IsInBucket(d.DeliveryDate, bucket))
                    .Sum(d => d.Weight);
                rowBucketTons.Add(ConvertToTons(tons));
            }

            rows.Add(new OverviewRowDto
            {
                Seq = sp.Seq,
                Category = "投料-在产",
                Section = sp.Section,
                CategoryNo = 2,
                RowNo = sp.RowNo,
                InProcurementTons = null,
                TotalRemainingTons = ConvertToTons(sp.TotalPending),
                PendingInProgressTons = sp.SplitByProductStatus ? ConvertToTons(sp.InProgressPending) : null,
                PendingFinishedTons = sp.SplitByProductStatus ? ConvertToTons(sp.FinishedPending) : null,
                EstDays = estDays > 0 ? estDays : null,
                EstDeadline = estDays > 0 ? now.AddDays(estDays) : null,
                DateBucketTons = rowBucketTons
            });
        }

        // ========== 行 10: 生产汇总 ==========
        // ⚠️ 按批次去重统计（区别于工段行的按节点匹配统计）：未产+在产批次有效重量各计一次，
        // 与工段行之和口径不同（同一批次可跨多工段重复计入），故汇总行单独计算，前端以「(现周转)」后缀标注口径
        var productionSummaryWeight = batches
            .Where(b => b.CurrentValidWeight.HasValue && b.CurrentValidWeight.Value > 0)
            .Sum(b => b.CurrentValidWeight!.Value);
        var prodBucketTons = buckets.Select(bucket =>
            ConvertToTons(batches
                .Where(b => b.CurrentValidWeight.HasValue && b.CurrentValidWeight.Value > 0
                            && IsInBucket(b.DeliveryDate, bucket))
                .Sum(b => b.CurrentValidWeight!.Value)))
            .ToList();

        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq,
            Category = "投料-在产",
            Section = "汇总",
            InProcurementTons = null,
            TotalRemainingTons = ConvertToTons(productionSummaryWeight),
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = prodBucketTons,
            IsSummary = true
        });

        // ========== 行 11: 成品检验（与成检看板口径对齐） ==========
        // 复用成检看板：候选=批次状态 InFinalInspection；档位=待检验/检验中/完成检验待入库。
        // 本行汇总「待检验+检验中」两档的生产重量（非定尺=批次理论成品重量；定尺=单支重×生产支数），
        // 预/正式合并、按批次去重——与成检看板 GetSummaryAsync.SummarizePending 完全同口径。
        var kanban = await _inspectionBoard.GetKanbanAsync();
        var fiPendingWeight = kanban
            .Where(x => x.KanbanStage is KanbanStageKeys.WaitingInspection or KanbanStageKeys.Inspecting)
            .GroupBy(x => x.ProductionBatchId)
            .Select(g => g.First())
            .Sum(x => x.ProductionWeight ?? 0m);

        var row8BucketTons = buckets.Select(_ => 0m).ToList();
        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 1,
            Category = "投料-成检",
            Section = "",
            CategoryNo = 3,
            RowNo = 1,
            InProcurementTons = null,
            TotalRemainingTons = ConvertToTons(fiPendingWeight),
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row8BucketTons
        });

        // ========== 行 12: 成检汇总（成检仅 1 行，汇总=自身） ==========
        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 2,
            Category = "投料-成检",
            Section = "汇总",
            InProcurementTons = null,
            TotalRemainingTons = ConvertToTons(fiPendingWeight),
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = row8BucketTons.ToList(),
            IsSummary = true
        });

        // ========== 行 13: 整体完工预计 ==========
        // 预计天数 = Max(生产工段天数) + 原料待产量(吨) / 20,30轧机日产(吨/天) + 成品检验 2 天（2026-08-19 由「总估算」改名，明确表达全部负荷消化完的总体预估；成检环节硬编码 2 天补齐）
        var rawPendingTons = allPendingEligibleKg > 0
            ? allPendingEligibleKg / 1000m
            : 0m;
        // 原料待产量 ÷ 20、30 轧机日产之和（段落日产合并后按生产模式取数；无运行时兜底，未配置→0）
        var daily2030 = coldParagraphs
            .Where(p => p.ParagraphKey == ProcessKeys.ColdRoll30 || p.ParagraphKey == ProcessKeys.ColdRoll20)
            .Sum(p => p.DailyFlowTarget ?? 0m);
        var extraDays = daily2030 > 0
            ? (int)Math.Ceiling(rawPendingTons / daily2030)
            : 0;
        var totalEstDays = maxProdEstDays + extraDays + 2;

        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 3,
            Category = "整体完工预计",
            Section = "",
            CategoryNo = 4,
            RowNo = 0,
            InProcurementTons = null,
            TotalRemainingTons = null,
            EstDays = totalEstDays > 0 ? totalEstDays : null,
            EstDeadline = totalEstDays > 0 ? now.AddDays(totalEstDays) : null,
            DateBucketTons = buckets.Select(_ => 0m).ToList()
        });

        // ========== 行 15: 订单延期-原料 ==========
        // 主值：延期量条件 + 工单关注=原料锁定(2) 的工单成品重量（TotalWeight）；
        // 副值（料）：同批工单的投料缺少量（复用 CalcPending 待投料口径，原料重转吨）。
        var stage2Delays = summaries.Where(s => s.ScheduleStage == 2).ToList();
        var rawMainBucketTons = buckets
            .Select(bucket => ConvertToTons(stage2Delays
                .Where(s => IsInBucket(s.DeliveryDate, bucket)
                            && s.EstimatedProcessCompletionDate.HasValue
                            && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                .Sum(s => s.TotalWeight)))
            .ToList();
        var rawSubBucketTons = buckets
            .Select(bucket => ConvertToTons(stage2Delays
                .Where(s => IsInBucket(s.DeliveryDate, bucket)
                            && s.EstimatedProcessCompletionDate.HasValue
                            && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                .Sum(s => ProductionSummaryHelper.CalcPending(s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight,
                    s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio))))
            .ToList();

        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 4,
            Category = "订单交期负荷",
            Section = "订单延期-原料",
            CategoryNo = 5,
            RowNo = 1,
            InProcurementTons = null,
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = rawMainBucketTons,
            DateBucketSubTons = rawSubBucketTons.Select(x => (decimal?)x).ToList(),
            SubValuePrefix = "待料",
            DateBucketSubOnly = true
        });

        // ========== 行 16: 订单延期-在产 ==========
        // 主值：延期量条件 + 工单关注=生产执行(3) 的工单成品重量；
        // 副值（在产）：同批工单（按工单号匹配）关联批次中状态=在产/未产 的理论成品重量和。
        var stage3Delays = summaries.Where(s => s.ScheduleStage == 3).ToList();
        var prodMainBucketTons = buckets
            .Select(bucket => ConvertToTons(stage3Delays
                .Where(s => IsInBucket(s.DeliveryDate, bucket)
                            && s.EstimatedProcessCompletionDate.HasValue
                            && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                .Sum(s => s.TotalWeight)))
            .ToList();
        var prodSubBucketTons = buckets
            .Select(bucket =>
            {
                var woNos = stage3Delays
                    .Where(s => IsInBucket(s.DeliveryDate, bucket)
                                && s.EstimatedProcessCompletionDate.HasValue
                                && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                    .Select(s => s.WorkOrderNo)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var weight = delayBatches
                    .Where(b => woNos.Contains(b.WorkOrderNo)
                                && (b.Status == BatchStatus.InProgress || b.Status == BatchStatus.None))
                    .Sum(b => b.TheoreticalOutputWeight ?? 0);
                return ConvertToTons(weight);
            })
            .ToList();

        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 5,
            Category = "订单交期负荷",
            Section = "订单延期-在产",
            CategoryNo = 5,
            RowNo = 2,
            InProcurementTons = null,
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = prodMainBucketTons,
            DateBucketSubTons = prodSubBucketTons.Select(x => (decimal?)x).ToList(),
            SubValuePrefix = "在产",
            DateBucketSubOnly = true
        });

        // ========== 行 17: 订单延期-成检 ==========
        // 主值：延期量条件 + 工单关注=成品检验(4) 的工单成品重量；
        // 副值（在检）：同批工单（按工单号匹配）关联批次中状态=成检 的理论成品重量和。
        var stage4Delays = summaries.Where(s => s.ScheduleStage == 4).ToList();
        var fiMainBucketTons = buckets
            .Select(bucket => ConvertToTons(stage4Delays
                .Where(s => IsInBucket(s.DeliveryDate, bucket)
                            && s.EstimatedProcessCompletionDate.HasValue
                            && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                .Sum(s => s.TotalWeight)))
            .ToList();
        var fiSubBucketTons = buckets
            .Select(bucket =>
            {
                var woNos = stage4Delays
                    .Where(s => IsInBucket(s.DeliveryDate, bucket)
                                && s.EstimatedProcessCompletionDate.HasValue
                                && s.EstimatedProcessCompletionDate.Value > s.DeliveryDate)
                    .Select(s => s.WorkOrderNo)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var weight = delayBatches
                    .Where(b => woNos.Contains(b.WorkOrderNo) && b.Status == BatchStatus.InFinalInspection)
                    .Sum(b => b.TheoreticalOutputWeight ?? 0);
                return ConvertToTons(weight);
            })
            .ToList();

        rows.Add(new OverviewRowDto
        {
            Seq = nextSeq + 6,
            Category = "订单交期负荷",
            Section = "订单延期-成检",
            CategoryNo = 5,
            RowNo = 3,
            InProcurementTons = null,
            TotalRemainingTons = null,
            EstDays = null,
            EstDeadline = null,
            DateBucketTons = fiMainBucketTons,
            DateBucketSubTons = fiSubBucketTons.Select(x => (decimal?)x).ToList(),
            SubValuePrefix = "在检",
            DateBucketSubOnly = true
        });

        // ========== 行序（2026-09-08 用户决策）：取消 2026-08-23 的「订单交期负荷置顶」，改为按自然构建序输出 ==========
        // 自然序：原料(1) → 投料-在产(2) → 投料-成检(3) → 整体完工预计(4) → 订单交期负荷(5-1/5-2/5-3)。
        // Seq 自增无空档且类别内次序固定，故不再重排（2026-08-30 起生产工段行完全遍历机台组，Seq 动态步进）。
        for (int i = 0; i < rows.Count; i++) rows[i].Seq = i + 1;

        return new ProductionOverviewDto
        {
            Rows = rows,
            DateBuckets = buckets.Select(b => new DateBucketDto
            {
                StartDate = b.Start,
                EndDate = b.End,
                Label = b.Label
            }).ToList(),
            GeneratedTime = now
        };
    }

    private record ProcessGroupInfo(
        int ProductionBatchId,
        int SequenceNumber,
        string ProcessName,
        string? ManufacturingSpec,
        int? ColdRolling, int? OilPipeCut, int? Degrease, int? EmulsionWash, int? UltrasonicWash, int? ClothPolish,
        int? BrightAnnealing, int? Solution, int? Straighten, int? CutToLength, int? ThicknessMeasure, int? Pickle,
        int? OuterPolish, int? InnerPolish, int? InnerGrinding, int? OuterSpotGrinding, int? SandBlasting,
        int? ShotBlasting, int? Inspection, int? WeldingHead, int? Welding, int? Lubrication, int? Packing,
        int? Warehouse, int? Extra1, int? Extra2,
        int? ColdDraw, int? EndCutting, int? InspectionSpare1, int? InspectionSpare2, int? Chamfering, int? OtherDeformation,
        int? PMIInspection, int? Endoscopy, int? HydrostaticPressure, int? UnderwaterPneumatic,
        int? EddyCurrent, int? Ultrasonic, int? PortColoring)
    {
        /// <summary>获取指定工段名称在此生产模式中的执行序号，null 表示此生产模式不含该工段</summary>
        public int? GetSectionSequence(string? sectionName)
        {
            var key = SectionKeys.ToKey(sectionName);
            if (key == null) return null;
            return key switch
            {
                SectionKeys.ColdRolling => ColdRolling,
                SectionKeys.OilPipeCut => OilPipeCut,
                SectionKeys.Degrease => Degrease,
                SectionKeys.EmulsionWash => EmulsionWash,
                SectionKeys.UltrasonicWash => UltrasonicWash,
                SectionKeys.ClothPolish => ClothPolish,
                SectionKeys.BrightAnnealing => BrightAnnealing,
                SectionKeys.Solution => Solution,
                SectionKeys.Straighten => Straighten,
                SectionKeys.CutToLength => CutToLength,
                SectionKeys.ThicknessMeasure => ThicknessMeasure,
                SectionKeys.Pickle => Pickle,
                SectionKeys.OuterPolish => OuterPolish,
                SectionKeys.InnerPolish => InnerPolish,
                SectionKeys.InnerGrinding => InnerGrinding,
                SectionKeys.OuterSpotGrinding => OuterSpotGrinding,
                SectionKeys.SandBlasting => SandBlasting,
                SectionKeys.ShotBlasting => ShotBlasting,
                SectionKeys.Inspection => Inspection,
                SectionKeys.WeldingHead => WeldingHead,
                SectionKeys.Welding => Welding,
                SectionKeys.Lubrication => Lubrication,
                SectionKeys.Packing => Packing,
                SectionKeys.Warehouse => Warehouse,
                SectionKeys.Extra1 => Extra1,
                SectionKeys.Extra2 => Extra2,
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                SectionKeys.ColdDraw => ColdDraw,
                SectionKeys.EndCutting => EndCutting,
                SectionKeys.InspectionSpare1 => InspectionSpare1,
                SectionKeys.InspectionSpare2 => InspectionSpare2,
                SectionKeys.Chamfering => Chamfering,
                SectionKeys.OtherDeformation => OtherDeformation,
                SectionKeys.PMIInspection => PMIInspection,
                SectionKeys.Endoscopy => Endoscopy,
                SectionKeys.HydrostaticPressure => HydrostaticPressure,
                SectionKeys.UnderwaterPneumatic => UnderwaterPneumatic,
                SectionKeys.EddyCurrent => EddyCurrent,
                SectionKeys.Ultrasonic => Ultrasonic,
                SectionKeys.PortColoring => PortColoring,
                _ => null
            };
        }
    }

    private static bool IsInBucket(DateTime date, (DateTime Start, DateTime End, string Label) bucket)
    {
        return date >= bucket.Start && date <= bucket.End;
    }

    /// <summary>
    /// 判定生产模式是否属于指定生产总览行。
    /// 荒管抛光：生产模式名称为"荒管处理"且带有抛光工段（OuterPolish 有值）；
    /// 冷轧/冷拔：逐生产模式行，rowProcessKeys 仅含该行对应生产模式 Key。
    /// </summary>
    private static bool ClassifySection(ProcessGroupInfo pg, string sectionKey, string[] rowProcessKeys)
    {
        // 荒管抛光
        if (sectionKey == ProductionOverviewRowKeys.Polish)
            return pg.ProcessName == ProcessKeys.RoughTubeProcessing && pg.OuterPolish.HasValue;

        // 冷轧/冷拔：按生产模式 Key 匹配（逐模式行，rowProcessKeys 含该行模式 Key）
        var key = ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName;
        return rowProcessKeys.Length > 0 && rowProcessKeys.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判定待执行生产模式将产出的产类（在制/成品），参考生产记录「产类」逻辑。
    /// 对冷轧/冷拔生产模式：成品判定 = 该生产模式制造规格 == 批次成品规格 且 批次制造物品属成品类（OrderMatch 三档均为成品），
    /// 与 <see cref="ProductStatusHelper.Calculate"/> 对冷轧/冷拔生产模式完全等价（荒管分支在冷轧/冷拔生产模式不触发）。
    /// </summary>
    private static string ClassifyPendingProductStatus(ProcessGroupInfo pg, OrderMatch? manufacturingItem, string? finishedSpec)
    {
        if (finishedSpec != null
            && string.Equals(pg.ManufacturingSpec, finishedSpec, StringComparison.OrdinalIgnoreCase)
            && ProductStatusHelper.IsFinishedManufacturingItem(manufacturingItem))
            return ProductStatuses.Finished;
        return ProductStatuses.InProgress;
    }

    /// <summary>
    /// 判断批次是否尚未到达指定生产模式位置
    /// </summary>
    private static bool IsNotReached(
        string? currentGroupName,
        string? currentSectionName,
        bool? currentSectionCompleted,
        List<ProcessGroupInfo> pgs,
        ProcessGroupInfo targetPg)
    {
        if (string.IsNullOrEmpty(currentGroupName))
            return true; // 批次未开始任何生产模式

        // 找到批次当前的生产模式
        var currentPg = pgs.FirstOrDefault(x => x.ProcessName == currentGroupName);
        if (currentPg == null || currentPg.SequenceNumber < targetPg.SequenceNumber)
            return true;

        if (currentPg.SequenceNumber == targetPg.SequenceNumber)
        {
            // 冷轧/冷拔类生产模式以「冷轧拔」为机台加工点（冷轧拔是本组第一道工段）。
            // 当前工段已越过冷轧拔（如脱脂/酸洗/检验等后工段）→ 该机台已轧完、不再占用机台产能，不应计入待产。
            // 2026-08-20 修复：实证 12 批次 ColdRoll50 组内冷轧拔(序号6)已完成、正处脱脂(序号8)未完工，原逻辑误计 5060 行待产。
            if (targetPg.ColdRolling.HasValue && currentSectionName != null)
            {
                var currentSeq = targetPg.GetSectionSequence(currentSectionName);
                if (currentSeq.HasValue && currentSeq.Value > targetPg.ColdRolling.Value)
                    return false;
            }

            // 同生产模式，但工段尚未完成
            if (currentSectionName != null
                && (currentSectionCompleted == null || currentSectionCompleted == false))
            {
                return true; // 当前正在此工段加工
            }
        }

        return false; // 已到达或已越过
    }

    /// <summary>
    /// 基于工段序号判断批次是否尚未到达目标工段（用于荒管抛光）
    /// 不依赖 CurrentSectionCompleted，而是比较当前工段序号与目标工段序号
    /// </summary>
    private static bool IsNotReachedBySection(
        string? currentGroupName,
        string? currentSectionName,
        List<ProcessGroupInfo> pgs,
        ProcessGroupInfo targetPg,
        string targetSectionName)
    {
        if (string.IsNullOrEmpty(currentGroupName))
            return true;

        var currentPg = pgs.FirstOrDefault(x => x.ProcessName == currentGroupName);
        if (currentPg == null || currentPg.SequenceNumber < targetPg.SequenceNumber)
            return true;

        if (currentPg.SequenceNumber == targetPg.SequenceNumber)
        {
            var targetSeq = targetPg.GetSectionSequence(targetSectionName);
            var currentSeq = currentSectionName != null ? targetPg.GetSectionSequence(currentSectionName) : null;

            if (targetSeq.HasValue && currentSeq.HasValue)
            {
                // 当前工段序号 < 目标工段序号 → 尚未达到
                return currentSeq.Value < targetSeq.Value;
            }
        }

        return false;
    }

    private static decimal ConvertToTons(decimal kg)
    {
        return Math.Round(kg / 1000m, 0);
    }
}
