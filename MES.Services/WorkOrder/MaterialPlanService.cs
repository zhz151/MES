using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using MES.Services.Printing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Services.WorkOrder;

/// <summary>
/// 用料计划服务实现
/// </summary>
public class MaterialPlanService : IMaterialPlanService
{
    private readonly AppDbContext _context;
    private readonly ILogger<MaterialPlanService> _logger;
    private readonly IStandardWorkDayService _standardWorkDayService;
    private readonly IConfigParameterService _configService;
    private readonly IProcessCycleDefaultService _processCycleDefaultService;
    private readonly IWorkOrderListSummaryRefreshService _readModelRefreshService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;

    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private ProcessCycleDefaultDto? _processCycleDefault;

    /// <summary>
    /// 工厂牌号替代映射（高级可替低级）：key=低级, value=高级
    /// </summary>
    private static readonly Dictionary<string, string> GradeSubstitutes = Core.Constants.GradeSubstitutes.Mapping;

    public MaterialPlanService(AppDbContext context, ILogger<MaterialPlanService> logger,
        IStandardWorkDayService standardWorkDayService,
        IConfigParameterService configService,
        IProcessCycleDefaultService processCycleDefaultService,
        IWorkOrderListSummaryRefreshService readModelRefreshService,
        IWorkOrderExecutionService workOrderExecutionService)
    {
        _context = context;
        _logger = logger;
        _standardWorkDayService = standardWorkDayService;
        _configService = configService;
        _processCycleDefaultService = processCycleDefaultService;
        _readModelRefreshService = readModelRefreshService;
        _workOrderExecutionService = workOrderExecutionService;
    }

    #region Config cache

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    /// <summary>
    /// 「周期-默认天数」单行配置（原 DefaultValue 类目的 StandardCycle / DefaultProcessCycle）。
    /// 服务实例内缓存一次，避免同一次计划保存/刷新重复取数。
    /// </summary>
    private async Task<ProcessCycleDefaultDto> GetProcessCycleDefaultAsync()
        => _processCycleDefault ??= await _processCycleDefaultService.GetAsync();

    #endregion

    #region 工艺周期计算（基于生产模式）

