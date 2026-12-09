namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批次计划「近日生产量数据」汇总行（结构A 指标列式，折叠卡片展示）。
/// 行 = 按「工段 + 生产模式」组合动态聚合（内抛+内修磨合并为一行），仅输出有产量的组合 + 合计行，
/// 列 = 前6日/前3日（均不含今日）/今日（实时）产量重量(kg)。
/// 统计口径：一般工段 = 生产记录（ExecDate）+ 委外回收量（RecoveryDate）；去油/酸洗 = 完工记录（CompleteDate）+ 委外回收量（不含生产记录）；
/// 检验项（表检等）与过程检验/成检数据不入本汇总（由「检验记录」上下文卡片承接）；委外回收仅回收量（不含未加工量）；
/// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
/// </summary>
public class BatchPlanSummaryRowDto
{
    /// <summary>工段中文名（冷轧/断切/…/内抛+内修磨）或"合计"</summary>
    public string SectionName { get; set; } = string.Empty;

    /// <summary>生产模式 Key（如 ColdRoll60）；无模式为 null，前端翻译为中文显示</summary>
    public string? ProcessName { get; set; }

    /// <summary>今日（实时）产量重量(kg；前端 /1000 显示 t)</summary>
    public decimal TodayWeight { get; set; }

    /// <summary>前3日产量重量(kg，[今天−3, 今天)，不含今日)</summary>
    public decimal Last3DaysWeight { get; set; }

    /// <summary>前6日产量重量(kg，[今天−6, 今天)，不含今日)</summary>
    public decimal Last7DaysWeight { get; set; }

    /// <summary>今日产量中来自委外回收的部分(kg，前端显示「总量(其中委外)」；是 TodayWeight 的子集)</summary>
    public decimal TodayOutsourceWeight { get; set; }

    /// <summary>前3日产量中来自委外回收的部分(kg，是 Last3DaysWeight 的子集)</summary>
    public decimal Last3DaysOutsourceWeight { get; set; }

    /// <summary>前6日产量中来自委外回收的部分(kg，是 Last7DaysWeight 的子集)</summary>
    public decimal Last7DaysOutsourceWeight { get; set; }
}
