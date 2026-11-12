namespace MES.Core.Enums;

public enum LengthStatus
{

    /// <summary>定尺（组内各支长度一致）</summary>
    Fixed,


    /// <summary>范围尺</summary>
    Range,


    /// <summary>非定尺</summary>
    NonFixed,


    /// <summary>
    /// 多种定尺 —— 工单层专用：组内各支均为定尺但长度不一致（原由 (Fixed, Min≠Max) 前端派生的「定尺（多）」）。
    /// 订单项次录入不产生此值，仅在工单创建时自动生成。
    /// </summary>
    MultiFixed
}
