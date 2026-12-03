using MES.Core.Constants;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;

namespace MES.Services.Extensions;

/// <summary>
/// ProcessGroup 的扩展方法，用于替代散落在各 Service 中的重复 switch 映射。
/// </summary>
public static class ProcessGroupExtensions
{
    /// <summary>
    /// 根据工段名（Key/规范中文/别名均可）从生产模式中获取对应的执行序号。
    /// 入参先经 SectionKeys.ToKey 归一为稳定 Key 再匹配。
    /// </summary>
    public static int? GetSectionSequence(this ProcessGroup pg, string? sectionName)
    {
        var key = SectionKeys.ToKey(sectionName);
        if (key == null) return null;
        return key switch
        {
            SectionKeys.ColdRolling => pg.ColdRolling,
            SectionKeys.OilPipeCut => pg.OilPipeCut,
            SectionKeys.Degrease => pg.Degrease,
            SectionKeys.EmulsionWash => pg.EmulsionWash,
            SectionKeys.UltrasonicWash => pg.UltrasonicWash,
            SectionKeys.ClothPolish => pg.ClothPolish,
            SectionKeys.BrightAnnealing => pg.BrightAnnealing,
            SectionKeys.Solution => pg.Solution,
            SectionKeys.Straighten => pg.Straighten,
            SectionKeys.CutToLength => pg.CutToLength,
            SectionKeys.ThicknessMeasure => pg.ThicknessMeasure,
            SectionKeys.Pickle => pg.Pickle,
            SectionKeys.OuterPolish => pg.OuterPolish,
            SectionKeys.InnerPolish => pg.InnerPolish,
            SectionKeys.InnerGrinding => pg.InnerGrinding,
            SectionKeys.OuterSpotGrinding => pg.OuterSpotGrinding,
            SectionKeys.SandBlasting => pg.SandBlasting,
            SectionKeys.ShotBlasting => pg.ShotBlasting,
            SectionKeys.Inspection => pg.Inspection,
            SectionKeys.WeldingHead => pg.WeldingHead,
            SectionKeys.Welding => pg.Welding,
            SectionKeys.Lubrication => pg.Lubrication,
            SectionKeys.Packing => pg.Packing,
            SectionKeys.Warehouse => pg.Warehouse,
            SectionKeys.Extra1 => pg.Extra1,
            SectionKeys.Extra2 => pg.Extra2,
            // 库内自定义工段（6 项；2026-09-27 提升为一等工段）
            SectionKeys.ColdDraw => pg.ColdDraw,
            SectionKeys.EndCutting => pg.EndCutting,
            SectionKeys.InspectionSpare1 => pg.InspectionSpare1,
            SectionKeys.InspectionSpare2 => pg.InspectionSpare2,
            SectionKeys.Chamfering => pg.Chamfering,
            // 其它变形（2026-10-14 新增）
            SectionKeys.OtherDeformation => pg.OtherDeformation,
            // 检验项（7 项；第 8 项「表检」= Inspection，见上）
            SectionKeys.PMIInspection => pg.PMIInspection,
            SectionKeys.Endoscopy => pg.Endoscopy,
            SectionKeys.HydrostaticPressure => pg.HydrostaticPressure,
            SectionKeys.UnderwaterPneumatic => pg.UnderwaterPneumatic,
            SectionKeys.EddyCurrent => pg.EddyCurrent,
            SectionKeys.Ultrasonic => pg.Ultrasonic,
            SectionKeys.PortColoring => pg.PortColoring,
            _ => null
        };
    }

