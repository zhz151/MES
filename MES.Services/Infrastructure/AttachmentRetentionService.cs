using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Configuration;

namespace MES.Services.Infrastructure;

/// <summary>
/// 附件保留期清理服务实现。
/// 保留期配置来自「系统-附件保留期」单行配置表 <c>AttachmentRetentionConfigs</c>
/// （2026-11-04 自全局参数 AttachmentRetention 类目拆出；页面可改、下一轮任务生效）：
/// <list type="bullet">
///   <item><c>Enabled</c>：是否启用（缺省启用）</item>
///   <item><c>ProductionRecordYears</c>：生产记录照片保留年数（默认 1）</item>
///   <item><c>QualityInspectionYears</c>：检验记录照片保留年数（默认 1）</item>
///   <item><c>InspectionPatrolYears</c>：巡检/整改验证照片保留年数（默认 1）</item>
///   <item><c>NonconformingFeedbackYears</c>：自检反馈照片保留年数（默认 5）</item>
///   <item><c>BatchWeighingYears</c>：轧拉坯称重照片保留年数（默认 1）</item>
///   <item><c>RepairOrderYears</c>：维修记录照片保留年数（默认 1）</item>
///   <item><c>QualityTestYears</c>：理化检验 / 炉号登记照片保留年数（默认 1）</item>
///   <item><c>ColdRollDrawFirstInspectionYears</c>：轧拉首检照片保留年数（默认 1）</item>
///   <item><c>BatchSize</c>：每批删除行数（默认 200）</item>
/// </list>
/// 删除顺序：先删数据库行并提交，再 best-effort 删磁盘文件 —— 最坏只留孤儿文件，
/// 不会出现「记录还在、图片打不开」的破图。年限 ≤ 0 视为不清理该表。
/// </summary>
public class AttachmentRetentionService : IAttachmentRetentionService
{
    private readonly AppDbContext _context;
    private readonly IAttachmentStorage _storage;
    private readonly ILogger<AttachmentRetentionService> _logger;

    public AttachmentRetentionService(
        AppDbContext context,
        IAttachmentStorage storage,
        ILogger<AttachmentRetentionService> logger)
    {
        _context = context;
        _storage = storage;
        _logger = logger;
    }

    public async Task<AttachmentCleanupResult> CleanupExpiredAsync(CancellationToken cancellationToken = default)
    {
        var result = new AttachmentCleanupResult();

        // 无配置行时取实体默认值（与「系统-附件保留期」页面兜底一致）
        var config = await _context.AttachmentRetentionConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? new AttachmentRetentionConfig();

        if (!config.Enabled)
        {
            _logger.LogInformation("附件过期清理已停用（AttachmentRetentionConfigs.Enabled = false），本次跳过");
            return result;
        }

        result.Enabled = true;

        var batchSize = Math.Clamp(config.BatchSize, 1, 5000);
        var now = DateTimeOffset.Now;

        var productionYears = config.ProductionRecordYears;
        var qualityYears = config.QualityInspectionYears;
        var patrolYears = config.InspectionPatrolYears;
        var feedbackYears = config.NonconformingFeedbackYears;
        var weighingYears = config.BatchWeighingYears;
        var repairYears = config.RepairOrderYears;
        var qualityTestYears = config.QualityTestYears;
        var firstInspectionYears = config.ColdRollDrawFirstInspectionYears;

        if (productionYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.ProductionRecordAttachments,
                now.AddYears(-productionYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.ProductionRecordDeleted = r.Count;
            result.ProductionRecordBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("生产记录照片保留年数为 {Years}（≤0），跳过该表", productionYears);
        }

        if (qualityYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.QualityInspectionRecordAttachments,
                now.AddYears(-qualityYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.QualityInspectionDeleted = r.Count;
            result.QualityInspectionBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("检验记录照片保留年数为 {Years}（≤0），跳过该表", qualityYears);
        }

        if (patrolYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.InspectionPatrolAttachments,
                now.AddYears(-patrolYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.InspectionPatrolDeleted = r.Count;
            result.InspectionPatrolBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("巡检照片保留年数为 {Years}（≤0），跳过该表", patrolYears);
        }

        if (feedbackYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.NonconformingFeedbackAttachments,
                now.AddYears(-feedbackYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.NonconformingFeedbackDeleted = r.Count;
            result.NonconformingFeedbackBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("自检反馈照片保留年数为 {Years}（≤0），跳过该表", feedbackYears);
        }

        if (weighingYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.BatchWeighingAttachments,
                now.AddYears(-weighingYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.BatchWeighingDeleted = r.Count;
            result.BatchWeighingBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("轧拉坯称重照片保留年数为 {Years}（≤0），跳过该表", weighingYears);
        }

        if (repairYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.RepairOrderAttachments,
                now.AddYears(-repairYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.RepairOrderDeleted = r.Count;
            result.RepairOrderBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("维修记录照片保留年数为 {Years}（≤0），跳过该表", repairYears);
        }

        if (qualityTestYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.QualityTestAttachments,
                now.AddYears(-qualityTestYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.QualityTestDeleted = r.Count;
            result.QualityTestBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("理化检验/炉号登记照片保留年数为 {Years}（≤0），跳过该表", qualityTestYears);
        }

        if (firstInspectionYears > 0)
        {
            var r = await CleanupTableAsync(
                _context.ColdRollDrawFirstInspectionAttachments,
                now.AddYears(-firstInspectionYears),
                batchSize,
                e => e.StoredName,
                e => e.SizeBytes,
                cancellationToken);
            result.ColdRollDrawFirstInspectionDeleted = r.Count;
            result.ColdRollDrawFirstInspectionBytes = r.Bytes;
            result.FileDeleteFailures += r.FileFailures;
        }
        else
        {
            _logger.LogWarning("轧拉首检照片保留年数为 {Years}（≤0），跳过该表", firstInspectionYears);
        }

        return result;
    }

    /// <summary>
    /// 分批清理单表：每批查出过期行 → 删除行并提交 → best-effort 删除对应文件。
    /// </summary>
    private async Task<(int Count, long Bytes, int FileFailures)> CleanupTableAsync<T>(
        DbSet<T> set,
        DateTimeOffset cutoff,
        int batchSize,
        Func<T, string> storedNameSelector,
        Func<T, long> sizeSelector,
        CancellationToken cancellationToken)
        where T : BaseEntity
    {
        var count = 0;
        long bytes = 0;
        var fileFailures = 0;

        while (true)
        {
            var rows = await set
                .Where(e => e.CreatedTime < cutoff)
                .OrderBy(e => e.CreatedTime)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            if (rows.Count == 0) break;

            var storedNames = rows
                .Select(storedNameSelector)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();
            bytes += rows.Sum(sizeSelector);

            _context.RemoveRange(rows);
            await _context.SaveChangesAsync(cancellationToken);
            count += rows.Count;

            foreach (var storedName in storedNames)
            {
                try
                {
                    await _storage.DeleteAsync(storedName, cancellationToken);
                }
                catch (Exception ex)
                {
                    fileFailures++;
                    _logger.LogWarning(ex, "删除附件文件失败（记录已删除，残留文件待清理）：{StoredName}", storedName);
                }
            }
        }

        return (count, bytes, fileFailures);
    }
}
