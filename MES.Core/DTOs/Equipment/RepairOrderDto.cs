using MES.Core.DTOs.Shared;
using MES.Core.Enums;
namespace MES.Core.DTOs.Equipment;

/// <summary>
/// 维修记录列表 DTO
/// </summary>
public class RepairOrderListDto
{
    public int Id { get; set; }
    public string RepairOrderNo { get; set; } = null!;
    public int EquipmentId { get; set; }
    public string EquipmentName { get; set; } = null!;
    public string? EquipmentCode { get; set; }
    public string? EquipmentLocation { get; set; }
    public string FaultDescription { get; set; } = null!;
    public RepairPriority Priority { get; set; }
    public RepairOrderStatus RepairStatus { get; set; } // 动态计算
    public string ReportPerson { get; set; } = null!;
    public DateTime ReportTime { get; set; }
    public string? AcceptPerson { get; set; }
    public DateTime? RepairStartTime { get; set; }
    public string? RepairPerson { get; set; }
    public DateTime? RepairEndTime { get; set; }
    public string? RepairContent { get; set; }

    /// <summary>报修照片张数（列表「照片」列，2026-12-12）</summary>
    public int AttachmentCount { get; set; }
}

/// <summary>
/// 设备台账「维修提醒」汇总 DTO（仅待维修 + 维修中，不含正常）
/// </summary>
public class OpenRepairSummaryDto
{
    /// <summary>待维修（未接单）总单数</summary>
    public int PendingCount { get; set; }

    /// <summary>维修中（已接单未完成）总单数</summary>
    public int InProgressCount { get; set; }

    /// <summary>待维修明细（按报修时间升序，取前 N 条）</summary>
    public List<RepairOrderListDto> PendingItems { get; set; } = new();

    /// <summary>维修中明细（按接单时间升序，取前 N 条）</summary>
    public List<RepairOrderListDto> InProgressItems { get; set; } = new();
}

/// <summary>
/// 维修记录照片附件 DTO（2026-12-12）
/// </summary>
public class RepairOrderAttachmentDto
{
    public int Id { get; set; }
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 创建维修工单请求
/// </summary>
public class CreateRepairOrderRequest
{
    public int EquipmentId { get; set; }
    public string FaultDescription { get; set; } = null!;
    public RepairPriority Priority { get; set; } = RepairPriority.Normal;
    public string ReportPerson { get; set; } = null!;
    public DateTime ReportTime { get; set; }
    public string? AcceptPerson { get; set; }
    public string? RepairPerson { get; set; }
    public DateTime? RepairStartTime { get; set; }
    public DateTime? RepairEndTime { get; set; }
    public string? RepairContent { get; set; }
}

/// <summary>
/// 更新维修工单请求
/// </summary>
public class UpdateRepairOrderRequest
{
    public string? FaultDescription { get; set; }
    public RepairPriority? Priority { get; set; }
    public string? ReportPerson { get; set; }
    public DateTime? ReportTime { get; set; }
    public string? AcceptPerson { get; set; }
    public string? RepairPerson { get; set; }
    public DateTime? RepairStartTime { get; set; }
    public DateTime? RepairEndTime { get; set; }
    public string? RepairContent { get; set; }
}

/// <summary>
/// 开始维修请求（维修接单：仅设置接单人和开始时间）
/// </summary>
public class StartRepairRequest
{
    /// <summary>接单人（当前扫码人）</summary>
    public string AcceptPerson { get; set; } = null!;
}

/// <summary>
/// 完成维修请求
/// </summary>
public class CompleteRepairRequest
{
    /// <summary>维修内容</summary>
    public string RepairContent { get; set; } = null!;

    /// <summary>维修人（可多人，合并写入 RepairPerson）</summary>
    public List<string>? RepairPersons { get; set; }
}

/// <summary>
/// 维修工单打印请求（批量）
/// </summary>
public class RepairOrderPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}
