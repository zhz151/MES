using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 系统-单位信息（「系统参数」菜单）。单行配置：单位名称 + 系统标题。
/// </summary>
public class SystemProfileService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.SystemProfile;

    public SystemProfileService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<SystemProfileDto>> GetAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<SystemProfileDto>>($"{BaseUrl}/get");
            return response ?? ApiResponse<SystemProfileDto>.Fail("获取单位信息失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SystemProfileDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(SystemProfileDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<SystemProfileDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
