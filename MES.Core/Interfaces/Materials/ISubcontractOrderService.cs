using MES.Core.Models;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
namespace MES.Core.Interfaces.Materials;

public interface ISubcontractOrderService
{
    Task<PagedResult<SubcontractOrderDto>> GetPagedAsync(SubcontractQueryParams query);
    Task<SubcontractOrderDto> GetByIdAsync(int id);
    Task<SubcontractOrderDto> CreateAsync(CreateSubcontractOrderRequest request);
    Task<SubcontractOrderDto> UpdateAsync(int id, UpdateSubcontractOrderRequest request);
    Task SyncAllAsync();
    Task UpdateStatusAsync(int id, UpdateOrderStatusRequest request);
    Task DeleteAsync(int id);

    // ========== 用料计划执行状态 ==========
    Task<List<ProcurementStatusDto>> GetProcurementStatusAsync();
    Task<List<OrderMismatchInfo>> GetMismatchedSubcontractOrdersAsync();
    Task<PlanDetailDto?> GetPlanDetailAsync(string workOrderNo, string materialCategory);

    // ========== 子项执行查询 ==========
    Task<PagedResult<SubcontractReturnItemListDto>> GetReturnItemListAsync(QueryParams query, string? status = null, SubcontractPiercingLinkFilterDto? linkFilter = null);
    Task<Dictionary<string, List<string>>> GetReturnItemFilterContextsAsync();

    // ========== 圆钢穿孔汇总（按子项聚合） ==========
    Task<List<SubcontractPiercingPendingDto>> GetPiercingPendingAsync();
    Task<SubcontractPiercingInProgressResultDto> GetPiercingInProgressAsync();
    Task<SubcontractPiercingMonthlyResultDto> GetPiercingMonthlyAsync();

    /// <summary>在穿孔二维表单元格下钻（委外单位/加工规格任一为空 = 不限该维度；urgencyKey = null 不限，空串 = 仅未分级）</summary>
    Task<List<InProgressOrderDto>> GetPiercingInProgressOrdersAsync(string? supplierName, string? processSpec, string? urgencyKey = null);

    // ========== 筛选上下文 ==========
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    // ========== 打印 ==========
    Task<byte[]> PrintReturnItemSelectedAsync(int[] ids, List<PrintColumnDef>? columns);
    Task<byte[]> PrintOrderAsync(int id);
    /// <summary>批量打印委外穿孔单 PDF（includeAmounts=false 时不打印加工单价/加工金额）</summary>
    Task<byte[]> PrintOrderBatchAsync(int[] ids, bool includeAmounts = true);
    Task<byte[]> PrintSubcontractOrderListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns);
}
