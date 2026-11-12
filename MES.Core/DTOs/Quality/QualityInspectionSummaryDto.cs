namespace MES.Core.DTOs.Quality;

/// <summary>
/// 检验记录「近日检验量数据」汇总行（结构A 指标列式，折叠卡片展示）。
/// 行 = 8 个成品检验项目（InspectionItem 枚举）+ 合计行，列 = 前6日/前3日（均不含今日）/今日（实时）检验重量(kg)。
/// 统计口径：每条检验记录按检验重量 Weight 计入所属检验项目；过程检验（表检）不计入；
/// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
/// </summary>
public class QualityInspectionRecentSummaryRowDto
{
    /// <summary>检验项目中文名（PMI检验/表检/…）或"合计"</summary>
    public string InspectionItem { get; set; } = string.Empty;

    /// <summary>今日（实时）检验重量(kg；前端 /1000 显示 t)</summary>
    public decimal TodayWeight { get; set; }

    /// <summary>前3日检验重量(kg，[今天−3, 今天)，不含今日)</summary>
    public decimal Last3DaysWeight { get; set; }

    /// <summary>前6日检验重量(kg，[今天−6, 今天)，不含今日)</summary>
    public decimal Last7DaysWeight { get; set; }
}

/// <summary>
/// 检验记录「月度检验量数据」汇总行（结构A 指标列式，折叠卡片展示）。
/// 行 = 8 个成品检验项目（InspectionItem 枚举）+ 合计行，列 = 本年 12 个月（1月~12月）检验重量(kg)。
/// 统计口径与「近日检验量数据」（GetRecentSummaryAsync）一致。
/// </summary>
public class QualityInspectionMonthlySummaryRowDto
{
    /// <summary>检验项目中文名（PMI检验/表检/…）或"合计"</summary>
    public string InspectionItem { get; set; } = string.Empty;

    /// <summary>本年各月检验重量(kg；前端 /1000 显示 t)，长度恒 12，索引 0=1月…11=12月</summary>
    public List<decimal> MonthlyWeights { get; set; } = new();
}
