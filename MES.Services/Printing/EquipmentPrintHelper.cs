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
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Services.Printing;

/// <summary>
/// 设备台账 PDF 打印模板（复用 TablePrintHelper）
/// </summary>
public static class EquipmentPrintHelper
{
    /// <summary>
    /// 按指定列定义生成PDF（用于前端按可见列打印）
    /// </summary>
    public static byte[] GenerateBatchPdf(List<EquipmentListDto> equipments, List<PrintColumnDef> columns,
        Dictionary<string, string>? processNameMap = null, Dictionary<string, string>? sectionNameMap = null)
    {
        var items = equipments.Select(m =>
        {
            var dict = new Dictionary<string, object>
            {
                ["Id"] = m.Id,
                ["EquipmentCode"] = m.EquipmentCode ?? "",
                ["EquipmentShortName"] = m.EquipmentShortName ?? "",
                ["EquipmentName"] = m.EquipmentName ?? "",
                ["ModelNumber"] = m.ModelNumber ?? "",
                ["TechnicalParams"] = m.TechnicalParams ?? "",
                ["Manufacturer"] = m.Manufacturer ?? "",
                ["InstallationDate"] = m.InstallationDate?.ToString("yyyy-MM-dd") ?? "",
                ["Remark"] = m.Remark ?? "",
                ["Location"] = m.Location ?? "",
                ["RelatedSection"] = JoinDisplayNames(m.RelatedSection, sectionNameMap),
                ["RelatedProcessKey"] = JoinDisplayNames(m.RelatedProcessKey, processNameMap),
                ["NeedInspection"] = m.NeedInspection,
                ["InspectionPerson"] = m.InspectionPerson ?? "",
                ["InspectionCycleDays"] = m.InspectionCycleDays,
                ["LastInspectionDate"] = m.LastInspectionDate?.ToString("yyyy-MM-dd") ?? "",
                ["InspectionStatus"] = EnumHelper.GetDisplayName(typeof(EquipmentTaskStatus), m.InspectionStatus),
                ["NeedMaintenance"] = m.NeedMaintenance,
                ["MaintPerson"] = m.MaintPerson ?? "",
                ["MaintCycleDays"] = m.MaintCycleDays,
                ["LastMaintDate"] = m.LastMaintDate?.ToString("yyyy-MM-dd") ?? "",
                ["MaintStatus"] = EnumHelper.GetDisplayName(typeof(EquipmentTaskStatus), m.MaintStatus),
                ["LastRepairDate"] = m.LastRepairDate?.ToString("yyyy-MM-dd") ?? "",
                ["LifecycleStatus"] = EnumHelper.GetDisplayName(typeof(LifecycleStatus), m.LifecycleStatus),
                ["UsageType"] = EnumHelper.GetDisplayName(typeof(UsageType), m.UsageType),
                ["RunningStatus"] = EnumHelper.GetDisplayName(typeof(RunningStatus), m.RunningStatus),
                ["CreatedTime"] = m.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
                ["UpdatedTime"] = m.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
            };
            return dict;
        }).ToList();

        return TablePrintHelper.GeneratePdf("设备台账列表", items, columns);
    }

    /// <summary>
    /// 多值串（关联工段/关联生产模式 = 英文 Key 逗号串）按项映射中文显示名，
    /// 未命中映射的项原样输出，以「、」连接。
    /// </summary>
    private static string JoinDisplayNames(string? raw, Dictionary<string, string>? nameMap)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var parts = raw.Split(new[] { ',', '，', '、', ';', '；' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return string.Empty;
        return string.Join("、", parts.Select(p =>
            nameMap != null && nameMap.TryGetValue(p, out var name) ? name : p));
    }
}
