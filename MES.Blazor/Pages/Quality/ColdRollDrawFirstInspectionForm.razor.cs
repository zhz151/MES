using System.Globalization;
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

public partial class ColdRollDrawFirstInspectionForm : IAsyncDisposable
{
    [Parameter] public int Id { get; set; }

    private static int MaxAttachments => ColdRollDrawFirstInspectionService.MaxAttachmentCount;

    /// <summary>
    /// JS 互操作目标不存在时的统一提示。
    /// 典型成因：浏览器仍在运行「attachment.js 加入之前」加载的旧版页面/SW 缓存。
    /// </summary>
    private const string StaleClientHint = "页面脚本未加载（页面版本过旧），请关闭本页重新打开，或按 Ctrl+Shift+R 强制刷新后再试";

    /// <summary>工段固定两项：冷轧 / 冷拔</summary>
    private static readonly List<string> SectionOptions = new()
    {
        SectionKeys.ColdRolling,
        SectionKeys.ColdDraw
    };

    private bool _isEditMode;
    private bool _isSaving;
    private string _errorMessage = string.Empty;
    private string _warningMessage = string.Empty;

    private ColdRollDrawFirstInspectionDto _form = new();
    private string _inspectionDate = DateTime.Now.ToString("yyyy-MM-dd");
    private string _inspectionTimeText = DateTime.Now.ToString("HH:mm");
    private string _batchNo = string.Empty;
    private string _processName = string.Empty;
    private string? _manufacturingSpec;
    private string _sectionName = SectionKeys.ColdRolling;
    private string? _equipmentNo;
    private int _inspectionQuantity;
    private FirstInspectionItemResult? _appearanceResult;
    private FirstInspectionItemResult? _innerHoleResult;
    private bool _meetsRequirement = true;

    private List<ColdRollDrawFirstInspectionProcessGroupOption> _processGroupOptions = new();
    private List<string> _specOptions = new();
    private List<string> _equipmentOptions = new();

    // ========== 操作人员工 ==========
    private List<EmployeeDto> _employees = new();
    private EmployeeDto? _operatorEmp;

    // ========== 照片 ==========
    private readonly List<ScanPhotoItem> _photos = new();

    protected override async Task OnInitializedAsync()
    {
        _isEditMode = Id > 0;
        await LoadEmployeesAsync();
        await LoadEquipmentOptionsAsync();
        if (_isEditMode)
        {
            await LoadExistingAsync();
        }
    }

    private async Task LoadEquipmentOptionsAsync()
    {
        var resp = await EquipmentService.GetOptionsAsync();
        var list = resp.Success && resp.Data != null ? resp.Data : new List<MES.Core.DTOs.Equipment.EquipmentOptionDto>();
        _equipmentOptions = list
            .Select(e => string.IsNullOrWhiteSpace(e.EquipmentShortName) ? e.EquipmentName : e.EquipmentShortName!)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
    }

