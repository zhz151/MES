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
}
