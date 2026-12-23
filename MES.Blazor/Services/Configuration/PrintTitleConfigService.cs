using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 系统-打印配置（「系统参数」菜单）。各细类配置标题（手工填写，留空=默认标题）+ 页脚/列表打印约定。
/// </summary>
public class PrintTitleConfigService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.PrintTitleConfig;

    public PrintTitleConfigService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<PrintTitleConfigDto>> GetAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<PrintTitleConfigDto>>($"{BaseUrl}/get");
            return response ?? ApiResponse<PrintTitleConfigDto>.Fail("获取打印配置失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PrintTitleConfigDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(PrintTitleConfigDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<PrintTitleConfigDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
