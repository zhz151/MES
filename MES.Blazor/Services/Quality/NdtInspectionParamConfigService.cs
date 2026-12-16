using MES.Core.DTOs.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 无损检验报告参数默认值配置前端服务（按检验项目一行：涡流 / 超声波）。
/// </summary>
public class NdtInspectionParamConfigService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.NdtInspectionParamConfig;

    public NdtInspectionParamConfigService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<List<NdtInspectionParamConfigDto>>> GetAllAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<NdtInspectionParamConfigDto>>>($"{BaseUrl}/get")
                   ?? ApiResponse<List<NdtInspectionParamConfigDto>>.Fail("获取参数配置失败");
        }
        catch (Exception ex) { return ApiResponse<List<NdtInspectionParamConfigDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<bool>> SaveAsync(List<NdtInspectionParamConfigDto> configs)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<NdtInspectionParamConfigDto>, ApiResponse<bool>>($"{BaseUrl}/save", configs)
                   ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex) { return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
