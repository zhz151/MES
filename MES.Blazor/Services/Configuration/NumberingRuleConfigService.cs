using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 单据编号规则配置（「系统参数」菜单 → 系统-单据编号规则，2026-12-21 独立配置表 NumberingRuleConfigs）。
/// </summary>
public class NumberingRuleConfigService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.NumberingRuleConfig;

    public NumberingRuleConfigService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<List<NumberingRuleConfigDto>>> GetAllAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<NumberingRuleConfigDto>>>($"{BaseUrl}/list");
            return response ?? ApiResponse<List<NumberingRuleConfigDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<NumberingRuleConfigDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<NumberingRuleConfigDto>> SaveAsync(NumberingRuleConfigSaveRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<NumberingRuleConfigSaveRequest, ApiResponse<NumberingRuleConfigDto>>($"{BaseUrl}/save", request);
            return response ?? ApiResponse<NumberingRuleConfigDto>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<NumberingRuleConfigDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
