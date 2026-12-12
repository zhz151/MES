namespace MES.Core.Constants;

/// <summary>
/// 维修记录照片张数上限（单一出口，前后端同源引用）。
/// 与生产记录 / 成品包装同口径：客户端压缩后单张约 250~400KB，4 张/条 ≈ 1.6MB。
/// </summary>
public static class RepairOrderPhotoLimits
{
    /// <summary>按「维修记录」计数的上限</summary>
    public const int PerRecord = 4;
}
