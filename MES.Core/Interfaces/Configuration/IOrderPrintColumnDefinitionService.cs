using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 订单上下文打印列布局配置服务接口：管理销售订单项次明细表 + 技术要求五档字段的显示配置
/// （显隐/列名/列顺序/列宽权重），数据库全局共享（仿 CertificatePrintColumnDefinition 模式）。
/// </summary>
public interface IOrderPrintColumnDefinitionService
{
    /// <summary>全量配置（「字段布局」面板加载），按 BlockKey 升序 + ColumnIndex 升序</summary>
    Task<List<OrderPrintColumnDefinitionDto>> GetAllAsync();

    /// <summary>
    /// 配置映射：$"{BlockKey}|{FieldKey}" → 配置 DTO（打印链路覆盖默认列定义用），IMemoryCache 5 分钟。
    /// </summary>
    Task<Dictionary<string, OrderPrintColumnDefinitionDto>> GetConfigMapAsync();

    /// <summary>
    /// 批量新增/更新（锚点 BlockKey+FieldKey），校验后写入并清缓存，返回写入行数。
    /// </summary>
    Task<int> SaveAllAsync(List<OrderPrintColumnDefinitionDto> items);
}