    /// <summary>
    /// 将工段步骤号写回生产模式对应列（<see cref="GetSectionSequence"/> 的逆操作）。
    /// 入参先经 SectionKeys.ToKey 归一为稳定 Key，未知工段不写。
    /// 供生产模式工段步骤号连续化重排使用。
    /// </summary>
    public static void SetSectionNumber(this ProcessGroup pg, string? sectionName, int sequence)
    {
        var key = SectionKeys.ToKey(sectionName);
        if (key == null) return;
        switch (key)
        {
            case SectionKeys.ColdRolling: pg.ColdRolling = sequence; break;
            case SectionKeys.OilPipeCut: pg.OilPipeCut = sequence; break;
            case SectionKeys.Degrease: pg.Degrease = sequence; break;
            case SectionKeys.EmulsionWash: pg.EmulsionWash = sequence; break;
            case SectionKeys.UltrasonicWash: pg.UltrasonicWash = sequence; break;
            case SectionKeys.ClothPolish: pg.ClothPolish = sequence; break;
            case SectionKeys.BrightAnnealing: pg.BrightAnnealing = sequence; break;
            case SectionKeys.Solution: pg.Solution = sequence; break;
            case SectionKeys.Straighten: pg.Straighten = sequence; break;
            case SectionKeys.CutToLength: pg.CutToLength = sequence; break;
            case SectionKeys.ThicknessMeasure: pg.ThicknessMeasure = sequence; break;
            case SectionKeys.Pickle: pg.Pickle = sequence; break;
            case SectionKeys.OuterPolish: pg.OuterPolish = sequence; break;
            case SectionKeys.InnerPolish: pg.InnerPolish = sequence; break;
            case SectionKeys.InnerGrinding: pg.InnerGrinding = sequence; break;
            case SectionKeys.OuterSpotGrinding: pg.OuterSpotGrinding = sequence; break;
            case SectionKeys.SandBlasting: pg.SandBlasting = sequence; break;
            case SectionKeys.ShotBlasting: pg.ShotBlasting = sequence; break;
            case SectionKeys.Inspection: pg.Inspection = sequence; break;
            case SectionKeys.WeldingHead: pg.WeldingHead = sequence; break;
            case SectionKeys.Welding: pg.Welding = sequence; break;
            case SectionKeys.Lubrication: pg.Lubrication = sequence; break;
            case SectionKeys.Packing: pg.Packing = sequence; break;
            case SectionKeys.Warehouse: pg.Warehouse = sequence; break;
            case SectionKeys.Extra1: pg.Extra1 = sequence; break;
            case SectionKeys.Extra2: pg.Extra2 = sequence; break;
            case SectionKeys.ColdDraw: pg.ColdDraw = sequence; break;
            case SectionKeys.EndCutting: pg.EndCutting = sequence; break;
            case SectionKeys.InspectionSpare1: pg.InspectionSpare1 = sequence; break;
            case SectionKeys.InspectionSpare2: pg.InspectionSpare2 = sequence; break;
            case SectionKeys.Chamfering: pg.Chamfering = sequence; break;
            case SectionKeys.OtherDeformation: pg.OtherDeformation = sequence; break;
            case SectionKeys.PMIInspection: pg.PMIInspection = sequence; break;
            case SectionKeys.Endoscopy: pg.Endoscopy = sequence; break;
            case SectionKeys.HydrostaticPressure: pg.HydrostaticPressure = sequence; break;
            case SectionKeys.UnderwaterPneumatic: pg.UnderwaterPneumatic = sequence; break;
            case SectionKeys.EddyCurrent: pg.EddyCurrent = sequence; break;
            case SectionKeys.Ultrasonic: pg.Ultrasonic = sequence; break;
            case SectionKeys.PortColoring: pg.PortColoring = sequence; break;
            default: break;
        }
    }

    /// <summary>
    /// 判断工段名（英文 Key / 规范中文 / 别名均可）是否属于 8 个检验项。
    /// 全仓「这是不是检验」的统一判定出口；入参先经 <see cref="SectionKeys.ToKey"/> 归一，
    /// 因此中文「表检」与英文 "Inspection" 等价。
    /// </summary>
    public static bool IsInspectionItem(string? sectionName)
        => InspectionItemDefs.IsInspectionItemField(SectionKeys.ToKey(sectionName));

    /// <summary>
    /// 取生产模式的「检验点」= 该组 8 个检验项中执行序号最大者。
    /// 检验项恒排在全部生产工段之后，故最大序号即该组的检验环节。
    /// 该组不含任何检验项时返回 null。
    /// </summary>
    public static (string SectionKey, int SequenceNumber)? GetInspectionPoint(this ProcessGroup pg)
    {
        (string SectionKey, int SequenceNumber)? best = null;
        foreach (var key in InspectionItemDefs.Keys)
        {
            var seq = pg.GetSectionSequence(key);
            if (!seq.HasValue) continue;
            if (best == null || seq.Value > best.Value.SequenceNumber)
                best = (key, seq.Value);
        }
        return best;
    }

