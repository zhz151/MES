using MES.Core.DTOs.Warehouse;
namespace MES.Core.Interfaces.Warehouse;

public interface IWarehouseService
{
    Task<List<WarehouseDto>> GetAllAsync(bool onlyActive = true);
    Task<WarehouseDto> GetByIdAsync(int id);
    Task<WarehouseDto> CreateAsync(CreateWarehouseRequest request);
    Task<WarehouseDto> UpdateAsync(int id, UpdateWarehouseRequest request);
    Task DeleteAsync(int id);
}
