using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Quality;
using MES.Data;
using MES.Data.Entities.Quality;

namespace MES.Services.Quality;

/// <summary>
/// 无损检验报告参数默认值配置服务（按检验项目一行：EddyCurrent 涡流 / Ultrasonic 超声波）。
/// <para>
/// 配置值存库（表 NdtInspectionParamConfig，迁移已种子两行）；
/// 缺行时读路径回退到与种子一致的内置默认值，保存即 upsert 建行。
/// 不适用项（涡流：探头类型/耦合剂；超声波：检测灵敏度/检测相位）一律清空为 NULL。
/// </para>
/// </summary>
public class NdtInspectionParamConfigService : INdtInspectionParamConfigService
{
    /// <summary>允许的检验项目（与报告服务、新建页一致）</summary>
    private static readonly string[] AllowedTypes =
    {
        nameof(SectionKeys.EddyCurrent),
        nameof(SectionKeys.Ultrasonic),
    };

    private readonly AppDbContext _context;

    public NdtInspectionParamConfigService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<NdtInspectionParamConfigDto>> GetAllAsync()
    {
        var entities = await _context.NdtInspectionParamConfigs
            .AsNoTracking()
            .ToListAsync();

        return AllowedTypes.Select(type =>
        {
            var entity = entities.FirstOrDefault(e =>
                string.Equals(e.InspectionType, type, StringComparison.OrdinalIgnoreCase));
            return entity != null ? MapToDto(entity) : BuildDefaultDto(type);
        }).ToList();
    }

    public async Task<bool> SaveAsync(List<NdtInspectionParamConfigDto> configs)
    {
        if (configs == null || configs.Count == 0)
            throw new BusinessException("参数配置不能为空");

        var normalized = new List<NdtInspectionParamConfigDto>();
        foreach (var raw in configs)
        {
            var dto = Normalize(raw);
            if (normalized.Any(n => string.Equals(n.InspectionType, dto.InspectionType, StringComparison.OrdinalIgnoreCase)))
                throw new BusinessException($"参数配置中检验项目「{dto.InspectionType}」重复");
            normalized.Add(dto);
        }

        var entities = await _context.NdtInspectionParamConfigs.ToListAsync();
        foreach (var dto in normalized)
        {
            var entity = entities.FirstOrDefault(e =>
                string.Equals(e.InspectionType, dto.InspectionType, StringComparison.OrdinalIgnoreCase));
            if (entity == null)
            {
                entity = new NdtInspectionParamConfig { InspectionType = dto.InspectionType };
                _context.NdtInspectionParamConfigs.Add(entity);
            }
            else
            {
                // 已存在行（大小写不敏感命中）也归一为规范类型名
                entity.InspectionType = dto.InspectionType;
            }

            entity.InstrumentModel = dto.InstrumentModel;
            entity.NdtMethod = dto.NdtMethod;
            entity.StandardSampleDefect = dto.StandardSampleDefect;
            entity.ProbeType = dto.ProbeType;
            entity.Couplant = dto.Couplant;
            entity.CalibrationFrequency = dto.CalibrationFrequency;
            entity.DetectionFrequency = dto.DetectionFrequency;
            entity.DetectionSensitivity = dto.DetectionSensitivity;
            entity.DetectionPhase = dto.DetectionPhase;
            entity.DetectionSpeed = dto.DetectionSpeed;
        }

        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>校验归一检验项目 + 清理空白字符串 + 不适用项置空（不随请求落脏值）。</summary>
    private static NdtInspectionParamConfigDto Normalize(NdtInspectionParamConfigDto? raw)
    {
        if (raw == null)
            throw new BusinessException("参数配置不能为空");

        var type = NormalizeInspectionType(raw.InspectionType);
        var dto = new NdtInspectionParamConfigDto
        {
            InspectionType = type,
            InstrumentModel = Clean(raw.InstrumentModel),
            NdtMethod = Clean(raw.NdtMethod),
            StandardSampleDefect = Clean(raw.StandardSampleDefect),
            ProbeType = Clean(raw.ProbeType),
            Couplant = Clean(raw.Couplant),
            CalibrationFrequency = Clean(raw.CalibrationFrequency),
            DetectionFrequency = Clean(raw.DetectionFrequency),
            DetectionSensitivity = Clean(raw.DetectionSensitivity),
            DetectionPhase = Clean(raw.DetectionPhase),
            DetectionSpeed = Clean(raw.DetectionSpeed),
        };

        if (string.Equals(type, nameof(SectionKeys.EddyCurrent), StringComparison.Ordinal))
        {
            dto.ProbeType = null;
            dto.Couplant = null;
        }
        else
        {
            dto.DetectionSensitivity = null;
            dto.DetectionPhase = null;
        }

        return dto;
    }

    private static string NormalizeInspectionType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BusinessException("检验项目不能为空");

        return AllowedTypes.FirstOrDefault(t => string.Equals(t, value.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessException($"检验项目「{value}」无效，仅支持涡流({nameof(SectionKeys.EddyCurrent)})或超声波({nameof(SectionKeys.Ultrasonic)})");
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static NdtInspectionParamConfigDto MapToDto(NdtInspectionParamConfig entity) => new()
    {
        Id = entity.Id,
        InspectionType = entity.InspectionType,
        InstrumentModel = entity.InstrumentModel,
        NdtMethod = entity.NdtMethod,
        StandardSampleDefect = entity.StandardSampleDefect,
        ProbeType = entity.ProbeType,
        Couplant = entity.Couplant,
        CalibrationFrequency = entity.CalibrationFrequency,
        DetectionFrequency = entity.DetectionFrequency,
        DetectionSensitivity = entity.DetectionSensitivity,
        DetectionPhase = entity.DetectionPhase,
        DetectionSpeed = entity.DetectionSpeed,
        UpdatedTime = entity.UpdatedTime,
    };

    /// <summary>缺行时的内置默认值（与迁移种子两行一致）。</summary>
    private static NdtInspectionParamConfigDto BuildDefaultDto(string type) =>
        string.Equals(type, nameof(SectionKeys.EddyCurrent), StringComparison.Ordinal)
            ? new NdtInspectionParamConfigDto
            {
                InspectionType = type,
                InstrumentModel = "钢研-7型",
                NdtMethod = "穿过式线圈-全周向",
                StandardSampleDefect = "径向3通孔圆周120°分布",
                CalibrationFrequency = "4h/次",
                DetectionFrequency = "9KHZ",
                DetectionSensitivity = "21dB",
                DetectionPhase = "85°",
                DetectionSpeed = "0.43m/s",
            }
            : new NdtInspectionParamConfigDto
            {
                InspectionType = type,
                InstrumentModel = "CTB-106",
                NdtMethod = "6通道探头旋转-钢管穿过式",
                StandardSampleDefect = "纵向/横向刻槽",
                ProbeType = "水浸式聚焦探头",
                Couplant = "水",
                CalibrationFrequency = "4h/次",
                DetectionFrequency = "5MHZ",
                DetectionSpeed = "0.29m/s",
            };
}
