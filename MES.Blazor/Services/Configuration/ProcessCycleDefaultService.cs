using MES.Blazor.Helpers;
using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 周期-默认天数（「生产参数」菜单）。单行配置：库存使用 / 库料改制或无工时兜底。
/// </summary>
public class ProcessCycleDefaultService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ProcessCycleDefault;

    public ProcessCycleDefaultService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<ProcessCycleDefaultDto>> GetAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<ProcessCycleDefaultDto>>($"{BaseUrl}/get");
            return response ?? ApiResponse<ProcessCycleDefaultDto>.Fail("获取配置失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<ProcessCycleDefaultDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(ProcessCycleDefaultDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<ProcessCycleDefaultDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
