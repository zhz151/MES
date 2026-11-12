using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.Helpers;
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
using MES.Core.Enums;
using MES.Core.Exceptions;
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
using MES.Core.Constants;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;

namespace MES.Services.Infrastructure;

/// <summary>
/// 扫码执行服务实现
/// </summary>
public class ScanService : IScanService
{
    private readonly AppDbContext _context;

    /// <summary>
    /// ProcessGroup 属性名 → 工段中文名映射（从 SectionDefs 引用）
    /// </summary>
    private static readonly Dictionary<string, string> SectionNameMap = SectionDefs.PropertyToName;

    /// <summary>
    /// ProcessGroup 中涉及的属性名字段列表（从 SectionDefs 引用）
    /// </summary>
    private static readonly string[] SectionFields = SectionDefs.PropertyNames;

    public ScanService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ScanResolveResultDto> ResolveAsync(string batchNo, int processGroupId)
    {
        var batch = await FindBatchAsync(batchNo);

        // 加载批次全部生产模式：产类预判（ProductStatusHelper）需比对成品规格生产模式/荒管处理组等
        var groups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .ToListAsync();

        var group = groups.FirstOrDefault(pg => pg.Id == processGroupId)
            ?? throw new BusinessException($"未找到生产模式（ID={processGroupId}）");

        // 产类预判（英文 Key）：扫码切割参数按此分流显示（成品→成切参数、荒管→平头数）
        var productStatus = ProductStatusHelper.Calculate(
            group.ProcessName, group.ManufacturingSpec, batch.ManufacturingItem, groups, batch.Specification);

        return BuildResult(batch, group, productStatus);
    }

