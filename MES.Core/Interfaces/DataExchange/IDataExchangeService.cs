using MES.Core.Models;

namespace MES.Core.Interfaces.DataExchange;

/// <summary>
/// 实体元数据
/// </summary>
public class EntityInfo
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>上下文归类（由 DisplayName 前缀解析，如「订单」「扫码」）</summary>
    public string Context { get; set; } = string.Empty;

    /// <summary>清空档位键（Staff/Equipment/Partner/Business/None，None=不可清空）</summary>
    public string ClearGroup { get; set; } = string.Empty;
}

/// <summary>
/// 数据导入导出服务接口
/// </summary>
public interface IDataExchangeService
{
    /// <summary>
    /// 获取所有支持的实体类型列表
    /// </summary>
    Task<List<EntityInfo>> GetEntitiesAsync();

    /// <summary>
    /// 获取实体显示名称（用于文件名）
    /// </summary>
    string GetEntityDisplayName(string entityKey);

    /// <summary>
    /// 导出指定实体的全部数据为 Excel 字节数组
    /// </summary>
    Task<byte[]> ExportAsync(string entityKey);

    /// <summary>
    /// 生成导入模板（含示例行）
    /// </summary>
    Task<byte[]> GenerateTemplateAsync(string entityKey);

    /// <summary>
    /// 预览导入结果（验证但不写入数据库）
    /// </summary>
    Task<ImportPreviewResult> PreviewAsync(string entityKey, byte[] fileData, string? userName);

    /// <summary>
    /// 执行导入（事务内操作）
    /// </summary>
    Task<ImportResult> ImportAsync(string entityKey, byte[] fileData, string? userName);

    /// <summary>
    /// 一键修复所有系统计算字段
    /// </summary>
    Task<DataFixReport> FixAllSystemFieldsAsync();
}
