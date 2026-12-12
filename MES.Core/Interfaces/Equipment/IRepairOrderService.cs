using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Equipment;
using MES.Core.Interfaces.Quality;
namespace MES.Core.Interfaces.Equipment;

public interface IRepairOrderService
{
    Task<PagedResult<RepairOrderListDto>> GetPagedAsync(RepairOrderQueryParams query);
    Task<RepairOrderListDto> GetByIdAsync(int id);
    Task<RepairOrderListDto> CreateAsync(CreateRepairOrderRequest request);
    Task<List<RepairOrderListDto>> CreateBatchAsync(List<CreateRepairOrderRequest> requests);
    Task<RepairOrderListDto> UpdateAsync(int id, UpdateRepairOrderRequest request);
    Task DeleteAsync(int id);
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);

    /// <summary>获取指定设备的待处理维修工单（Pending/InProgress）</summary>
    Task<List<RepairOrderListDto>> GetPendingByEquipmentAsync(int equipmentId);

    /// <summary>设备台账维修提醒汇总（待维修 + 维修中，按单分组取前 take 条）</summary>
    Task<OpenRepairSummaryDto> GetOpenRepairSummaryAsync(int take);

    /// <summary>开始维修（设置维修人和开始时间）</summary>
    Task<RepairOrderListDto> StartRepairAsync(int id, StartRepairRequest request);

    /// <summary>完成维修（填写维修内容、备件、结束时间）</summary>
    Task<RepairOrderListDto> CompleteRepairAsync(int id, CompleteRepairRequest request);

    // ========== 照片附件（2026-12-12，每条维修单上限 4 张） ==========

    /// <summary>附件张数上限（前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>查询某条维修记录的照片列表</summary>
    Task<List<RepairOrderAttachmentDto>> GetAttachmentsAsync(int id);

    /// <summary>上传照片附件（超过上限抛业务异常）</summary>
    Task<RepairOrderAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容；附件或文件不存在返回 null</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId);

    /// <summary>删除照片附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int id, int attachmentId);
}
