
using MES.Core.DTOs.WorkOrder;
namespace MES.Core.Interfaces.WorkOrder;

/// <summary>
/// planType: 1=PurchaseSemiPlan, 4=RoundBarPiercingPlan
/// </summary>
public interface IMaterialPlanProcessGroupService
{
    Task<List<MaterialPlanProcessGroupDto>> GetByPlanAsync(int planType, int planId);
}
