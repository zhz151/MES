using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities.Batch;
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

        // 产类预判（英文 Key）：随解析结果返回供展示；扫码页已不再据此分流切割参数（定尺明细对所有产类开放）
        var productStatus = ProductStatusHelper.Calculate(
            group.ProcessName, group.ManufacturingSpec, batch.ManufacturingItem, groups, batch.Specification);

        return await BuildResultAsync(batch, groups, group, productStatus);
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

        // 当前位置建议（巡检按批次自动定位）：当前工段未完工 → 在产当前工段；已完工/未开工 → 待产下一工段
        var suggestion = BatchPositionHelper.Resolve(
            batch.CurrentGroupName,
            batch.CurrentSectionName,
            batch.CurrentSectionCompleted,
            batch.NextSectionName,
            groups);

        return new ScanBatchResolveResultDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            Status = batch.Status,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            TagNo = batch.TagNo,
            UnitWeight = unitWeight,
            CurrentOutsource = batch.CurrentOutsource,
            SuggestedProcessGroupId = suggestion.ProcessGroupId,
            SuggestedSectionKey = suggestion.SectionKey,
            SuggestedIsPending = suggestion.IsPending,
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

    /// <summary>
    /// 构建解析结果。2026-12-13：自动算重取数与「生产记录新建」统一口径 ——
    /// 同时下发该生产模式「最近一次轧拉坯称重」与「理论支数/理论重量」，前端变形三工段优先取称重、无称重取理论。
    /// </summary>
    private async Task<ScanResolveResultDto> BuildResultAsync(
        ProductionBatch batch, List<ProcessGroup> groups, ProcessGroup group, string productStatus)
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

        // 理论重量：第 1 道 = 批次现有效原料重量，第 i 道按加工损耗率递减（参数缺省 2.5%）
        int? theoreticalSectionWeight = null;
        if (batch.CurrentValidWeight.HasValue)
        {
            var groupDiscountRate = await _context.ConfigParameters.AsNoTracking()
                .Where(c => c.Category == "ProcessingDiscount" && c.ParamKey == "GroupDiscountRate")
                .Select(c => (decimal?)c.ParamValue)
                .FirstOrDefaultAsync() ?? 0.025m;

            theoreticalSectionWeight = ProcessDiscountCalculator
                .Compute(groups, batch.CurrentValidWeight.Value, groupDiscountRate)
                .FirstOrDefault(s => s.ProcessGroupId == group.Id)?.TheoreticalWeight;
        }

        // 理论投入支数：批次现有效支数 × 本模式之前各生产模式断切倍率累乘
        int? theoreticalSectionQuantity = batch.CurrentValidQty is > 0
            ? ProcessDiscountCalculator.ComputeTheoreticalQuantity(groups, group, batch.CurrentValidQty.Value)
            : null;

        // 轧拉坯称重：该批次 + 该生产模式；跨天可多次称重，取最近一次（与生产记录新建页/委外自动填充一致）
        var weighing = await _context.BatchWeighings.AsNoTracking()
            .Where(w => w.ProductionBatchId == batch.Id && w.ProcessGroupId == group.Id)
            .OrderByDescending(w => w.WeighDate)
            .ThenByDescending(w => w.Id)
            .Select(w => new { w.Quantity, w.Weight })
            .FirstOrDefaultAsync();

        // 各工段的自动回填支数 / 重量 / 单支重（2026-12-13 支数锚点模型，2026-12-14 增补第 5 类）：
        // 投料 / 称重 / 断切 / 定尺 / 过程检流转支数，取距本工段最近且不晚于它的锚点。
        // 断切/定尺本行取「前序锚点 × 本模式断切倍率」作切后支数建议；定尺重量 = 支数 × 成品口径单支重。
        // 无实测锚点时按理论兜底。
        var batchRecords = await _context.ProductionRecords.AsNoTracking()
            .Where(r => r.ProductionBatchId == batch.Id)
            .ToListAsync();
        var batchWeighings = await _context.BatchWeighings.AsNoTracking()
            .Where(w => w.ProductionBatchId == batch.Id)
            .ToListAsync();
        var batchInspections = await _context.QualityInspectionRecords.AsNoTracking()
            .Where(q => q.ProductionBatchId == batch.Id)
            .ToListAsync();

        var suggestedUnitWeight = QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, unitWeight);

        var sectionAutoQuantities = new Dictionary<string, int>(StringComparer.Ordinal);
        var sectionAutoWeights = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var sectionAutoUnitWeights = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var sectionAnchorQuantities = new Dictionary<string, int>(StringComparer.Ordinal);
        var sectionAnchorWeights = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var field in SectionFields)
        {
            var value = GetSectionValue(group, field);
            if (!value.HasValue) continue;

            var isBranch = QuantityAnchorResolver.IsQuantityChangeSection(field);

            var anchor = QuantityAnchorResolver.Resolve(
                batch, groups, batchRecords, batchWeighings, group.Id, field,
                inspections: batchInspections);

            int? qty;
            int? preQty;
            decimal? preWeight;
            if (anchor.HasAnchor)
            {
                // 投料锚点是批次「原始投料」，未经前序工序损耗 / 断切倍率 → 投影为本道次理论值；
                // 称重 / 断切 / 定尺 为实测锚点，原样使用（与生产记录新建页同口径）。
                if (string.Equals(anchor.Source, QuantityAnchorResolver.SourceInput, StringComparison.Ordinal)
                    && theoreticalSectionQuantity is > 0
                    && theoreticalSectionWeight.HasValue)
                {
                    preQty = theoreticalSectionQuantity;
                    preWeight = theoreticalSectionWeight;
                }
                else
                {
                    preQty = anchor.Quantity;
                    preWeight = anchor.Weight;
                }
                qty = isBranch
                    ? QuantityAnchorResolver.SuggestBranchQuantity(preQty, group)
                    : preQty;
            }
            else
            {
                preQty = theoreticalSectionQuantity;
                preWeight = theoreticalSectionWeight;
                qty = isBranch
                    ? QuantityAnchorResolver.SuggestTheoreticalQuantity(group, theoreticalSectionQuantity, field)
                    : theoreticalSectionQuantity;
            }

            decimal? weight;
            if (isBranch)
            {
                // 断切/定尺：整数倍切分，切后单支重 = 切前单支重 ÷ N，重量随支数下降（切损不入批次重量）
                var split = WeightAutoFillHelper.SplitBranchWeight(qty, preQty, preWeight);
                weight = split.Weight ?? preWeight;
            }
            else
            {
                weight = preWeight;
            }

            if (preQty.HasValue) sectionAnchorQuantities[field] = preQty.Value;
            if (preWeight.HasValue) sectionAnchorWeights[field] = preWeight.Value;
            if (qty.HasValue) sectionAutoQuantities[field] = qty.Value;
            if (weight.HasValue) sectionAutoWeights[field] = weight.Value;
            if (qty is > 0 && weight.HasValue)
                sectionAutoUnitWeights[field] = weight.Value / qty.Value;
        }

        // 已报工记录条数：变形三工段允许多条，进入表单时提示以防止分批报工重复录入（2026-12-13）
        var reportedRecordCount = await _context.ProductionRecords.AsNoTracking()
            .CountAsync(r => r.ProductionBatchId == batch.Id && r.ProcessGroupId == group.Id);

        return new ScanResolveResultDto
        {
            ProductionBatchNo = batch.ProductionBatchNo,
            PlantGrade = batch.PlantGrade,
            ProcessGroupId = group.Id,
            ProcessName = group.ProcessName,
            ManufacturingSpec = group.ManufacturingSpec,
            AvailableSections = availableSections,
            UnitWeight = unitWeight,
            WeighingQuantity = weighing?.Quantity,
            WeighingWeight = weighing?.Weight,
            TheoreticalSectionQuantity = theoreticalSectionQuantity,
            TheoreticalSectionWeight = theoreticalSectionWeight,
            SectionAutoQuantities = sectionAutoQuantities,
            SectionAutoWeights = sectionAutoWeights,
            SectionAutoUnitWeights = sectionAutoUnitWeights,
            SectionAnchorQuantities = sectionAnchorQuantities,
            SectionAnchorWeights = sectionAnchorWeights,
            SuggestedUnitWeight = suggestedUnitWeight,
            InputQuantity = batch.InputQuantity,
            InputWeight = batch.InputWeight,
            ProductionRatio = batch.ProductionRatio,
            ProductStatus = productStatus,
            ReportedRecordCount = reportedRecordCount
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
