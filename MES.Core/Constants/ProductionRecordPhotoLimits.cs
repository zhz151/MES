namespace MES.Core.Constants;

/// <summary>
/// 生产记录照片张数上限（单一出口，前后端同源引用）。
/// 与质量上下文照片同口径：客户端压缩后单张约 250~400KB，4 张/条 ≈ 1.6MB。
/// </summary>
public static class ProductionRecordPhotoLimits
{
    /// <summary>按「生产记录」计数的上限</summary>
    public const int PerRecord = 4;
}
