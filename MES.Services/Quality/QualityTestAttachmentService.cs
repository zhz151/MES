using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Quality;

namespace MES.Services.Quality;

/// <summary>
/// 理化检验 / 炉号登记记录照片附件服务 —— 一张通用表（TestType + RecordId），无外键。
/// 记录删除时由对应记录服务调用 <see cref="DeleteAllForRecordAsync"/> 清理行与磁盘文件。
/// </summary>
public class QualityTestAttachmentService : IQualityTestAttachmentService
{
    private readonly AppDbContext _context;
    private readonly IAttachmentStorage _storage;
    private readonly IConfigParameterService? _configService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new(StringComparer.OrdinalIgnoreCase);

    public QualityTestAttachmentService(
        AppDbContext context,
        IAttachmentStorage storage,
        IConfigParameterService? configService = null)
    {
        _context = context;
        _storage = storage;
        _configService = configService;
    }

    /// <summary>读取配置参数（实例内按类别缓存；未注入配置服务时回退默认值，便于既有单测）</summary>
    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (_configService == null) return defaultValue;
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category)
                  ?? new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    /// <summary>照片张数上限（按记录计数，QualityThreshold.PhotoMaxPerRecord，默认 4）</summary>
    private async Task<int> GetPhotoMaxPerRecordAsync()
        => QualityPhotoLimits.ResolvePerRecord(await GetConfigAsync(
            QualityThresholdKeys.Category,
            QualityThresholdKeys.PhotoMaxPerRecordKey,
            QualityThresholdKeys.PhotoMaxPerRecordDefault));

    public int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    public async Task<List<QualityTestAttachmentDto>> GetAttachmentsAsync(QualityTestType testType, int recordId)
    {
        return await _context.QualityTestAttachments
            .AsNoTracking()
            .Where(a => a.TestType == testType && a.RecordId == recordId)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new QualityTestAttachmentDto
            {
                Id = a.Id,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes,
                SortOrder = a.SortOrder,
                CreatedTime = a.CreatedTime
            })
            .ToListAsync();
    }

    public async Task<Dictionary<int, int>> GetAttachmentCountsAsync(
        QualityTestType testType, IReadOnlyCollection<int> recordIds)
    {
        if (recordIds.Count == 0) return new Dictionary<int, int>();

        var ids = recordIds.Distinct().ToList();
        var rows = await _context.QualityTestAttachments
            .AsNoTracking()
            .Where(a => a.TestType == testType && ids.Contains(a.RecordId))
            .GroupBy(a => a.RecordId)
            .Select(g => new { RecordId = g.Key, Count = g.Count() })
            .ToListAsync();

        return rows.ToDictionary(r => r.RecordId, r => r.Count);
    }

    public async Task<QualityTestAttachmentDto> AddAttachmentAsync(
        QualityTestType testType, int recordId, Stream content, string fileName, string contentType)
    {
        if (!await RecordExistsAsync(testType, recordId))
            throw new BusinessException("记录不存在，无法上传照片");

        var count = await _context.QualityTestAttachments
            .CountAsync(a => a.TestType == testType && a.RecordId == recordId);
        var maxCount = await GetPhotoMaxPerRecordAsync();
        if (count >= maxCount)
            throw new BusinessException($"照片数量已达上限（{maxCount} 张）");

        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new QualityTestAttachment
        {
            TestType = testType,
            RecordId = recordId,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.QualityTestAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 脱离变更跟踪并回收磁盘文件，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new QualityTestAttachmentDto
        {
            Id = entity.Id,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(
        QualityTestType testType, int recordId, int attachmentId)
    {
        var att = await _context.QualityTestAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId
                                      && a.TestType == testType
                                      && a.RecordId == recordId);
        if (att == null) return null;

        var bytes = await _storage.ReadAsync(att.StoredName);
        if (bytes == null) return null;

        return new AttachmentContent
        {
            Content = bytes,
            ContentType = att.ContentType,
            FileName = att.FileName
        };
    }

    public async Task DeleteAttachmentAsync(QualityTestType testType, int recordId, int attachmentId)
    {
        var att = await _context.QualityTestAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId
                                      && a.TestType == testType
                                      && a.RecordId == recordId)
            ?? throw new BusinessException("照片不存在或已被删除");

        _context.QualityTestAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    public async Task DeleteAllForRecordAsync(QualityTestType testType, int recordId)
    {
        var rows = await _context.QualityTestAttachments
            .Where(a => a.TestType == testType && a.RecordId == recordId)
            .ToListAsync();
        if (rows.Count == 0) return;

        _context.QualityTestAttachments.RemoveRange(rows);
        await _context.SaveChangesAsync();

        foreach (var row in rows)
        {
            try
            {
                await _storage.DeleteAsync(row.StoredName);
            }
            catch
            {
                // 文件删除失败不阻断：最坏留下孤儿文件，不会出现「记录还在、图片打不开」
            }
        }
    }

    /// <summary>按记录类型校验目标记录是否存在（无外键，需业务侧校验）</summary>
    private Task<bool> RecordExistsAsync(QualityTestType testType, int recordId)
        => testType switch
        {
            QualityTestType.ChemicalAnalysis => _context.ChemicalAnalyses.AnyAsync(r => r.Id == recordId),
            QualityTestType.HardnessTest => _context.HardnessTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.GrainSizeTest => _context.GrainSizeTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.PittingCorrosionTest => _context.PittingCorrosionTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.IntergranularCorrosionTest => _context.IntergranularCorrosionTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.TensileTest => _context.TensileTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.MetallographicTest => _context.MetallographicTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.FlatteningTest => _context.FlatteningTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.FlaringTest => _context.FlaringTests.AnyAsync(r => r.Id == recordId),
            QualityTestType.FurnaceRegistration => _context.FurnaceRegistrations.AnyAsync(r => r.Id == recordId),
            _ => Task.FromResult(false)
        };
}
