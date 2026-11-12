namespace MES.Data.Entities.Configuration;

/// <summary>
/// 工位 — 固定在车间设备旁的二维码标识
/// 扫码报工时先扫工位码绑定上下文（设备+工段+报工类型），再扫批次条码
/// 工段决定这个工位做什么生产模式，生产模式则由批次和工段共同匹配确定
/// ReportType 决定报工写入哪张表以及使用哪个表单模板
/// </summary>
public class Workstation : BaseEntity
{
    /// <summary>工位编码（如 W001, ACID-IN），二维码内容</summary>
    public string Code { get; set; } = null!;

    /// <summary>工位名称（如"3号抛光机"），仅供界面显示</summary>
    public string? Name { get; set; }

    /// <summary>设备名称（自动填入报工表单）</summary>
    public string? EquipmentName { get; set; }

    /// <summary>
    /// 工段名 — 工位确定做的生产模式类型（如"外抛光""冷轧拔""检验"），一律存标准工段 Key。
    /// <para>
    /// 2026-11-04 起检验项并入本列（原独立列 <c>InspectionItem</c> 已删除）：
    /// 成品检验工位在此存检验项 Key（如 <c>Ultrasonic</c>），过程检验工位固定为「表检」<c>Inspection</c>。
    /// 全部报工类型必填，由 Service 按 ReportType 校验取值域。
    /// </para>
    /// </summary>
    public string? SectionName { get; set; }

    /// <summary>
    /// 报工模板类型 — 决定扫码表单形态、操作人过滤范围与提交端点
    /// ProductionRecord | PicklingInRecord | PicklingOutRecord
    /// | SectionOutsource | OutsourceRecovery | ProcessInspection
    /// | FinalInspection
    /// <para>过程检验与成品检验已合并写入同一张检验记录表，类型差异由 <see cref="SectionName"/> 表达。</para>
    /// </summary>
    public string ReportType { get; set; } = null!;

    /// <summary>是否启用</summary>
    public bool IsActive { get; set; } = true;
}
