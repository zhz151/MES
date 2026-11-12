using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

namespace MES.Services.Configuration;

/// <summary>
/// 默认工艺周期（「周期-默认天数」）服务 —— 单行配置，现场可按实际状况调整。
/// 2026-11-04 自全局参数 DefaultValue 类目拆出（StandardCycle=库存使用默认，DefaultProcessCycle=库料改制/无工时兜底）；
/// 保存后全量刷新工单执行读模型与用料计划总览（周期变更影响工量与理论截日）。
/// </summary>
public class ProcessCycleDefaultService : IProcessCycleDefaultService
{
    private const int DefaultStandardCycle = 3;
    private const int DefaultProcessCycleValue = 22;
    private const int DefaultBufferDays = 1;
    private const int DefaultInspectionFixedDays = 1;

    private readonly AppDbContext _context;
    private readonly IServiceScopeFactory _scopeFactory;

    public ProcessCycleDefaultService(AppDbContext context, IServiceScopeFactory scopeFactory)
    {
        _context = context;
        _scopeFactory = scopeFactory;
    }

    public async Task<ProcessCycleDefaultDto> GetAsync()
    {
        var entity = await _context.ProcessCycleDefaults
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();

        if (entity == null)
        {
            return new ProcessCycleDefaultDto
            {
                StandardCycle = DefaultStandardCycle,
                DefaultProcessCycle = DefaultProcessCycleValue,
                BufferDays = DefaultBufferDays,
                InspectionFixedDays = DefaultInspectionFixedDays,
            };
        }

        return new ProcessCycleDefaultDto
        {
            Id = entity.Id,
            StandardCycle = entity.StandardCycle,
            DefaultProcessCycle = entity.DefaultProcessCycle,
            BufferDays = entity.BufferDays,
            InspectionFixedDays = entity.InspectionFixedDays,
            Remark = entity.Remark,
            UpdatedTime = entity.UpdatedTime.DateTime,
        };
    }

    public async Task<bool> SaveAsync(ProcessCycleDefaultDto dto)
    {
        if (dto.StandardCycle < 0 || dto.StandardCycle > 365)
            throw new BusinessException("库存使用默认工艺周期须在 0~365 天之间");
        if (dto.DefaultProcessCycle < 0 || dto.DefaultProcessCycle > 365)
            throw new BusinessException("库料改制/无工时默认工艺周期须在 0~365 天之间");
        if (dto.BufferDays < 0 || dto.BufferDays > 30)
            throw new BusinessException("缓冲天数须在 0~30 天之间");
        if (dto.InspectionFixedDays < 0 || dto.InspectionFixedDays > 30)
            throw new BusinessException("检验固定天数须在 0~30 天之间");

        var entity = await _context.ProcessCycleDefaults.OrderBy(e => e.Id).FirstOrDefaultAsync();
        if (entity == null)
        {
            entity = new ProcessCycleDefault
            {
                StandardCycle = dto.StandardCycle,
                DefaultProcessCycle = dto.DefaultProcessCycle,
                BufferDays = dto.BufferDays,
                InspectionFixedDays = dto.InspectionFixedDays,
                Remark = dto.Remark,
            };
            _context.ProcessCycleDefaults.Add(entity);
        }
        else
        {
            entity.StandardCycle = dto.StandardCycle;
            entity.DefaultProcessCycle = dto.DefaultProcessCycle;
            entity.BufferDays = dto.BufferDays;
            entity.InspectionFixedDays = dto.InspectionFixedDays;
            entity.Remark = dto.Remark;
        }

        var saved = await _context.SaveChangesAsync() > 0;
        if (saved)
            await ConfigurationReadModelRefresher.RefreshAllAsync(_scopeFactory, _context);
        return saved;
    }
}
