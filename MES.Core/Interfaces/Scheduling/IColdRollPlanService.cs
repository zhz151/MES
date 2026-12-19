
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.Shared;
namespace MES.Core.Interfaces.Scheduling;

/// <summary>
/// 冷轧计划看板服务 — 按规格维度聚合生产批次的时间桶重量分布
/// </summary>
public interface IColdRollPlanService
{
    /// <summary>
    /// 获取冷轧计划看板数据
    /// </summary>
    /// <param name="sectionFilter">工段筛选：null=全部, "60冷轧", "50冷轧", "30冷轧", "20冷轧", "三辊冷轧", "冷拔"</param>
    Task<List<ColdRollPlanRowDto>> GetPlanAsync(string? sectionFilter);

    /// <summary>
    /// 获取冷轧排程汇总（分档与主列表统一：在轧/待轧 各分 总量/优先急/顺位急/待料急/余量）
    /// </summary>
    /// <param name="sectionFilter">工段筛选：null=全部</param>
    /// <param name="maxDiff">工量差筛选：null=全部(待轧近), 2=近2天, 4=近4天</param>
    Task<List<ColdRollPlanSummaryDto>> GetScheduleSummaryAsync(string? sectionFilter, int? maxDiff = null);

    /// <summary>
    /// 获取冷轧排程排机估算（按轧机类型聚合：冷轧5060/冷轧2030/冷轧三辊/冷拔）
    /// 流转总量=已排程批次近6天量；在制品/成品按排程产出形态拆分；机台需求数=Σ(流转量÷单机单日量)÷6 四舍五入
    /// </summary>
    Task<List<ColdRollMachineEstimateDto>> GetMachineEstimateAsync();

    /// <summary>
    /// 获取冷轧排程建议（半自动）：机台类型组级 优先急锁定 → 流转保底 → 产能平衡 三步决策。
    /// 只读不写，矛盾（A/A'/B）标注交人；一键采用由前端走既有 save-all 通道回填小表。
    /// </summary>
    Task<List<ColdRollScheduleSuggestionDto>> GetScheduleSuggestionAsync();

    /// <summary>
    /// 打印冷轧排程列表（打印选中：前端按当前可见列组装 Items，直接返回 PDF 文件）
    /// </summary>
    Task<byte[]> PrintColdRollPlanListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns);

}
