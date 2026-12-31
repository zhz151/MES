using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 单位信息（「系统-单位信息」）服务 —— 单行配置：单位名称 + 系统标题。
/// 多单位复用时各单位自行配置；前端顶栏经 DisplayMapPreloader 预加载显示。
/// </summary>
public class SystemProfileService : ISystemProfileService
{
    private readonly AppDbContext _context;

    public SystemProfileService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<SystemProfileDto> GetAsync()
    {
        var entity = await _context.SystemProfiles
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();

        if (entity == null)
            return new SystemProfileDto();

        return new SystemProfileDto
        {
            Id = entity.Id,
            CompanyName = entity.CompanyName,
            SystemTitle = entity.SystemTitle,
            Remark = entity.Remark,
            UpdatedTime = entity.UpdatedTime.DateTime,
        };
    }

    public async Task<bool> SaveAsync(SystemProfileDto dto)
    {
        var companyName = dto.CompanyName?.Trim() ?? string.Empty;
        var systemTitle = dto.SystemTitle?.Trim() ?? string.Empty;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(companyName))
            errors.Add("单位名称不能为空");
        else if (companyName.Length > 100)
            errors.Add("单位名称长度不能超过 100 个字符");
        if (string.IsNullOrWhiteSpace(systemTitle))
            errors.Add("系统标题不能为空");
        else if (systemTitle.Length > 50)
            errors.Add("系统标题长度不能超过 50 个字符");
        if (errors.Count > 0)
            throw new BusinessException(string.Join("；", errors));

        var remark = string.IsNullOrWhiteSpace(dto.Remark) ? null : dto.Remark.Trim();
        if (remark != null && remark.Length > 200)
            throw new BusinessException("备注长度不能超过 200 个字符");

        var entity = await _context.SystemProfiles.OrderBy(e => e.Id).FirstOrDefaultAsync();
        if (entity == null)
        {
            entity = new SystemProfile
            {
                CompanyName = companyName,
                SystemTitle = systemTitle,
                Remark = remark,
            };
            _context.SystemProfiles.Add(entity);
        }
        else
        {
            entity.CompanyName = companyName;
            entity.SystemTitle = systemTitle;
            entity.Remark = remark;
        }

        return await _context.SaveChangesAsync() > 0;
    }
}
