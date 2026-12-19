using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 订单上下文打印配置服务接口：管理销售订单/技术要求打印的标题、字体字号、档名列宽（Key→Value 键值对），
/// 数据库全局共享（仿 CertificatePrintSetting 模式）。
/// </summary>
public interface IOrderPrintSettingService
{
    /// <summary>全量配置（「打印设置」对话框加载），按 Key 升序</summary>
    Task<List<OrderPrintSettingDto>> GetAllAsync();

    /// <summary>配置映射：Key → Value（打印链路覆盖版式用），IMemoryCache 5 分钟</summary>
    Task<Dictionary<string, string>> GetSettingMapAsync();

    /// <summary>批量新增/更新（锚点 Key），校验后写入并清缓存，返回写入行数</summary>
    Task<int> SaveAllAsync(List<OrderPrintSettingDto> items);
}
