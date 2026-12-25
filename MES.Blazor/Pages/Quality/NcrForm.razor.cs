using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Shared.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Configuration;
using MES.Blazor.Shared;

namespace MES.Blazor.Pages.Quality;

[Authorize(Roles = Roles.Policies.QualityView)]
public partial class NcrForm
{
    [Inject] private NcrService NcrService { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private ISnackbar Snackbar { get; set; } = null!;
    [Inject] private IDialogService DialogService { get; set; } = null!;
    [Inject] private DictValueDefinitionService DictValueDefinitionService { get; set; } = null!;
    [Inject] private AuthenticationStateProvider AuthProvider { get; set; } = null!;

    [Parameter] public int Id { get; set; }

    // 从卡片点击传入的查询参数
    [SupplyParameterFromQuery] public string? batchNo { get; set; }
    [SupplyParameterFromQuery] public string? sourceType { get; set; }
    [SupplyParameterFromQuery] public int? defectQty { get; set; }
    [SupplyParameterFromQuery] public int? defectWeight { get; set; }
    [SupplyParameterFromQuery] public string? inspector { get; set; }
    [SupplyParameterFromQuery] public string? inspectionItem { get; set; }
    [SupplyParameterFromQuery] public string? reportDate { get; set; }
    [SupplyParameterFromQuery] public string? defectDescription { get; set; }

    /// <summary>工段（英文 Key；被动来源由待处理行带出）</summary>
    [SupplyParameterFromQuery] public string? sectionName { get; set; }

    /// <summary>现场处理（自检反馈/巡检由待处理行带出）</summary>
    [SupplyParameterFromQuery] public string? onSiteAction { get; set; }

    /// <summary>来源待处理记录定位键（被动来源带出，保存时写入 Ncr.SourceGroupKey 供待处理列表去重、照片入口定位）</summary>
    [SupplyParameterFromQuery] public string? groupKey { get; set; }

    /// <summary>来源自检反馈单 Id（待处理列表的「自检反馈」行带入，保存时写入 Ncr 完成闭环）</summary>
    [SupplyParameterFromQuery] public int? feedbackId { get; set; }

    /// <summary>来源巡检单 Id（待处理列表的「巡检」行带入，保存时写入 Ncr.InspectionPatrolId 完成闭环）</summary>
    [SupplyParameterFromQuery] public int? patrolId { get; set; }

    private CreateNcrRequest _formData = new();
    private bool _isEditMode;
    private bool _isSaving;
    private NcrStatus _currentStatus;

    /// <summary>当前「生产批号」对应批次主键（0=未匹配到批次，此时不显示「批次执行进度」入口）</summary>
    private int _batchId;

    /// <summary>当前工单号所属订单号（供「工单号」文字链接弹「工单进度树」；无匹配为空 → 降级纯文本）</summary>
    private string? _salesOrderNo;

    /// <summary>是否有权查看批次执行进度（Policies.BatchView 为逗号分隔多角色串，须逐个 IsInRole）</summary>
    private bool _canViewBatchProgress;

    /// <summary>来源记录（检验记录/自检反馈单）是否已上传照片（有则显示照片入口，无则忽略）</summary>
    private bool _hasSourcePhotos;

    // 责任类别字典下拉：初始预置内置 5 项中文（避免依赖异步字典导致的英文/空白空窗），异步字典加载成功后覆盖为完整配置（含自定义项）
    private List<DictValueInfoDto> _responsibilityOptions = NcrResponsibilityKeys.All
        .Select(k => new DictValueInfoDto
        {
            Value = k,
            DisplayName = NcrResponsibilityKeys.ToChinese(k) ?? k,
            DisplayOrder = 0,
            IsEnabled = true
        })
        .ToList();

    // 处置方式字典下拉：初始预置内置 8 项中文（避免依赖异步字典导致的英文/空白空窗），异步字典加载成功后覆盖为完整配置（含自定义项）
    private List<DictValueInfoDto> _disposalOptions = NcrDisposalKeys.All
        .Select(k => new DictValueInfoDto
        {
            Value = k,
            DisplayName = NcrDisposalKeys.ToChinese(k) ?? k,
            DisplayOrder = 0,
            IsEnabled = true
        })
        .ToList();

    /// <summary>处置方式多选（字段本体为下拉多选，提交时以英文 Key 逗号串归一存储）</summary>
    private HashSet<string> _selectedDisposalMethods = new(StringComparer.Ordinal);

    /// <summary>处置方式多选变更回调（MudSelect.SelectedValuesChanged 形参为 IEnumerable&lt;string&gt;）</summary>
    private void OnDisposalMethodsChanged(IEnumerable<string>? values)
        => _selectedDisposalMethods = values?.ToHashSet(StringComparer.Ordinal)
            ?? new HashSet<string>(StringComparer.Ordinal);

    // 待处理卡片
    private List<NcrPendingCheckDto> _pendingItems = new();
    private bool _showPending = false;

    /// <summary>
    /// 被动来源（过程检验/成品检验超阈值建单）：G1 额外显示「次品流向 + 让步支数/重量/说明」。
    /// 主动（自检反馈，人工上报）无让步放行概念，隐藏这 4 个字段。
    /// </summary>
    private bool _isPassiveSource;

    // 日期字符串绑定（禁止 MudDatePicker）
    private string _reportDate = DateTime.Today.ToString("yyyy-MM-dd");
    private string _disposalCompleteDate = "";
    private string _analysisConfirmDate = "";
    private string _actionPlanDate = "";
    private string _actionVerifyDate = "";
    private string _personCompleteDate = "";

    // ========== 列显示管理 ==========

    private const string ColumnPrefsKey = "ncr_form";
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "ProductionBatchNo", Width = "60", Label = "生产批号" },
        new() { Key = "WorkOrderNo",       Width = "60", Label = "工单号" },
        new() { Key = "SourceType",        Width = "60", Label = "来源" },
        new() { Key = "InspectionItem",    Width = "60", Label = "检验项目" },
        new() { Key = "ReportDate",        Width = "60", Label = "检验日期" },
        new() { Key = "FlowDetail",        Width = "60", Label = "流向明细" },
        new() { Key = "DefectQuantity",    Width = "60", Label = "不合格/总检" },
        new() { Key = "Percentage",        Width = "60", Label = "占比" },
    };

    private async Task InitColumnsAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync(ColumnPrefsKey, null);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                {
                    match.Visible = s.Visible;
                    match.UserWidth = s.UserWidth;
                }
            }
            var reordered = new List<ColumnDef>();
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null && !reordered.Contains(match))
                    reordered.Add(match);
            }
            foreach (var c in _allColumns)
            {
                if (!reordered.Contains(c))
                    reordered.Add(c);
            }
            _allColumns = reordered;
        }
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync(ColumnPrefsKey, null, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
    }

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    protected override async Task OnInitializedAsync()
    {
        await InitColumnsAsync();

        _isEditMode = Id > 0;

        var authState = await AuthProvider.GetAuthenticationStateAsync();
        _canViewBatchProgress = Roles.Policies.BatchView
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(authState.User.IsInRole);

        await LoadResponsibilityOptionsAsync();
        await LoadDisposalOptionsAsync();

        if (_isEditMode)
        {
            await LoadExistingAsync();
        }
        else
        {
            _formData.ReportDate = DateTime.Today;

            // 加载待处理卡片（非编辑模式）
            await LoadPendingChecksAsync();

            // 从卡片点击传入的参数自动填充
            if (!string.IsNullOrEmpty(batchNo))
            {
                await AutoFillFromPending(batchNo);
            }
        }
    }

    private async Task AutoFillFromPending(string batchNo)
    {
        try
        {
            _salesOrderNo = null;
            // 先调取批次基本信息
            var lookup = await NcrService.LookupBatchAsync(batchNo);
            if (lookup.Success && lookup.Data != null)
            {
                _batchId = lookup.Data.ProductionBatchId;
                _salesOrderNo = lookup.Data.SalesOrderNo;
                _formData.WorkOrderNo = lookup.Data.WorkOrderNo;
                _formData.PlantGrade = lookup.Data.PlantGrade;
                _formData.Specification = lookup.Data.Specification;
            }

            _formData.ProductionBatchNo = batchNo;
            _formData.DefectiveQuantity = defectQty is > 0 ? defectQty : null;
            _formData.DefectiveWeight = defectWeight;

            // 反馈日期 = 检验记录中的检验日期
            if (!string.IsNullOrEmpty(reportDate) && DateTime.TryParse(reportDate, out var parsedDate))
            {
                _formData.ReportDate = parsedDate;
                _reportDate = parsedDate.ToString("yyyy-MM-dd");
            }

            // 问题描述 = 次品情况描述（从检验记录取）
            _formData.ProblemDescription = defectDescription ?? "";

            // 被动来源（有组定位键 = 超阈值建单）
            _isPassiveSource = !string.IsNullOrEmpty(groupKey);

            // 来源类型 + 工段 + 现场处理
            _formData.SourceType = sourceType;
            _formData.SectionName = sectionName ?? "";
            _formData.OnSiteAction = onSiteAction ?? "";

            // 反馈人 = 检验员（实名串「姓名(编号)」→ 纯姓名简化）
            _formData.Reporter = DisplayHelper.FormatPersonName(inspector);

            // 来源待处理组定位键（被动来源带出，保存后同组不再重复列出）
            _formData.SourceGroupKey = groupKey ?? "";

            // 来源自检反馈单（仅「自检反馈」来源有值）：保存时写入 Ncr.NonconformingFeedbackId
            _formData.NonconformingFeedbackId = feedbackId;

            // 来源巡检单（仅「巡检」来源有值）：保存时写入 Ncr.InspectionPatrolId
            _formData.InspectionPatrolId = patrolId;

            await RefreshSourcePhotoEntryAsync();
        }
        catch
        {
            // 静默处理，用户可手动填写
        }
    }

    private async Task FillFromCard(NcrPendingCheckDto item)
    {
        try
        {
            // 批次基本信息
            var lookup = await NcrService.LookupBatchAsync(item.ProductionBatchNo);
            if (lookup.Success && lookup.Data != null)
            {
                _batchId = lookup.Data.ProductionBatchId;
                _salesOrderNo = lookup.Data.SalesOrderNo;
                _formData.WorkOrderNo = lookup.Data.WorkOrderNo;
                _formData.PlantGrade = lookup.Data.PlantGrade;
                _formData.Specification = lookup.Data.Specification;
            }
            if (string.IsNullOrWhiteSpace(_salesOrderNo))
                _salesOrderNo = item.SalesOrderNo;

            _formData.ProductionBatchNo = item.ProductionBatchNo;
            // 次品支数允许为空：卡片未给出（0）时留空，避免一直显示 0
            _formData.DefectiveQuantity = item.DefectQuantity > 0 ? item.DefectQuantity : null;
            _formData.DefectiveWeight = item.DefectiveWeight;

            // 反馈日期
            _formData.ReportDate = item.ReportDate;
            _reportDate = item.ReportDate.ToString("yyyy-MM-dd");

            // 问题描述
            _formData.ProblemDescription = item.DefectDescription ?? "";

            // 被动来源（超阈值遗漏）
            _isPassiveSource = item.Bucket == NcrPendingBucket.OverageMissing;

            // 来源类型 + 工段 + 现场处理
            _formData.SourceType = item.SourceType;
            _formData.SectionName = item.SectionName ?? "";
            _formData.OnSiteAction = item.OnSiteAction ?? "";

            // 反馈人（实名串「姓名(编号)」→ 纯姓名简化）
            _formData.Reporter = DisplayHelper.FormatPersonName(item.Inspector);

            // 来源待处理组定位键（保存后同组不再重复列出）
            _formData.SourceGroupKey = item.GroupKey ?? "";

            // 来源自检反馈单（保存时写入 Ncr.NonconformingFeedbackId 完成闭环）
            _formData.NonconformingFeedbackId = item.NonconformingFeedbackId;

            // 来源巡检单（保存时写入 Ncr.InspectionPatrolId 完成闭环）
            _formData.InspectionPatrolId = item.InspectionPatrolId;

            await RefreshSourcePhotoEntryAsync();

            Snackbar.Add("已从卡片填充表单", Severity.Success);
        }
        catch
        {
            Snackbar.Add("填充失败，请手动填写", Severity.Warning);
        }
    }

    private static string GetInspectionItemDisplay(string? item, string? sourceType)
    {
        _ = sourceType; // 2026-11-02：过程检/成品检统一存检验工段 Key，一律中文化
        return string.IsNullOrEmpty(item) ? "" : DisplayHelper.GetInspectionItemText(item);
    }

    private async Task LoadExistingAsync()
    {
        var response = await NcrService.GetByIdAsync(Id);
        if (!response.Success || response.Data == null)
        {
            Snackbar.Add($"加载失败: {response.Message}", Severity.Error);
            return;
        }

        var dto = response.Data;
        _currentStatus = dto.Status;

        // G1
        _formData.SourceType = dto.SourceType;
        _formData.ReportDate = dto.ReportDate;
        _formData.SectionName = dto.SectionName;
        _formData.Reporter = DisplayHelper.FormatPersonName(dto.Reporter);
        _formData.ProductionBatchNo = dto.ProductionBatchNo;
        _batchId = dto.ProductionBatchId;
        _salesOrderNo = dto.SalesOrderNo;
        _formData.WorkOrderNo = dto.WorkOrderNo;
        _formData.PlantGrade = dto.PlantGrade;
        _formData.Specification = dto.Specification;
        _formData.DefectiveQuantity = dto.DefectiveQuantity;
        _formData.DefectiveWeight = dto.DefectiveWeight;
        _formData.ProblemDescription = dto.ProblemDescription;
        _formData.OnSiteAction = dto.OnSiteAction;
        _formData.SourceGroupKey = dto.SourceGroupKey;
        // 来源自检反馈单（主动来源）：供「来源照片」入口定位该反馈单的问题照片
        _formData.NonconformingFeedbackId = dto.NonconformingFeedbackId;
        // 来源巡检单（巡检来源）：保存后保持闭环引用
        _formData.InspectionPatrolId = dto.InspectionPatrolId;
        _isPassiveSource = !string.IsNullOrEmpty(dto.SourceGroupKey);

        // G2
        _formData.DisposalMethod = dto.DisposalMethod;
        _selectedDisposalMethods = new HashSet<string>(
            (dto.DisposalMethod ?? "").Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.Ordinal);
        _formData.DisposalRemark = dto.DisposalRemark;
        _formData.DisposalConfirmer = dto.DisposalConfirmer;
        _formData.DisposalCompleteDate = dto.DisposalCompleteDate;

        // G3
        _formData.RootCauseAnalysis = dto.RootCauseAnalysis;
        _formData.Severity = dto.Severity;
        _formData.AnalysisConfirmer = dto.AnalysisConfirmer;
        _formData.AnalysisConfirmDate = dto.AnalysisConfirmDate;

        // G4
        _formData.ResponsibilityCategory = dto.ResponsibilityCategory;
        _formData.ResponsibleDept = dto.ResponsibleDept;
        _formData.ResponsiblePerson = dto.ResponsiblePerson;
        _formData.PersonDisposition = dto.PersonDisposition;
        _formData.PersonConfirmer = dto.PersonConfirmer;
        _formData.PersonCompleteDate = dto.PersonCompleteDate;

        // G5
        _formData.CorrectiveAction = dto.CorrectiveAction;
        _formData.ActionPlanner = dto.ActionPlanner;
        _formData.ActionPlanDate = dto.ActionPlanDate;
        _formData.ActionVerifier = dto.ActionVerifier;
        _formData.ActionVerifyDate = dto.ActionVerifyDate;
        _formData.VerifyResult = dto.VerifyResult;

        // 日期字符串
        _reportDate = dto.ReportDate.ToString("yyyy-MM-dd");
        _disposalCompleteDate = dto.DisposalCompleteDate?.ToString("yyyy-MM-dd") ?? "";
        _analysisConfirmDate = dto.AnalysisConfirmDate?.ToString("yyyy-MM-dd") ?? "";
        _actionPlanDate = dto.ActionPlanDate?.ToString("yyyy-MM-dd") ?? "";
        _actionVerifyDate = dto.ActionVerifyDate?.ToString("yyyy-MM-dd") ?? "";
        _personCompleteDate = dto.PersonCompleteDate?.ToString("yyyy-MM-dd") ?? "";

        EnsureSelectedResponsibilityMapped();
        EnsureSelectedDisposalMapped();

        await RefreshSourcePhotoEntryAsync();
    }

    /// <summary>编辑加载后兜底：当前责任类别不在选项集合（字典禁用/缺失/异步未达）时补入中文项，杜绝英文直显</summary>
    private void EnsureSelectedResponsibilityMapped()
    {
        var selected = _formData.ResponsibilityCategory;
        if (string.IsNullOrWhiteSpace(selected)) return;
        if (_responsibilityOptions.Any(o => string.Equals(o.Value, selected, StringComparison.OrdinalIgnoreCase))) return;
        _responsibilityOptions.Insert(0, new DictValueInfoDto
        {
            Value = selected,
            DisplayName = NcrResponsibilityKeys.ToChinese(selected)
                ?? DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, selected)
                ?? selected,
            DisplayOrder = -1,
            IsEnabled = true
        });
    }

    /// <summary>
    /// 生产批号变更时自动调取批次信息
    /// </summary>
    private async Task OnBatchNoChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _batchId = 0;
            _salesOrderNo = null;
            return;
        }

        var response = await NcrService.LookupBatchAsync(value.Trim());
        if (response.Success && response.Data != null)
        {
            _batchId = response.Data.ProductionBatchId;
            _salesOrderNo = response.Data.SalesOrderNo;
            _formData.WorkOrderNo = response.Data.WorkOrderNo;
            _formData.PlantGrade = response.Data.PlantGrade;
            _formData.Specification = response.Data.Specification;
            // 次品支数允许为空：合计为 0 时留空
            _formData.DefectiveQuantity = response.Data.DefectiveQuantity is > 0 ? response.Data.DefectiveQuantity : null;
            _formData.DefectiveWeight = response.Data.DefectiveWeight;
        }
        else
        {
            _batchId = 0;
            _salesOrderNo = null;
        }
        // 不清空已有字段（允许手动修改）
    }

    /// <summary>打开「批次执行进度」卡片（复用批次计划同一弹窗，不跳转批次详情页）</summary>
    private async Task OpenBatchProgressAsync()
    {
        if (_batchId <= 0) return;
        var parameters = new DialogParameters
        {
            { nameof(BatchProgressDialog.BatchId), _batchId },
            { nameof(BatchProgressDialog.ProductionBatchNo), _formData.ProductionBatchNo }
        };
        var options = new DialogOptions
        {
            MaxWidth = MaxWidth.Large,
            CloseOnEscapeKey = true
        };
        await DialogService.ShowAsync<BatchProgressDialog>("批次执行进度", parameters, options);
    }

    /// <summary>
    /// 判定是否显示「来源照片」入口：按来源定位键（过程检验/成品检验）、来源自检反馈单或巡检单查询，
    /// 有照片才显示入口；未拍照/未上传则不显示（忽略）。
    /// </summary>
    private async Task RefreshSourcePhotoEntryAsync()
    {
        var groupKey = _formData.SourceGroupKey;
        var feedbackId = _formData.NonconformingFeedbackId;
        var patrolId = _formData.InspectionPatrolId;
        if (string.IsNullOrWhiteSpace(groupKey) && feedbackId is null or <= 0 && patrolId is null or <= 0)
        {
            _hasSourcePhotos = false;
            return;
        }

        try
        {
            var result = await NcrService.GetSourcePhotosAsync(groupKey, feedbackId, patrolId);
            _hasSourcePhotos = result.Success && result.Data is { Count: > 0 };
        }
        catch
        {
            _hasSourcePhotos = false;
        }
    }

    /// <summary>打开来源照片只读弹窗（按来源定位取该来源记录的照片）</summary>
    private async Task OpenSourcePhotosAsync()
    {
        if (!_hasSourcePhotos) return;
        var parameters = new DialogParameters
        {
            { nameof(NcrSourcePhotoDialog.GroupKey), _formData.SourceGroupKey },
            { nameof(NcrSourcePhotoDialog.FeedbackId), _formData.NonconformingFeedbackId },
            { nameof(NcrSourcePhotoDialog.PatrolId), _formData.InspectionPatrolId },
            { nameof(NcrSourcePhotoDialog.ProductionBatchNo), _formData.ProductionBatchNo }
        };
        var options = new DialogOptions
        {
            MaxWidth = MaxWidth.Large,
            CloseOnEscapeKey = true
        };
        await DialogService.ShowAsync<NcrSourcePhotoDialog>("来源照片", parameters, options);
    }

    // ========== 责任类别字典 ==========

    /// <summary>加载责任类别字典下拉（配置表动态，失败/空兜底内置 5 值）</summary>
    private async Task LoadResponsibilityOptionsAsync()
    {
        var result = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.NcrResponsibilityKey);
        if (result.Success && result.Data is { Count: > 0 })
        {
            _responsibilityOptions = result.Data;
        }
        else
        {
            _responsibilityOptions = NcrResponsibilityKeys.All
                .Select(k => new DictValueInfoDto
                {
                    Value = k,
                    DisplayName = DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, k) ?? k,
                    DisplayOrder = 0,
                    IsEnabled = true
                })
                .ToList();
        }
    }

    /// <summary>打开责任类别字典管理弹窗（弹窗内可新增/改名/删除/启停）</summary>
    private async Task OpenResponsibilityDictAsync()
    {
        var parameters = new DialogParameters
        {
            { nameof(DictValueManageDialog.DictKey), DictValueDefaults.NcrResponsibilityKey },
            { nameof(DictValueManageDialog.Title), "责任类别字典" },
            { nameof(DictValueManageDialog.ValuePrefix), "NcrRC_" },
            { nameof(DictValueManageDialog.OnChanged),
              EventCallback.Factory.Create(this, RefreshResponsibilityOptionsAsync) }
        };
        await DialogService.ShowAsync<DictValueManageDialog>("责任类别字典", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, CloseOnEscapeKey = true });
    }

    /// <summary>字典变更后刷新责任类别下拉，并保证当前选中项仍可显示中文</summary>
    private async Task RefreshResponsibilityOptionsAsync()
    {
        await LoadResponsibilityOptionsAsync();
        EnsureSelectedResponsibilityMapped();
        StateHasChanged();
    }

    // ========== 处置方式字典 ==========

    /// <summary>加载处置方式字典下拉（配置表动态，失败/空兜底内置 8 值）</summary>
    private async Task LoadDisposalOptionsAsync()
    {
        var result = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.NcrDisposalKey);
        if (result.Success && result.Data is { Count: > 0 })
        {
            _disposalOptions = result.Data;
        }
        else
        {
            _disposalOptions = NcrDisposalKeys.All
                .Select(k => new DictValueInfoDto
                {
                    Value = k,
                    DisplayName = DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, k) ?? k,
                    DisplayOrder = 0,
                    IsEnabled = true
                })
                .ToList();
        }
    }

    /// <summary>编辑加载后兜底：当前处置方式（多选）不在选项集合（字典禁用/缺失/异步未达）时补入中文项，杜绝英文直显</summary>
    private void EnsureSelectedDisposalMapped()
    {
        foreach (var selected in _selectedDisposalMethods.ToList())
        {
            if (string.IsNullOrWhiteSpace(selected)) continue;
            if (_disposalOptions.Any(o => string.Equals(o.Value, selected, StringComparison.OrdinalIgnoreCase))) continue;
            _disposalOptions.Insert(0, new DictValueInfoDto
            {
                Value = selected,
                DisplayName = NcrDisposalKeys.ToChinese(selected)
                    ?? DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, selected)
                    ?? selected,
                DisplayOrder = -1,
                IsEnabled = true
            });
        }
    }

    /// <summary>打开处置方式字典管理弹窗（弹窗内可新增/改名/删除/启停）</summary>
    private async Task OpenDisposalDictAsync()
    {
        var parameters = new DialogParameters
        {
            { nameof(DictValueManageDialog.DictKey), DictValueDefaults.NcrDisposalKey },
            { nameof(DictValueManageDialog.Title), "处置方式字典" },
            { nameof(DictValueManageDialog.ValuePrefix), "NcrDM_" },
            { nameof(DictValueManageDialog.OnChanged),
              EventCallback.Factory.Create(this, RefreshDisposalOptionsAsync) }
        };
        await DialogService.ShowAsync<DictValueManageDialog>("处置方式字典", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, CloseOnEscapeKey = true });
    }

    /// <summary>字典变更后刷新处置方式下拉，并保证已选值仍可显示中文</summary>
    private async Task RefreshDisposalOptionsAsync()
    {
        await LoadDisposalOptionsAsync();
        EnsureSelectedDisposalMapped();
        StateHasChanged();
    }

    /// <summary>处置方式多选闭合框显示文本（选项中文优先，兜底字典/静态）</summary>
    private string GetDisposalOptionText(string value)
    {
        var opt = _disposalOptions.FirstOrDefault(o =>
            string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
        return opt?.DisplayName
               ?? NcrDisposalKeys.ToChinese(value)
               ?? DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, value)
               ?? value;
    }

    /// <summary>多选处置方式 → 英文 Key 逗号串（按字典顺序排序）；无选中返回 null</summary>
    private string? BuildDisposalMethodValue()
    {
        var selected = _selectedDisposalMethods
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0) return null;

        var ordered = _disposalOptions
            .Where(o => selected.Contains(o.Value))
            .Select(o => o.Value)
            .ToList();
        // 兜底：选项集合中缺失的已选值仍保留，避免静默丢失
        ordered.AddRange(selected.Where(k => !ordered.Contains(k, StringComparer.OrdinalIgnoreCase)));
        return string.Join(",", ordered);
    }

    private Task Save() => SaveInternal(null);

    /// <summary>
    /// 「忽略」：走正常登记流程保存一张 状态=忽略 的不合格报告。
    /// 该条待处理记录因已有对应 NCR（SourceGroupKey 命中）不再出现在待处理列表。
    /// </summary>
    private async Task Ignore()
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("确认忽略",
            new DialogParameters
            {
                ["ContentText"] = "确定忽略本待处理记录？将按正常流程登记一张「忽略」状态的不合格报告，该记录不再出现在待处理列表。",
                ["ConfirmText"] = "忽略"
            });
        if ((await dialog.Result).Canceled) return;

        await SaveInternal(NcrStatus.Ignored);
    }

    private async Task SaveInternal(NcrStatus? status)
    {
        // 提交时汇总校验（页面不显示必填星号、不做实时校验）
        var errors = new List<string>();
        if (ParseDate(_reportDate) == null)
            errors.Add("反馈日期不能为空");
        if (string.IsNullOrWhiteSpace(_formData.ProductionBatchNo))
            errors.Add("生产批号不能为空");
        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        // 日期字符串转 DateTime
        ApplyDateStrings();

        _isSaving = true;
        try
        {
            if (_isEditMode)
            {
                var updateRequest = new UpdateNcrRequest
                {
                    SourceType = _formData.SourceType,
                    ReportDate = _formData.ReportDate,
                    SectionName = _formData.SectionName,
                    Reporter = _formData.Reporter,
                    WorkOrderNo = _formData.WorkOrderNo,
                    PlantGrade = _formData.PlantGrade,
                    Specification = _formData.Specification,
                    DefectiveQuantity = _formData.DefectiveQuantity,
                    DefectiveWeight = _formData.DefectiveWeight,
                    ProblemDescription = _formData.ProblemDescription,
                    OnSiteAction = _formData.OnSiteAction,
                    DisposalMethod = _formData.DisposalMethod,
                    DisposalRemark = _formData.DisposalRemark,
                    DisposalConfirmer = _formData.DisposalConfirmer,
                    DisposalCompleteDate = _formData.DisposalCompleteDate,
                    RootCauseAnalysis = _formData.RootCauseAnalysis,
                    Severity = _formData.Severity,
                    AnalysisConfirmer = _formData.AnalysisConfirmer,
                    AnalysisConfirmDate = _formData.AnalysisConfirmDate,
                    ResponsibilityCategory = _formData.ResponsibilityCategory,
                    ResponsibleDept = _formData.ResponsibleDept,
                    ResponsiblePerson = _formData.ResponsiblePerson,
                    PersonDisposition = _formData.PersonDisposition,
                    PersonConfirmer = _formData.PersonConfirmer,
                    PersonCompleteDate = _formData.PersonCompleteDate,
                    CorrectiveAction = _formData.CorrectiveAction,
                    ActionPlanner = _formData.ActionPlanner,
                    ActionPlanDate = _formData.ActionPlanDate,
                    ActionVerifier = _formData.ActionVerifier,
                    ActionVerifyDate = _formData.ActionVerifyDate,
                    VerifyResult = _formData.VerifyResult,
                };

                var result = await NcrService.UpdateAsync(Id, updateRequest);
                if (result.Success)
                {
                    Snackbar.Add("保存成功", Severity.Success);
                    Navigation.NavigateTo("/quality/ncr");
                }
                else
                {
                    Snackbar.Add($"保存失败: {result.Message}", Severity.Error);
                }
            }
            else
            {
                _formData.Status = status;
                var result = await NcrService.CreateAsync(_formData);
                if (result.Success)
                {
                    Snackbar.Add(status == NcrStatus.Ignored ? "已忽略（已登记忽略状态不合格报告）" : "创建成功", Severity.Success);
                    Navigation.NavigateTo("/quality/ncr");
                }
                else
                {
                    Snackbar.Add($"创建失败: {result.Message}", Severity.Error);
                }
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"操作失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSaving = false;
        }
    }

    private void ApplyDateStrings()
    {
        _formData.ReportDate = ParseDate(_reportDate) ?? DateTime.Today;
        _formData.DisposalCompleteDate = ParseDate(_disposalCompleteDate);
        _formData.AnalysisConfirmDate = ParseDate(_analysisConfirmDate);
        _formData.ActionPlanDate = ParseDate(_actionPlanDate);
        _formData.ActionVerifyDate = ParseDate(_actionVerifyDate);
        _formData.PersonCompleteDate = ParseDate(_personCompleteDate);

        // 处置方式多选 → 逗号串（后端再次归一）
        _formData.DisposalMethod = BuildDisposalMethodValue();

        // 主动（自检反馈/人工上报）无待处理组定位键
        if (!_isPassiveSource)
        {
            _formData.SourceGroupKey = null;
        }
    }

    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (DateTime.TryParse(value, out var dt)) return dt;
        return null;
    }

    private void GoBack()
    {
        Navigation.NavigateTo("/quality/ncr");
    }

    // ========== 待处理卡片 ==========

    private async Task LoadPendingChecksAsync()
    {
        try
        {
            var result = await NcrService.GetPendingChecksAsync();
            if (result.Success && result.Data != null)
                _pendingItems = result.Data;
        }
        catch { }
    }

    private void TogglePendingChecks() => _showPending = !_showPending;

    /// <summary>待处理选择器分两组：正常提交（自检反馈）/ 超阈值遗漏（检验数据反查）</summary>
    private List<(string Title, List<NcrPendingCheckDto> Items)> PendingGroups => new()
    {
        ("待处理批次(正常提交)", _pendingItems.Where(i => i.Bucket == NcrPendingBucket.NormalSubmitted).ToList()),
        ("待处理批次(超阈值遗漏)", _pendingItems.Where(i => i.Bucket == NcrPendingBucket.OverageMissing).ToList())
    };

    /// <summary>组内流向明细（仅被动「超阈值遗漏」组）：如「返整2/入在制库3/让步6」</summary>
    private static string GetFlowDetailText(NcrPendingCheckDto item)
    {
        if (item.Bucket != NcrPendingBucket.OverageMissing) return "";
        var parts = new List<string>();
        if (item.ReworkQuantity > 0) parts.Add($"{DisplayHelper.GetFlowDirectionText(FlowDirection.Rework)}{item.ReworkQuantity}");
        if (item.InProcessWarehouseQuantity > 0) parts.Add($"{DisplayHelper.GetFlowDirectionText(FlowDirection.InProcessWarehouse)}{item.InProcessWarehouseQuantity}");
        if (item.FinishedWarehouseQuantity > 0) parts.Add($"{DisplayHelper.GetFlowDirectionText(FlowDirection.FinishedWarehouse)}{item.FinishedWarehouseQuantity}");
        if (item.ScrapQuantity > 0) parts.Add($"{DisplayHelper.GetFlowDirectionText(FlowDirection.Scrap)}{item.ScrapQuantity}");
        if (item.ReturnQuantity > 0) parts.Add($"{DisplayHelper.GetFlowDirectionText(FlowDirection.Return)}{item.ReturnQuantity}");
        if (item.ConcessionQuantity > 0) parts.Add($"让步{item.ConcessionQuantity}");
        return string.Join("/", parts);
    }

    // ========== 枚举选项 ==========

    private string GetStatusText(NcrStatus status) => DisplayHelper.GetNcrStatusText(status);

    private static string GetSourceTypeText(string? sourceType)
        => string.IsNullOrEmpty(sourceType) ? "" : EnumHelper.GetDisplayName<NcrPendingSourceType>(sourceType);

    private static Color GetWarningColor() => Color.Warning;

    private static Color GetSourceTypeColor(string sourceType)
        => sourceType == nameof(NcrPendingSourceType.ProcessInspection) ? Color.Info
         : sourceType == nameof(NcrPendingSourceType.NonconformingFeedback) ? Color.Warning
         : sourceType == nameof(NcrPendingSourceType.InspectionPatrol) ? Color.Tertiary
         : Color.Primary;

}
