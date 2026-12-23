namespace MES.Data.Entities.Configuration;

/// <summary>
/// 工位 — 固定在车间设备旁的二维码标识
/// 扫码报工时先扫工位码绑定上下文（工段+报工类型），再扫批次条码；
/// 设备不固化在工位上（2026-12-11 起），扫批次后按「工段 + 生产模式」选择
/// 工段决定这个工位做什么生产模式，生产模式则由批次和工段共同匹配确定
/// ReportType 决定报工写入哪张表以及使用哪个表单模板
/// </summary>
public class Workstation : BaseEntity
{
    /// <summary>工位编码（2026-12-22 重编：C=生产工位、J=检验工位、T=特殊工位，如 C001/C008/J001/T001），二维码内容</summary>
    public string Code { get; set; } = null!;

    /// <summary>工位名称（如"3号抛光机"），仅供界面显示</summary>
    public string? Name { get; set; }

    /// <summary>
    /// 工段/检验项 — 一律存标准 Key（2026-12-11 起）。
    /// <para>
    /// 普通报工 = 生产工段 Key 或 8 个检验项 Key（含「表检」<c>Inspection</c>）；
    /// 入缸出缸 = 生产工段 Key；
    /// 委外收发 / 轧拉坯称重 / 巡检 / 自检 = 不绑定工段，恒为 null。
    /// </para>
    /// </summary>
    public string? SectionName { get; set; }

    /// <summary>
    /// 报工模板类型 — 决定扫码表单形态、操作人过滤范围与提交端点。
    /// ProductionRecord | PicklingInOut | SubcontractInOut | BilletWeighing | Patrol | SelfInspection
    /// <para>2026-12-11 起设备不再固化在工位上，扫描批次后按工段/生产模式选择。</para>
    /// </summary>
    public string ReportType { get; set; } = null!;

    /// <summary>是否启用</summary>
    public bool IsActive { get; set; } = true;
}
