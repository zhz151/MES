using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;

namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 轧拉坯称重服务接口
/// <para>
/// 记录「表检（过程检验）后、下个生产模式变形前」对坯料的人工点支数 + 整包称重；
/// 称重时用户选定刚完成的生产模式，服务端推导其后第一个含变形工段的生产模式作为「下生产模式」，
/// 记录挂在下生产模式上，同一批次同一下生产模式同一天只保留最新一条（同日重复提交删旧建新覆盖，跨天允许多次）。
/// </para>
/// </summary>
public interface IBatchWeighingService
{
    /// <summary>
    /// 跨批次分页查询轧拉坯称重记录
    /// </summary>
    Task<PagedResult<BatchWeighingDto>> GetPagedAsync(QueryParams query);

    /// <summary>
    /// 按批次 + 下生产模式取单条称重记录（生产记录页自动填充用；无记录返回 null）
    /// </summary>
    Task<BatchWeighingDto?> GetByBatchProcessGroupAsync(int productionBatchId, int processGroupId);

    /// <summary>
    /// 按生产批号取新建页联动信息（批次填充字段 + 该批次全部可选生产模式）
    /// </summary>
    Task<BatchWeighingBatchInfoDto> GetBatchInfoAsync(string productionBatchNo);

    /// <summary>
    /// 按生产批号取该批次全部称重记录（委外新建页自动填充用，按下生产模式序号升序）
    /// </summary>
    Task<List<BatchWeighingDto>> GetByBatchNoAsync(string productionBatchNo);

    /// <summary>
    /// 创建单条轧拉坯称重
    /// </summary>
    Task<BatchWeighingDto> CreateAsync(CreateBatchWeighingRequest request);

    /// <summary>
    /// 批量创建轧拉坯称重（列表式录入页；全量校验通过后一次提交）
    /// </summary>
    Task<List<BatchWeighingDto>> CreateManyAsync(CreateBatchWeighingsRequest request);

    /// <summary>
    /// 更新轧拉坯称重（内联编辑）
    /// </summary>
    Task<BatchWeighingDto> UpdateAsync(int id, UpdateBatchWeighingRequest request);

    /// <summary>
    /// 删除轧拉坯称重
    /// </summary>
    Task DeleteAsync(int id);

    /// <summary>取某条称重记录的照片列表</summary>
    Task<List<BatchWeighingAttachmentDto>> GetAttachmentsAsync(int id);

    /// <summary>上传照片</summary>
    Task<BatchWeighingAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType);

    /// <summary>读取照片内容</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId);

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int id, int attachmentId);

    /// <summary>按称重记录 Id 批量打印（生成 PDF 字节流）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);
}