    public async Task<ScanBatchResolveResultDto> GetBatchProcessGroupsAsync(string batchNo)
    {
        var batch = await FindBatchAsync(batchNo);

        var groups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .OrderBy(pg => pg.SequenceNumber)
            .ToListAsync();

        var groupOptions = groups.Select(g => new ProcessGroupOption
        {
            Id = g.Id,
            SequenceNumber = g.SequenceNumber,
            ProcessName = g.ProcessName,
            ManufacturingSpec = g.ManufacturingSpec,
            SectionNames = GetAvailableSectionNames(g),
            // 检验项 8 项任一有值即为检验生产模式（「表检」= Inspection，其余 7 项见 SectionDefs）
            IsInspectionGroup = g.Inspection.HasValue || g.PMIInspection.HasValue
                || g.Endoscopy.HasValue || g.HydrostaticPressure.HasValue || g.UnderwaterPneumatic.HasValue
                || g.EddyCurrent.HasValue || g.Ultrasonic.HasValue || g.PortColoring.HasValue
        }).ToList();

        // 计算单支重量（总重量/总支数，Round 4），用于扫码自动算重（同 BuildResult 口径）
        decimal? unitWeight = null;
        if (batch.TotalQuantity > 0)
        {
            var weight = batch.CurrentValidWeight ?? batch.TotalWeight;
            unitWeight = Math.Round(weight / batch.TotalQuantity, 4);
        }

        return new ScanBatchResolveResultDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            Status = batch.Status,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            TagNo = batch.TagNo,
            UnitWeight = unitWeight,
            ProcessGroups = groupOptions
        };
    }

    /// <summary>
    /// 获取生产模式中非 null 工段的中文名称列表
    /// </summary>
    private static List<string> GetAvailableSectionNames(ProcessGroup group)
    {
        var names = new List<string>();
        foreach (var field in SectionFields)
        {
            var value = GetSectionValue(group, field);
            if (value.HasValue)
            {
                var name = SectionNameMap.GetValueOrDefault(field, field);
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
        }
        return names;
    }

    public async Task<ScanEquipmentResolveResultDto> ResolveEquipmentAsync(string equipmentCode)
    {
        var equipment = await _context.Equipment
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.EquipmentCode == equipmentCode)
            ?? throw new BusinessException($"未找到设备：{equipmentCode}");

        return new ScanEquipmentResolveResultDto
        {
            EquipmentId = equipment.Id,
            EquipmentCode = equipment.EquipmentCode,
            EquipmentName = equipment.EquipmentName,
            Location = equipment.Location,
            RelatedSection = equipment.RelatedSection,
            ModelNumber = equipment.ModelNumber,
        };
    }

    private async Task<ProductionBatch> FindBatchAsync(string batchNo)
    {
        return await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo)
            ?? throw new BusinessException($"未找到批次：{batchNo}");
    }

    private static ScanResolveResultDto BuildResult(ProductionBatch batch, ProcessGroup group, string productStatus)
    {
        var availableSections = new List<SectionOption>();
        foreach (var field in SectionFields)
        {
            var value = GetSectionValue(group, field);
            if (value.HasValue)
            {
                availableSections.Add(new SectionOption
                {
                    SectionName = SectionNameMap.GetValueOrDefault(field, field),
                    SequenceNumber = value.Value
                });
            }
        }

        availableSections = availableSections.OrderBy(s => s.SequenceNumber).ToList();

        // 计算单支重量（总重量/总支数），用于扫码自动算重
        decimal? unitWeight = null;
        if (batch.TotalQuantity > 0)
        {
            var weight = batch.CurrentValidWeight ?? batch.TotalWeight;
            unitWeight = Math.Round(weight / batch.TotalQuantity, 4);
        }

        return new ScanResolveResultDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            PlantGrade = batch.PlantGrade,
            ProcessGroupId = group.Id,
            ProcessName = group.ProcessName,
            ManufacturingSpec = group.ManufacturingSpec,
            AvailableSections = availableSections,
            UnitWeight = unitWeight,
            ProductStatus = productStatus
        };
    }

    private static int? GetSectionValue(ProcessGroup group, string fieldName)
    {
        return fieldName switch
        {
            "ColdRolling" => group.ColdRolling,
            nameof(ProcessGroup.OilPipeCut) => group.OilPipeCut,
            nameof(ProcessGroup.Degrease) => group.Degrease,
            nameof(ProcessGroup.EmulsionWash) => group.EmulsionWash,
            nameof(ProcessGroup.UltrasonicWash) => group.UltrasonicWash,
            nameof(ProcessGroup.ClothPolish) => group.ClothPolish,
            nameof(ProcessGroup.BrightAnnealing) => group.BrightAnnealing,
            nameof(ProcessGroup.Solution) => group.Solution,
            nameof(ProcessGroup.Straighten) => group.Straighten,
            "CutToLength" => group.CutToLength,
            nameof(ProcessGroup.ThicknessMeasure) => group.ThicknessMeasure,
            nameof(ProcessGroup.Pickle) => group.Pickle,
            nameof(ProcessGroup.OuterPolish) => group.OuterPolish,
            nameof(ProcessGroup.InnerPolish) => group.InnerPolish,
            nameof(ProcessGroup.InnerGrinding) => group.InnerGrinding,
            nameof(ProcessGroup.OuterSpotGrinding) => group.OuterSpotGrinding,
            nameof(ProcessGroup.SandBlasting) => group.SandBlasting,
            nameof(ProcessGroup.ShotBlasting) => group.ShotBlasting,
            nameof(ProcessGroup.Inspection) => group.Inspection,
            nameof(ProcessGroup.WeldingHead) => group.WeldingHead,
            nameof(ProcessGroup.Welding) => group.Welding,
            nameof(ProcessGroup.Lubrication) => group.Lubrication,
            nameof(ProcessGroup.Packing) => group.Packing,
            nameof(ProcessGroup.Warehouse) => group.Warehouse,
            nameof(ProcessGroup.Extra1) => group.Extra1,
            nameof(ProcessGroup.Extra2) => group.Extra2,
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            nameof(ProcessGroup.ColdDraw) => group.ColdDraw,
            "EndCutting" => group.EndCutting,
            "InspectionSpare1" => group.InspectionSpare1,
            "InspectionSpare2" => group.InspectionSpare2,
            nameof(ProcessGroup.Chamfering) => group.Chamfering,
            nameof(ProcessGroup.OtherDeformation) => group.OtherDeformation,
            nameof(ProcessGroup.PMIInspection) => group.PMIInspection,
            nameof(ProcessGroup.Endoscopy) => group.Endoscopy,
            nameof(ProcessGroup.HydrostaticPressure) => group.HydrostaticPressure,
            nameof(ProcessGroup.UnderwaterPneumatic) => group.UnderwaterPneumatic,
            nameof(ProcessGroup.EddyCurrent) => group.EddyCurrent,
            nameof(ProcessGroup.Ultrasonic) => group.Ultrasonic,
            nameof(ProcessGroup.PortColoring) => group.PortColoring,
            _ => null
        };
    }
}
