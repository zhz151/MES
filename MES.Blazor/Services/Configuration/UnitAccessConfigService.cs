using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 系统-单位授权（2026-12-28，仅超级管理员可见）。单行配置：单位管理员账号 / 页面白名单 / 数据工具可见实体清单。
/// </summary>
public class UnitAccessConfigService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.UnitAccessConfig;

    public UnitAccessConfigService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<UnitAccessConfigDto>> GetAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<UnitAccessConfigDto>>($"{BaseUrl}/get");
            return response ?? ApiResponse<UnitAccessConfigDto>.Fail("获取配置失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<UnitAccessConfigDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(UnitAccessConfigDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<UnitAccessConfigDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
