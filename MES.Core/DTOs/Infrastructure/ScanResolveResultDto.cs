namespace MES.Core.DTOs.Infrastructure;

/// <summary>
/// 扫码解析结果
/// </summary>
public class ScanResolveResultDto
{
    /// <summary>批次号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>工厂牌号（钢种）</summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>生产模式ID</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>可用工段列表（ProcessGroup 非 null 字段，排除 8 个检验项）</summary>
    public List<SectionOption> AvailableSections { get; set; } = new();

    /// <summary>单支重量(kg)，用于扫码报工自动计算总重量 = 支数 × UnitWeight</summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>产类预判（英文 Key：Finished=成品 / RoughTube=荒管 / InProgress=在制），扫码切割参数按此分流显示</summary>
    public string? ProductStatus { get; set; }
}

/// <summary>
/// 工段选项
/// </summary>
public class SectionOption
{
    /// <summary>工段名称</summary>
    public string SectionName { get; set; } = null!;

    /// <summary>执行序号</summary>
    public int SequenceNumber { get; set; }
}
