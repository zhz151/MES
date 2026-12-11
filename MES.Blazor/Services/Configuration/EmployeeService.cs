using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Services;

public class EmployeeService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Employee;

    public EmployeeService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<EmployeeDto>>> GetPagedAsync(QueryParams query)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 })
                url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<EmployeeDto>>>(url);
            return response ?? ApiResponse<PagedResult<EmployeeDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<EmployeeDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 按生产工段获取启用员工（普通生产工位扫码操作人下拉），走 GetPagedAsync + SectionName 筛选
    /// </summary>
    public async Task<ApiResponse<List<EmployeeDto>>> GetBySectionAsync(string? sectionName)
        => await GetEnabledEmployeesAsync(new List<FilterDescriptor>
        {
            new() { Field = "SectionName", Operator = "equals", Value = sectionName }
        });

    /// <summary>
    /// 按报工职责获取启用员工（称重/委外经办/巡检等特殊现场报工候选）。
    /// 职责未配置时返回空集，由调用方回退全员（GetAllActiveAsync）。
    /// </summary>
    public async Task<ApiResponse<List<EmployeeDto>>> GetByDutyAsync(string dutyKey)
        => await GetEnabledEmployeesAsync(new List<FilterDescriptor>
        {
            new() { Field = "ReportDuties", Operator = "equals", Value = dutyKey }
        });

    /// <summary>获取全部启用员工（报工职责未配置时的回退来源）</summary>
    public async Task<ApiResponse<List<EmployeeDto>>> GetAllActiveAsync()
        => await GetEnabledEmployeesAsync(new List<FilterDescriptor>(), pageSize: 1000);

    /// <summary>按筛选条件获取启用员工，扫码操作人下拉统一入口（空值筛选自动忽略）</summary>
    private async Task<ApiResponse<List<EmployeeDto>>> GetEnabledEmployeesAsync(List<FilterDescriptor> filters, int pageSize = 200)
    {
        try
        {
            var query = new QueryParams { PageIndex = 1, PageSize = pageSize, SortBy = "Code" };
            var effective = filters
                .Where(f => !string.IsNullOrWhiteSpace(f.Value?.ToString()))
                .ToList();
            // IsActive 必须在服务端下推：否则先在 200 条里截断再过滤，可能把启用员工挤掉
            effective.Add(new FilterDescriptor { Field = "IsActive", Operator = "equals", Value = "true" });
            query.Filters = effective;
            var result = await GetPagedAsync(query);
            if (result.Success && result.Data != null)
                return ApiResponse<List<EmployeeDto>>.Ok(result.Data.Items.Where(e => e.IsActive).ToList());
            return ApiResponse<List<EmployeeDto>>.Fail(result.Message ?? "获取员工失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<EmployeeDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>当前登录账号对应的员工档案（扫码默认操作人；找不到档案时 Data=null）</summary>
    public async Task<ApiResponse<EmployeeDto?>> GetMeAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<EmployeeDto?>>($"{BaseUrl}/me")
                   ?? ApiResponse<EmployeeDto?>.Fail("请求失败");
        }
        catch (Exception ex) { return ApiResponse<EmployeeDto?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<EmployeeDto>> GetByCodeAsync(string code)
    {
        try
        {
            var url = $"{BaseUrl}/{Uri.EscapeDataString(code)}";
            return await _http.GetFromJsonAsync<ApiResponse<EmployeeDto>>(url)
                   ?? ApiResponse<EmployeeDto>.Fail("请求失败");
        }
        catch (Exception ex) { return ApiResponse<EmployeeDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<bool>> SaveAsync(EmployeeDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<EmployeeDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> DeleteAsync(int id)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<object?, ApiResponse<bool>>($"{BaseUrl}/delete/{id}", null);
            return response ?? ApiResponse<bool>.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>一键补齐存量员工登录账号（用户名=工号、密码=123456、仅扫码权限），返回新建账号数</summary>
    public async Task<ApiResponse<int>> SyncAccountsAsync()
    {
        try
        {
            var response = await _http.PostAsJsonAsync<object?, ApiResponse<int>>($"{BaseUrl}/sync-accounts", null);
            return response ?? ApiResponse<int>.Fail("补齐账号失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<int>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>列头筛选上下文（ExcelFilter 下拉选项）</summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