    /// <summary>
    /// 获取生产模式中所有非空工段（含序号），按执行顺序排序
    /// </summary>
    public static List<(string SectionName, int SequenceNumber)> GetNonEmptySections(this ProcessGroup pg)
    {
        var result = new List<(string SectionName, int SequenceNumber)>(SectionDefs.All.Length);

        void AddIfHasValue(int? value, string name)
        {
            if (value.HasValue)
                result.Add((name, value.Value));
        }

        AddIfHasValue(pg.ColdRolling, SectionDefs.ColdRolling);
        AddIfHasValue(pg.OilPipeCut, SectionDefs.OilPipeCut);
        AddIfHasValue(pg.Degrease, SectionDefs.Degrease);
        AddIfHasValue(pg.EmulsionWash, SectionDefs.EmulsionWash);
        AddIfHasValue(pg.UltrasonicWash, SectionDefs.UltrasonicWash);
        AddIfHasValue(pg.ClothPolish, SectionDefs.ClothPolish);
        AddIfHasValue(pg.BrightAnnealing, SectionDefs.BrightAnnealing);
        AddIfHasValue(pg.Solution, SectionDefs.Solution);
        AddIfHasValue(pg.Straighten, SectionDefs.Straighten);
        AddIfHasValue(pg.CutToLength, SectionDefs.CutToLength);
        AddIfHasValue(pg.ThicknessMeasure, SectionDefs.ThicknessMeasure);
        AddIfHasValue(pg.Pickle, SectionDefs.Pickle);
        AddIfHasValue(pg.OuterPolish, SectionDefs.OuterPolish);
        AddIfHasValue(pg.InnerPolish, SectionDefs.InnerPolish);
        AddIfHasValue(pg.InnerGrinding, SectionDefs.InnerGrinding);
        AddIfHasValue(pg.OuterSpotGrinding, SectionDefs.OuterSpotGrinding);
        AddIfHasValue(pg.SandBlasting, SectionDefs.SandBlasting);
        AddIfHasValue(pg.ShotBlasting, SectionDefs.ShotBlasting);
        AddIfHasValue(pg.Inspection, SectionDefs.Inspection);
        AddIfHasValue(pg.WeldingHead, SectionDefs.WeldingHead);
        AddIfHasValue(pg.Welding, SectionDefs.Welding);
        AddIfHasValue(pg.Lubrication, SectionDefs.Lubrication);
        AddIfHasValue(pg.Packing, SectionDefs.Packing);
        AddIfHasValue(pg.Warehouse, SectionDefs.Warehouse);
        AddIfHasValue(pg.Extra1, SectionDefs.Extra1);
        AddIfHasValue(pg.Extra2, SectionDefs.Extra2);
        AddIfHasValue(pg.ColdDraw, SectionDefs.ColdDraw);
        AddIfHasValue(pg.EndCutting, SectionDefs.EndCutting);
        AddIfHasValue(pg.InspectionSpare1, SectionDefs.InspectionSpare1);
        AddIfHasValue(pg.InspectionSpare2, SectionDefs.InspectionSpare2);
        AddIfHasValue(pg.Chamfering, SectionDefs.Chamfering);
        AddIfHasValue(pg.OtherDeformation, SectionDefs.OtherDeformation);
        AddIfHasValue(pg.PMIInspection, SectionDefs.PMIInspection);
        AddIfHasValue(pg.Endoscopy, SectionDefs.Endoscopy);
        AddIfHasValue(pg.HydrostaticPressure, SectionDefs.HydrostaticPressure);
        AddIfHasValue(pg.UnderwaterPneumatic, SectionDefs.UnderwaterPneumatic);
        AddIfHasValue(pg.EddyCurrent, SectionDefs.EddyCurrent);
        AddIfHasValue(pg.Ultrasonic, SectionDefs.Ultrasonic);
        AddIfHasValue(pg.PortColoring, SectionDefs.PortColoring);

        return result.OrderBy(s => s.SequenceNumber).ToList();
    }

