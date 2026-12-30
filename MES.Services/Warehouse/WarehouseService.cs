using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Data;

namespace MES.Services.Warehouse;

public class WarehouseService : IWarehouseService
{
    private readonly AppDbContext _context;

    public WarehouseService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<WarehouseDto>> GetAllAsync(bool onlyActive = true)
    {
        var query = _context.Warehouses
            .AsNoTracking();

        if (onlyActive)
        {
            query = query.Where(w => w.IsActive);
        }

        return await query
            .OrderBy(w => w.SortOrder)
            .Select(w => new WarehouseDto
            {
                Id = w.Id,
                Code = w.Code,
                Name = w.Name,
                SortOrder = w.SortOrder,
                IsActive = w.IsActive,
                Remark = w.Remark
            })
            .ToListAsync();
    }

    public async Task<WarehouseDto> GetByIdAsync(int id)
    {
        var entity = await _context.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("仓库不存在");

        return ToDto(entity);
    }

    private static WarehouseDto ToDto(MES.Data.Entities.Warehouse.Warehouse entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        Name = entity.Name,
        SortOrder = entity.SortOrder,
        IsActive = entity.IsActive,
        Remark = entity.Remark
    };

    public async Task<WarehouseDto> CreateAsync(CreateWarehouseRequest request)
    {
        var exists = await _context.Warehouses
            .AnyAsync(w => w.Code == request.Code);

        if (exists)
            throw new BusinessException($"仓库代码 '{request.Code}' 已存在");

        var entity = new MES.Data.Entities.Warehouse.Warehouse
        {
            Code = request.Code,
            Name = request.Name,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            Remark = request.Remark
        };

        _context.Warehouses.Add(entity);
        await _context.SaveChangesAsync();

        return ToDto(entity);
    }

    public async Task<WarehouseDto> UpdateAsync(int id, UpdateWarehouseRequest request)
    {
        var entity = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("仓库不存在");

        if (!string.IsNullOrEmpty(request.Code) && request.Code != entity.Code)
        {
            var exists = await _context.Warehouses
                .AnyAsync(w => w.Code == request.Code && w.Id != id);
            if (exists)
                throw new BusinessException($"仓库代码 '{request.Code}' 已存在");
            entity.Code = request.Code;
        }

        if (!string.IsNullOrEmpty(request.Name))
            entity.Name = request.Name;
        if (request.SortOrder.HasValue)
            entity.SortOrder = request.SortOrder.Value;
        if (request.IsActive.HasValue)
            entity.IsActive = request.IsActive.Value;
        if (request.Remark != null)
            entity.Remark = request.Remark;

        await _context.SaveChangesAsync();
        return ToDto(entity);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("仓库不存在");

        var hasBatches = await _context.InventoryBatches
            .AnyAsync(b => b.WarehouseId == id);

        if (hasBatches)
            throw new BusinessException("该仓库下存在库存批次，无法删除");

        _context.Warehouses.Remove(entity);
        await _context.SaveChangesAsync();
    }
}
