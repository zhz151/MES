using System.Net.Http.Json;
using MES.Shared.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Models;

namespace MES.Blazor.Services;

/// <summary>
/// 批次计划薄表前端服务
/// </summary>
public class BatchPlanScheduleService
{
    private readonly AuthHttpClient _http;

    public BatchPlanScheduleService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<bool> SaveAsync(BatchPlanScheduleDto dto)
    {
        var response = await _http.PostAsJsonAsync(
            $"{ApiEndpoints.BatchPlanSchedule}/save", dto);
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>全量计划；返回 false = 当前页签没有可安排的批次（后端命中 0 条）。</summary>
    public async Task<bool> PlanAllAsync(string? sectionTab)
        => await PostPlanAsync("plan-all", sectionTab);

    /// <summary>进度调整保留计划；返回 false = 当前页签没有可安排的批次（后端命中 0 条）。</summary>
    public async Task<bool> PlanKeepAdjustmentAsync(string? sectionTab)
        => await PostPlanAsync("plan-keep-adjustment", sectionTab);

    private async Task<bool> PostPlanAsync(string action, string? sectionTab)
    {
        var url = $"{ApiEndpoints.BatchPlanSchedule}/{action}";
        if (!string.IsNullOrEmpty(sectionTab))
            url += $"?sectionTab={Uri.EscapeDataString(sectionTab)}";
        var response = await _http.PostAsJsonAsync<object?>(url, null);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        return body?.Data ?? false;
    }
}