    /// <summary>
    /// 获取生产模式中所有非空工段的稳定 Key（含序号），按执行顺序排序。
    /// 供存储值校验/派生写入使用（记录/批次 SectionName 存英文 Key）。
    /// </summary>
    public static List<(string SectionKey, int SequenceNumber)> GetNonEmptySectionKeys(this ProcessGroup pg)
        => pg.GetNonEmptySections()
            .Select(s => (SectionKeys.ToKey(s.SectionName)!, s.SequenceNumber))
            .Where(x => x.Item1 != null)
            .ToList();

    /// <summary>
    /// 构建批次的「全局工位号」映射：按生产模式行序（SequenceNumber）依次遍历，
    /// 每个非空工段占一个全局工位，编号从 1 连续递增。
    /// 生产模式内部的工段序号现在各自从 1 开始（组内顺序），跨模式比较
    /// （当前工段/下一工段/剩余工量/流转判定/计划目标序）必须换算成本全局工位号。
    /// 键 = (生产模式Id, 工段 Key)。
    /// </summary>
    public static Dictionary<(int ProcessGroupId, string SectionKey), int> BuildGlobalSectionSequenceMap(
        this IEnumerable<ProcessGroup> processGroups)
    {
        var map = new Dictionary<(int, string), int>();
        var running = 0;
        foreach (var pg in processGroups.OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id))
        {
            foreach (var (sectionKey, _) in pg.GetNonEmptySectionKeys())
            {
                running++;
                map[(pg.Id, sectionKey)] = running;
            }
        }
        return map;
    }

    /// <summary>
    /// 从 <see cref="BuildGlobalSectionSequenceMap"/> 的映射中取全局工位号。
    /// 工段名先经 <see cref="SectionKeys.ToKey"/> 归一；不在该生产模式内时返回 null。
    /// <para>
    /// 2026-11-02：存量检验记录可能存的是老枚举名 <c>VisualInspection</c>，
    /// 再经 <see cref="InspectionItemDefs.ToSectionKey"/> 兜底归一为工段 Key（表检），
    /// 与检验记录列表/打印同一出口 —— 否则「有记录但进度卡/流转判定匹配不上」。
    /// </para>
    /// </summary>
    public static int? GetGlobalSectionSequence(
        this Dictionary<(int ProcessGroupId, string SectionKey), int> map,
        int processGroupId,
        string? sectionName)
    {
        var key = SectionKeys.ToKey(sectionName) ?? InspectionItemDefs.ToSectionKey(sectionName);
        if (key == null || !SectionKeys.IsKey(key)) return null;
        return map.TryGetValue((processGroupId, key), out var seq) ? seq : null;
    }

    /// <summary>
    /// 从 <see cref="BuildGlobalSectionSequenceMap"/> 的映射中按全局工位号反查 (生产模式Id, 工段 Key)。
    /// 全局工位号是 1..N 的双射（每个非空工段恰好占一号），故反查结果唯一；
    /// 序号不在映射内时返回 null。供「目标序 → 目标生产模式/工段/执行规格」的反套使用。
    /// </summary>
    public static (int ProcessGroupId, string SectionKey)? ResolveByGlobalSequence(
        this Dictionary<(int ProcessGroupId, string SectionKey), int> map,
        int sequence)
    {
        foreach (var kv in map)
            if (kv.Value == sequence) return kv.Key;
        return null;
    }

    /// <summary>
    /// 枚举委外区间 [起始, 截止]（全局工位号闭区间）内的所有工位，按全局序号升序返回。
    /// 多工段允许跨生产模式，故按全局工位号展开；单工段时返回仅含起始工位。
    /// 起止任一不在批次映射内、或截止早于起始时返回空列表。
    /// </summary>
    public static List<(int ProcessGroupId, string SectionKey)> EnumerateSectionRange(
        this Dictionary<(int ProcessGroupId, string SectionKey), int> map,
        int startProcessGroupId,
        string? startSection,
        int endProcessGroupId,
        string? endSection)
    {
        var startSeq = map.GetGlobalSectionSequence(startProcessGroupId, startSection);
        var endSeq = map.GetGlobalSectionSequence(endProcessGroupId, endSection);
        if (startSeq == null || endSeq == null || endSeq.Value < startSeq.Value) return new();
        return map
            .Where(kv => kv.Value >= startSeq.Value && kv.Value <= endSeq.Value)
            .OrderBy(kv => kv.Value)
            .Select(kv => kv.Key)
            .ToList();
    }
}
