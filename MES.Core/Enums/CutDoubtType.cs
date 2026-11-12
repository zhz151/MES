namespace MES.Core.Enums;

/// <summary>
/// 定尺存疑类型
/// QuantityMismatch = 疑问-数量（有定尺记录，但 |定尺支数−投料理论成品支|/投料理论成品支 &gt; 5%）
/// MissingRecords   = 疑问-缺少（需求=是、执行=否，批次已到成检/完成且非强制完成 → 缺少正式成品定尺记录；⚠️ 2026-11-01「预检」已删除，原「预检批次除外」分支不再存在）
/// Normal           = 正常（有定尺记录，数量偏差在 5% 内）
/// null（略）：无定尺需求 / 执行=否未到成检/完成 / 投料理论成品支不可得
/// </summary>
public enum CutDoubtType
{
    QuantityMismatch,
    MissingRecords,
    Normal
}
