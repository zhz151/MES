using MES.Core.DTOs.Scheduling;

namespace MES.Core.Interfaces.Scheduling;

/// <summary>
/// 产检负荷总览服务接口 — 生产执行计划页顶部卡片数据源
/// </summary>
public interface IProductionOverviewService
{
    /// <summary>获取产检负荷总览（按生产模式统计当前快照/紧急性/主工段待在产/累加待在产/预产天数）</summary>
    Task<ProductionInspectionLoadDto> GetInspectionLoadAsync();
}
