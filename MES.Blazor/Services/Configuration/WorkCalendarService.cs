using MES.Blazor.Helpers;
using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 周期-工作日历（「生产参数」菜单，2026-12-09）。逐日维护是否工作日。
/// </summary>
public class WorkCalendarService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.WorkCalendar;

    public WorkCalendarService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<WorkCalendarMonthDto>> GetMonthAsync(string month)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<WorkCalendarMonthDto>>($"{BaseUrl}/month?month={month}");
            return response ?? ApiResponse<WorkCalendarMonthDto>.Fail("获取工作日历失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<WorkCalendarMonthDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<int>> SaveAsync(List<WorkCalendarDayDto> days)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<List<WorkCalendarDayDto>, ApiResponse<int>>($"{BaseUrl}/save", days);
            return response ?? ApiResponse<int>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<int>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
