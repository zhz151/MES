namespace MES.Data.Entities.Quality;

/// <summary>
/// 成品包装定尺明细（2026-11-15 新增）—— 仅长度状态为定尺族（Fixed / MultiFixed）时有值。
/// 一行 = 一个长度明细；整包支数由本子表支数合计驱动。
/// </summary>
public class FinishedPackagingCutLine : BaseEntity
{
    /// <summary>所属成品包装记录</summary>
    public int FinishedPackagingRecordId { get; set; }

    /// <summary>行号（从 1 连续）</summary>
    public int SequenceNumber { get; set; }

    /// <summary>长度明细（mm）</summary>
    public decimal Length { get; set; }

    /// <summary>支数</summary>
    public int Quantity { get; set; }

    /// <summary>重量(kg)：按本行米数占整包总米数的比例分摊整包重量，服务端计算并落库</summary>
    public decimal Weight { get; set; }

    // ========== 导航属性 ==========

    /// <summary>所属成品包装记录</summary>
    public FinishedPackagingRecord FinishedPackagingRecord { get; set; } = null!;
}
