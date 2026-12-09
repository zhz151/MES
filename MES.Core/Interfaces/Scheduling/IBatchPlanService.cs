using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Scheduling;
namespace MES.Core.Interfaces.Scheduling;

/// <summary>
/// 在产明细计划服务接口 —— 三表 LEFT JOIN 实时查询
/// </summary>
public interface IBatchPlanService
{
    /// <summary>
    /// 全量加载（含冷轧排程维度），按单个工段筛选后返回全部记录。
    /// 兼容既有调用方（如工段生产状态服务）；内部委托 <see cref="GetAllByTabsAsync"/>。
    /// </summary>
    Task<List<BatchPlanDto>> GetAllAsync(string? sectionTab);

    /// <summary>
    /// 全量加载（含冷轧排程维度），按多个工段 Tab 取并集（同一批次命中多个 Tab 只返回一次）。
    /// 空集合 = 不筛选（「全部」）。每个 Tab 的命中口径与 <see cref="GetAllAsync"/> 单值筛选完全一致。
    /// </summary>
    Task<List<BatchPlanDto>> GetAllByTabsAsync(IReadOnlyCollection<string>? sectionTabs);

    /// <summary>
    /// 各工段 Tab 的批次数（键 = Tab Key，口径与 <see cref="GetAllByTabsAsync"/> 选中该 Tab 时的行数一致）。
    /// 供前端隐藏无数据的 Tab 按钮；末行不做「全部」统计。
    /// </summary>
    Task<Dictionary<string, int>> GetSectionTabCountsAsync();

    /// <summary>
    /// 跨工段汇总（实时查询）：按工段 Tab 逐工段归桶统计批次数/总重量/流转/重点/等级分布，末尾追加"合计"行（全量唯一批次）。
    /// 每工段行口径与 GetAllAsync(sectionTab) 完全一致；一个批次可能命中多个工段，故各工段行批次数之和可能大于合计。
    /// </summary>
    Task<List<BatchPlanSummaryRowDto>> GetSummaryAsync();

    /// <summary>
    /// 获取工段筛选 Tab 选项（配置驱动）：冷轧冷拔类 = ProcessDefinitions 启用生产模式，
    /// 普通工段 = StandardWorkDays 启用工段（扣除冷轧拔/表检），末尾固定「表检-荒管」「表检-在制」「表检-成品」。
    /// 前端 Tab 渲染与委外在产列排序（Display→序）共用。
    /// </summary>
    Task<List<BatchPlanSectionTabDto>> GetSectionTabOptionsAsync();

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<MES.Core.DTOs.Shared.PrintColumnDef> columns);
}
