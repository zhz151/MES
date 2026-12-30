using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Interfaces.Quality;

namespace MES.Blazor.Pages.Quality;

public partial class InspectionPatrolForm : IAsyncDisposable
{
    [Parameter] public int Id { get; set; }

    private static int MaxAttachments => InspectionPatrolService.MaxAttachmentPerType;

    /// <summary>页面脚本版本过旧（attachment.js 未加载）时的统一提示</summary>
    private const string StaleClientHint = "页面脚本未加载（页面版本过旧），请关闭本页重新打开，或按 Ctrl+Shift+R 强制刷新后再试";

    private bool _isEditMode;
    private bool _isSaving;
    private string _errorMessage = string.Empty;

    /// <summary>非致命提示（如「单据已保存但部分照片上传失败」）——与硬失败分开显示，避免红色误读</summary>
    private string _warningMessage = string.Empty;

    private InspectionPatrolDto _form = new();
    private string _patrolDate = DateTime.Today.ToString("yyyy-MM-dd");
    private string _batchNo = string.Empty;
    private string _processName = string.Empty;
    private string? _manufacturingSpec;
    private string _sectionName = string.Empty;

    private List<InspectionPatrolProcessGroupOption> _processGroupOptions = new();
    private List<string> _specOptions = new();
    private List<string> _sectionOptions = new();

    /// <summary>在产单位/车间 候选（区域车间档案 ∪ 委外单位档案；手输须命中档案）</summary>
    private InspectionPatrolPositionOptionsDto? _positionOptions;

    // ========== 照片 ==========
    private readonly List<ScanPhotoItem> _patrolPhotos = new();

    protected override async Task OnInitializedAsync()
    {
        _isEditMode = Id > 0;
        await LoadPositionOptionsAsync();
        await LoadEmployeesAsync();
        await LoadInspectorCandidatesAsync();
        if (_isEditMode)
            await LoadExistingAsync();
    }

    private async Task LoadPositionOptionsAsync()
    {
        var resp = await PatrolService.GetPositionOptionsAsync();
        if (resp.Success && resp.Data != null)
            _positionOptions = resp.Data;
    }

    private async Task LoadExistingAsync()
    {
        var response = await PatrolService.GetByIdAsync(Id);
        if (!response.Success || response.Data == null)
        {
            Snackbar.Add($"加载失败: {response.Message}", Severity.Error);
            return;
        }

        var dto = response.Data;
        _form = dto;
        _patrolDate = dto.PatrolDate.ToString("yyyy-MM-dd");
        _batchNo = dto.ProductionBatchNo;
        _processName = dto.ProcessName;
        _manufacturingSpec = dto.ManufacturingSpec;
        _sectionName = dto.SectionName;

        // 存量存档为纯姓名，回填选中项供下拉显示（档案里已无此人则包临时实例，仍能看到原文本）
        _inspectorEmp = ToEmployeeSelection(dto.Inspector);

        // 带出批次生产模式选项
        if (!string.IsNullOrWhiteSpace(dto.ProductionBatchNo))
        {
            var lookup = await PatrolService.LookupBatchAsync(dto.ProductionBatchNo);
            if (lookup.Success && lookup.Data != null)
            {
                _form.WorkOrderNo = lookup.Data.WorkOrderNo;
                _form.PlantGrade = lookup.Data.PlantGrade;
                _processGroupOptions = lookup.Data.ProcessGroups;
                UpdateSpecOptions();
                UpdateSectionOptions();
            }
        }

        // 加载已有照片预览
        foreach (var att in dto.Attachments)
        {
            var bytes = await PatrolService.GetAttachmentBytesAsync(Id, att.Id);
            if (bytes == null) continue;
            var base64 = Convert.ToBase64String(bytes);
            string? url;
            try
            {
                url = await JS.InvokeAsync<string?>("MES.base64ToObjectUrl", base64, att.ContentType);
            }
            catch (JSException)
            {
                Snackbar.Add(StaleClientHint, Severity.Warning);
                break;
            }
            if (string.IsNullOrEmpty(url)) continue;
            _patrolPhotos.Add(new ScanPhotoItem
            {
                AttachmentId = att.Id,
                FileName = att.FileName,
                ContentType = att.ContentType,
                Base64 = base64,
                PreviewUrl = url
            });
        }
    }

    // ========== 巡检人 自动补全（员工档案驱动） ==========

    /// <summary>全量启用员工（巡检人候选兜底 + 存量回填用）</summary>
    private List<EmployeeDto> _employees = new();

