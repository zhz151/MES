using MES.Core.Models;

namespace MES.Core.Interfaces.DataExchange;

/// <summary>
/// 数据工具「清空数据」服务接口（分档删除 / 单表删除 / 一键删除全部四档）
/// </summary>
public interface IDataClearService
{
    /// <summary>
    /// 预览清空（不写入数据库）：行数、阻塞项、级联清理项、关联账号数
    /// </summary>
    Task<DataClearPreview> PreviewAsync(DataClearRequest request, CancellationToken ct = default);

    /// <summary>
    /// 执行清空（单事务）：返回结果报告
    /// </summary>
    Task<DataClearResult> ClearAsync(DataClearRequest request, CancellationToken ct = default);
}
