namespace MES.Data.Entities.Equipment;

/// <summary>
/// 维修记录（维修工单）
/// </summary>
public class RepairOrder : BaseEntity
{
    /// <summary>
    /// 工单编号，格式 WX-YYYYMMDD-XXX
    /// </summary>
    public string RepairOrderNo { get; set; } = string.Empty;

    /// <summary>
    /// 关联设备
    /// </summary>
    public int EquipmentId { get; set; }

    /// <summary>
    /// 故障描述
    /// </summary>
    public string FaultDescription { get; set; } = string.Empty;

    /// <summary>
    /// 优先级：Normal(普通) / Urgent(紧急) / Emergency(特急)
    /// </summary>
    public string Priority { get; set; } = nameof(MES.Core.Enums.RepairPriority.Normal);

    /// <summary>
    /// 维修状态：Pending(待维修) / InProgress(维修中) / Completed(已完成)
    /// </summary>
    public string RepairStatus { get; set; } = nameof(MES.Core.Enums.RepairOrderStatus.Pending);

    // ========== 报修 ==========

    /// <summary>
    /// 报修人
    /// </summary>
    public string ReportPerson { get; set; } = string.Empty;

    /// <summary>
    /// 报修时间
    /// </summary>
    public DateTime ReportTime { get; set; }

    // ========== 维修 ==========

    /// <summary>
    /// 接单人（维修接单时的扫码人）
    /// </summary>
    public string? AcceptPerson { get; set; }

    /// <summary>
    /// 维修开始时间
    /// </summary>
    public DateTime? RepairStartTime { get; set; }

    /// <summary>
    /// 维修人（维修完成时填写，可多人）
    /// </summary>
    public string? RepairPerson { get; set; }

    /// <summary>
    /// 维修结束时间
    /// </summary>
    public DateTime? RepairEndTime { get; set; }

    /// <summary>
    /// 维修内容/结果
    /// </summary>
    public string? RepairContent { get; set; }

    /// <summary>报修现场照片（最多 4 张，2026-12-12 新增）</summary>
    public ICollection<RepairOrderAttachment> Attachments { get; set; } = new List<RepairOrderAttachment>();
}