    /// <summary>巡检人选中项</summary>
    private EmployeeDto? _inspectorEmp;

    /// <summary>加载全量启用员工（巡检人候选兜底 + 存量回填用；空筛选自动忽略=不按工段收窄）</summary>
    private async Task LoadEmployeesAsync()
    {
        var resp = await EmployeeService.GetBySectionAsync(null);
        _employees = resp.Success && resp.Data != null ? resp.Data : new List<EmployeeDto>();
        if (_employees.Count == 0)
            Snackbar.Add("员工档案候选加载失败，请联系管理员检查员工档案", Severity.Warning);
    }

    /// <summary>巡检人候选（报工职责=巡检的员工；无人配置该职责时回退全量启用员工）</summary>
    private List<EmployeeDto> _inspectorCandidates = new();

    private async Task LoadInspectorCandidatesAsync()
    {
        var r = await EmployeeService.GetByDutyAsync(ReportDutyKeys.Patrol);
        _inspectorCandidates = r.Success && r.Data is { Count: > 0 } ? r.Data : _employees;
    }

    /// <summary>下拉显示文本：只显姓名（null 安全）</summary>
    private static string EmployeeDisplay(EmployeeDto? e) => e?.Name ?? string.Empty;

    /// <summary>
    /// 纯姓名 → 下拉选中项（档案命中用档案实例，档案外/为空则为空或临时实例）。
    /// 编辑已存单时用：档案里已无此人也要能把原文本显示出来。
    /// </summary>
    private EmployeeDto? ToEmployeeSelection(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _employees.FirstOrDefault(e =>
                   string.Equals(e.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? new EmployeeDto { Name = name.Trim() };
    }

    /// <summary>按姓名/工号内存模糊过滤（空关键字=列全部，上限 50）</summary>
    private static IEnumerable<EmployeeDto> FilterEmployees(IEnumerable<EmployeeDto> source, string? keyword)
    {
        IEnumerable<EmployeeDto> result;
        if (string.IsNullOrWhiteSpace(keyword))
        {
            result = source;
        }
        else
        {
            var kw = keyword.Trim();
            result = source.Where(e =>
                (e.Name?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.Code?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        return result.Take(50);
    }

    private static string EmployeeKey(EmployeeDto e)
        => string.IsNullOrEmpty(e.Code) ? (e.Name ?? string.Empty) : $"{e.Code}|{e.Name}";

    /// <summary>巡检人下拉过滤：候选优先（巡检职责），输入关键字时再并入全部启用员工命中项</summary>
    private Task<IEnumerable<EmployeeDto>> FilterInspectorAsync(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
            return Task.FromResult(FilterEmployees(_inspectorCandidates, keyword));

        var matched = FilterEmployees(_inspectorCandidates, keyword).ToList();
        // 关键字再并入全部启用员工命中项（允许临时参与巡检的非职责人员被搜到）
        var seen = matched.Select(EmployeeKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in FilterEmployees(_employees, keyword))
        {
            if (seen.Add(EmployeeKey(e))) matched.Add(e);
        }
        return Task.FromResult<IEnumerable<EmployeeDto>>(matched.Take(50));
    }

    private void OnInspectorSelected(EmployeeDto? emp)
    {
        _inspectorEmp = emp;
        if (emp != null) _form.Inspector = emp.Name;
    }

    /// <summary>巡检人手输通道：文本与当前选中项一致=下拉回填（忽略），否则视为档案外手输并脱离选中态</summary>
    private void OnInspectorTextChanged(string? text)
    {
        if (_inspectorEmp != null && string.Equals(EmployeeDisplay(_inspectorEmp), text, StringComparison.Ordinal))
            return;
        _inspectorEmp = null;
        _form.Inspector = text ?? string.Empty;
    }

    // ========== 在产单位候选（区域车间 ∪ 委外单位档案；手输须命中档案） ==========

    private static IEnumerable<string> SearchOption(List<string>? options, string? keyword)
    {
        if (options == null || options.Count == 0) return Enumerable.Empty<string>();
        if (string.IsNullOrWhiteSpace(keyword)) return options.Take(50);
        var kw = keyword.Trim();
        return options.Where(o => o.Contains(kw, StringComparison.OrdinalIgnoreCase)).Take(50);
    }

    private Task<IEnumerable<string>> SearchOptionAsync(List<string>? options, string? keyword)
        => Task.FromResult(SearchOption(options, keyword));

    /// <summary>在产单位/车间 值变更（可手输，提交时校验须命中档案）</summary>
    private void OnProductionUnitChanged(string? value)
    {
        _form.ProductionUnit = value;
    }

    // ========== 生产批号带出 ==========

    private async Task OnBatchNoChanged(string value)
    {
        _batchNo = value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_batchNo)) return;
        await LookupBatchAsync();
    }

    private async Task LookupBatchAsync()
    {
        if (string.IsNullOrWhiteSpace(_batchNo))
        {
            Snackbar.Add("请先输入生产批号", Severity.Warning);
            return;
        }

        var response = await PatrolService.LookupBatchAsync(_batchNo.Trim());
        if (!response.Success)
        {
            Snackbar.Add($"查询失败: {response.Message}", Severity.Error);
            return;
        }
        if (response.Data == null)
        {
            Snackbar.Add($"生产批号「{_batchNo}」不存在", Severity.Warning);
            _processGroupOptions = new();
            _specOptions = new();
            _sectionOptions = new();
            return;
        }

        _batchNo = response.Data.ProductionBatchNo;
        _form.ProductionBatchId = response.Data.ProductionBatchId;
        _form.WorkOrderNo = response.Data.WorkOrderNo;
        _form.PlantGrade = response.Data.PlantGrade;

        // 批次在产信息带出：委外单位 → 在产单位/车间。带出后可改选（提交须命中档案）。
        if (!string.IsNullOrWhiteSpace(response.Data.CurrentOutsource))
            _form.ProductionUnit = response.Data.CurrentOutsource;

        _processGroupOptions = response.Data.ProcessGroups;

        // 默认定位批次当前位置（在产当前工段 / 待产下一工段），仍可改选其它生产模式/工段
        var suggestedPg = response.Data.SuggestedProcessGroupId is int suggestedGroupId
            ? _processGroupOptions.FirstOrDefault(p => p.ProcessGroupId == suggestedGroupId)
            : null;
        if (suggestedPg != null)
        {
            _processName = suggestedPg.ProcessName;
            _manufacturingSpec = suggestedPg.ManufacturingSpec;
            _sectionName = response.Data.SuggestedSectionKey ?? string.Empty;
        }
        // 无位置建议时：保持已选生产模式（若仍存在），否则默认第一道生产模式
        else if (_processGroupOptions.All(pg => !ProcessDisplayHelper.IsSameProcessMode(pg.ProcessName, _processName)))
        {
            _processName = _processGroupOptions.FirstOrDefault()?.ProcessName ?? string.Empty;
            _manufacturingSpec = null;
            _sectionName = string.Empty;
        }
        UpdateSpecOptions();
        UpdateSectionOptions();
        Snackbar.Add("已带出批次信息", Severity.Success);
    }

    private void OnProcessNameChanged(string? value)
    {
        _processName = value ?? string.Empty;
        _manufacturingSpec = null;
        _sectionName = string.Empty;
        UpdateSpecOptions();
        UpdateSectionOptions();
    }

    private void OnManufacturingSpecChanged(string? value)
    {
        _manufacturingSpec = value;
        _sectionName = string.Empty;
        UpdateSectionOptions();
    }

    /// <summary>按所选生产模式列出可用制造规格</summary>
    private void UpdateSpecOptions()
    {
        // 存量/历史写法（英文 Key 或旧显示名）归一为当前选项显示名，保证下拉能选中
        var matchedName = _processGroupOptions
            .FirstOrDefault(pg => ProcessDisplayHelper.IsSameProcessMode(pg.ProcessName, _processName))?.ProcessName;
        if (!string.IsNullOrEmpty(matchedName) && !string.Equals(matchedName, _processName, StringComparison.Ordinal))
            _processName = matchedName;

        _specOptions = _processGroupOptions
            .Where(pg => ProcessDisplayHelper.IsSameProcessMode(pg.ProcessName, _processName) && !string.IsNullOrWhiteSpace(pg.ManufacturingSpec))
            .Select(pg => pg.ManufacturingSpec!)
            .Distinct()
            .OrderBy(s => s)
            .ToList();

        if (_manufacturingSpec != null && !_specOptions.Contains(_manufacturingSpec))
            _manufacturingSpec = null;
        if (_manufacturingSpec == null && _specOptions.Count > 0)
            _manufacturingSpec = _specOptions[0];
    }

    /// <summary>按 生产模式名称+制造规格 定位生产模式，列出其工段</summary>
    private void UpdateSectionOptions()
    {
        var pg = _processGroupOptions.FirstOrDefault(p =>
                     ProcessDisplayHelper.IsSameProcessMode(p.ProcessName, _processName) && p.ManufacturingSpec == _manufacturingSpec)
                 ?? _processGroupOptions.FirstOrDefault(p => ProcessDisplayHelper.IsSameProcessMode(p.ProcessName, _processName));

        _sectionOptions = pg?.Sections ?? new List<string>();
        if (!string.IsNullOrEmpty(_sectionName) && !_sectionOptions.Contains(_sectionName))
            _sectionName = string.Empty;
        if (string.IsNullOrEmpty(_sectionName) && _sectionOptions.Count > 0)
            _sectionName = _sectionOptions[0];
    }

    // ========== 结果判定 ==========

    /// <summary>合格时不保留现场处理与上报（避免切换后残留不合格侧数据）</summary>
    private void OnResultJudgmentChanged(InspectionResultJudgment value)
    {
        _form.ResultJudgment = value;
        if (value != InspectionResultJudgment.Fail)
        {
            _form.OnSiteAction = null;
            _form.NeedReportToNcr = false;
        }
    }

    /// <summary>上报仅在判定为不合格时可选；切回合格时取消勾选</summary>
    private void OnNeedReportChanged(bool value)
    {
        _form.NeedReportToNcr = _form.ResultJudgment == InspectionResultJudgment.Fail && value;
    }

    // ========== 照片 ==========

    /// <summary>
    /// 删除已保存的附件（由 ScanPhotoPicker.OnDeleteExisting 调用）。
    /// 返回 true 表示已删除，组件据此移除本地项；待上传项由组件自行移除、不走本方法。
    /// </summary>
    private async Task<bool> RemovePhotoAsync(ScanPhotoItem photo)
    {
        try
        {
            if (photo.AttachmentId.HasValue)
            {
                var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
                {
                    ["ContentText"] = $"确定要删除照片「{photo.FileName}」吗？",
                    ["ConfirmText"] = "确认删除",
                    ["Color"] = Color.Error
                });
                var dr = await dialog.Result;
                // dr 为 null（对话框被环境销毁/未返回结果）时按「取消」处理，避免 NRE
                if (dr is null || dr.Canceled) return false;

                var result = await PatrolService.DeleteAttachmentAsync(Id, photo.AttachmentId.Value);
                if (!result.Success)
                {
                    Snackbar.Add(result.Message ?? "删除照片失败", Severity.Error);
                    return false;
                }
            }

            Snackbar.Add("照片已删除", Severity.Success);
            return true;
        }
        catch (Exception ex)
        {
            // 异常必须落成可见反馈：本方法被 ScanPhotoPicker.OnDeleteExisting 直接 await，
            // 未捕获会冒泡到 MudIconButton.OnClickHandler，按钮表现为「点了没反应」
            Snackbar.Add($"删除照片失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            return false;
        }
    }

    // ========== 保存 ==========

    private async Task Save()
    {
        _errorMessage = string.Empty;
        _warningMessage = string.Empty;

        var errors = new List<string>();
        if (!DateTime.TryParse(_patrolDate, out var patrolDate))
            errors.Add("巡检日期格式无效（请用 yyyy-MM-dd）");
        if (string.IsNullOrWhiteSpace(_form.Inspector)) errors.Add("巡检人不能为空");
        if (string.IsNullOrWhiteSpace(_batchNo)) errors.Add("生产批号不能为空");
        if (string.IsNullOrWhiteSpace(_processName)) errors.Add("生产模式不能为空");
        if (string.IsNullOrWhiteSpace(_sectionName)) errors.Add("工段名称不能为空");
        if (string.IsNullOrWhiteSpace(_form.InspectionContent)) errors.Add("巡检内容描述不能为空");
        if (_form.ResultJudgment == InspectionResultJudgment.Fail
            && string.IsNullOrWhiteSpace(_form.OnSiteAction))
            errors.Add("结果判定为不合格时，现场处理不能为空");

        var productionUnit = _form.ProductionUnit?.Trim();
        if (!string.IsNullOrWhiteSpace(productionUnit)
            && !(_positionOptions?.ProductionUnits?.Any(u => string.Equals(u, productionUnit, StringComparison.OrdinalIgnoreCase)) ?? false))
            errors.Add($"在产单位/车间 '{productionUnit}' 不在可选列表中，请从下拉列表选择");

        if (errors.Count > 0)
        {
            var msg = string.Join("；", errors);
            Snackbar.Add(msg, Severity.Error);
            _errorMessage = msg;
            return;
        }

        _isSaving = true;
        StateHasChanged();
        try
        {
            var isFail = _form.ResultJudgment == InspectionResultJudgment.Fail;
            var onSiteAction = isFail && !string.IsNullOrWhiteSpace(_form.OnSiteAction)
                ? _form.OnSiteAction.Trim() : null;

            InspectionPatrolDto? saved;
            if (_isEditMode)
            {
                var result = await PatrolService.UpdateAsync(Id, new UpdateInspectionPatrolRequest
                {
                    PatrolDate = patrolDate,
                    Inspector = _form.Inspector,
                    ProductionBatchNo = _batchNo.Trim(),
                    ProductionBatchId = _form.ProductionBatchId,
                    ProcessName = _processName,
                    ManufacturingSpec = _manufacturingSpec,
                    SectionName = _sectionName,
                    ProductionUnit = string.IsNullOrWhiteSpace(productionUnit) ? null : productionUnit,
                    InspectionContent = _form.InspectionContent.Trim(),
                    ResultJudgment = _form.ResultJudgment,
                    OnSiteAction = onSiteAction,
                    NeedReportToNcr = isFail && _form.NeedReportToNcr
                });
                if (!result.Success || result.Data == null)
                {
                    _errorMessage = result.Message ?? "保存失败";
                    Snackbar.Add($"保存失败: {_errorMessage}", Severity.Error);
                    return;
                }
                saved = result.Data;
            }
            else
            {
                var result = await PatrolService.CreateAsync(new CreateInspectionPatrolRequest
                {
                    PatrolDate = patrolDate,
                    Inspector = _form.Inspector.Trim(),
                    DataSource = "MANUAL",
                    ProductionBatchNo = _batchNo.Trim(),
                    ProductionBatchId = _form.ProductionBatchId,
                    ProcessName = _processName,
                    ManufacturingSpec = _manufacturingSpec,
                    SectionName = _sectionName,
                    ProductionUnit = string.IsNullOrWhiteSpace(productionUnit) ? null : productionUnit,
                    InspectionContent = _form.InspectionContent.Trim(),
                    ResultJudgment = _form.ResultJudgment,
                    OnSiteAction = onSiteAction,
                    NeedReportToNcr = isFail && _form.NeedReportToNcr
                });
                if (!result.Success || result.Data == null)
                {
                    _errorMessage = result.Message ?? "创建失败";
                    Snackbar.Add($"创建失败: {_errorMessage}", Severity.Error);
                    return;
                }
                saved = result.Data;
            }

            // 上传待上传照片
            var uploadFailed = 0;
            var pending = _patrolPhotos.Where(p => !p.AttachmentId.HasValue).ToList();

            foreach (var photo in pending)
            {
                try
                {
                    var bytes = Convert.FromBase64String(photo.Base64);
                    var up = await PatrolService.UploadAttachmentAsync(
                        saved.Id, InspectionPatrolPhotoTypes.Patrol, bytes, photo.FileName, photo.ContentType);
                    if (!up.Success || up.Data == null)
                    {
                        uploadFailed++;
                        continue;
                    }
                    // 回填附件 Id：留在本页重试时不会重复上传同一张
                    photo.AttachmentId = up.Data.Id;
                }
                catch (Exception)
                {
                    uploadFailed++;
                }
            }

            if (uploadFailed > 0)
            {
                // 不跳转：留在本页让失败可见，用户可直接再点「保存」重试（已成功的照片不会重复上传）
                _warningMessage = $"巡检单已保存，但有 {uploadFailed} 张照片上传失败。请再点一次「保存」重试，或稍后进入编辑页补传。";
                Snackbar.Add(_warningMessage, Severity.Warning);
                return;
            }

            Snackbar.Add("保存成功", Severity.Success);

            Navigation.NavigateTo("/quality/patrol-and-self-inspection/inspection-patrol");
        }
        catch (Exception ex)
        {
            _errorMessage = ErrorMessageHelper.ToChinese(ex);
            Snackbar.Add(_errorMessage, Severity.Error);
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private void GoBack() => Navigation.NavigateTo("/quality/patrol-and-self-inspection/inspection-patrol");

    public async ValueTask DisposeAsync()
    {
        try { await JS.InvokeVoidAsync("MES.revokeAllObjectUrls"); } catch { }
    }
}
