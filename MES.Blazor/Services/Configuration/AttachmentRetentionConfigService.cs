using MES.Blazor.Helpers;
using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 系统-附件保留期（「系统参数」菜单）。单行配置：清理开关 / 批大小 / 四类附件保留年数。
/// </summary>
public class AttachmentRetentionConfigService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.AttachmentRetentionConfig;

    public AttachmentRetentionConfigService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<AttachmentRetentionConfigDto>> GetAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<AttachmentRetentionConfigDto>>($"{BaseUrl}/get");
            return response ?? ApiResponse<AttachmentRetentionConfigDto>.Fail("获取配置失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<AttachmentRetentionConfigDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(AttachmentRetentionConfigDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<AttachmentRetentionConfigDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