    private async Task LoadExistingAsync()
    {
        var response = await FirstInspectionService.GetByIdAsync(Id);
        if (!response.Success || response.Data == null)
        {
            Snackbar.Add($"加载失败: {response.Message}", Severity.Error);
            return;
        }

        var dto = response.Data;
        _form = dto;
        _inspectionDate = dto.InspectionTime.ToString("yyyy-MM-dd");
        _inspectionTimeText = dto.InspectionTime.ToString("HH:mm");
        _batchNo = dto.ProductionBatchNo;
        _processName = dto.ProcessName;
        _manufacturingSpec = dto.ManufacturingSpec;
        _sectionName = string.IsNullOrWhiteSpace(dto.SectionName) ? SectionKeys.ColdRolling : dto.SectionName!;
        _equipmentNo = dto.EquipmentNo;
        _inspectionQuantity = dto.InspectionQuantity;
        _appearanceResult = dto.AppearanceResult;
        _innerHoleResult = dto.InnerHoleResult;
        _meetsRequirement = dto.MeetsRequirement;

        // 存量设备号不在台账候选中（已改名/已删）时补入候选，保证下拉能显示原值
        if (!string.IsNullOrWhiteSpace(_equipmentNo)
            && !_equipmentOptions.Contains(_equipmentNo!, StringComparer.OrdinalIgnoreCase))
        {
            _equipmentOptions.Insert(0, _equipmentNo!);
        }

        // 存量存档为纯姓名，回填选中项供下拉显示（档案里已无此人则包临时实例，仍能看到原文本）
        _operatorEmp = ToEmployeeSelection(dto.Operator);

        // 带出批次生产模式选项
        if (!string.IsNullOrWhiteSpace(dto.ProductionBatchNo))
        {
            var lookup = await FirstInspectionService.LookupBatchAsync(dto.ProductionBatchNo);
            if (lookup.Success && lookup.Data != null)
            {
                _form.WorkOrderNo = lookup.Data.WorkOrderNo;
                _form.PlantGrade = lookup.Data.PlantGrade;
                _processGroupOptions = lookup.Data.ProcessGroups;
                UpdateSpecOptions(keepCurrent: true);
            }
        }

        // 加载已有照片预览
        foreach (var att in dto.Attachments)
        {
            var bytes = await FirstInspectionService.GetAttachmentBytesAsync(Id, att.Id);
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
            _photos.Add(new ScanPhotoItem
            {
                AttachmentId = att.Id,
                FileName = att.FileName,
                ContentType = att.ContentType,
                Base64 = base64,
                PreviewUrl = url
            });
        }
    }

    // ========== 操作人自动补全 ==========

    private async Task LoadEmployeesAsync()
    {
        var resp = await EmployeeService.GetBySectionAsync(null);
        _employees = resp.Success && resp.Data != null ? resp.Data : new List<EmployeeDto>();
        if (_employees.Count == 0)
            Snackbar.Add("员工档案候选加载失败，请联系管理员检查员工档案", Severity.Warning);
    }

    private static string EmployeeDisplay(EmployeeDto? e) => e?.Name ?? string.Empty;

