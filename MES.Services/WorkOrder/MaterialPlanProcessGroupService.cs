using Microsoft.EntityFrameworkCore;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Core.Exceptions;
using System.Linq.Expressions;

namespace MES.Services.WorkOrder;

public class MaterialPlanProcessGroupService : IMaterialPlanProcessGroupService
{
    private readonly AppDbContext _context;

    public MaterialPlanProcessGroupService(AppDbContext context)
    {
        _context = context;
    }

    private static readonly Expression<Func<SemiPlanProcessGroup, MaterialPlanProcessGroupDto>> SemiToDtoExpr = e => new MaterialPlanProcessGroupDto
    {
        Id = e.Id,
        SequenceNumber = e.SequenceNumber,
        ProcessName = e.ProcessName,
        ManufacturingSpec = e.ManufacturingSpec,
        OuterDiameterTolerance = e.OuterDiameterTolerance,
        WallThicknessTolerance = e.WallThicknessTolerance,
        ManufacturingLength = e.ManufacturingLength,
        CuttingTreatment = e.CuttingTreatment,
        InnerDieSpec = e.InnerDieSpec,
        HeatTreatmentTemp = e.HeatTreatmentTemp,
        HeatTreatmentSoak = e.HeatTreatmentSoak,
        Remark = e.Remark,
        ColdRolling = e.ColdRolling,
        OilPipeCut = e.OilPipeCut,
        Degrease = e.Degrease,
        EmulsionWash = e.EmulsionWash,
        UltrasonicWash = e.UltrasonicWash,
        ClothPolish = e.ClothPolish,
        BrightAnnealing = e.BrightAnnealing,
        Solution = e.Solution,
        Straighten = e.Straighten,
        CutToLength = e.CutToLength,
        ThicknessMeasure = e.ThicknessMeasure,
        Pickle = e.Pickle,
        OuterPolish = e.OuterPolish,
        InnerPolish = e.InnerPolish,
        InnerGrinding = e.InnerGrinding,
        OuterSpotGrinding = e.OuterSpotGrinding,
        SandBlasting = e.SandBlasting,
        ShotBlasting = e.ShotBlasting,
        Inspection = e.Inspection,
        WeldingHead = e.WeldingHead,
        Welding = e.Welding,
        Lubrication = e.Lubrication,
        Packing = e.Packing,
        Warehouse = e.Warehouse,
        Extra1 = e.Extra1,
        Extra2 = e.Extra2,
        // 6 个库内自定义工段（2026-09-27 提升为一等工段）
        ColdDraw = e.ColdDraw,
        EndCutting = e.EndCutting,
        InspectionSpare1 = e.InspectionSpare1,
        InspectionSpare2 = e.InspectionSpare2,
        Chamfering = e.Chamfering,
        OtherDeformation = e.OtherDeformation,
        PMIInspection = e.PMIInspection,
        Endoscopy = e.Endoscopy,
        HydrostaticPressure = e.HydrostaticPressure,
        UnderwaterPneumatic = e.UnderwaterPneumatic,
        EddyCurrent = e.EddyCurrent,
        Ultrasonic = e.Ultrasonic,
        PortColoring = e.PortColoring,
        CreatedTime = e.CreatedTime,
        CreatedBy = e.CreatedBy
    };
    private static readonly Expression<Func<PiercingPlanProcessGroup, MaterialPlanProcessGroupDto>> PiercingToDtoExpr = e => new MaterialPlanProcessGroupDto
    {
        Id = e.Id,
        SequenceNumber = e.SequenceNumber,
        ProcessName = e.ProcessName,
        ManufacturingSpec = e.ManufacturingSpec,
        OuterDiameterTolerance = e.OuterDiameterTolerance,
        WallThicknessTolerance = e.WallThicknessTolerance,
        ManufacturingLength = e.ManufacturingLength,
        CuttingTreatment = e.CuttingTreatment,
        InnerDieSpec = e.InnerDieSpec,
        HeatTreatmentTemp = e.HeatTreatmentTemp,
        HeatTreatmentSoak = e.HeatTreatmentSoak,
        Remark = e.Remark,
        ColdRolling = e.ColdRolling,
        OilPipeCut = e.OilPipeCut,
        Degrease = e.Degrease,
        EmulsionWash = e.EmulsionWash,
        UltrasonicWash = e.UltrasonicWash,
        ClothPolish = e.ClothPolish,
        BrightAnnealing = e.BrightAnnealing,
        Solution = e.Solution,
        Straighten = e.Straighten,
        CutToLength = e.CutToLength,
        ThicknessMeasure = e.ThicknessMeasure,
        Pickle = e.Pickle,
        OuterPolish = e.OuterPolish,
        InnerPolish = e.InnerPolish,
        InnerGrinding = e.InnerGrinding,
        OuterSpotGrinding = e.OuterSpotGrinding,
        SandBlasting = e.SandBlasting,
        ShotBlasting = e.ShotBlasting,
        Inspection = e.Inspection,
        WeldingHead = e.WeldingHead,
        Welding = e.Welding,
        Lubrication = e.Lubrication,
        Packing = e.Packing,
        Warehouse = e.Warehouse,
        Extra1 = e.Extra1,
        Extra2 = e.Extra2,
        // 6 个库内自定义工段（2026-09-27 提升为一等工段）
        ColdDraw = e.ColdDraw,
        EndCutting = e.EndCutting,
        InspectionSpare1 = e.InspectionSpare1,
        InspectionSpare2 = e.InspectionSpare2,
        Chamfering = e.Chamfering,
        OtherDeformation = e.OtherDeformation,
        PMIInspection = e.PMIInspection,
        Endoscopy = e.Endoscopy,
        HydrostaticPressure = e.HydrostaticPressure,
        UnderwaterPneumatic = e.UnderwaterPneumatic,
        EddyCurrent = e.EddyCurrent,
        Ultrasonic = e.Ultrasonic,
        PortColoring = e.PortColoring,
        CreatedTime = e.CreatedTime,
        CreatedBy = e.CreatedBy
    };

    public async Task<List<MaterialPlanProcessGroupDto>> GetByPlanAsync(int planType, int planId)
    {
        return planType switch
        {
            1 => await _context.SemiPlanProcessGroups
                .AsNoTracking()
                .Where(e => e.PurchaseSemiPlanId == planId)
                .OrderBy(e => e.SequenceNumber)
                .Select(SemiToDtoExpr)
                .ToListAsync(),

            4 => await _context.PiercingPlanProcessGroups
                .AsNoTracking()
                .Where(e => e.RoundBarPiercingPlanId == planId)
                .OrderBy(e => e.SequenceNumber)
                .Select(PiercingToDtoExpr)
                .ToListAsync(),

            _ => throw new BusinessException($"无效的用料计划类型: {planType}")
        };
    }

}
