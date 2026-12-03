namespace MES.Core.Enums;

/// <summary>
/// 生产类型（按业务顺序：厂内变形生产 3 档 → 非变形入厂检验 3 档 → 对外加工 1 档）。
/// <para>
/// 「…生产」= 厂内涉及变形工段；「…成检」= 投料规格≈成品规格，只做断切/酸洗/检验等非变形工段。
/// ⚠️ 「…成检」是**生产类型**的取值，表示该批次以成品要求做入厂检验，
/// 与成品检验模块的检验阶段 <see cref="InspectionStage.FormalInspection"/>（显示名同为「成检」）不是同一字段、互不相干。
/// </para>
/// </summary>
public enum ProductionType
{
    /// <summary>荒管生产（原料=荒管，厂内变形工段）</summary>
    RoughTube,

    /// <summary>半成品生产（原料=半成品，厂内变形工段）</summary>
    SemiFinished,

    /// <summary>库料改制（原料=余料/成品(含次品)/半成品，厂内变形工段；Key 沿用历史名 InProcess）</summary>
    InProcess,

    /// <summary>库料成检（厂内非变形：只断切/酸洗/检验，投料规格≈成品规格）</summary>
    Inventory,

    /// <summary>外购成检（非自产料，非变形，只做入厂检验）</summary>
    OutsourcedPurchased,

    /// <summary>委外成检（我方料外发加工后回厂开卡，本质同外购，只做入厂检验）</summary>
    Subcontract,

    /// <summary>对外加工（客户来料，原料不属本公司，本厂加工到指定规格）</summary>
    ExternalProcessing
}
