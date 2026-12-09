namespace MES.Core.DTOs.Materials;

/// <summary>
/// 委外制成品页「委外制成品未完成」卡片点击联动筛选条件（2026-12-09）。
/// 与未完成单元格同源：命中单据 = 未完成（排除强制完成/已完成）、
/// 逐单在外未回量 Max(0, 实发 - 已回收) &gt; 0，且委外单位与工单紧急性同时匹配。
/// 故点击某格后主表筛选出的行集与格值逐单对齐。
/// </summary>
public class SubcontractFinishedLinkFilterDto
{
    /// <summary>委外单位（null/空 = 不限；"未填写单位" = 匹配委外单位为空的单据）</summary>
    public string? SupplierName { get; set; }

    /// <summary>工单紧急性 Key（null = 不限；空字符串 = 未分级）。取值见 <see cref="MES.Core.Constants.UrgencyLevelKeys"/></summary>
    public string? UrgencyKey { get; set; }
}
