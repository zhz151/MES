namespace MES.Core.Enums;

/// <summary>
/// 定尺切割长度匹配标识
/// FullMatch = 完全匹配：成品长度 = 本工单号的定尺长度
/// null（不适用）：非成品切割 / 非定尺 / 预成切 / 无成品长度 / 定尺集合为空
/// </summary>
public enum CutLengthMatchType
{
    /// <summary>完全匹配：成品长度 = 本工单号的定尺长度</summary>
    FullMatch
}
