using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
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
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Scheduling;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 批次计划薄表服务 — 单条保存 + 批量计划安排
/// </summary>
public class BatchPlanScheduleService : IBatchPlanScheduleService
{
    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefService;

    public BatchPlanScheduleService(AppDbContext context, IProcessDefinitionService processDefService)
    {
        _context = context;
        _processDefService = processDefService;
    }

    public async Task<List<BatchPlanScheduleDto>> GetAllAsync()
    {
        return await _context.BatchPlanSchedules
            .AsNoTracking()
            .OrderBy(b => b.Id)
            .Select(b => ToDto(b))
            .ToListAsync();
    }

    public async Task<bool> SaveAsync(BatchPlanScheduleDto dto)
    {
        var existing = await _context.BatchPlanSchedules
            .FirstOrDefaultAsync(b => b.BatchId == dto.BatchId);

        if (existing != null)
        {
            // 只持久化手工编辑字段（暂停/抢单/备注）。流转字段（IsFlow/FlowLevel/工段等）由计划安排 PlanAllAsync 生成维护，
            // 此处一律不写——前端读时覆盖后传入的流转字段是"覆盖后假值"，若写入会破坏 DB 原流转，导致切回"否"无法复原
            existing.IsPaused = dto.IsPaused;
            existing.IsGrabOrder = dto.IsGrabOrder;
            existing.PlanRemark = dto.PlanRemark;
        }
        else
        {
            _context.BatchPlanSchedules.Add(new BatchPlanSchedule
            {
                BatchId = dto.BatchId,
                IsPaused = dto.IsPaused,
                IsFlow = dto.IsFlow,
                FlowLevel = dto.FlowLevel,
                FlowSection = dto.FlowSection,
                FlowCRType = dto.FlowCRType,
                PlanOuterDiameterSpan = dto.PlanOuterDiameterSpan,
                FlowExecSpec = dto.FlowExecSpec,
                TargetSequence = dto.TargetSequence,
                ExecutionSequence = dto.ExecutionSequence,
                IsGrabOrder = dto.IsGrabOrder,
                PlanRemark = dto.PlanRemark,
            });
        }

        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// 实时排程档位 → 薄表等级（V5.28 五档映射，与前端 PlanLevelFromScheduleTier 保持一致）：
    /// 优先急→1 优先急 / 顺位急→2 顺位急 / 待料急→3 待料急 / 顺·带→4 一般 / 略→5 略
    /// </summary>
    private static int MapScheduleTierToPlanLevel(int tier) => tier switch
    {
        1 => 1, // 优先急
        2 => 2, // 顺位急
        3 => 3, // 待料急
        4 => 4, // 顺 → 一般
        5 => 4, // 带 → 一般
        _ => 5, // 略
    };

    public async Task<bool> PlanAllAsync(string? sectionTab)
    {
        // 中文 Tab 名归一为 Key（生产模式/工段），表检固定档（荒管检/在制检/成品检）保持中文
        // 与 BatchPlanService 列表共用同一归一方法，避免「在制检」被 ProcessKeys 归一成 InProcessRepair 等漂移
        sectionTab = BatchPlanService.NormalizeSectionTab(sectionTab);

        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();
        // 1. 查询活跃批次（与列表同口径：只要不是"已完成"即计入，含成检 InFinalInspection 批次）
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();

        var joined = from b in batchQuery
                     join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                     from s in sj.DefaultIfEmpty()
                     join plan in planQuery on s.WorkOrderId equals plan.WorkOrderId into planj
                     from plan in planj.DefaultIfEmpty()
                     select new { b, s, plan };

        // 工单暂停（IsPaused）批次排除，不参与批次计划（与 BatchPlanService 列表口径一致）
        joined = joined.Where(x => x.s == null || !x.s.IsPaused);

        // 2. 工段筛选（与 BatchPlanService.GetPagedAsync 完全同口径，避免「列表能看到但计划安排漏掉」）
        if (!string.IsNullOrEmpty(sectionTab))
        {
            if (crKeys.Contains(sectionTab))
            {
                // 冷轧/冷拔类：在产 = 当前模式=Tab 且当前工段为冷轧/冷拔；待产 = 下一工段为冷轧/冷拔（内存再按所属模式精过滤）
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentGroupName != null && x.b.CurrentGroupName.Contains(sectionTab) &&
                     (x.b.CurrentSectionName == SectionKeys.ColdRolling || x.b.CurrentSectionName == SectionKeys.ColdDraw)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     (x.b.NextSectionName == SectionKeys.ColdRolling || x.b.NextSectionName == SectionKeys.ColdDraw)));
            }
            else if (sectionTab == BatchPlanSectionTabs.RoughTubeInspection
                     || sectionTab == BatchPlanSectionTabs.InProcessInspection
                     || sectionTab == BatchPlanSectionTabs.FinishedInspection)
            {
                // 表检固定档（荒管/在制/成品）：只认「表检」工段，产类精过滤在加载生产模式后内存判定
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false && x.b.CurrentSectionName == SectionKeys.Inspection) ||
                    (x.b.CurrentSectionCompleted != false && x.b.NextSectionName == SectionKeys.Inspection));
            }
            else
            {
                // 其它：待在产执行工段=Tab名（精确匹配英文 Key / 兼容存量中文，避免「定尺」→「CutToLength」子串误匹配「EndCutting」）
                var tabKey = sectionTab;
                var tabCn = SectionKeys.ToChinese(sectionTab);
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentSectionName != null &&
                     (x.b.CurrentSectionName == tabKey || x.b.CurrentSectionName == tabCn)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     x.b.NextSectionName != null &&
                     (x.b.NextSectionName == tabKey || x.b.NextSectionName == tabCn)));
            }
        }

        var batchData = await joined.Select(x => new
        {
            x.b.Id,
            x.b.CurrentSectionCompleted,
            x.b.CurrentGroupName,
            x.b.NextProcess,
            x.b.CurrentSectionName,
            x.b.NextSectionName,
            x.b.ManufacturingItem,
            x.b.CurrentSpec,
            x.b.CorrespondingSpec,
            x.b.CurrentEquipmentName,
            x.b.CurrentOutsource,
            UrgencyLevel = x.plan != null && x.plan.UrgencyLevel != null ? x.plan.UrgencyLevel : (x.s != null ? x.s.UrgencyLevel : null),
            // G4（COALESCE：工单计划薄表优先，无覆盖则回退系统值；summary 关注状态 5 档映射到排程 4 档：0/1→0 完成、2→1 原料锁定、3→2 生产执行、4→3 成品检验）
            ScheduleStage = x.plan != null && x.plan.ScheduleStage != null
                ? x.plan.ScheduleStage.Value
                : (x.s != null
                    ? (x.s.ScheduleStage == 0 || x.s.ScheduleStage == 1 ? 0
                        : x.s.ScheduleStage == 2 ? 1
                        : x.s.ScheduleStage == 3 ? 2
                        : x.s.ScheduleStage == 4 ? 3
                        : x.s.ScheduleStage)
                    : 0),
            AttentionProcess = x.plan != null && x.plan.ProductionAttentionProcess != null ? x.plan.ProductionAttentionProcess : (x.s != null ? x.s.ProductionAttentionProcess : null),
            ProductionFlowProperty = x.plan != null && x.plan.ProductionFlowProperty != null ? x.plan.ProductionFlowProperty : (x.s != null ? x.s.ProductionFlowProperty : null),
            IsUrging = x.s != null && x.s.IsUrging,
            IsBatchDelivery = x.s != null && x.s.IsBatchDelivery,
            x.b.PlantGrade,
            x.b.Specification,
            x.b.MinLength,
            x.b.MaxLength,
            x.b.CurrentValidWeight,
        }).ToListAsync();

        if (batchData.Count == 0) return false;

        // 3. 加载 ProcessGroups
        var batchIds = batchData.Select(x => x.Id).ToList();
        var allPgs = await _context.Set<ProcessGroup>()
            .AsNoTracking()
            .Where(pg => batchIds.Contains(pg.ProductionBatchId))
            .OrderBy(pg => pg.ProductionBatchId)
            .ThenBy(pg => pg.SequenceNumber)
            .ToListAsync();
        var pgLookup = allPgs.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 表检固定档（荒管/在制/成品）按产类、冷轧拔类按「待产工段所属生产模式」——均需批次全部生产模式内存精过滤；
        // 与 BatchPlanService.GetPagedAsync 完全同口径（替代旧版用 NextProcess 判产类的漂移写法）。
        var isInspectionTab = sectionTab == BatchPlanSectionTabs.RoughTubeInspection
            || sectionTab == BatchPlanSectionTabs.InProcessInspection
            || sectionTab == BatchPlanSectionTabs.FinishedInspection;
        var isColdTab = !string.IsNullOrEmpty(sectionTab) && crKeys.Contains(sectionTab);
        if (isInspectionTab || isColdTab)
        {
            var expectedStatus = sectionTab == BatchPlanSectionTabs.RoughTubeInspection ? ProductStatuses.RoughTube
                : sectionTab == BatchPlanSectionTabs.FinishedInspection ? ProductStatuses.Finished
                : ProductStatuses.InProgress;
            batchData = batchData.Where(b =>
            {
                if (!pgLookup.TryGetValue(b.Id, out var pgs) || pgs.Count == 0) return false;

                if (isInspectionTab)
                {
                    var pendingProcess = b.CurrentSectionCompleted == false
                        ? b.CurrentGroupName
                        : BatchPlanService.ResolveOwningModeOfNextSection(pgs, b.CurrentGroupName, b.CurrentSectionName, b.NextSectionName);
                    return BatchPlanService.ComputePendingProductStatus(
                        pendingProcess, b.ManufacturingItem, pgs, b.Specification) == expectedStatus;
                }

                // 冷轧/冷拔：在产已在 SQL 命中当前模式；待产按下一工段所属模式精确归属
                if (b.CurrentSectionCompleted == false) return true;
                var owningMode = BatchPlanService.ResolveOwningModeOfNextSection(pgs, b.CurrentGroupName, b.CurrentSectionName, b.NextSectionName);
                return owningMode != null && owningMode.Contains(sectionTab!);
            }).ToList();
            if (batchData.Count == 0) return false;
        }

        // 防御去重：WorkOrderExecutionSummary.WorkOrderNo 只是普通索引（唯一的是 WorkOrderId），
        // 理论上同工单号多行会让 joined 出现重复批次；薄表 UK_BPS_BatchId 唯一，重复 Add 会撞唯一索引。
        // 按 BatchId 保留首条，确保每个批次只处理一次。
        if (batchData.Count > 1)
            batchData = batchData.GroupBy(x => x.Id).Select(g => g.First()).ToList();

        // 4. 加载冷轧排程小表
        var scheduleAll = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .ToListAsync();
        var scheduleLookup = scheduleAll.ToDictionary(
            s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
            StringComparer.OrdinalIgnoreCase);

        // 5. 加载已有计划记录
        var existingPlans = await _context.BatchPlanSchedules
            .Where(bp => batchIds.Contains(bp.BatchId))
            .ToListAsync();
        var existingLookup = existingPlans.ToDictionary(bp => bp.BatchId);

        // 6. 计算并 Upsert（V5.28 三规则：规则(1) 冷轧排程优先 → 规则(2) 重点生产批次兜底 → 规则(3) 降级）
        foreach (var b in batchData)
        {
            // 构造 G11 计算属性辅助对象（ComputeColdRollDimensions 内部推导 IsFlow/ScheduleTier/TargetSequence
            // 并反套 TargetProcessType/TargetSection/TargetExecSpec；FlowTarget/FlowCRType 为内部推导输入）
            var dto = new BatchPlanDto
            {
                BatchId = b.Id,
                CurrentSectionCompleted = b.CurrentSectionCompleted,
                CurrentGroupName = b.CurrentGroupName,
                CurrentSectionName = b.CurrentSectionName,
                CurrentSpec = b.CurrentSpec,
                CorrespondingSpec = b.CorrespondingSpec,
                // 产类推导（待轧匹配键 ProductStatus）必须与 G11 实时口径一致：成品判定依赖制造规格==批次规格 + 制造物品
                ManufacturingItem = b.ManufacturingItem,
                Specification = b.Specification,
                CurrentEquipmentName = b.CurrentEquipmentName,
                CurrentOutsource = b.CurrentOutsource,
                NextProcess = b.NextProcess,
                NextSectionName = b.NextSectionName,
                UrgencyLevel = b.UrgencyLevel,
                ProductionFlowProperty = b.ProductionFlowProperty,
                AttentionProcess = b.AttentionProcess,
            };

            // 判定字段（未产/无生产模式批次也纳入，执行序由当前生产模式推导）
            List<ProcessGroup>? pgs = null;
            if (pgLookup.TryGetValue(b.Id, out var pgList) && pgList.Count > 0)
            {
                pgs = pgList;
                var currentPg = pgs.FirstOrDefault(pg => pg.ProcessName == b.CurrentGroupName);
                // 执行序 = 全局工位号（跨生产模式可比较；与 TargetSequence/AttentionProcessSectionSequence 同尺度）
                dto.ExecutionSequence = currentPg == null
                    ? null
                    : pgs.BuildGlobalSectionSequenceMap()
                        .GetGlobalSectionSequence(currentPg.Id, b.CurrentSectionName);
                dto.AttentionProcessSectionSequence = BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, b.AttentionProcess, mainSectionMap);
                BatchPlanService.ComputeColdRollDimensions(dto, pgs, scheduleLookup, crKeys);
            }
            dto.IsKeyBatch = BatchPlanService.ComputeIsKeyBatch(dto, crKeys);

            // 填充薄表字段（2026-12-03 整组统一：冷轧排程/重点兜底两类触发都走同一套，
            // 目标生产模式/工段/执行规格均由目标序反套，见 BatchPlanService.FillTargetDisplay）
            bool planIsFlow;
            int planFlowLevel;
            string? planFlowSection, planFlowCRType, planOuterDiameterSpan, planFlowExecSpec;
            int? planTargetSequence, planExecutionSequence;
            bool? planCompletionGoal;

            if (dto.IsFlow)   // 规则(1) 流转（含冷轧排程命中 + 重点兜底）
            {
                planIsFlow = true;
                planFlowLevel = MapScheduleTierToPlanLevel(dto.ScheduleTier);
                planFlowSection = dto.TargetSection;
                planFlowCRType = dto.TargetProcessType;
                planOuterDiameterSpan = dto.OuterDiameterSpan;
                planFlowExecSpec = dto.TargetExecSpec;
                planTargetSequence = dto.TargetSequence;
                planExecutionSequence = dto.ExecutionSequence;
                planCompletionGoal = dto.CompletionGoal; // 待轧=生产中(false) / 完工冷轧·重点兜底=完工(true)
            }
            else   // 规则(2) 降级（执行序仍按状态跟踪"现执行序"填入；流转=否）
            {
                planIsFlow = false;
                planFlowLevel = 5; // 略
                planFlowSection = null;
                planFlowCRType = null;
                planOuterDiameterSpan = null;
                planFlowExecSpec = null;
                planTargetSequence = 0;
                planExecutionSequence = dto.ExecutionSequence;
                planCompletionGoal = null; // 不流转无完工目标
            }

            // 计划备注 = 关联冷轧排程的待轧设备号（计划安排=重置：先清空再填充；不点计划安排时前端可手工内联更改）
            var planRemark = string.IsNullOrEmpty(dto.CR_SchedMachineNo) ? null : dto.CR_SchedMachineNo;

            // Upsert（保留原有 抢单 和 备注）
            if (existingLookup.TryGetValue(b.Id, out var existing))
            {
                existing.IsFlow = planIsFlow;
                existing.FlowLevel = planFlowLevel;
                existing.FlowSection = planFlowSection;
                existing.FlowCRType = planFlowCRType;
                existing.PlanOuterDiameterSpan = planOuterDiameterSpan;
                existing.FlowExecSpec = planFlowExecSpec;
                existing.TargetSequence = planTargetSequence;
                existing.ExecutionSequence = planExecutionSequence;
                existing.CompletionGoal = planCompletionGoal;
                // 计划安排=重置备注：先清空再填充冷轧计划的待轧设备号（用户原意，手工更改仅在未点计划安排时保留）
                existing.PlanRemark = planRemark;
            }
            else
            {
                _context.BatchPlanSchedules.Add(new BatchPlanSchedule
                {
                    BatchId = b.Id,
                    IsFlow = planIsFlow,
                    FlowLevel = planFlowLevel,
                    FlowSection = planFlowSection,
                    FlowCRType = planFlowCRType,
                    PlanOuterDiameterSpan = planOuterDiameterSpan,
                    FlowExecSpec = planFlowExecSpec,
                    TargetSequence = planTargetSequence,
                    ExecutionSequence = planExecutionSequence,
                    CompletionGoal = planCompletionGoal,
                    IsGrabOrder = false,
                    PlanRemark = planRemark,
                });
            }
        }

        await _context.SaveChangesAsync();
        return true;
    }

    private static BatchPlanScheduleDto ToDto(BatchPlanSchedule entity)
    {
        return new BatchPlanScheduleDto
        {
            Id = entity.Id,
            BatchId = entity.BatchId,
            IsPaused = entity.IsPaused,
            IsFlow = entity.IsFlow,
            FlowLevel = entity.FlowLevel,
            FlowSection = entity.FlowSection,
            FlowCRType = entity.FlowCRType,
            PlanOuterDiameterSpan = entity.PlanOuterDiameterSpan,
            FlowExecSpec = entity.FlowExecSpec,
            TargetSequence = entity.TargetSequence,
            ExecutionSequence = entity.ExecutionSequence,
            IsGrabOrder = entity.IsGrabOrder,
            PlanRemark = entity.PlanRemark,
        };
    }

}
