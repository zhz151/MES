using MES.Core.Constants;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
namespace MES.Core.DTOs.Equipment;

/// <summary>
/// 设备列表 DTO（全字段）
/// </summary>
public class EquipmentListDto
{
    public int Id { get; set; }
    public string EquipmentCode { get; set; } = null!;
    public string? EquipmentShortName { get; set; }
    public string EquipmentName { get; set; } = null!;
    public string? ModelNumber { get; set; }
    public string? TechnicalParams { get; set; }
    public string? Manufacturer { get; set; }
    public DateTime? InstallationDate { get; set; }
    public string? Remark { get; set; }
    public string Location { get; set; } = string.Empty;
    public string? RelatedSection { get; set; }
    public string? RelatedProcessKey { get; set; }

    // 点检
    public bool NeedInspection { get; set; }
    public string? InspectionPerson { get; set; }
    public int InspectionCycleDays { get; set; }
    public DateTime? LastInspectionDate { get; set; }
    public EquipmentTaskStatus InspectionStatus { get; set; }  // 查询时实时计算

    // 保养
    public bool NeedMaintenance { get; set; }
    public string? MaintPerson { get; set; }
    public int MaintCycleDays { get; set; }
    public DateTime? LastMaintDate { get; set; }
    public EquipmentTaskStatus MaintStatus { get; set; }  // 查询时实时计算

    // 维修
    public DateTime? LastRepairDate { get; set; }

    // 状态
    public LifecycleStatus LifecycleStatus { get; set; }
    public UsageType UsageType { get; set; }
    public RunningStatus RunningStatus { get; set; }  // 物化存储

    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 设备详情 DTO（保留向后兼容，内容同 ListDto）
/// </summary>
public class EquipmentDetailDto : EquipmentListDto
{
}

/// <summary>设备台账提醒：待点检/待保养逾期设备（卡片用精简字段）</summary>
public class EquipmentAttentionItemDto
{
    public int Id { get; set; }
    public string EquipmentCode { get; set; } = null!;
    /// <summary>设备名称（简写优先）</summary>
    public string EquipmentName { get; set; } = null!;
    public string Location { get; set; } = string.Empty;
    /// <summary>最近点检/保养日（从未执行则为 null）</summary>
    public DateTime? LastDate { get; set; }
    /// <summary>点检/保养周期（天）</summary>
    public int CycleDays { get; set; }
    /// <summary>点检/保养负责人</summary>
    public string? Person { get; set; }
}

/// <summary>设备台账提醒汇总：待点检 + 待保养（均为逾期）</summary>
public class EquipmentAttentionSummaryDto
{
    public int OverdueInspectionCount { get; set; }
    public List<EquipmentAttentionItemDto> OverdueInspectionItems { get; set; } = new();
    public int OverdueMaintCount { get; set; }
    public List<EquipmentAttentionItemDto> OverdueMaintItems { get; set; } = new();
}

/// <summary>
/// 设备下拉选项 DTO（精简字段）。
///
/// 用途：维修工单建单页的设备选择（<c>GET api/equipment/options</c>，仅需登录）；
/// 以及生产记录 / 检验记录的「生产设备」受控下拉（按「关联工段 + 关联生产模式」过滤）。
/// 存在理由：「设备维修」域自 2026-09-16 起整域仅需登录，而全字段台账
/// <c>GET api/equipment/all</c> 仍受 EquipmentView 控制 → 建单页若直连 all，
/// 现场岗会 403 静默失效（下拉空白、无报错）。
/// ⚠️ 只放「选设备 + 按工段/生产模式过滤」必需的字段，勿顺手加字段把它变成台账副本。
/// </summary>
public class EquipmentOptionDto
{
    public int Id { get; set; }
    public string EquipmentCode { get; set; } = null!;
    /// <summary>设备简写（下拉显示优先，空则回退 EquipmentName）</summary>
    public string? EquipmentShortName { get; set; }
    public string EquipmentName { get; set; } = null!;
    public string Location { get; set; } = string.Empty;
    /// <summary>关联工段（英文 Key 逗号分隔串；空 = 不关联任何工段）</summary>
    public string? RelatedSection { get; set; }
    /// <summary>关联生产模式（英文 Key 逗号分隔串；空 = 适用于全部生产模式）</summary>
    public string? RelatedProcessKey { get; set; }
}

/// <summary>
/// 创建设备请求
/// </summary>
public class CreateEquipmentRequest
{
    public string EquipmentCode { get; set; } = null!;
    public string? EquipmentShortName { get; set; }
    public string EquipmentName { get; set; } = null!;
    public string? ModelNumber { get; set; }
    public string? TechnicalParams { get; set; }
    public string? Manufacturer { get; set; }
    public DateTime? InstallationDate { get; set; }
    public string? Remark { get; set; }
    public string Location { get; set; } = string.Empty;
    public string? RelatedSection { get; set; }
    public string? RelatedProcessKey { get; set; }

    // 点检
    public bool NeedInspection { get; set; }
    public string? InspectionPerson { get; set; }
    public int InspectionCycleDays { get; set; } = EquipmentDefaults.InspectionCycleDays;

    // 保养
    public bool NeedMaintenance { get; set; }
    public string? MaintPerson { get; set; }
    public int MaintCycleDays { get; set; } = EquipmentDefaults.MaintCycleDays;

    // 状态
    public LifecycleStatus LifecycleStatus { get; set; } = LifecycleStatus.Active;
    public UsageType UsageType { get; set; } = UsageType.Primary;
}

/// <summary>
/// 更新设备请求（不含状态字段）
/// </summary>
public class UpdateEquipmentRequest
{
    public string EquipmentCode { get; set; } = null!;
    public string? EquipmentShortName { get; set; }
    public string EquipmentName { get; set; } = null!;
    public string? ModelNumber { get; set; }
    public string? TechnicalParams { get; set; }
    public string? Manufacturer { get; set; }
    public DateTime? InstallationDate { get; set; }
    public string? Remark { get; set; }
    public string Location { get; set; } = string.Empty;
    public string? RelatedSection { get; set; }
    public string? RelatedProcessKey { get; set; }

    // 点检
    public bool NeedInspection { get; set; }
    public string? InspectionPerson { get; set; }
    public int InspectionCycleDays { get; set; } = EquipmentDefaults.InspectionCycleDays;

    // 保养
    public bool NeedMaintenance { get; set; }
    public string? MaintPerson { get; set; }
    public int MaintCycleDays { get; set; } = EquipmentDefaults.MaintCycleDays;

    // 状态（不含点检/保养/运行状态）
    public LifecycleStatus LifecycleStatus { get; set; }
    public UsageType UsageType { get; set; }
}

/// <summary>
/// 设备台账打印请求（批量）
/// </summary>
public class EquipmentPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}
