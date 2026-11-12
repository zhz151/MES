using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Quality;
namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 生产记录服务接口（内部生产记录/工段委外/委外回收）
/// </summary>
public interface IProductionRecordService
{
    // ========== 内部生产记录 ==========

    /// <summary>
    /// 获取批次的生产记录列表（固定 序号→执行日期 升序，仅分页）
    /// </summary>
    Task<PagedResult<ProductionRecordDto>> GetProductionRecordsAsync(int batchId, int pageIndex, int pageSize);

    /// <summary>
    /// 创建内部生产记录（同步更新批次实时跟踪字段）
    /// </summary>
    Task<ProductionRecordDto> CreateProductionRecordAsync(CreateProductionRecordRequest request);

    /// <summary>
    /// 批量创建内部生产记录
    /// </summary>
    Task<List<ProductionRecordDto>> BatchCreateProductionRecordsAsync(List<CreateProductionRecordRequest> requests);

    /// <summary>
    /// 更新内部生产记录
    /// </summary>
    Task<ProductionRecordDto> UpdateProductionRecordAsync(int id, UpdateProductionRecordRequest request);

    /// <summary>
    /// 仅替换定尺切割明细（列表页子表弹窗专用；不触碰父记录其它字段）
    /// </summary>
    /// <param name="forceSubmit">强制提交（2026-11-06）：非预成切长度不符合工单定尺集合时不再阻断；硬校验不受豁免</param>
    Task<ProductionRecordDto> UpdateCutLinesAsync(int id, List<SaveProductionRecordCutLineRequest> lines, bool forceSubmit = false);

    /// <summary>
    /// 取工单定尺长度集合（前端提交前做定尺切割长度 A 档判定用；集合为空 = 工单非定尺或定尺明细缺失）
    /// </summary>
    Task<List<decimal>> GetWorkOrderFixedLengthsAsync(string workOrderNo);

    /// <summary>
    /// 取订单定尺长度集合（前端提交前做 B 档提醒 / C 档红警判定用；集合为空 = 订单非定尺）
    /// </summary>
    Task<List<decimal>> GetOrderFixedLengthsAsync(string salesOrderNo);

    /// <summary>
    /// 删除内部生产记录
    /// </summary>
    Task DeleteProductionRecordAsync(int id);

    /// <summary>
    /// 获取生产记录「加工重量」自动填充取数（上一生产模式表检单位重量/合格重量、
    /// 本批次最小合格重量、批次现有效原料重量）
    /// </summary>
    Task<ProductionRecordInspectionDefaultsDto> GetInspectionDefaultsAsync(int productionBatchId, int processGroupId);

    // ========== 工段委外 ==========

    Task RefreshBatchTrackingFieldsAsync(int batchId);

    /// <summary>
    /// 批量刷新多个批次的实时跟踪字段（一次查询 + 一次SaveChanges）
    /// </summary>
    Task BatchUpdateBatchTrackingAsync(ICollection<int> batchIds);

    /// <summary>
    /// 获取批次跟踪可视化数据（前端进度图展示用）
    /// </summary>
    Task<BatchTrackingVisualDto> GetTrackingVisualAsync(int batchId);

    // ========== 跨批次查询（用于独立页面） ==========

    /// <summary>
    /// 跨批次查询所有内部生产记录
    /// </summary>
    Task<PagedResult<ProductionRecordDto>> GetAllProductionRecordsAsync(QueryParams query);

    /// <summary>
    /// 跨批次查询所有工段委外记录
    /// </summary>
    Task<PagedResult<SectionOutsourceDto>> GetAllSectionOutsourcesAsync(QueryParams query);

    /// <summary>
    /// 跨批次查询所有委外回收记录
    /// </summary>
    Task<PagedResult<OutsourceRecoveryDto>> GetAllOutsourceRecoveriesAsync(QueryParams query);

    /// <summary>
    /// 获取所有内部生产记录（不含分页，用于 ProductionRecords 页面列表展示）
    /// </summary>
    Task<List<ProductionRecordDto>> GetAllProductionRecordListAsync();

    /// <summary>
    /// 获取所有工段委外记录（不含分页，用于 SectionOutsources 页面列表展示）
    /// </summary>
    Task<List<SectionOutsourceDto>> GetAllSectionOutsourceListAsync();

    /// <summary>
    /// 获取所有委外回收记录（不含分页，用于 OutsourceRecoveries 页面列表展示）
    /// </summary>
    Task<List<OutsourceRecoveryDto>> GetAllOutsourceRecoveryListAsync();

    /// <summary>
    /// 跨批次查询所有定尺切割明细（平铺：一行 = 一条定尺行 + 父记录执行上下文），
    /// 供「定尺数据」独立只读页面使用
    /// </summary>
    Task<PagedResult<ProductionRecordCutLineListDto>> GetAllCutLinesAsync(QueryParams query);

    // ========== 筛选上下文 ==========

    /// <summary>
    /// 获取生产记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>
    /// 获取定尺明细筛选上下文（各列去重值），用于「定尺数据」页 ExcelFilter 下拉选项
    /// </summary>
    Task<Dictionary<string, List<string>>> GetCutLineFilterContextsAsync();

    // ========== 打印 ==========

    /// <summary>
    /// 批量打印生产记录
    /// </summary>
    Task<byte[]> PrintProductionRecordBatchAsync(int[] ids, List<PrintColumnDef> columns);

    // ========== 照片附件 ==========

    /// <summary>附件张数上限（前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }

    /// <summary>获取生产记录的照片附件列表</summary>
    Task<List<ProductionRecordAttachmentDto>> GetAttachmentsAsync(int id);

    /// <summary>上传照片附件</summary>
    Task<ProductionRecordAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容；附件或文件不存在返回 null</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId);

    /// <summary>删除照片附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int id, int attachmentId);
}
