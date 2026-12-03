namespace MES.Core.Constants;

/// <summary>
/// 生产类型常量（对应 ProductionBatch.ProductionType 字段的合法值，DB 存储枚举名）
/// </summary>
public static class ProductionTypeKeys
{
    // DB 存储的是枚举名，常量值与枚举名一致
    public const string RoughTube = "RoughTube";
    public const string SemiFinished = "SemiFinished";
    public const string InProcess = "InProcess";
    public const string Inventory = "Inventory";
    public const string OutsourcedPurchased = "OutsourcedPurchased";
    public const string Subcontract = "Subcontract";
    public const string ExternalProcessing = "ExternalProcessing";

    /// <summary>
    /// 全部生产类型（按业务顺序：厂内变形生产 3 档 → 非变形入厂检验 3 档 → 对外加工 1 档）。
    /// ⚠️ 该顺序同时是订单进度树「生产投料」标题后缀的排序依据，勿随意调整。
    /// </summary>
    public static readonly string[] All =
    {
        RoughTube, SemiFinished, InProcess, Inventory, OutsourcedPurchased, Subcontract, ExternalProcessing
    };
}
