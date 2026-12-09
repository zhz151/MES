namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批次计划「月度生产量数据」汇总行（结构A 指标列式，折叠卡片展示）。
/// 行 = 按「工段 + 生产模式」组合动态聚合（内抛+内修磨合并为一行），仅输出有产量的组合 + 合计行，
/// 列 = 本年 12 个月（1月~12月）产量重量(kg)。
/// 统计口径与「近日生产量数据」（GetSummaryAsync）一致：一般工段 = 生产记录（ExecDate）+ 委外回收量（RecoveryDate）；
/// 去油/酸洗 = 完工记录（CompleteDate）+ 委外回收量（不含生产记录）；
/// 检验项（表检等）与过程检验/成检数据不入本汇总；委外回收仅回收量（不含未加工量）。
/// 仅日期窗口由 [今天−6, 今天+1) 改为 [本年1月1日, 次年1月1日)，按每个月份分别统计。
/// </summary>
public class BatchPlanMonthlySummaryRowDto
{
    /// <summary>工段中文名（冷轧/断切/…/内抛+内修磨）或"合计"</summary>
    public string SectionName { get; set; } = string.Empty;

    /// <summary>生产模式 Key（如 ColdRoll60）；无模式为 null，前端翻译为中文显示</summary>
    public string? ProcessName { get; set; }

    /// <summary>本年各月产量重量(kg；前端 /1000 显示 t)，长度恒 12，索引 0=1月…11=12月</summary>
    public List<decimal> MonthlyWeights { get; set; } = new();

    /// <summary>
    /// 本年各月中来自委外回收的部分(kg；前端显示「总量(其中委外)」)，长度恒 12，索引同上；
    /// 是 MonthlyWeights 的子集（生产记录/过程检验不计入本列表）。
    /// </summary>
    public List<decimal> MonthlyOutsourceWeights { get; set; } = new();
}