    private EmployeeDto? ToEmployeeSelection(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _employees.FirstOrDefault(e =>
                   string.Equals(e.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? new EmployeeDto { Name = name.Trim() };
    }

    private static bool MatchesKeyword(EmployeeDto e, string kw)
        => (e.Name?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false)
        || (e.Code?.Contains(kw, StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>操作人候选：启用员工按工段（冷轧+冷拔，本质自检）软过滤，无候选回退全员；关键字可搜全员</summary>
    private Task<IEnumerable<EmployeeDto>> FilterOperatorAsync(string? keyword)
    {
        var source = _employees;
        var inSection = _employees.Where(e => (e.SectionName ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Any(s => SectionOptions.Contains(s.Trim(), StringComparer.OrdinalIgnoreCase))).ToList();
        if (inSection.Count > 0) source = inSection;

        if (string.IsNullOrWhiteSpace(keyword))
            return Task.FromResult(source.Take(50));

        var kw = keyword.Trim();
        var matched = source.Where(e => MatchesKeyword(e, kw)).ToList();
        var seen = matched.Select(e => e.Id).ToHashSet();
        foreach (var e in _employees)
        {
            if (MatchesKeyword(e, kw) && seen.Add(e.Id)) matched.Add(e);
        }
        return Task.FromResult<IEnumerable<EmployeeDto>>(matched.Take(50));
    }

    private void OnOperatorSelected(EmployeeDto? emp)
    {
        _operatorEmp = emp;
        if (emp != null) _form.Operator = emp.Name;
    }

    /// <summary>操作人手输通道：文本与当前选中项一致=下拉回填（忽略），否则视为档案外手输并脱离选中态</summary>
    private void OnOperatorTextChanged(string? text)
    {
        if (_operatorEmp != null && string.Equals(EmployeeDisplay(_operatorEmp), text, StringComparison.Ordinal))
            return;
        _operatorEmp = null;
        _form.Operator = text ?? string.Empty;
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

        var response = await FirstInspectionService.LookupBatchAsync(_batchNo.Trim());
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
            return;
        }

        _batchNo = response.Data.ProductionBatchNo;
        _form.WorkOrderNo = response.Data.WorkOrderNo;
        _form.PlantGrade = response.Data.PlantGrade;
        _processGroupOptions = response.Data.ProcessGroups;

        // 默认定位批次当前位置（在产当前工段 / 待产下一工段），工段仅在其为冷轧/冷拔时跟随，否则保持当前选择
        var suggestedPg = response.Data.SuggestedProcessGroupId is int suggestedGroupId
            ? _processGroupOptions.FirstOrDefault(p => p.ProcessGroupId == suggestedGroupId)
            : null;
        if (suggestedPg != null)
        {
            _processName = suggestedPg.ProcessName;
            _manufacturingSpec = suggestedPg.ManufacturingSpec;
            if (IsFirstInspectionSection(response.Data.SuggestedSectionKey))
                _sectionName = response.Data.SuggestedSectionKey!;
        }
        else if (_processGroupOptions.All(pg => !ProcessDisplayHelper.IsSameProcessMode(pg.ProcessName, _processName)))
        {
            _processName = _processGroupOptions.FirstOrDefault()?.ProcessName ?? string.Empty;
            _manufacturingSpec = null;
        }
        UpdateSpecOptions(keepCurrent: true);
        Snackbar.Add("已带出批次信息", Severity.Success);
    }

    private static bool IsFirstInspectionSection(string? sectionKey)
        => string.Equals(sectionKey, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase)
        || string.Equals(sectionKey, SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase);

    private void OnProcessNameChanged(string? value)
    {
        _processName = value ?? string.Empty;
        _manufacturingSpec = null;
        UpdateSpecOptions();
    }

    private void OnManufacturingSpecChanged(string? value) => _manufacturingSpec = value;

    /// <summary>按所选生产模式列出可用制造规格</summary>
    private void UpdateSpecOptions(bool keepCurrent = false)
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

        if (!keepCurrent && _manufacturingSpec != null && !_specOptions.Contains(_manufacturingSpec))
            _manufacturingSpec = null;
        if (_manufacturingSpec == null && _specOptions.Count > 0)
            _manufacturingSpec = _specOptions[0];
    }

    // ========== 照片 ==========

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
                if (dr is null || dr.Canceled) return false;

                var result = await FirstInspectionService.DeleteAttachmentAsync(Id, photo.AttachmentId.Value);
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

        var dateOk = DateTime.TryParseExact(_inspectionDate?.Trim(), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var inspectionDate);
        if (!dateOk) errors.Add("首检日期格式无效（请用 yyyy-MM-dd）");

        var timeOk = TimeSpan.TryParseExact(_inspectionTimeText?.Trim(), new[] { "h\\:mm", "hh\\:mm" },
            CultureInfo.InvariantCulture, out var inspectionTime);
        if (!timeOk) errors.Add("首检时间格式无效（请用 HH:mm）");

        if (string.IsNullOrWhiteSpace(_form.Operator)) errors.Add("操作人不能为空");
        if (string.IsNullOrWhiteSpace(_batchNo)) errors.Add("生产批号不能为空");
        if (string.IsNullOrWhiteSpace(_processName)) errors.Add("生产模式不能为空");
        if (string.IsNullOrWhiteSpace(_sectionName)) errors.Add("工段名称不能为空");
        if (_inspectionQuantity <= 0) errors.Add("首检支数必须大于 0");
        if (!_appearanceResult.HasValue) errors.Add("请选择检项-外表");
        if (!_innerHoleResult.HasValue) errors.Add("请选择检项-内孔");
        if (!_meetsRequirement && string.IsNullOrWhiteSpace(_form.OnSiteAction))
            errors.Add("符合要求为否时，现场处理不能为空");

        if (errors.Count > 0)
        {
            var msg = string.Join("；", errors);
            Snackbar.Add(msg, Severity.Error);
            _errorMessage = msg;
            return;
        }

        var inspectionTimeFinal = inspectionDate.Date + inspectionTime;
        var matchedPg = _processGroupOptions.FirstOrDefault(p =>
            ProcessDisplayHelper.IsSameProcessMode(p.ProcessName, _processName) && p.ManufacturingSpec == _manufacturingSpec)
            ?? _processGroupOptions.FirstOrDefault(p => ProcessDisplayHelper.IsSameProcessMode(p.ProcessName, _processName));

        _isSaving = true;
        StateHasChanged();
        try
        {
            ColdRollDrawFirstInspectionDto? saved;
            if (_isEditMode)
            {
                var result = await FirstInspectionService.UpdateAsync(Id, new UpdateColdRollDrawFirstInspectionRequest
                {
                    InspectionTime = inspectionTimeFinal,
                    Operator = _form.Operator.Trim(),
                    EquipmentNo = _equipmentNo,
                    ProductionBatchNo = _batchNo.Trim(),
                    ProcessGroupId = matchedPg?.ProcessGroupId,
                    ProcessName = _processName,
                    ManufacturingSpec = _manufacturingSpec,
                    SectionName = _sectionName,
                    InspectionQuantity = _inspectionQuantity,
                    AppearanceResult = _appearanceResult,
                    InnerHoleResult = _innerHoleResult,
                    OuterDiameterRange = _form.OuterDiameterRange,
                    WallThicknessRange = _form.WallThicknessRange,
                    LengthRange = _form.LengthRange,
                    AdditionalProblemDescription = _form.AdditionalProblemDescription,
                    MeetsRequirement = _meetsRequirement,
                    OnSiteAction = _form.OnSiteAction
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
                var result = await FirstInspectionService.CreateAsync(new CreateColdRollDrawFirstInspectionRequest
                {
                    InspectionTime = inspectionTimeFinal,
                    Operator = _form.Operator.Trim(),
                    EquipmentNo = _equipmentNo,
                    ProductionBatchNo = _batchNo.Trim(),
                    ProcessGroupId = matchedPg?.ProcessGroupId,
                    ProcessName = _processName,
                    ManufacturingSpec = _manufacturingSpec,
                    SectionName = _sectionName,
                    InspectionQuantity = _inspectionQuantity,
                    AppearanceResult = _appearanceResult,
                    InnerHoleResult = _innerHoleResult,
                    OuterDiameterRange = _form.OuterDiameterRange,
                    WallThicknessRange = _form.WallThicknessRange,
                    LengthRange = _form.LengthRange,
                    AdditionalProblemDescription = _form.AdditionalProblemDescription,
                    MeetsRequirement = _meetsRequirement,
                    OnSiteAction = _form.OnSiteAction
                });
                if (!result.Success || result.Data == null)
                {
                    _errorMessage = result.Message ?? "创建失败";
                    Snackbar.Add($"创建失败: {_errorMessage}", Severity.Error);
                    return;
                }
                saved = result.Data;
            }

            // 上传待上传照片（逐张隔离：单张失败/异常不阻断其余，也不回滚已保存的单据）
            var uploadFailed = 0;
            foreach (var photo in _photos.Where(p => !p.AttachmentId.HasValue))
            {
                try
                {
                    var bytes = Convert.FromBase64String(photo.Base64);
                    var up = await FirstInspectionService.UploadAttachmentAsync(saved.Id, bytes, photo.FileName, photo.ContentType);
                    if (!up.Success || up.Data == null)
                    {
                        uploadFailed++;
                        continue;
                    }
                    photo.AttachmentId = up.Data.Id;
                }
                catch (Exception)
                {
                    uploadFailed++;
                }
            }

            if (uploadFailed > 0)
            {
                _warningMessage = $"单据已保存，但有 {uploadFailed} 张照片上传失败。请再点一次「保存」重试，或稍后进入编辑页补传。";
                Snackbar.Add(_warningMessage, Severity.Warning);
                return;
            }

            Snackbar.Add("保存成功", Severity.Success);
            Navigation.NavigateTo("/quality/patrol-and-self-inspection/cold-roll-draw-first-inspection");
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

    private void GoBack() => Navigation.NavigateTo("/quality/patrol-and-self-inspection/cold-roll-draw-first-inspection");

    public async ValueTask DisposeAsync()
    {
        try { await JS.InvokeVoidAsync("MES.revokeAllObjectUrls"); } catch { }
    }
}
