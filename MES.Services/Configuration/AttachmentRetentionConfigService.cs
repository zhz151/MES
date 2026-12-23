using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 附件保留期配置（「系统-附件保留期」）服务 —— 单行配置。
/// 2026-11-04 自全局参数 AttachmentRetention 类目拆出（6 个键 → 单表 6 列）。
/// 该配置只被 Hangfire 清理任务读取（每轮任务实时查库），保存后无需刷新读模型。
/// </summary>
public class AttachmentRetentionConfigService : IAttachmentRetentionConfigService
{
    private const int DefaultBatchSize = 200;

    private readonly AppDbContext _context;

    public AttachmentRetentionConfigService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<AttachmentRetentionConfigDto> GetAsync()
    {
        var entity = await _context.AttachmentRetentionConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();

        if (entity == null)
            return new AttachmentRetentionConfigDto { BatchSize = DefaultBatchSize };

        return new AttachmentRetentionConfigDto
        {
            Id = entity.Id,
            Enabled = entity.Enabled,
            BatchSize = entity.BatchSize,
            ProductionRecordYears = entity.ProductionRecordYears,
            QualityInspectionYears = entity.QualityInspectionYears,
            InspectionPatrolYears = entity.InspectionPatrolYears,
            NonconformingFeedbackYears = entity.NonconformingFeedbackYears,
            BatchWeighingYears = entity.BatchWeighingYears,
            RepairOrderYears = entity.RepairOrderYears,
            QualityTestYears = entity.QualityTestYears,
            ColdRollDrawFirstInspectionYears = entity.ColdRollDrawFirstInspectionYears,
            Remark = entity.Remark,
            UpdatedTime = entity.UpdatedTime.DateTime,
        };
    }

    public async Task<bool> SaveAsync(AttachmentRetentionConfigDto dto)
    {
        if (dto.BatchSize < 1 || dto.BatchSize > 5000)
            throw new BusinessException("每批删除行数须在 1~5000 之间");

        var errors = new List<string>();
        if (dto.ProductionRecordYears < 0 || dto.ProductionRecordYears > 50)
            errors.Add("「生产记录照片」保留年数须在 0~50 之间");
        if (dto.QualityInspectionYears < 0 || dto.QualityInspectionYears > 50)
            errors.Add("「检验记录照片」保留年数须在 0~50 之间");
        if (dto.InspectionPatrolYears < 0 || dto.InspectionPatrolYears > 50)
            errors.Add("「巡检照片」保留年数须在 0~50 之间");
        if (dto.NonconformingFeedbackYears < 0 || dto.NonconformingFeedbackYears > 50)
            errors.Add("「自检反馈照片」保留年数须在 0~50 之间");
        if (dto.BatchWeighingYears < 0 || dto.BatchWeighingYears > 50)
            errors.Add("「轧拉坯称重照片」保留年数须在 0~50 之间");
        if (dto.RepairOrderYears < 0 || dto.RepairOrderYears > 50)
            errors.Add("「维修记录照片」保留年数须在 0~50 之间");
        if (dto.QualityTestYears < 0 || dto.QualityTestYears > 50)
            errors.Add("「理化检验/炉号登记照片」保留年数须在 0~50 之间");
        if (dto.ColdRollDrawFirstInspectionYears < 0 || dto.ColdRollDrawFirstInspectionYears > 50)
            errors.Add("「轧拉首检照片」保留年数须在 0~50 之间");
        if (errors.Count > 0)
            throw new BusinessException(string.Join("；", errors));

        var entity = await _context.AttachmentRetentionConfigs.OrderBy(e => e.Id).FirstOrDefaultAsync();
        if (entity == null)
        {
            entity = new AttachmentRetentionConfig
            {
                Enabled = dto.Enabled,
                BatchSize = dto.BatchSize,
                ProductionRecordYears = dto.ProductionRecordYears,
                QualityInspectionYears = dto.QualityInspectionYears,
                InspectionPatrolYears = dto.InspectionPatrolYears,
                NonconformingFeedbackYears = dto.NonconformingFeedbackYears,
                BatchWeighingYears = dto.BatchWeighingYears,
                RepairOrderYears = dto.RepairOrderYears,
                QualityTestYears = dto.QualityTestYears,
                ColdRollDrawFirstInspectionYears = dto.ColdRollDrawFirstInspectionYears,
                Remark = dto.Remark,
            };
            _context.AttachmentRetentionConfigs.Add(entity);
        }
        else
        {
            entity.Enabled = dto.Enabled;
            entity.BatchSize = dto.BatchSize;
            entity.ProductionRecordYears = dto.ProductionRecordYears;
            entity.QualityInspectionYears = dto.QualityInspectionYears;
            entity.InspectionPatrolYears = dto.InspectionPatrolYears;
            entity.NonconformingFeedbackYears = dto.NonconformingFeedbackYears;
            entity.BatchWeighingYears = dto.BatchWeighingYears;
            entity.RepairOrderYears = dto.RepairOrderYears;
            entity.QualityTestYears = dto.QualityTestYears;
            entity.ColdRollDrawFirstInspectionYears = dto.ColdRollDrawFirstInspectionYears;
            entity.Remark = dto.Remark;
        }

        return await _context.SaveChangesAsync() > 0;
    }
}
