
using MES.Core.DTOs.Scheduling;
namespace MES.Core.Interfaces.Scheduling;

/// <summary>
/// 生产工段待产量现况服务接口：按(生产模式、工段)维度统计批次现况
/// </summary>
public interface ISectionProductionStatusService
{
    /// <summary>
    /// 获取所有(生产模式、工段)维度的生产待产现况汇总
    /// </summary>
    Task<List<SectionProductionStatusDto>> GetStatusAsync();
}
