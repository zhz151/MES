namespace MES.Core.Enums;

/// <summary>
/// 理化检验 / 炉号登记记录类型（通用照片附件表 <c>QualityTestAttachment</c> 的类型键）。
/// 仅用于附件归属，不参与任何业务判定；存储为枚举名字符串。
/// </summary>
public enum QualityTestType
{
    /// <summary>化学检验</summary>
    ChemicalAnalysis,

    /// <summary>硬度检验</summary>
    HardnessTest,

    /// <summary>晶粒度检验</summary>
    GrainSizeTest,

    /// <summary>点腐蚀检验</summary>
    PittingCorrosionTest,

    /// <summary>晶间腐蚀检验</summary>
    IntergranularCorrosionTest,

    /// <summary>室温拉伸检验</summary>
    TensileTest,

    /// <summary>金相检验</summary>
    MetallographicTest,

    /// <summary>压扁检验</summary>
    FlatteningTest,

    /// <summary>扩口检验</summary>
    FlaringTest,

    /// <summary>炉号登记</summary>
    FurnaceRegistration
}
