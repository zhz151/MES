using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 无损检验报告（涡流/超声波）服务（2026-11-01）。
/// </summary>
public interface INdtInspectionReportService
{
    Task<PagedResult<NdtInspectionReportDto>> GetAllAsync(QueryParams query);
    Task<NdtInspectionReportDto?> GetByIdAsync(int id);
    Task<NdtInspectionReportDto> CreateAsync(CreateNdtInspectionReportRequest request);
    Task<NdtInspectionReportDto> UpdateAsync(int id, UpdateNdtInspectionReportRequest request);
    Task DeleteAsync(int id);
    Task<List<NdtInspectionReportDto>> BatchCreateAsync(List<CreateNdtInspectionReportRequest> requests);
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);
    /// <summary>打印选中报告（单据式 PDF：每条一页，标题随检验项目带 -涡流探伤/-超声波探伤）</summary>
    Task<byte[]> PrintSelectedAsync(int[] ids);
    /// <summary>待建报告的检验记录（涡流/超声波，且同批号+项目+日期+检验员+定尺长度尚无报告）</summary>
    Task<List<PendingNdtInspectionRecordDto>> GetPendingInspectionRecordsAsync();
}
