using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Api.Controllers.Configuration;

[ApiController]
[Route("api/dict-value-definition")]
[Authorize]
public class DictValueDefinitionController : ControllerBase
{
    private readonly IDictValueDefinitionService _service;

    /// <summary>NCR 页面允许质量编辑维护的字典键白名单</summary>
    private static readonly HashSet<string> NcrManagedDictKeys = new(StringComparer.Ordinal)
    {
        DictValueDefaults.NcrResponsibilityKey,
        DictValueDefaults.NcrDisposalKey
    };

    public DictValueDefinitionController(IDictValueDefinitionService service)
    {
        _service = service;
    }

    /// <summary>是否拥有全部字典维护权（Admin）</summary>
    private bool CanManageAllDictionaries =>
        Roles.Policies.ConfigurationEdit.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Any(r => User.IsInRole(r.Trim()));

    private bool CanAccessDictKey(string? dictKey) =>
        CanManageAllDictionaries ||
        (!string.IsNullOrWhiteSpace(dictKey) && NcrManagedDictKeys.Contains(dictKey));

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.NcrDictionaryEdit)]
    public async Task<ActionResult<ApiResponse<PagedResult<DictValueDefinitionDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        QueryParams query = new() { PageIndex = pageIndex, PageSize = pageSize, Keyword = keyword, SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy, IsDescending = isDescending };
        if (!string.IsNullOrEmpty(filters))
            query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new List<FilterDescriptor>();

        if (!CanManageAllDictionaries)
        {
            // 非超级管理员仅可访问 NCR 字典（处置方式/责任类别）：校验客户端 DictKey 筛选并追加白名单约束
            var dictKeyFilters = query.Filters?
                .Where(f => string.Equals(f.Field, "DictKey", StringComparison.OrdinalIgnoreCase))
                .ToList() ?? new List<FilterDescriptor>();
            if (dictKeyFilters.Count == 0)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<PagedResult<DictValueDefinitionDto>>.Fail("无权查看该字典数据"));
            foreach (var filter in dictKeyFilters)
            {
                var op = (filter.Operator ?? string.Empty).ToLowerInvariant();
                if (op == "equals")
                {
                    if (!NcrManagedDictKeys.Contains(filter.Value ?? string.Empty))
                        return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<PagedResult<DictValueDefinitionDto>>.Fail("无权查看该字典数据"));
                }
                else if (op == "in")
                {
                    if (filter.Values == null || filter.Values.Count == 0 || filter.Values.Any(v => !NcrManagedDictKeys.Contains(v)))
                        return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<PagedResult<DictValueDefinitionDto>>.Fail("无权查看该字典数据"));
                }
                else
                {
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<PagedResult<DictValueDefinitionDto>>.Fail("无权查看该字典数据"));
                }
            }
            query.Filters ??= new List<FilterDescriptor>();
            query.Filters.Add(new FilterDescriptor
            {
                Field = "DictKey",
                Operator = "in",
                Values = NcrManagedDictKeys.ToList()
            });
        }

        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<DictValueDefinitionDto>>.Ok(result));
    }

    /// <summary>全量显示映射：DictKey → Value → DisplayName（配置表优先，兜底 DictValueDefaults），前端显示层用</summary>
    [HttpGet("display-map")]
    public async Task<ActionResult<ApiResponse<Dictionary<string, Dictionary<string, string>>>>> GetDisplayMap()
    {
        var result = await _service.GetDisplayMapAsync();
        return Ok(ApiResponse<Dictionary<string, Dictionary<string, string>>>.Ok(result));
    }

    /// <summary>启用字典值列表：配置表 IsEnabled=true 按 DisplayOrder 升序 + 静态兜底追加末尾（下拉选项动态加载用）</summary>
    [HttpGet("enabled-values")]
    public async Task<ActionResult<ApiResponse<List<DictValueInfoDto>>>> GetEnabledValues([FromQuery] string? key)
    {
        var result = await _service.GetEnabledValuesAsync(key ?? string.Empty);
        return Ok(ApiResponse<List<DictValueInfoDto>>.Ok(result));
    }

    /// <summary>列筛选上下文：可筛列的 DISTINCT 值，供前端 ExcelFilter 下拉加载</summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.ConfigurationView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>恢复默认：为该 DictKey 生成静态兜底（DictValueDefaults）中缺失的默认行，返回新增行数</summary>
    [HttpPost("restore-defaults")]
    [Authorize(Roles = Roles.Policies.NcrDictionaryEdit)]
    public async Task<ActionResult<ApiResponse<int>>> RestoreDefaults([FromQuery] string? key)
    {
        var dictKey = key ?? string.Empty;
        if (!CanAccessDictKey(dictKey))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<int>.Fail("无权维护该字典"));
        var result = await _service.RestoreDefaultsAsync(dictKey);
        return Ok(ApiResponse<int>.Ok(result));
    }

    /// <summary>字典值被业务数据引用的条数（删除前校验，>0 禁止删除）</summary>
    [HttpGet("usage")]
    [Authorize(Roles = Roles.Policies.NcrDictionaryEdit)]
    public async Task<ActionResult<ApiResponse<int>>> GetUsage([FromQuery] string? key, [FromQuery] string? value)
    {
        var dictKey = key ?? string.Empty;
        if (!CanAccessDictKey(dictKey))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<int>.Fail("无权维护该字典"));
        var result = await _service.GetUsageCountAsync(dictKey, value ?? string.Empty);
        return Ok(ApiResponse<int>.Ok(result));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.ConfigurationView)]
    public async Task<ActionResult<ApiResponse<DictValueDefinitionDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        if (result == null)
            return NotFound(ApiResponse<DictValueDefinitionDto>.Fail("字典值配置不存在"));
        return Ok(ApiResponse<DictValueDefinitionDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.NcrDictionaryEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] DictValueDefinitionDto dto)
    {
        if (!CanManageAllDictionaries)
        {
            if (!CanAccessDictKey(dto.DictKey))
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<bool>.Fail("无权维护该字典"));
            if (dto.Id > 0)
            {
                // 更新场景：以库内原字典键为准，禁止借修改行跨字典写入
                var existing = await _service.GetByIdAsync(dto.Id);
                if (existing == null || !CanAccessDictKey(existing.DictKey))
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<bool>.Fail("无权维护该字典"));
            }
        }
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("delete/{id}")]
    [Authorize(Roles = Roles.Policies.NcrDictionaryEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
    {
        if (!CanManageAllDictionaries)
        {
            var existing = await _service.GetByIdAsync(id);
            if (existing == null || !CanAccessDictKey(existing.DictKey))
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<bool>.Fail("无权维护该字典"));
        }
        var result = await _service.DeleteAsync(id);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
