using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Batch;
namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 批次服务接口
/// </summary>
public interface IBatchService
{
    // ========== 生产批次 ==========

    /// <summary>
    /// 分页查询批次列表
    /// </summary>
    Task<PagedResult<ProductionBatchListDto>> GetPagedAsync(BatchQueryParams query);

    /// <summary>
    /// 根据ID获取批次详情
    /// </summary>
    Task<ProductionBatchDetailDto> GetByIdAsync(int id);

    /// <summary>
    /// 创建生产批次（同时从工单复制冗余字段）
    /// </summary>
    Task<ProductionBatchListDto> CreateAsync(CreateProductionBatchRequest request);

    /// <summary>
    /// 更新批次信息
    /// </summary>
    Task<ProductionBatchDetailDto> UpdateAsync(int id, UpdateProductionBatchRequest request);

    /// <summary>
    /// 更新批次状态
    /// </summary>
    Task UpdateStatusAsync(int id, UpdateBatchStatusRequest request);

    /// <summary>
    /// 删除批次
    /// </summary>
    Task DeleteAsync(int id);

    /// <summary>
    /// 批量保存批次（头更新 + 状态 + 生产模式全量替换，单事务）
    /// </summary>
    Task<SaveBatchResponse> SaveAllAsync(int id, SaveBatchRequest request);

    /// <summary>
    /// 批次拆分（先拆再改）：以原批次为基础创建新的子批次，不扣减原批次任何字段/量
    /// </summary>
    Task<ProductionBatchListDto> SplitBatchAsync(int sourceBatchId, SplitBatchRequest request);

    /// <summary>
    /// 获取原批次下一个可用的拆分生产批号（原批号 + 单个大写字母，A→Z）
    /// </summary>
    Task<string> GetNextSplitBatchNoAsync(int sourceBatchId);

    /// <summary>
    /// 获取批次拆分通知（实时派生：原批次需为「非工单 + 完成」；拆分数量需在 0.8X~1.1X 区间）
    /// </summary>
    Task<List<SplitAlertDto>> GetSplitAlertsAsync();

    // ========== 生产模式 ==========

    /// <summary>
    /// 获取批次的生产模式列表
    /// </summary>
    Task<List<ProcessGroupDto>> GetProcessGroupsAsync(int batchId);

    /// <summary>
    /// 添加生产模式
    /// </summary>
    Task<ProcessGroupDto> AddProcessGroupAsync(int batchId, CreateProcessGroupRequest request);

    // ========== 查询 ==========

    /// <summary>
    /// 获取可用的库存批次（已出库生产领用且尚未被生产批次引用）
    /// </summary>
    Task<List<AvailableBatchDto>> GetAvailableBatchesAsync();

    /// <summary>
    /// 获取下一个生产批号（YYMM-XXXX 格式）
    /// </summary>
    Task<string> GetNextBatchNoAsync();

    /// <summary>
    /// 获取上一条生产批次的生产模式数据（用于快速复制）
    /// </summary>
    Task<List<CreateProcessGroupRequest>> GetLastBatchProcessGroupsAsync();

    // ========== 打印 ==========

    /// <summary>
    /// 打印批次详情
    /// </summary>
    Task<byte[]> PrintBatchAsync(int id);

    /// <summary>
    /// 打印选中批次
    /// </summary>
    Task<byte[]> PrintBatchSelectedAsync(int[] ids, List<PrintColumnDef> columns);

    /// <summary>
    /// 打印工艺流转卡（A4 分区块，列选择）
    /// </summary>
    Task<byte[]> PrintProcessCardAsync(ProcessCardPrintRequest request);

    /// <summary>
    /// 验证所有生产批次的工单号在工单表中是否存在，返回不匹配的列表
    /// </summary>
    Task<List<ProductionBatchWorkOrderMismatchDto>> VerifyWorkOrderNosAsync();

    /// <summary>
    /// 根据生产批号获取批次详情（含生产模式，用于前端自动填充）
    /// </summary>
    Task<ProductionBatchDetailDto> GetByBatchNoAsync(string batchNo);

    /// <summary>
    /// 首页「生产批次进度查询」卡候选搜索：按生产批号归一化（去空格、去连字符、忽略大小写）后模糊匹配。
    /// 关键字归一化后不足 3 个字符返回空列表；精确命中（归一化后相等）排最前；
    /// 最多返回 <paramref name="limit"/> 条，其余按生产批号倒序。
    /// </summary>
    Task<List<BatchProgressSearchItemDto>> SearchByBatchNoAsync(string keyword, int limit = 20);

    /// <summary>
    /// 根据生产批号获取生产模式（用于前端自动填充，返回 CreateProcessGroupRequest 列表）
    /// </summary>
    Task<List<CreateProcessGroupRequest>> GetProcessGroupsByBatchNoAsync(string batchNo);

    /// <summary>
    /// 获取相邻批次导航信息（上一条/下一条）
    /// </summary>
    Task<AdjacentBatchDto> GetAdjacentBatchAsync(int currentId);

    /// <summary>
    /// 获取 ExcelFilter 列筛选上下文（各列 distinct 值）
    /// </summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>
    /// 获取过程检验缺陷率超过 3% 的批次列表（建议调整有效投料量）
    /// </summary>
    Task<List<DefectRateBatchDto>> GetDefectRateAlertsAsync();

    /// <summary>
    /// 流转判定虚拟补账（一次性维护入口）：针对规则2「跳生产模式」与规则3「变形类无主工段」两类疑问，
    /// 自动补插内部生产记录（Remark="虚拟补账"，不补工段委外；规则1 日期错位不处理，由人工调整）。
    /// <paramref name="dryRun"/>=true 只返回候选明细不写库；false 时单事务写库并刷新受影响批次跟踪字段，
    /// 事务提交后全量刷新工单执行读模型（+ 用料计划总览）。幂等：已补过的模式不再产生候选。
    /// </summary>
    Task<FlowJudgmentBackfillResult> VirtualBackfillFlowJudgmentAsync(bool dryRun = false);
}
