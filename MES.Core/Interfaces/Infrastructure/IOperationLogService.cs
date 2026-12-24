using MES.Core.DTOs.Infrastructure;
using MES.Core.Models;

namespace MES.Core.Interfaces.Infrastructure;

/// <summary>
/// 统一操作日志服务接口
/// </summary>
public interface IOperationLogService
{
    /// <summary>
    /// 添加操作日志（当前登录用户为超级管理员 Admin 时不记录）
    /// </summary>
    /// <param name="module">模块名称（Batch / Order / WorkOrder / ProductionRecord / QualityInspectionRecord / InventoryBatch / OutboundRecord / SectionOutsource / OutsourceRecovery / Ncr / PurchaseOrder / SubcontractOrder / FinishedPackaging）</param>
    /// <param name="entityId">关联业务主键</param>
    /// <param name="operationType">操作类型（创建 / 批量创建 / 变更 / 删除 / 清理关联记录 / 拆分 等）</param>
    /// <param name="detail">操作详情</param>
    /// <param name="entityNo">业务编号（生产批号/订单号/工单号/入库号等）</param>
    Task AddLogAsync(string module, int entityId, string operationType, string? detail = null, string? entityNo = null);

    /// <summary>
    /// 获取指定模块和业务实体的操作日志列表（按时间倒序）
    /// </summary>
    Task<List<OperationLogDto>> GetLogsAsync(string module, int entityId);

    /// <summary>
    /// 分页查询操作日志（全部模块）。
    /// keyword 模糊匹配 模块 / 操作类型 / 业务编号 / 操作人 / 详情；module / operationType 为空表示不限；日期为闭区间（含起止当日）。
    /// </summary>
    Task<PagedResult<OperationLogDto>> GetPagedAsync(
        int pageIndex, int pageSize,
        string? keyword = null,
        string? module = null,
        string? operationType = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true);
}