    /// <summary>
    /// 从生产模式工段列表计算工艺周期（天）：累计所有工段天数
    /// </summary>
    internal static int CalculateStandardCycleFromSections(
        List<(string SectionName, int Sequence)> sections,
        Dictionary<string, double> dayMap)
    {
        if (sections.Count == 0) return 0;

        double totalDays = 0;
        foreach (var section in sections)
        {
            var sectionKey = SectionKeys.ToKey(section.SectionName);
            totalDays += sectionKey != null ? dayMap.GetValueOrDefault(sectionKey, 0) : 0;
        }

        return (int)Math.Round(totalDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 提取生产模式的所有非空工段
    /// </summary>
    internal static List<(string SectionName, int Sequence)> ExtractSections(
        int? coldRollDraw, int? oilPipeCut, int? degrease, int? emulsionWash, int? ultrasonicWash, int? clothPolish,
        int? brightAnnealing, int? solution, int? straighten, int? cut, int? thicknessMeasure, int? pickle,
        int? outerPolish, int? innerPolish, int? innerGrinding, int? outerSpotGrinding, int? sandBlasting,
        int? shotBlasting, int? inspection, int? weldingHead, int? welding, int? lubrication, int? packing,
        int? warehouse, int? extra1, int? extra2,
        int? coldDraw, int? cut2, int? printing, int? colorMark, int? chamfering, int? otherDeformation,
        int? pmiInspection, int? endoscopy, int? hydrostaticPressure, int? underwaterPneumatic,
        int? eddyCurrent, int? ultrasonic, int? portColoring)
    {
        var sections = new List<(string, int)>();
        if (coldRollDraw.HasValue) sections.Add((SectionDefs.ColdRolling, coldRollDraw.Value));
        if (oilPipeCut.HasValue) sections.Add((SectionDefs.OilPipeCut, oilPipeCut.Value));
        if (degrease.HasValue) sections.Add((SectionDefs.Degrease, degrease.Value));
        if (emulsionWash.HasValue) sections.Add((SectionDefs.EmulsionWash, emulsionWash.Value));
        if (ultrasonicWash.HasValue) sections.Add((SectionDefs.UltrasonicWash, ultrasonicWash.Value));
        if (clothPolish.HasValue) sections.Add((SectionDefs.ClothPolish, clothPolish.Value));
        if (brightAnnealing.HasValue) sections.Add((SectionDefs.BrightAnnealing, brightAnnealing.Value));
        if (solution.HasValue) sections.Add((SectionDefs.Solution, solution.Value));
        if (straighten.HasValue) sections.Add((SectionDefs.Straighten, straighten.Value));
        if (cut.HasValue) sections.Add((SectionDefs.CutToLength, cut.Value));
        if (thicknessMeasure.HasValue) sections.Add((SectionDefs.ThicknessMeasure, thicknessMeasure.Value));
        if (pickle.HasValue) sections.Add((SectionDefs.Pickle, pickle.Value));
        if (outerPolish.HasValue) sections.Add((SectionDefs.OuterPolish, outerPolish.Value));
        if (innerPolish.HasValue) sections.Add((SectionDefs.InnerPolish, innerPolish.Value));
        if (innerGrinding.HasValue) sections.Add((SectionDefs.InnerGrinding, innerGrinding.Value));
        if (outerSpotGrinding.HasValue) sections.Add((SectionDefs.OuterSpotGrinding, outerSpotGrinding.Value));
        if (sandBlasting.HasValue) sections.Add((SectionDefs.SandBlasting, sandBlasting.Value));
        if (shotBlasting.HasValue) sections.Add((SectionDefs.ShotBlasting, shotBlasting.Value));
        if (inspection.HasValue) sections.Add((SectionDefs.Inspection, inspection.Value));
        if (weldingHead.HasValue) sections.Add((SectionDefs.WeldingHead, weldingHead.Value));
        if (welding.HasValue) sections.Add((SectionDefs.Welding, welding.Value));
        if (lubrication.HasValue) sections.Add((SectionDefs.Lubrication, lubrication.Value));
        if (packing.HasValue) sections.Add((SectionDefs.Packing, packing.Value));
        if (warehouse.HasValue) sections.Add((SectionDefs.Warehouse, warehouse.Value));
        if (extra1.HasValue) sections.Add((SectionDefs.Extra1, extra1.Value));
        if (extra2.HasValue) sections.Add((SectionDefs.Extra2, extra2.Value));
        // 6 个库内自定义工段（2026-09-27 提升为一等工段）
        if (coldDraw.HasValue) sections.Add((SectionDefs.ColdDraw, coldDraw.Value));
        if (cut2.HasValue) sections.Add((SectionDefs.EndCutting, cut2.Value));
        if (printing.HasValue) sections.Add((SectionDefs.InspectionSpare1, printing.Value));
        if (colorMark.HasValue) sections.Add((SectionDefs.InspectionSpare2, colorMark.Value));
        if (chamfering.HasValue) sections.Add((SectionDefs.Chamfering, chamfering.Value));
        if (otherDeformation.HasValue) sections.Add((SectionDefs.OtherDeformation, otherDeformation.Value));
        if (pmiInspection.HasValue) sections.Add((SectionDefs.PMIInspection, pmiInspection.Value));
        if (endoscopy.HasValue) sections.Add((SectionDefs.Endoscopy, endoscopy.Value));
        if (hydrostaticPressure.HasValue) sections.Add((SectionDefs.HydrostaticPressure, hydrostaticPressure.Value));
        if (underwaterPneumatic.HasValue) sections.Add((SectionDefs.UnderwaterPneumatic, underwaterPneumatic.Value));
        if (eddyCurrent.HasValue) sections.Add((SectionDefs.EddyCurrent, eddyCurrent.Value));
        if (ultrasonic.HasValue) sections.Add((SectionDefs.Ultrasonic, ultrasonic.Value));
        if (portColoring.HasValue) sections.Add((SectionDefs.PortColoring, portColoring.Value));
        return sections;
    }

    /// <summary>
    /// 校验生产模式不可为空，为空时抛出友好错误
    /// </summary>
    private static void EnsureProcessGroupsNotEmpty(List<SavePlanProcessGroupItem>? items, string message)
    {
        if (items is not { Count: > 0 })
            throw new BusinessException(message);
    }

    /// <summary>
    /// 从生产模式请求项提取所有非空工段（供工艺周期内算）
    /// </summary>
    private static List<(string SectionName, int Sequence)> BuildProcessGroupSections(List<SavePlanProcessGroupItem> items)
    {
        var sections = new List<(string, int)>();
        foreach (var pg in items)
        {
            sections.AddRange(ExtractSections(
                pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash,
                pg.UltrasonicWash, pg.ClothPolish, pg.BrightAnnealing, pg.Solution,
                pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding,
                pg.SandBlasting, pg.ShotBlasting, pg.Inspection, pg.WeldingHead,
                pg.Welding, pg.Lubrication, pg.Packing, pg.Warehouse,
                pg.Extra1, pg.Extra2,
                pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure,
                pg.UnderwaterPneumatic, pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring));
        }
        return sections;
    }

    /// <summary>
    /// 按工单交货状态计算生产模式工艺周期（天）；算不出返回 0
    /// </summary>
    private async Task<int> ComputeStandardCycleAsync(int workOrderId, List<SavePlanProcessGroupItem> items)
    {
        var workOrder = await _context.WorkOrders.FindAsync(workOrderId);
        if (workOrder == null) return 0;
        var sections = BuildProcessGroupSections(items);
        var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
        return CalculateStandardCycleFromSections(sections, dayMap);
    }

    #endregion

    #region 原料采购计划

    public async Task<List<PurchaseSemiPlanDto>> GetSemiPlansAsync(int workOrderId)
    {
        var plans = await _context.PurchaseSemiPlans
            .Where(p => p.WorkOrderId == workOrderId)
            .OrderByDescending(p => p.CreatedTime)
            .ToListAsync();

        return plans.Select(p => p.ToDto()).ToList();
    }

    public async Task<PurchaseSemiPlanDto> GetSemiPlanByIdAsync(int id)
    {
        var plan = await _context.PurchaseSemiPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("原料采购计划不存在");
        return plan.ToDto();
    }

    public async Task<PurchaseSemiPlanDto> CreateSemiPlanAsync(CreatePurchaseSemiPlanRequest request)
    {
        var workOrder = await _context.WorkOrders.FindAsync(request.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        // 非定尺: 支数不能为空
        if (workOrder.LengthStatus == LengthStatus.NonFixed && request.RequiredPieces == null)
            throw new BusinessException("非定尺模式下需求支数为必填");

        // 执行测算
        var calc = await CalculateInternalAsync(workOrder, request);

        var plan = new PurchaseSemiPlan
        {
            WorkOrderId = request.WorkOrderId,
            PlanDate = request.PlanDate,
            AdjustedWallThickness = request.AdjustedWallThickness,
            YieldRate = request.YieldRate,
            InputMultiple = request.InputMultiple,
            QualifiedRate = request.QualifiedRate,
            Density = calc.Density,
            UnitWeight = calc.UnitWeight,
            RawUnitWeight = calc.RawUnitWeight,
            PlantGrade = request.PlantGrade,
            RawMaterialType = request.RawMaterialType,
            RawMaterialSpec = request.RawMaterialSpec,
            RequiredUnitWeight = request.RequiredUnitWeight,
            RequiredPieces = request.RequiredPieces,
            RequiredWeight = request.RequiredWeight,
            RequiredDate = request.RequiredDate,
            Remark = request.Remark,
        };

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 无生产模式不可提交（工艺工量需生产模式内算）
                EnsureProcessGroupsNotEmpty(request.ProcessGroups, "荒管采购计划必须填写生产模式");

                _context.PurchaseSemiPlans.Add(plan);
                await _context.SaveChangesAsync();

                // 保存生产模式
                if (request.ProcessGroups is { Count: > 0 })
                {
                    int seq = 1;
                    foreach (var pg in request.ProcessGroups)
                    {
                        _context.SemiPlanProcessGroups.Add(new SemiPlanProcessGroup
                        {
                            PurchaseSemiPlanId = plan.Id,
                            SequenceNumber = seq++,
                            ProcessName = pg.ProcessName,
                            ManufacturingSpec = pg.ManufacturingSpec,
                            OuterDiameterTolerance = pg.OuterDiameterTolerance,
                            WallThicknessTolerance = pg.WallThicknessTolerance,
                            ManufacturingLength = pg.ManufacturingLength,
                            CuttingTreatment = pg.CuttingTreatment,
                            InnerDieSpec = pg.InnerDieSpec,
                            HeatTreatmentTemp = pg.HeatTreatmentTemp,
                            HeatTreatmentSoak = pg.HeatTreatmentSoak,
                            Remark = pg.Remark,
                            ColdRolling = pg.ColdRolling,
                            OilPipeCut = pg.OilPipeCut,
                            Degrease = pg.Degrease,
                            EmulsionWash = pg.EmulsionWash,
                            UltrasonicWash = pg.UltrasonicWash,
                            ClothPolish = pg.ClothPolish,
                            BrightAnnealing = pg.BrightAnnealing,
                            Solution = pg.Solution,
                            Straighten = pg.Straighten,
                            CutToLength = pg.CutToLength,
                            ThicknessMeasure = pg.ThicknessMeasure,
                            Pickle = pg.Pickle,
                            OuterPolish = pg.OuterPolish,
                            InnerPolish = pg.InnerPolish,
                            InnerGrinding = pg.InnerGrinding,
                            OuterSpotGrinding = pg.OuterSpotGrinding,
                            SandBlasting = pg.SandBlasting,
                            ShotBlasting = pg.ShotBlasting,
                            Inspection = pg.Inspection,
                            WeldingHead = pg.WeldingHead,
                            Welding = pg.Welding,
                            Lubrication = pg.Lubrication,
                            Packing = pg.Packing,
                            Warehouse = pg.Warehouse,
                            Extra1 = pg.Extra1,
                            Extra2 = pg.Extra2,
                            PMIInspection = pg.PMIInspection,
                            Endoscopy = pg.Endoscopy,
                            HydrostaticPressure = pg.HydrostaticPressure,
                            UnderwaterPneumatic = pg.UnderwaterPneumatic,
                            EddyCurrent = pg.EddyCurrent,
                            Ultrasonic = pg.Ultrasonic,
                            PortColoring = pg.PortColoring
                        });
                    }
                    await _context.SaveChangesAsync();
                }

                // 从生产模式计算工艺周期
                var semiGroups = await _context.SemiPlanProcessGroups
                    .Where(g => g.PurchaseSemiPlanId == plan.Id)
                    .ToListAsync();
                var semiSections = new List<(string, int)>();
                foreach (var pg in semiGroups)
                {
                    semiSections.AddRange(ExtractSections(
                        pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash,
                        pg.UltrasonicWash, pg.ClothPolish, pg.BrightAnnealing, pg.Solution,
                        pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                        pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding,
                        pg.SandBlasting, pg.ShotBlasting, pg.Inspection, pg.WeldingHead,
                        pg.Welding, pg.Lubrication, pg.Packing, pg.Warehouse,
                        pg.Extra1, pg.Extra2,
                        pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                        pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure,
                        pg.UnderwaterPneumatic, pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring));
                }
                var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
                plan.StandardCycle = CalculateStandardCycleFromSections(semiSections, dayMap);
                if (plan.StandardCycle == 0)
                    throw new BusinessException("工艺周期计算失败：生产模式工段数据不完整，无法计算工艺周期");
                _context.Entry(plan).Property(e => e.StandardCycle).IsModified = true;
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(request.WorkOrderId);

        _logger.LogInformation("创建原料采购计划成功: 工单ID {WorkOrderId}, 原料规格 {Spec}, 重量 {Weight}",
            request.WorkOrderId, request.RawMaterialSpec, request.RequiredWeight);

        return plan.ToDto();
    }

    public async Task DeleteSemiPlanAsync(int id)
    {
        var plan = await _context.PurchaseSemiPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("原料采购计划不存在");

        var workOrderId = plan.WorkOrderId;
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                _context.PurchaseSemiPlans.Remove(plan);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(workOrderId);

        _logger.LogInformation("删除原料采购计划成功: ID {Id}", id);
    }

    public async Task<PurchaseSemiPlanDto> UpdateSemiPlanAsync(int id, CreatePurchaseSemiPlanRequest request)
    {
        var plan = await _context.PurchaseSemiPlans.FindAsync(id)
            ?? throw new BusinessException("原料采购计划不存在");

        // 更新测算参数
        plan.AdjustedWallThickness = request.AdjustedWallThickness;
        plan.YieldRate = request.YieldRate;
        plan.InputMultiple = request.InputMultiple;
        plan.QualifiedRate = request.QualifiedRate;
        plan.RawMaterialType = request.RawMaterialType;

        // 更新原料信息
        plan.PlantGrade = request.PlantGrade;
        plan.RawMaterialSpec = request.RawMaterialSpec;
        plan.RequiredUnitWeight = request.RequiredUnitWeight;
        plan.RequiredPieces = request.RequiredPieces;
        plan.RequiredWeight = request.RequiredWeight;
        plan.RequiredDate = request.RequiredDate;
        plan.Remark = request.Remark;

        var workOrder = await _context.WorkOrders.FindAsync(plan.WorkOrderId)
            ?? throw new BusinessException("关联工单不存在");

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 无生产模式不可提交（工艺工量需生产模式内算）
                EnsureProcessGroupsNotEmpty(request.ProcessGroups, "荒管采购计划必须填写生产模式");

                // 全量替换生产模式
                var existingGroups = await _context.SemiPlanProcessGroups
                    .Where(g => g.PurchaseSemiPlanId == id)
                    .ToListAsync();
                _context.SemiPlanProcessGroups.RemoveRange(existingGroups);

                if (request.ProcessGroups is { Count: > 0 })
                {
                    int seq = 1;
                    foreach (var pg in request.ProcessGroups)
                    {
                        _context.SemiPlanProcessGroups.Add(new SemiPlanProcessGroup
                        {
                            PurchaseSemiPlanId = id,
                            SequenceNumber = seq++,
                            ProcessName = pg.ProcessName,
                            ManufacturingSpec = pg.ManufacturingSpec,
                            OuterDiameterTolerance = pg.OuterDiameterTolerance,
                            WallThicknessTolerance = pg.WallThicknessTolerance,
                            ManufacturingLength = pg.ManufacturingLength,
                            CuttingTreatment = pg.CuttingTreatment,
                            InnerDieSpec = pg.InnerDieSpec,
                            HeatTreatmentTemp = pg.HeatTreatmentTemp,
                            HeatTreatmentSoak = pg.HeatTreatmentSoak,
                            Remark = pg.Remark,
                            ColdRolling = pg.ColdRolling,
                            OilPipeCut = pg.OilPipeCut,
                            Degrease = pg.Degrease,
                            EmulsionWash = pg.EmulsionWash,
                            UltrasonicWash = pg.UltrasonicWash,
                            ClothPolish = pg.ClothPolish,
                            BrightAnnealing = pg.BrightAnnealing,
                            Solution = pg.Solution,
                            Straighten = pg.Straighten,
                            CutToLength = pg.CutToLength,
                            ThicknessMeasure = pg.ThicknessMeasure,
                            Pickle = pg.Pickle,
                            OuterPolish = pg.OuterPolish,
                            InnerPolish = pg.InnerPolish,
                            InnerGrinding = pg.InnerGrinding,
                            OuterSpotGrinding = pg.OuterSpotGrinding,
                            SandBlasting = pg.SandBlasting,
                            ShotBlasting = pg.ShotBlasting,
                            Inspection = pg.Inspection,
                            WeldingHead = pg.WeldingHead,
                            Welding = pg.Welding,
                            Lubrication = pg.Lubrication,
                            Packing = pg.Packing,
                            Warehouse = pg.Warehouse,
                            Extra1 = pg.Extra1,
                            Extra2 = pg.Extra2,
                            PMIInspection = pg.PMIInspection,
                            Endoscopy = pg.Endoscopy,
                            HydrostaticPressure = pg.HydrostaticPressure,
                            UnderwaterPneumatic = pg.UnderwaterPneumatic,
                            EddyCurrent = pg.EddyCurrent,
                            Ultrasonic = pg.Ultrasonic,
                            PortColoring = pg.PortColoring
                        });
                    }
                }

                await _context.SaveChangesAsync();

                // 从生产模式重新计算工艺周期
                var semiGroups = await _context.SemiPlanProcessGroups
                    .Where(g => g.PurchaseSemiPlanId == id)
                    .ToListAsync();
                var semiSections = new List<(string, int)>();
                foreach (var pg in semiGroups)
                {
                    semiSections.AddRange(ExtractSections(
                        pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash,
                        pg.UltrasonicWash, pg.ClothPolish, pg.BrightAnnealing, pg.Solution,
                        pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                        pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding,
                        pg.SandBlasting, pg.ShotBlasting, pg.Inspection, pg.WeldingHead,
                        pg.Welding, pg.Lubrication, pg.Packing, pg.Warehouse,
                        pg.Extra1, pg.Extra2,
                        pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                        pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure,
                        pg.UnderwaterPneumatic, pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring));
                }
                var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
                plan.StandardCycle = CalculateStandardCycleFromSections(semiSections, dayMap);
                if (plan.StandardCycle == 0)
                    throw new BusinessException("工艺周期计算失败：生产模式工段数据不完整，无法计算工艺周期");
                _context.Entry(plan).Property(e => e.StandardCycle).IsModified = true;
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(plan.WorkOrderId);

        _logger.LogInformation("更新原料采购计划成功: ID {Id}", id);
        return plan.ToDto();
    }

    #endregion

    #region 成品采购计划

    public async Task<List<PurchaseFinishedPlanDto>> GetFinishedPlansAsync(int workOrderId)
    {
        var plans = await _context.PurchaseFinishedPlans
            .Where(p => p.WorkOrderId == workOrderId)
            .OrderByDescending(p => p.CreatedTime)
            .ToListAsync();

        return plans.Select(p => p.ToDto()).ToList();
    }

    public async Task<PurchaseFinishedPlanDto> GetFinishedPlanByIdAsync(int id)
    {
        var plan = await _context.PurchaseFinishedPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("成品采购计划不存在");
        return plan.ToDto();
    }

    public async Task<PurchaseFinishedPlanDto> CreateFinishedPlanAsync(CreatePurchaseFinishedPlanRequest request)
    {
        var workOrder = await _context.WorkOrders.FindAsync(request.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        // 定尺：支数必须填写
        if (workOrder.LengthStatus.IsFixedFamily() && (request.RequiredPiece == null || request.RequiredPiece <= 0))
            throw new BusinessException("定尺模式下采购支数不能为空");

        var defaultStandardCycle = (await GetProcessCycleDefaultAsync()).StandardCycle;
        var plan = new PurchaseFinishedPlan
        {
            WorkOrderId = request.WorkOrderId,
            PlanDate = request.PlanDate,
            ProductType = request.ProductType,
            RequiredPiece = request.RequiredPiece,
            RequiredWeight = request.RequiredWeight,
            InputMultiple = request.InputMultiple,
            RequiredDate = request.RequiredDate,
            Remark = request.Remark,
            PlantGrade = request.PlantGrade,
            Specification = request.Specification,
            OuterDiameterNegative = request.OuterDiameterNegative,
            OuterDiameterPositive = request.OuterDiameterPositive,
            WallThicknessNegative = request.WallThicknessNegative,
            WallThicknessPositive = request.WallThicknessPositive,
            LengthStatus = request.LengthStatus,
            MinLength = request.MinLength,
            MaxLength = request.MaxLength,
            DeliveryState = request.DeliveryState,
            DeliveryStateAppendix = request.DeliveryStateAppendix,
            StandardCycle = defaultStandardCycle // 成品采购默认天数
        };

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                _context.PurchaseFinishedPlans.Add(plan);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(request.WorkOrderId);

        _logger.LogInformation("创建成品采购计划成功: 工单ID {WorkOrderId}, 重量 {Weight}",
            request.WorkOrderId, request.RequiredWeight);

        return plan.ToDto();
    }

    public async Task<List<PurchaseFinishedPlanDto>> CreateFinishedPlanBatchAsync(List<CreatePurchaseFinishedPlanRequest> requests)
    {
        if (requests.Count == 0)
            return new List<PurchaseFinishedPlanDto>();

        // 校验所有请求属于同一工单
        var distinctWorkOrderIds = requests.Select(r => r.WorkOrderId).Distinct().ToList();
        if (distinctWorkOrderIds.Count > 1)
            throw new BusinessException("批量创建成品采购计划时所有记录必须属于同一工单");

        var workOrderId = distinctWorkOrderIds[0];
        var workOrder = await _context.WorkOrders.FindAsync(workOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        var plans = new List<PurchaseFinishedPlan>();
        var defaultStandardCycle = (await GetProcessCycleDefaultAsync()).StandardCycle;
        foreach (var request in requests)
        {
            if (workOrder.LengthStatus.IsFixedFamily() && (request.RequiredPiece == null || request.RequiredPiece <= 0))
                throw new BusinessException("定尺模式下采购支数不能为空");

            plans.Add(new PurchaseFinishedPlan
            {
                WorkOrderId = workOrderId,
                PlanDate = request.PlanDate,
                ProductType = request.ProductType,
                RequiredPiece = request.RequiredPiece,
                RequiredWeight = request.RequiredWeight,
                InputMultiple = request.InputMultiple,
                RequiredDate = request.RequiredDate,
                Remark = request.Remark,
                PlantGrade = request.PlantGrade,
                Specification = request.Specification,
                OuterDiameterNegative = request.OuterDiameterNegative,
                OuterDiameterPositive = request.OuterDiameterPositive,
                WallThicknessNegative = request.WallThicknessNegative,
                WallThicknessPositive = request.WallThicknessPositive,
                LengthStatus = request.LengthStatus,
                MinLength = request.MinLength,
                MaxLength = request.MaxLength,
                DeliveryState = request.DeliveryState,
                DeliveryStateAppendix = request.DeliveryStateAppendix,
                StandardCycle = defaultStandardCycle // 成品采购默认天数
            });
        }

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                _context.PurchaseFinishedPlans.AddRange(plans);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(workOrderId);

        _logger.LogInformation("批量创建成品采购计划成功: 工单ID {WorkOrderId}, 共 {Count} 条", workOrderId, plans.Count);
        return plans.Select(p => p.ToDto()).ToList();
    }

    public async Task<PurchaseFinishedPlanDto> UpdateFinishedPlanAsync(int id, CreatePurchaseFinishedPlanRequest request)
    {
        var plan = await _context.PurchaseFinishedPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("成品采购计划不存在");

        var workOrder = await _context.WorkOrders.FindAsync(plan.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("关联工单不存在");

        // 定尺：支数必须填写
        if (workOrder.LengthStatus.IsFixedFamily() && (request.RequiredPiece == null || request.RequiredPiece <= 0))
            throw new BusinessException("定尺模式下采购支数不能为空");

        // 更新字段
        plan.PlanDate = request.PlanDate;
        plan.ProductType = request.ProductType;
        plan.RequiredPiece = request.RequiredPiece;
        plan.RequiredWeight = request.RequiredWeight;
        plan.InputMultiple = request.InputMultiple;
        plan.RequiredDate = request.RequiredDate;
        plan.Remark = request.Remark;
        plan.PlantGrade = request.PlantGrade;
        plan.Specification = request.Specification;
        plan.OuterDiameterNegative = request.OuterDiameterNegative;
        plan.OuterDiameterPositive = request.OuterDiameterPositive;
        plan.WallThicknessNegative = request.WallThicknessNegative;
        plan.WallThicknessPositive = request.WallThicknessPositive;
        plan.LengthStatus = request.LengthStatus;
        plan.MinLength = request.MinLength;
        plan.MaxLength = request.MaxLength;
        plan.DeliveryState = request.DeliveryState;
        plan.DeliveryStateAppendix = request.DeliveryStateAppendix;

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(plan.WorkOrderId);

        _logger.LogInformation("更新成品采购计划成功: ID {Id}", id);
        return plan.ToDto();
    }

    public async Task DeleteFinishedPlanAsync(int id)
    {
        var plan = await _context.PurchaseFinishedPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("成品采购计划不存在");

        var workOrderId = plan.WorkOrderId;
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                _context.PurchaseFinishedPlans.Remove(plan);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(workOrderId);

        _logger.LogInformation("删除成品采购计划成功: ID {Id}", id);
    }

    #endregion

    #region 库存使用 / 库料改制（仅查询有无料；2026-11-10 起不再创建计划）

    public async Task<List<AvailableInventoryBatchDto>> GetAvailableInventoryAsync(int workOrderId, int? excludePlanId = null)
    {
        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == workOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        // 解析外径和壁厚
        var odOrNull = SpecificationParser.ParseOuterDiameter(workOrder.Specification);
        var wtOrNull = SpecificationParser.ParseWallThickness(workOrder.Specification);
        if (odOrNull == null || wtOrNull == null)
            return new List<AvailableInventoryBatchDto>();

        var od = odOrNull.Value;
        var wt = wtOrNull.Value;

        // 计算实际OD和WT（公差中值）
        var odActual = od - 0.5m * workOrder.OuterDiameterNegative + 0.5m * workOrder.OuterDiameterPositive;
        var wtActual = wt - 0.5m * workOrder.WallThicknessNegative + 0.5m * workOrder.WallThicknessPositive;

        // 计算工单需求单支重量
        var density = await _context.StandardGradeMappings
            .AsNoTracking()
            .Where(g => g.PlantGrade == workOrder.PlantGrade)
            .Select(g => g.Density)
            .FirstOrDefaultAsync();
        if (density == 0) density = 7.93m; // 默认密度

        // 从配置表读取尺寸公差系数和默认长度
        var odLowerRatio = await GetConfigAsync("DimensionTolerance", "OdLower", 1.002m);
        var odUpperRatio = await GetConfigAsync("DimensionTolerance", "OdUpper", 0.998m);
        var wtLowerRatio = await GetConfigAsync("DimensionTolerance", "WtLower", 1.02m);
        var wtUpperRatio = await GetConfigAsync("DimensionTolerance", "WtUpper", 0.98m);
        var unitWeightLength = await GetConfigAsync("LengthDefault", "UnitWeightLength", 4500m);
        var pipeLength = await GetConfigAsync("LengthDefault", "PipeLength", 6000m);

        // 单米重量 = π × 密度 × WT_实际 × (OD_实际 - WT_实际) / 1000
        var unitWeightPerMeter = Math.Round(
            (decimal)Math.PI * density * wtActual * (odActual - wtActual) / 1000m, 6);

        decimal requiredUnitWeight;
        if (workOrder.LengthStatus == LengthStatus.NonFixed)
        {
            // 非定尺：默认长度（从配置表读取）
            requiredUnitWeight = Math.Round(unitWeightPerMeter * unitWeightLength / 1000m, 3);
        }
        else
        {
            // 定尺/范围尺：取MaxLength
            var lengthMm = workOrder.MaxLength ?? (int)pipeLength;
            requiredUnitWeight = Math.Round(unitWeightPerMeter * lengthMm / 1000m, 3);
        }

        // 外径边界
        var odMin = Math.Round((od - workOrder.OuterDiameterNegative) * odLowerRatio, 3);
        var odMax = Math.Round((od + workOrder.OuterDiameterPositive) * odUpperRatio, 3);

        // 壁厚边界
        var wtMin = Math.Round((wt - workOrder.WallThicknessNegative) * wtLowerRatio, 3);
        var wtMax = Math.Round((wt + workOrder.WallThicknessPositive) * wtUpperRatio, 3);

        // 查询可用库存（计划不再锁定/预留批次，凡有物理剩余的可用料批次均列出）
        var query = _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.RemainingWeight > 0
                && InventoryMaterialTypes.InventoryPlanUsable.Contains(b.MaterialType));

        // 牌号条件：精确匹配 或 高级替代
        var eligibleGrades = new List<string> { workOrder.PlantGrade };
        if (GradeSubstitutes.TryGetValue(workOrder.PlantGrade, out var substitute))
        {
            eligibleGrades.Add(substitute);
        }

        query = query.Where(b => eligibleGrades.Contains(b.PlantGrade));

        var batches = await query.ToListAsync();

        // 内存筛选（外径/壁厚/长度/单支重量条件需要计算）
        var available = batches
            .Where(b =>
            {
                // 条件③④：外径/壁厚符合
                // 有实际规格则从中解析，否则从名义规格解析
                var specForBatch = b.ActualSpecification ?? b.Specification;
                var batchOd = SpecificationParser.ParseOuterDiameter(specForBatch);
                var batchWt = SpecificationParser.ParseWallThickness(specForBatch);
                if (batchOd == null || batchWt == null)
                    return false;
                if (batchOd < odMin || batchOd > odMax)
                    return false;
                if (batchWt < wtMin || batchWt > wtMax)
                    return false;

                // 条件⑤：长度符合 - 库存MinLength ≥ 工单MaxLength
                if (b.MinLength.HasValue && workOrder.MaxLength.HasValue)
                {
                    if (b.MinLength < workOrder.MaxLength)
                        return false;
                }

                // 条件⑥：单支重量符合 - 库存UnitWeight ≥ 工单需求单支重量
                if (b.UnitWeight.HasValue)
                {
                    if (b.UnitWeight < requiredUnitWeight)
                        return false;
                }

                return true;
            })
            .Select(b => new AvailableInventoryBatchDto
            {
                Id = b.Id,
                InventoryBatchNo = b.InventoryBatchNo,
                MaterialType = EnumHelper.TryParse<MaterialType>(b.MaterialType),
                PlantGrade = b.PlantGrade,
                Specification = b.Specification,
                ActualSpecification = b.ActualSpecification,
                LengthStatus = EnumHelper.TryParse<LengthStatus>(b.LengthStatus),
                MinLength = b.MinLength,
                MaxLength = b.MaxLength,
                RemainingQuantity = b.RemainingQuantity,
                RemainingWeight = b.RemainingWeight,
                UnitWeight = b.UnitWeight,
                ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
                LocationArea = b.LocationArea,
                LocationRack = b.LocationRack,
            })
        .ToList();

        return available;
    }

    public async Task<List<AvailableInventoryBatchDto>> GetAvailableReworkInventoryAsync(int workOrderId, ReworkType reworkType, int? excludePlanId = null)
    {
        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == workOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        // 解析名义外径和壁厚
        var nominalOdOrNull = SpecificationParser.ParseOuterDiameter(workOrder.Specification);
        var nominalWtOrNull = SpecificationParser.ParseWallThickness(workOrder.Specification);
        if (nominalOdOrNull == null || nominalWtOrNull == null)
            return new List<AvailableInventoryBatchDto>();

        var nominalOd = nominalOdOrNull.Value;
        var nominalWt = nominalWtOrNull.Value;

        // 计算测算OD/WT（公差中值法）
        var calculatedOd = nominalOd - 0.5m * workOrder.OuterDiameterNegative + 0.5m * workOrder.OuterDiameterPositive;
        var calculatedWt = nominalWt - 0.5m * workOrder.WallThicknessNegative + 0.5m * workOrder.WallThicknessPositive;

        // 计算工单需求单支重量
        var density = await _context.StandardGradeMappings
            .AsNoTracking()
            .Where(g => g.PlantGrade == workOrder.PlantGrade)
            .Select(g => g.Density)
            .FirstOrDefaultAsync();
        if (density == 0) density = 7.93m;

        var unitWeightPerMeter = Math.Round(
            (decimal)Math.PI * density * calculatedWt * (calculatedOd - calculatedWt) / 1000m, 6);

        // 从配置表读取默认长度和改制系数
        var unitWeightLength = await GetConfigAsync("LengthDefault", "UnitWeightLength", 4500m);
        var pipeLength = await GetConfigAsync("LengthDefault", "PipeLength", 6000m);
        var emptyDrawingOdLower = await GetConfigAsync("ReworkRatio", "EmptyDrawingOdLower", 1.05m);
        var fewerPassOdLower = await GetConfigAsync("ReworkRatio", "FewerPassOdLower", 1.1m);
        var odUpper = await GetConfigAsync("ReworkRatio", "OdUpper", 2.0m);
        var emptyDrawingWtLower = await GetConfigAsync("ReworkRatio", "EmptyDrawingWtLower", 0.95m);
        var fewerPassWtLower = await GetConfigAsync("ReworkRatio", "FewerPassWtLower", 1.05m);
        var emptyDrawingWtUpper = await GetConfigAsync("ReworkRatio", "EmptyDrawingWtUpper", 1.05m);
        var fewerPassWtUpper = await GetConfigAsync("ReworkRatio", "FewerPassWtUpper", 2.0m);
        var minUnitWeightRatio = await GetConfigAsync("ReworkRatio", "MinUnitWeightRatio", 1.05m);

        decimal requiredUnitWeight;
        if (workOrder.LengthStatus == LengthStatus.NonFixed)
        {
            requiredUnitWeight = Math.Round(unitWeightPerMeter * unitWeightLength / 1000m, 3);
        }
        else
        {
            var lengthMm = workOrder.MaxLength ?? (int)pipeLength;
            requiredUnitWeight = Math.Round(unitWeightPerMeter * lengthMm / 1000m, 3);
        }

        // 排除规则：316L0不可替代316H0
        var exclude316L0For316H0 = string.Equals(workOrder.PlantGrade, "316H0", StringComparison.OrdinalIgnoreCase);

        // 合格牌号：工单本身牌号 + 高级替代牌号
        var eligibleGrades = new List<string> { workOrder.PlantGrade };
        if (GradeSubstitutes.TryGetValue(workOrder.PlantGrade, out var higherGrade))
        {
            if (!(exclude316L0For316H0 && string.Equals(higherGrade, "316L0", StringComparison.OrdinalIgnoreCase)))
            {
                eligibleGrades.Add(higherGrade);
            }
        }

        // 改制可用库存（计划不再锁定/预留批次）
        var query = _context.InventoryBatches
            .AsNoTracking()
            .Where(b => b.RemainingWeight > 0
                && eligibleGrades.Contains(b.PlantGrade));

        // 物料名称筛选
        query = reworkType switch
        {
            ReworkType.EmptyDrawing or ReworkType.FewerPass => query.Where(b =>
                InventoryMaterialTypes.EmptyDrawingReworkUsable.Contains(b.MaterialType)
                || (b.MaterialType == InventoryMaterialTypes.SemiFinished && !b.IsLinkedToWorkOrder)
                || (b.MaterialType == InventoryMaterialTypes.DefectSemi && b.LiabilityType == LiabilityTypeKeys.FactoryDepartment)
                || (b.MaterialType == InventoryMaterialTypes.DefectFinished && b.LiabilityType == LiabilityTypeKeys.FactoryDepartment)
                || (b.MaterialType == InventoryMaterialTypes.DefectWIP && b.LiabilityType == LiabilityTypeKeys.FactoryDepartment)),
            ReworkType.ManualSelect => query.Where(b =>
                !InventoryMaterialTypes.ManualSelectReworkExcluded.Contains(b.MaterialType)),
            _ => query.Where(b => false) // 未知类型返回空
        };

        var batches = await query.ToListAsync();

        // 计算各类型边界条件
        var odMin = reworkType switch
        {
            ReworkType.EmptyDrawing => Math.Round(calculatedOd * emptyDrawingOdLower, 3),
            ReworkType.FewerPass => Math.Round(calculatedOd * fewerPassOdLower, 3),
            _ => 0m // ManualSelect: 不限外径
        };
        var odMax = reworkType switch
        {
            ReworkType.EmptyDrawing => Math.Round(calculatedOd * odUpper, 3),
            ReworkType.FewerPass => Math.Round(calculatedOd * odUpper, 3),
            _ => decimal.MaxValue // ManualSelect: 外径上限无限制
        };

        var wtMin = reworkType switch
        {
            ReworkType.EmptyDrawing => Math.Round(calculatedWt * emptyDrawingWtLower, 3),
            ReworkType.FewerPass => Math.Round(calculatedWt * fewerPassWtLower, 3),
            ReworkType.ManualSelect => Math.Round(calculatedWt, 3),
            _ => 0m
        };
        var wtMax = reworkType switch
        {
            ReworkType.EmptyDrawing => Math.Round(calculatedWt * emptyDrawingWtUpper, 3),
            ReworkType.FewerPass => Math.Round(calculatedWt * fewerPassWtUpper, 3),
            _ => decimal.MaxValue // ManualSelect: 不限壁厚上限
        };

        var minUnitWeight = Math.Round(requiredUnitWeight * minUnitWeightRatio, 3);

        var available = batches
            .Where(b =>
            {
                // 外径/壁厚条件：有实际规格则从中解析，否则从名义规格解析
                var specForBatch = b.ActualSpecification ?? b.Specification;
                var batchOd = SpecificationParser.ParseOuterDiameter(specForBatch);
                var batchWt = SpecificationParser.ParseWallThickness(specForBatch);
                if (batchOd == null || batchWt == null)
                    return false;
                if (reworkType != ReworkType.ManualSelect && (batchOd < odMin || batchOd > odMax))
                    return false;
                if (batchWt < wtMin || batchWt > wtMax)
                    return false;

                // 单支重量条件
                if (b.UnitWeight.HasValue)
                {
                    if (b.UnitWeight < minUnitWeight)
                        return false;
                }

                return true;
            })
            .Select(b => new AvailableInventoryBatchDto
            {
                Id = b.Id,
                InventoryBatchNo = b.InventoryBatchNo,
                MaterialType = EnumHelper.TryParse<MaterialType>(b.MaterialType),
                PlantGrade = b.PlantGrade,
                Specification = b.Specification,
                ActualSpecification = b.ActualSpecification,
                LengthStatus = EnumHelper.TryParse<LengthStatus>(b.LengthStatus),
                MinLength = b.MinLength,
                MaxLength = b.MaxLength,
                RemainingQuantity = b.RemainingQuantity,
                RemainingWeight = b.RemainingWeight,
                UnitWeight = b.UnitWeight,
                ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
                LocationArea = b.LocationArea,
                LocationRack = b.LocationRack,
            })
            .ToList();

        return available;
    }

    #endregion

    #region 圆棒穿孔计划

    public async Task<List<RoundBarPiercingPlanDto>> GetPiercingPlansAsync(int workOrderId)
    {
        var plans = await _context.RoundBarPiercingPlans
            .Where(p => p.WorkOrderId == workOrderId)
            .OrderByDescending(p => p.CreatedTime)
            .ToListAsync();

        return plans.Select(p => p.ToDto()).ToList();
    }

    public async Task<RoundBarPiercingPlanDto> GetPiercingPlanByIdAsync(int id)
    {
        var plan = await _context.RoundBarPiercingPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("圆棒穿孔计划不存在");
        return plan.ToDto();
    }

    public async Task<RoundBarPiercingPlanDto> CreatePiercingPlanAsync(CreateRoundBarPiercingPlanRequest request)
    {
        var workOrder = await _context.WorkOrders.FindAsync(request.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        // 非定尺: 支数不能为空
        if (workOrder.LengthStatus == LengthStatus.NonFixed && request.RequiredPieces == null)
            throw new BusinessException("非定尺模式下需求支数为必填");

        // 执行测算
        var calc = await CalculateInternalAsync(workOrder, new CreatePurchaseSemiPlanRequest
        {
            AdjustedWallThickness = request.AdjustedWallThickness,
            YieldRate = request.YieldRate,
            InputMultiple = request.InputMultiple,
            QualifiedRate = request.QualifiedRate
        });

        var plan = new RoundBarPiercingPlan
        {
            WorkOrderId = request.WorkOrderId,
            PlanDate = request.PlanDate,
            AdjustedWallThickness = request.AdjustedWallThickness,
            YieldRate = request.YieldRate,
            InputMultiple = request.InputMultiple,
            QualifiedRate = request.QualifiedRate,
            Density = calc.Density,
            UnitWeight = calc.UnitWeight,
            RawUnitWeight = calc.RawUnitWeight,
            PlantGrade = request.PlantGrade,
            RawMaterialType = request.RawMaterialType,
            RoundBarSpec = request.RoundBarSpec,
            PiercingSpec = request.PiercingSpec,
            RequiredUnitWeight = request.RequiredUnitWeight,
            RequiredPieces = request.RequiredPieces,
            RequiredWeight = request.RequiredWeight,
            RequiredDate = request.RequiredDate,
            Remark = request.Remark,
        };

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 无生产模式不可提交（工艺工量需生产模式内算）
                EnsureProcessGroupsNotEmpty(request.ProcessGroups, "圆棒穿孔计划必须填写生产模式");

                _context.RoundBarPiercingPlans.Add(plan);
                await _context.SaveChangesAsync();

                // 保存生产模式
                if (request.ProcessGroups is { Count: > 0 })
                {
                    int seq = 1;
                    foreach (var pg in request.ProcessGroups)
                    {
                        _context.PiercingPlanProcessGroups.Add(new PiercingPlanProcessGroup
                        {
                            RoundBarPiercingPlanId = plan.Id,
                            SequenceNumber = seq++,
                            ProcessName = pg.ProcessName,
                            ManufacturingSpec = pg.ManufacturingSpec,
                            OuterDiameterTolerance = pg.OuterDiameterTolerance,
                            WallThicknessTolerance = pg.WallThicknessTolerance,
                            ManufacturingLength = pg.ManufacturingLength,
                            CuttingTreatment = pg.CuttingTreatment,
                            InnerDieSpec = pg.InnerDieSpec,
                            HeatTreatmentTemp = pg.HeatTreatmentTemp,
                            HeatTreatmentSoak = pg.HeatTreatmentSoak,
                            Remark = pg.Remark,
                            ColdRolling = pg.ColdRolling,
                            OilPipeCut = pg.OilPipeCut,
                            Degrease = pg.Degrease,
                            EmulsionWash = pg.EmulsionWash,
                            UltrasonicWash = pg.UltrasonicWash,
                            ClothPolish = pg.ClothPolish,
                            BrightAnnealing = pg.BrightAnnealing,
                            Solution = pg.Solution,
                            Straighten = pg.Straighten,
                            CutToLength = pg.CutToLength,
                            ThicknessMeasure = pg.ThicknessMeasure,
                            Pickle = pg.Pickle,
                            OuterPolish = pg.OuterPolish,
                            InnerPolish = pg.InnerPolish,
                            InnerGrinding = pg.InnerGrinding,
                            OuterSpotGrinding = pg.OuterSpotGrinding,
                            SandBlasting = pg.SandBlasting,
                            ShotBlasting = pg.ShotBlasting,
                            Inspection = pg.Inspection,
                            WeldingHead = pg.WeldingHead,
                            Welding = pg.Welding,
                            Lubrication = pg.Lubrication,
                            Packing = pg.Packing,
                            Warehouse = pg.Warehouse,
                            Extra1 = pg.Extra1,
                            Extra2 = pg.Extra2,
                            PMIInspection = pg.PMIInspection,
                            Endoscopy = pg.Endoscopy,
                            HydrostaticPressure = pg.HydrostaticPressure,
                            UnderwaterPneumatic = pg.UnderwaterPneumatic,
                            EddyCurrent = pg.EddyCurrent,
                            Ultrasonic = pg.Ultrasonic,
                            PortColoring = pg.PortColoring
                        });
                    }
                    await _context.SaveChangesAsync();
                }

                // 从生产模式计算工艺周期
                var pierceGroups = await _context.PiercingPlanProcessGroups
                    .Where(g => g.RoundBarPiercingPlanId == plan.Id)
                    .ToListAsync();
                var pierceSections = new List<(string, int)>();
                foreach (var pg in pierceGroups)
                {
                    pierceSections.AddRange(ExtractSections(
                        pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash,
                        pg.UltrasonicWash, pg.ClothPolish, pg.BrightAnnealing, pg.Solution,
                        pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                        pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding,
                        pg.SandBlasting, pg.ShotBlasting, pg.Inspection, pg.WeldingHead,
                        pg.Welding, pg.Lubrication, pg.Packing, pg.Warehouse,
                        pg.Extra1, pg.Extra2,
                        pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                        pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure,
                        pg.UnderwaterPneumatic, pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring));
                }
                var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
                plan.StandardCycle = CalculateStandardCycleFromSections(pierceSections, dayMap);
                if (plan.StandardCycle == 0)
                    throw new BusinessException("工艺周期计算失败：生产模式工段数据不完整，无法计算工艺周期");
                _context.Entry(plan).Property(e => e.StandardCycle).IsModified = true;
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(request.WorkOrderId);

        _logger.LogInformation("创建圆棒穿孔计划成功: 工单ID {WorkOrderId}, 圆棒规格 {Spec}, 穿孔规格 {Piercing}, 重量 {Weight}",
            request.WorkOrderId, request.RoundBarSpec, request.PiercingSpec, request.RequiredWeight);

        return plan.ToDto();
    }

    public async Task<RoundBarPiercingPlanDto> UpdatePiercingPlanAsync(int id, UpdateRoundBarPiercingPlanRequest request)
    {
        var plan = await _context.RoundBarPiercingPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("圆棒穿孔计划不存在");

        var workOrder = await _context.WorkOrders.FindAsync(plan.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("关联工单不存在");

        // 非定尺: 支数不能为空
        if (workOrder.LengthStatus == LengthStatus.NonFixed && request.RequiredPieces == null)
            throw new BusinessException("非定尺模式下需求支数为必填");

        // 执行测算
        var calc = await CalculateInternalAsync(workOrder, new CreatePurchaseSemiPlanRequest
        {
            AdjustedWallThickness = request.AdjustedWallThickness,
            YieldRate = request.YieldRate,
            InputMultiple = request.InputMultiple,
            QualifiedRate = request.QualifiedRate
        });

        // 更新字段
        plan.PlanDate = request.PlanDate;
        plan.AdjustedWallThickness = request.AdjustedWallThickness;
        plan.YieldRate = request.YieldRate;
        plan.InputMultiple = request.InputMultiple;
        plan.QualifiedRate = request.QualifiedRate;
        plan.Density = calc.Density;
        plan.UnitWeight = calc.UnitWeight;
        plan.RawUnitWeight = calc.RawUnitWeight;
        plan.PlantGrade = request.PlantGrade;
        plan.RawMaterialType = request.RawMaterialType;
        plan.RoundBarSpec = request.RoundBarSpec;
        plan.PiercingSpec = request.PiercingSpec;
        plan.RequiredUnitWeight = request.RequiredUnitWeight;
        plan.RequiredPieces = request.RequiredPieces;
        plan.RequiredWeight = request.RequiredWeight;
        plan.RequiredDate = request.RequiredDate;
        plan.Remark = request.Remark;

        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                // 无生产模式不可提交（工艺工量需生产模式内算）
                EnsureProcessGroupsNotEmpty(request.ProcessGroups, "圆棒穿孔计划必须填写生产模式");

                // 全量替换生产模式
                var existingGroups = await _context.PiercingPlanProcessGroups
                    .Where(g => g.RoundBarPiercingPlanId == id)
                    .ToListAsync();
                _context.PiercingPlanProcessGroups.RemoveRange(existingGroups);

                if (request.ProcessGroups is { Count: > 0 })
                {
                    int seq = 1;
                    foreach (var pg in request.ProcessGroups)
                    {
                        _context.PiercingPlanProcessGroups.Add(new PiercingPlanProcessGroup
                        {
                            RoundBarPiercingPlanId = id,
                            SequenceNumber = seq++,
                            ProcessName = pg.ProcessName,
                            ManufacturingSpec = pg.ManufacturingSpec,
                            OuterDiameterTolerance = pg.OuterDiameterTolerance,
                            WallThicknessTolerance = pg.WallThicknessTolerance,
                            ManufacturingLength = pg.ManufacturingLength,
                            CuttingTreatment = pg.CuttingTreatment,
                            InnerDieSpec = pg.InnerDieSpec,
                            HeatTreatmentTemp = pg.HeatTreatmentTemp,
                            HeatTreatmentSoak = pg.HeatTreatmentSoak,
                            Remark = pg.Remark,
                            ColdRolling = pg.ColdRolling,
                            OilPipeCut = pg.OilPipeCut,
                            Degrease = pg.Degrease,
                            EmulsionWash = pg.EmulsionWash,
                            UltrasonicWash = pg.UltrasonicWash,
                            ClothPolish = pg.ClothPolish,
                            BrightAnnealing = pg.BrightAnnealing,
                            Solution = pg.Solution,
                            Straighten = pg.Straighten,
                            CutToLength = pg.CutToLength,
                            ThicknessMeasure = pg.ThicknessMeasure,
                            Pickle = pg.Pickle,
                            OuterPolish = pg.OuterPolish,
                            InnerPolish = pg.InnerPolish,
                            InnerGrinding = pg.InnerGrinding,
                            OuterSpotGrinding = pg.OuterSpotGrinding,
                            SandBlasting = pg.SandBlasting,
                            ShotBlasting = pg.ShotBlasting,
                            Inspection = pg.Inspection,
                            WeldingHead = pg.WeldingHead,
                            Welding = pg.Welding,
                            Lubrication = pg.Lubrication,
                            Packing = pg.Packing,
                            Warehouse = pg.Warehouse,
                            Extra1 = pg.Extra1,
                            Extra2 = pg.Extra2,
                            PMIInspection = pg.PMIInspection,
                            Endoscopy = pg.Endoscopy,
                            HydrostaticPressure = pg.HydrostaticPressure,
                            UnderwaterPneumatic = pg.UnderwaterPneumatic,
                            EddyCurrent = pg.EddyCurrent,
                            Ultrasonic = pg.Ultrasonic,
                            PortColoring = pg.PortColoring
                        });
                    }
                }

                await _context.SaveChangesAsync();

                // 从生产模式重新计算工艺周期
                var pierceGroups = await _context.PiercingPlanProcessGroups
                    .Where(g => g.RoundBarPiercingPlanId == id)
                    .ToListAsync();
                var pierceSections = new List<(string, int)>();
                foreach (var pg in pierceGroups)
                {
                    pierceSections.AddRange(ExtractSections(
                        pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash,
                        pg.UltrasonicWash, pg.ClothPolish, pg.BrightAnnealing, pg.Solution,
                        pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                        pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding,
                        pg.SandBlasting, pg.ShotBlasting, pg.Inspection, pg.WeldingHead,
                        pg.Welding, pg.Lubrication, pg.Packing, pg.Warehouse,
                        pg.Extra1, pg.Extra2,
                        pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                        pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure,
                        pg.UnderwaterPneumatic, pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring));
                }
                var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
                plan.StandardCycle = CalculateStandardCycleFromSections(pierceSections, dayMap);
                if (plan.StandardCycle == 0)
                    throw new BusinessException("工艺周期计算失败：生产模式工段数据不完整，无法计算工艺周期");
                _context.Entry(plan).Property(e => e.StandardCycle).IsModified = true;
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(plan.WorkOrderId);

        _logger.LogInformation("更新圆棒穿孔计划成功: ID {Id}, 工单ID {WorkOrderId}, 圆棒规格 {Spec}",
            id, plan.WorkOrderId, request.RoundBarSpec);

        return plan.ToDto();
    }

    public async Task DeletePiercingPlanAsync(int id)
    {
        var plan = await _context.RoundBarPiercingPlans.FindAsync(id);
        if (plan == null)
            throw new BusinessException("圆棒穿孔计划不存在");

        var workOrderId = plan.WorkOrderId;
        var transaction = await _context.Database.BeginTransactionAsync();
        using (transaction)
        {
            try
            {
                _context.RoundBarPiercingPlans.Remove(plan);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        await RefreshReadModelAsync(workOrderId);

        _logger.LogInformation("删除圆棒穿孔计划成功: ID {Id}", id);
    }

    #endregion

    #region 用料测算

    public async Task<MaterialCalculateResult> CalculateAsync(MaterialCalculateRequest request)
    {
        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == request.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        return await CalculateInternalAsync(workOrder, new CreatePurchaseSemiPlanRequest
        {
            AdjustedWallThickness = request.AdjustedWallThickness,
            YieldRate = request.YieldRate,
            InputMultiple = request.InputMultiple,
            QualifiedRate = request.QualifiedRate
        });
    }

    /// <summary>
    /// 内部测算逻辑
    /// </summary>
    private async Task<MaterialCalculateResult> CalculateInternalAsync(
        WoEntity workOrder, CreatePurchaseSemiPlanRequest request)
    {
        var result = new MaterialCalculateResult();

        // 1. 查询密度（从牌号对表按工厂牌号查找）
        var gradeMapping = await _context.StandardGradeMappings
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.PlantGrade == workOrder.PlantGrade);
        result.Density = gradeMapping?.Density ?? 7.93m; // 默认密度

        // 从配置表读取默认长度
        var pipeLength = await GetConfigAsync("LengthDefault", "PipeLength", 6000m);

        // 2. 解析外径
        var odOrNull = SpecificationParser.ParseOuterDiameter(workOrder.Specification);

        // 3. 单米重量(kg/m) = π × 密度 × 调整壁厚 × (外径 - 调整壁厚) / 1000
        var adjustedWT = request.AdjustedWallThickness;
        if (odOrNull.HasValue)
        {
            result.UnitWeightPerMeter = Math.Round(
                (decimal)Math.PI * result.Density * adjustedWT * (odOrNull.Value - adjustedWT) / 1000m, 6);
        }

        // 4. 非定尺：不计算单重
        if (workOrder.LengthStatus == LengthStatus.NonFixed)
        {
            return result;
        }

        // 5. 成品单重(kg/支) = 单米重量 × 最大长度(m) / 1000
        var maxLengthM = (workOrder.MaxLength ?? (int)pipeLength) / 1000m;
        result.UnitWeight = Math.Round(result.UnitWeightPerMeter * maxLengthM, 3);

        // 6. 原料单重(kg/支，页面显示为「需求单重」) = 成品单重 ÷ (成材率/100) × 每支产出
        //    四舍五入保留 1 位小数（与写入侧 WeightRoundingHelper 的 1 位重量口径一致，
        //    避免测算结果显示 3 位、落库后被收敛成 1 位的前后不一致）
        if (request.YieldRate > 0)
        {
            var yieldDecimal = request.YieldRate / 100m;
            result.RawUnitWeight = WeightRoundingHelper.Round(
                result.UnitWeight.Value / yieldDecimal * request.InputMultiple);
        }

        // 7. 原料支数 = ROUND(总支数 ÷ 每支产出 ÷ (正品率/100), 0)
        if (request.QualifiedRate > 0 && request.InputMultiple > 0)
        {
            var qualifiedDecimal = request.QualifiedRate / 100m;
            result.RequiredPieces = (int)Math.Round(
                workOrder.TotalQuantity / (decimal)request.InputMultiple / qualifiedDecimal);
        }

        // 8. 原料重量(kg，页面显示为「需求重量」) = 原料单重 × 原料支数
        //    四舍五入取整（无小数位）；基于上一步已收敛到 1 位的原料单重计算，页面显示与落库值一致
        if (result.RawUnitWeight.HasValue && result.RequiredPieces.HasValue)
        {
            result.RequiredWeight = Math.Round(
                result.RawUnitWeight.Value * result.RequiredPieces.Value, 0, MidpointRounding.AwayFromZero);
        }

        return result;
    }

    #endregion

    #region 计划状态

    private async Task RefreshReadModelAsync(int workOrderId)
    {
        try
        {
            var wo = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => w.Id == workOrderId)
                .Select(w => new { w.SalesOrderNo, w.WorkOrderNo })
                .FirstOrDefaultAsync();

            if (wo != null && !string.IsNullOrEmpty(wo.SalesOrderNo))
            {
                await _readModelRefreshService.RefreshBySalesOrderAsync(wo.SalesOrderNo);
                await TryRefreshExecutionSummaryAsync(wo.WorkOrderNo);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读模型刷新失败（不影响主流程）: WorkOrderId={WorkOrderId}", workOrderId);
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

    #endregion

    #region 打印

    public async Task<byte[]> PrintSemiPlanAsync(int planId)
    {
        var plan = await _context.PurchaseSemiPlans.FindAsync(planId);
        if (plan == null)
            throw new BusinessException("原料采购计划不存在");

        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == plan.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        return MaterialPlanPrintHelper.GenerateSemiPlanPdf(plan, workOrder);
    }

    public async Task<byte[]> PrintFinishedPlanAsync(int planId)
    {
        var plan = await _context.PurchaseFinishedPlans.FindAsync(planId);
        if (plan == null)
            throw new BusinessException("成品采购计划不存在");

        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == plan.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        return MaterialPlanPrintHelper.GenerateFinishPlanPdf(plan, workOrder);
    }

    public async Task<byte[]> PrintPiercingPlanAsync(int planId)
    {
        var plan = await _context.RoundBarPiercingPlans.FindAsync(planId);
        if (plan == null)
            throw new BusinessException("圆棒穿孔计划不存在");

        var workOrder = await _context.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(wo => wo.Id == plan.WorkOrderId);
        if (workOrder == null)
            throw new BusinessException("工单不存在");

        return MaterialPlanPrintHelper.GeneratePiercingPlanPdf(plan, workOrder);
    }

    public async Task<byte[]> PrintSelectedPlansAsync(MaterialPlanBatchPrintRequest request)
    {
        var workOrderIds = request.WorkOrderIds;
        if (workOrderIds.Length == 0)
            throw new BusinessException("请选择工单");

        // 批量查询工单，避免 N+1
        var workOrders = await _context.WorkOrders.AsNoTracking()
            .Where(wo => workOrderIds.Contains(wo.Id))
            .ToDictionaryAsync(wo => wo.Id);

        // 按计划类型批量查询，固定最多 3 次数据库查询
        var semiItems = new List<(PurchaseSemiPlan, WoEntity)>();
        var finishItems = new List<(PurchaseFinishedPlan, WoEntity)>();
        var piercingItems = new List<(RoundBarPiercingPlan, WoEntity)>();

        if (request.IncludeSemi)
        {
            var plans = await _context.PurchaseSemiPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();
            semiItems = plans
                .Where(p => workOrders.ContainsKey(p.WorkOrderId))
                .Select(p => (p, workOrders[p.WorkOrderId]))
                .ToList();
        }

        if (request.IncludeFinish)
        {
            var plans = await _context.PurchaseFinishedPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();
            finishItems = plans
                .Where(p => workOrders.ContainsKey(p.WorkOrderId))
                .Select(p => (p, workOrders[p.WorkOrderId]))
                .ToList();
        }

        if (request.IncludeRoundBarPiercing)
        {
            var plans = await _context.RoundBarPiercingPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();
            piercingItems = plans
                .Where(p => workOrders.ContainsKey(p.WorkOrderId))
                .Select(p => (p, workOrders[p.WorkOrderId]))
                .ToList();
        }

        // 按计划类型生成汇总文档
        var documents = new List<IDocument>();

        if (semiItems.Any())
            documents.Add(MaterialPlanPrintHelper.CreateBatchSemiPlanDocument(semiItems));
        if (finishItems.Any())
            documents.Add(MaterialPlanPrintHelper.CreateBatchFinishPlanDocument(finishItems));
        if (piercingItems.Any())
            documents.Add(MaterialPlanPrintHelper.CreateBatchPiercingPlanDocument(piercingItems));

        if (documents.Count == 0)
            throw new BusinessException("没有找到符合条件的计划");

        if (documents.Count == 1)
            return documents[0].GeneratePdf();

        return Document.Merge(documents).GeneratePdf();
    }

    #endregion

    // ========== 仓库出库工单号回填 ==========

    public async Task<List<InventoryPlanWorkOrderDto>> GetInventoryPlanWorkOrdersAsync(IEnumerable<string> inventoryBatchNos)
    {
        var batchNos = inventoryBatchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (batchNos.Count == 0) return new List<InventoryPlanWorkOrderDto>();

        // 只认同「已计划 / 已确认」的计划；已取消、已完成不出现在自动填充范围
        var rows = await _context.InventoryPlans.AsNoTracking()
            .Where(p => (p.PlanStatus == InventoryPlanStatus.Planned || p.PlanStatus == InventoryPlanStatus.Confirmed)
                     && batchNos.Contains(p.InventoryBatchNo))
            .Join(_context.InventoryBatches.AsNoTracking(),
                p => p.InventoryBatchNo,
                b => b.InventoryBatchNo,
                (p, b) => new { b.InventoryBatchNo, p.WorkOrderId })
            .Join(_context.WorkOrders.AsNoTracking(),
                x => x.WorkOrderId,
                w => w.Id,
                (x, w) => new { x.InventoryBatchNo, w.WorkOrderNo })
            .Where(x => x.WorkOrderNo != null && x.WorkOrderNo != "")
            .ToListAsync();

        // 同一批次命中多个工单 → 不填（歧义交给人工），批次号/工单号内存比较忽略大小写
        return rows
            .GroupBy(x => x.InventoryBatchNo, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var workOrderNos = g.Select(x => x.WorkOrderNo!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return workOrderNos.Count == 1
                    ? new InventoryPlanWorkOrderDto
                    {
                        InventoryBatchNo = g.First().InventoryBatchNo,
                        WorkOrderNo = workOrderNos[0]
                    }
                    : null;
            })
            .Where(x => x != null)
            .Cast<InventoryPlanWorkOrderDto>()
            .ToList();
    }

}

#region Mapping Extensions

internal static class MaterialPlanMappingExtensions
{
    public static PurchaseSemiPlanDto ToDto(this PurchaseSemiPlan entity)
    {
        return new PurchaseSemiPlanDto
        {
            Id = entity.Id,
            WorkOrderId = entity.WorkOrderId,
            PlanDate = entity.PlanDate,
            AdjustedWallThickness = entity.AdjustedWallThickness,
            YieldRate = entity.YieldRate,
            InputMultiple = entity.InputMultiple,
            QualifiedRate = entity.QualifiedRate,
            Density = entity.Density,
            UnitWeight = entity.UnitWeight,
            RawUnitWeight = entity.RawUnitWeight,
            PlantGrade = entity.PlantGrade,
            RawMaterialType = entity.RawMaterialType,
            RawMaterialSpec = entity.RawMaterialSpec,
            RequiredUnitWeight = entity.RequiredUnitWeight,
            RequiredPieces = entity.RequiredPieces,
            RequiredWeight = entity.RequiredWeight,
            RequiredDate = entity.RequiredDate,
            Remark = entity.Remark,
            StandardCycle = entity.StandardCycle,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy
        };
    }

    public static RoundBarPiercingPlanDto ToDto(this RoundBarPiercingPlan entity)
    {
        return new RoundBarPiercingPlanDto
        {
            Id = entity.Id,
            WorkOrderId = entity.WorkOrderId,
            PlanDate = entity.PlanDate,
            AdjustedWallThickness = entity.AdjustedWallThickness,
            YieldRate = entity.YieldRate,
            InputMultiple = entity.InputMultiple,
            QualifiedRate = entity.QualifiedRate,
            Density = entity.Density,
            UnitWeight = entity.UnitWeight,
            RawUnitWeight = entity.RawUnitWeight,
            PlantGrade = entity.PlantGrade,
            RawMaterialType = entity.RawMaterialType,
            RoundBarSpec = entity.RoundBarSpec,
            PiercingSpec = entity.PiercingSpec,
            RequiredUnitWeight = entity.RequiredUnitWeight,
            RequiredPieces = entity.RequiredPieces,
            RequiredWeight = entity.RequiredWeight,
            RequiredDate = entity.RequiredDate,
            Remark = entity.Remark,
            StandardCycle = entity.StandardCycle,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy
        };
    }

    public static PurchaseFinishedPlanDto ToDto(this PurchaseFinishedPlan entity)
    {
        return new PurchaseFinishedPlanDto
        {
            Id = entity.Id,
            WorkOrderId = entity.WorkOrderId,
            PlanDate = entity.PlanDate,
            ProductType = entity.ProductType,
            RequiredPiece = entity.RequiredPiece,
            RequiredWeight = entity.RequiredWeight,
            InputMultiple = entity.InputMultiple,
            RequiredDate = entity.RequiredDate,
            Remark = entity.Remark,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            OuterDiameterNegative = entity.OuterDiameterNegative,
            OuterDiameterPositive = entity.OuterDiameterPositive,
            WallThicknessNegative = entity.WallThicknessNegative,
            WallThicknessPositive = entity.WallThicknessPositive,
            LengthStatus = entity.LengthStatus,
            MinLength = entity.MinLength,
            MaxLength = entity.MaxLength,
            DeliveryState = entity.DeliveryState,
            DeliveryStateAppendix = entity.DeliveryStateAppendix,
            StandardCycle = entity.StandardCycle
        };
    }

}


#endregion
