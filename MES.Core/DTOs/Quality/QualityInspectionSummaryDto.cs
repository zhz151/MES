namespace MES.Core.DTOs.Quality;

/// <summary>
/// 检验记录「近日检验数据」汇总行（折叠卡片展示）。
/// 行 = 「检验项目 + 生产模式」组合（检验项目按路线顺序、组内按生产模式配置顺序），列 = 前6日/前3日（均不含今日）/今日（实时）检验重量(kg)。
/// 统计口径：每条检验记录按检验重量 Weight 计入所属「检验项目（SectionName）+ 生产模式（ProcessName）」组合；
/// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
/// 合计行由前端按当前展示行求和（支持按生产模式筛选），后端不返回合计行。
/// </summary>
public class QualityInspectionRecentSummaryRowDto
{
    /// <summary>检验项目中文名（PMI检验/表检/…；不含「合计」）</summary>
    public string InspectionItem { get; set; } = string.Empty;

    /// <summary>生产模式（记录存储值/英文 Key；空串表示未登记，前端显示「-」）</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>今日（实时）检验重量(kg；前端 /1000 显示 t)</summary>
    public decimal TodayWeight { get; set; }

    /// <summary>前3日检验重量(kg，[今天−3, 今天)，不含今日)</summary>
    public decimal Last3DaysWeight { get; set; }

    /// <summary>前6日检验重量(kg，[今天−6, 今天)，不含今日)</summary>
    public decimal Last7DaysWeight { get; set; }
}

/// <summary>
/// 检验记录「月度检验数据」汇总行（折叠卡片展示）。
/// 行 = 「检验项目 + 生产模式」组合，列 = 本年 12 个月（1月~12月）检验重量(kg)。
/// 统计口径与「近日检验数据」（GetRecentSummaryAsync）一致；合计行由前端求和。
/// </summary>
public class QualityInspectionMonthlySummaryRowDto
{
    /// <summary>检验项目中文名（PMI检验/表检/…；不含「合计」）</summary>
    public string InspectionItem { get; set; } = string.Empty;

    /// <summary>生产模式（记录存储值/英文 Key；空串表示未登记，前端显示「-」）</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>本年各月检验重量(kg；前端 /1000 显示 t)，长度恒 12，索引 0=1月…11=12月</summary>
    public List<decimal> MonthlyWeights { get; set; } = new();
}
