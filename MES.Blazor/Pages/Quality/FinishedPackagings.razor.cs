using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Blazor.Helpers;
using MES.Blazor.Shared;
using System.Text.Json;

namespace MES.Blazor.Pages.Quality;

public partial class FinishedPackagings
{
    private MudTable<FinishedPackagingDto>? table;
    private List<FinishedPackagingDto> _pageItems = new();
    private int _totalCount;
    private int _currentPage = 1, _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty, _dateFrom = string.Empty, _dateTo = string.Empty;
    private string sortColumn = "packagingdate";
    private bool sortDescending = true;

    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 备料库内联编辑下拉（制造状态 / 制态附录）
    private readonly List<(string Value, string Text)> _manufacturingStatusOptions =
        DisplayHelper.GetEnumOptions<DeliveryState>()
            .Select(o => (o.Value, o.Display))
            .ToList();

    /// <summary>制态附录字典下拉选项（DictKey=DeliveryStateAppendixKey，配置表动态）</summary>
    private List<(string Value, string Text)> _statusAppendixOptions = new();

    /// <summary>加载制态附录字典下拉（失败/空兜底内置值）</summary>
    private async Task LoadStatusAppendixOptionsAsync()
    {
        try
        {
            var result = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.DeliveryStateAppendixKey);
            _statusAppendixOptions = result.Success && result.Data is { Count: > 0 }
                ? result.Data.Select(d => (d.Value, d.DisplayName)).ToList()
                : DeliveryStateAppendixKeys.All.Select(k => (k, k)).ToList();
        }
        catch
        {
            _statusAppendixOptions = DeliveryStateAppendixKeys.All.Select(k => (k, k)).ToList();
        }
    }

    /// <summary>打印勾选集合（行首复选框，编辑中的行不参与）</summary>
    private HashSet<int> selectedIds = new();

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    { "Shift", "Quantity", "Weight", "Meters", "TheoreticalWeight", "CutLineCount", "AttachmentCount" };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // 列偏好版本号（key=col_prefs_finished-packaging_v8）
    private const string ColumnPrefsVersion = "v9";

    // 分组键：1 基础信息 / 2 批次填充信息 / 3 子表与照片 / 4 其他
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // 组1 基础信息
        new() { Key = "PackagingDate",        Label = "包装日期", SortKey = "packagingdate", FilterType = "date", Width = "110", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "PackagingNo",          Label = "包装编号", SortKey = "packagingno", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Shift",              Label = "班次",     SortKey = "shift", FilterType = "enum", Width = "70", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Operator",             Label = "操作人",   SortKey = "operator", FilterType = "string", Width = "140", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "ProductionBatchNo",    Label = "生产批号", SortKey = "productionbatchno", FilterType = "string", Width = "100", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "AdditionalBatchNos",   Label = "附加批次", SortKey = "additionalbatchnos", FilterType = "string", Width = "140", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "PackagingDestination", Label = "入库向",   SortKey = "packagingdestination", FilterType = "string", Width = "100", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Quantity",             Label = "支数",     SortKey = "quantity", Width = "70", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Weight",               Label = "重量(kg)", SortKey = "weight", Width = "90", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Meters",               Label = "米数",     SortKey = "meters", Width = "90", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "TheoreticalWeight",    Label = "理算重量(kg)", SortKey = "theoreticalweight", Width = "110", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "PackageRemark",        Label = "包装备注", SortKey = "packageremark", FilterType = "string", Width = "140", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "AttachmentCount",      Label = "照片",     Width = "80", GroupKey = 1, GroupName = "基础信息" },
        // 组2 批次填充信息（成品库仅炉号/实际规格可改，工厂牌号/名义规格/制造状态/制态附录由批次覆写；备料库均可改）
        new() { Key = "HeatNo",               Label = "炉号",     SortKey = "heatno", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "WorkOrderNo",          Label = "归属工单", SortKey = "workorderno", FilterType = "string", Width = "110", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "PlantGrade",           Label = "工厂牌号", SortKey = "plantgrade", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "Specification",        Label = "名义规格", SortKey = "specification", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "ActualSpecification",  Label = "实际规格", SortKey = "actualspecification", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "ManufacturingStatus",        Label = "制造状态", SortKey = "manufacturingstatus", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "ManufacturingStatusAppendix",Label = "制态附录", SortKey = "manufacturingstatusappendix", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次填充信息" },
        new() { Key = "LengthStatus",         Label = "长度状态", SortKey = "lengthstatus", FilterType = "string", Width = "90", GroupKey = 2, GroupName = "批次填充信息" },
        // 组3 子表
        new() { Key = "CutLineCount",         Label = "明细",     Width = "80", GroupKey = 3, GroupName = "子表" },
        // 组4 其他
        new() { Key = "DataSource",           Label = "数据来源", SortKey = "datasource", FilterType = "enum", Width = "90", Visible = false, GroupKey = 4, GroupName = "其他",
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
        new() { Key = "UpdatedTime",          Label = "更新时间", SortKey = "updatedtime", Width = "120", Visible = false, GroupKey = 4, GroupName = "其他" },
    };

    private async Task<TableData<FinishedPackagingDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            if (_isFirstLoad) { state.Page = _restoredPageIndex; _isFirstLoad = false; }
            if (_resetToFirstPage) { state.Page = 0; _resetToFirstPage = false; }

            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "packagingdate";
            DateTime? df = DateTime.TryParse(_dateFrom, out var d) ? d : null;
            DateTime? dt = DateTime.TryParse(_dateTo, out var dd) ? dd : null;

            var result = await FinishedPackagingSvc.GetAllAsync(
                pageIndex: state.Page + 1, pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy, isDescending: sortDescending,
                packagingDateFrom: df, packagingDateTo: dt,
                filters: SerializeFilters());

            if (version != _loadVersion)
                return new TableData<FinishedPackagingDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items; _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
            }
            else { _pageItems = new(); _totalCount = 0; }
        }
        catch { _pageItems = new(); _totalCount = 0; }
        return new TableData<FinishedPackagingDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = _columnFilters.Where(kv => kv.Value.Count > 0)
            .Select(kv => new FilterDescriptor { Field = kv.Key, Operator = "in", Values = kv.Value.ToList() }).ToList();
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await FinishedPackagingSvc.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                _filterContextOptions.Clear();
                foreach (var kvp in result.Data)
                    _filterContextOptions[kvp.Key] = kvp.Value
                        .Select(v => new ExcelFilterOption { Value = v, Display = ToFilterDisplay(kvp.Key, v), Count = 0 })
                        .ToList();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    /// <summary>筛选下拉显示值中文化（筛选值仍是英文 Key，逻辑不变）</summary>
    private static string ToFilterDisplay(string fieldKey, string value) => fieldKey switch
    {
        "Shift" => DisplayHelper.GetShiftTypeText(value),
        "PackagingDestination" => DisplayHelper.GetPackagingDestinationText(value),
        "ManufacturingStatus" => DisplayHelper.GetDeliveryStateText(value),
        "LengthStatus" => DisplayHelper.GetLengthStatusText(value),
        _ => value
    };

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0) _columnFilters[fieldKey] = selectedValues;
        else _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    { _searchKeyword = value ?? string.Empty; _resetToFirstPage = true; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateFromChanged(string value)
    { _dateFrom = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateToChanged(string value)
    { _dateTo = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task ToggleSort(string sortKey)
    {
        if (sortColumn == sortKey) sortDescending = !sortDescending;
        else { sortColumn = sortKey; sortDescending = false; }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏与表格列宽同步：每次渲染后调用（内部防重复注册监听）
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#finished-packaging-list-table"); } catch { }
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync("finished-packaging", ColumnPrefsVersion, _allColumns);
    private async Task ResetColumnDisplay() { _allColumns = GetAllColumnDefs(); await SaveColumnPrefs(); }
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("finished-packaging", ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null) m.Visible = s.Visible; }
            var re = new List<ColumnDef>();
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null && !re.Contains(m)) re.Add(m); }
            foreach (var c in _allColumns) { if (!re.Contains(c)) re.Add(c); }
            _allColumns = re;
        }
        var ss = await PageState.LoadAsync("finished-packaging");
        if (ss != null)
        {
            sortColumn = ss.SortBy ?? "packagingdate"; sortDescending = ss.IsDescending;
            _searchKeyword = ss.Keyword ?? string.Empty; _restoredPageIndex = Math.Max(0, ss.PageIndex - 1);
            if (ss.Extras?.ContainsKey("dateFrom") == true) _dateFrom = ss.Extras["dateFrom"];
            if (ss.Extras?.ContainsKey("dateTo") == true) _dateTo = ss.Extras["dateTo"];
            if (ss.Extras?.ContainsKey("columnFilters") == true)
                try { _columnFilters = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ss.Extras["columnFilters"])?.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)) ?? new(); } catch { }
        }
        if (ss != null && table != null) await table.ReloadServerData();
        await LoadFilterContextsAsync();
        await LoadStatusAppendixOptionsAsync();
        await LoadOperatorsAsync();
    }

    // ========== 操作人（包装入库工段，可多选，与新建页同款） ==========

    private List<EmployeeDto> _allEmployees = new();
    private Dictionary<string, EmployeeDto> _empByDisplay = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadOperatorsAsync()
    {
        var resp = await EmployeeService.GetBySectionAsync(null);
        _allEmployees = resp.Success && resp.Data != null ? resp.Data : new();
        _empByDisplay = new Dictionary<string, EmployeeDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _allEmployees)
        {
            var display = $"{e.Name}({e.Code})";
            if (!string.IsNullOrEmpty(display)) _empByDisplay.TryAdd(display, e);
            if (!string.IsNullOrEmpty(e.Name)) _empByDisplay.TryAdd(e.Name, e);
        }
    }

    /// <summary>按「姓名(工号)」或纯姓名反查员工；null 安全</summary>
    private EmployeeDto? ResolveEmp(string? key)
        => key != null && _empByDisplay.TryGetValue(key, out var emp) ? emp : null;

    /// <summary>操作人候选 = 员工档案「包装入库」工段（SectionKeys.Packing）；已选人员必须并入，否则多选无法取消</summary>
    private List<EmployeeDto> GetRowOperatorOptions(string? operatorText = null)
    {
        var options = _allEmployees
            .Where(e => OperatorMatchHelper.MatchesSection(e, SectionKeys.Packing))
            .OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var selected in ParseOperators(operatorText))
            if (!options.Contains(selected)) options.Add(selected);
        return options;
    }

    private List<EmployeeDto> ParseOperators(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();
        var list = new List<EmployeeDto>();
        foreach (var seg in OperatorNameHelper.Split(text))
        {
            var emp = ResolveEmp(seg);
            if (emp != null && !list.Contains(emp)) list.Add(emp);
        }
        return list;
    }

    /// <summary>员工多选列表 → 「姓名(工号)、」分隔字符串（与后端 OperatorNameHelper.Split 约定一致）</summary>
    private static string? FormatOperators(IEnumerable<EmployeeDto?> list)
    {
        var arr = list.Where(e => e != null)
            .Select(e => $"{e!.Name}({e!.Code})")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return arr.Count == 0 ? null : string.Join("、", arr);
    }

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string PackagingDate { get; set; } = "";
        public ShiftType? Shift { get; set; }
        public string? Operator { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? AdditionalBatchNos { get; set; }
        /// <summary>入库向（备料批次锁定备料库；已入库记录保存时服务端拒绝改向）</summary>
        public PackagingDestination PackagingDestination { get; set; } = PackagingDestination.FinishedGoods;
        public decimal Weight { get; set; }
        public string? PackageRemark { get; set; }
        public string? HeatNo { get; set; }
        /// <summary>归属工单号（只读：成品库=生产批次工单，备料库为空）</summary>
        public string? WorkOrderNo { get; set; }
        public string? PlantGrade { get; set; }
        public string? Specification { get; set; }
        /// <summary>实际规格（两种入库向均可改）</summary>
        public string? ActualSpecification { get; set; }
        public string? ManufacturingStatus { get; set; }
        public string? ManufacturingStatusAppendix { get; set; }
        /// <summary>支数（非定尺族可编辑；定尺族由子表驱动只读）</summary>
        public int? Quantity { get; set; }
        /// <summary>米数（非定尺族可编辑；定尺族由子表驱动只读）</summary>
        public decimal? Meters { get; set; }
        /// <summary>理算重量（非定尺族可编辑；定尺族服务端按公式重算）</summary>
        public decimal? TheoreticalWeight { get; set; }
        /// <summary>原定尺明细（保存时原样回传，避免被误清空）</summary>
        public List<FinishedPackagingCutLineDto> CutLines { get; set; } = new();
    }

    private async Task StartEditAsync(FinishedPackagingDto item)
    {
        // 取完整记录（含定尺明细），保证保存时子表不被覆盖清空
        var full = await FinishedPackagingSvc.GetByIdAsync(item.Id);
        if (!full.Success || full.Data == null)
        {
            Snackbar.Add(full.Message ?? "加载记录失败", Severity.Error);
            return;
        }
        var d = full.Data;
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            PackagingDate = d.PackagingDate.ToString("yyyy-MM-dd"),
            Shift = d.Shift,
            Operator = d.Operator,
            ProductionBatchNo = d.ProductionBatchNo,
            AdditionalBatchNos = d.AdditionalBatchNos,
            PackagingDestination = d.PackagingDestination,
            Weight = d.Weight,
            PackageRemark = d.PackageRemark,
            HeatNo = d.HeatNo,
            WorkOrderNo = d.WorkOrderNo,
            PlantGrade = d.PlantGrade,
            Specification = d.Specification,
            ActualSpecification = d.ActualSpecification,
            ManufacturingStatus = d.ManufacturingStatus,
            ManufacturingStatusAppendix = d.ManufacturingStatusAppendix,
            Quantity = d.Quantity,
            Meters = d.Meters,
            TheoreticalWeight = d.TheoreticalWeight,
            CutLines = d.CutLines
        };
        StateHasChanged();
    }

    private void CancelEdit(FinishedPackagingDto item)
    { _editingIds.Remove(item.Id); _editCache.Remove(item.Id); }

    private async Task SaveEdit(FinishedPackagingDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;
        if (!DateTime.TryParse(cache.PackagingDate, out var date))
        { Snackbar.Add("包装日期格式无效", Severity.Error); return; }

        // 炉号校验：必须存在于「炉号登记」，且其「关联工厂牌号」与本记录工厂牌号一致（可强制提交）
        var issues = await CheckHeatNoAsync(item, cache);
        if (issues == null) return;
        var force = false;
        if (issues.Count > 0)
        {
            if (!await ConfirmForceSubmitAsync(issues)) return;
            force = true;
        }

        await SubmitUpdateAsync(item, cache, date, force);
    }

    /// <summary>提交前炉号校验（返回 null = 校验接口调用失败，已提示）</summary>
    private async Task<List<FinishedPackagingHeatNoIssueDto>?> CheckHeatNoAsync(FinishedPackagingDto item, EditCache cache)
    {
        var result = await FinishedPackagingSvc.CheckHeatNosAsync(new FinishedPackagingHeatNoCheckRequest
        {
            Rows = new List<FinishedPackagingHeatNoCheckItem>
            {
                new()
                {
                    RowNo = 1,
                    HeatNo = cache.HeatNo,
                    PlantGrade = cache.PlantGrade,
                    ProductionBatchNo = item.ProductionBatchNo
                }
            }
        });
        if (!result.Success)
        {
            Snackbar.Add(result.Message ?? "炉号校验失败", Severity.Error);
            return null;
        }
        return result.Data ?? new List<FinishedPackagingHeatNoIssueDto>();
    }

    /// <summary>炉号问题确认框（确认 = 强制提交）</summary>
    private async Task<bool> ConfirmForceSubmitAsync(List<FinishedPackagingHeatNoIssueDto> issues)
    {
        var text = string.Join("\n", issues.Select(i => $"第 {i.RowNo} 行：{i.Issue}"));
        var dialog = DialogService.Show<ConfirmDialog>("炉号校验未通过", new DialogParameters
        {
            ["ContentText"] = $"{text}\n\n是否仍要强制提交？",
            ["ConfirmText"] = "仍然保存",
            ["Color"] = Color.Warning
        });
        var dr = await dialog.Result;
        return !dr.Canceled;
    }

    private async Task SubmitUpdateAsync(FinishedPackagingDto item, EditCache cache, DateTime date, bool force)
    {
        _isSaving = true; StateHasChanged();
        try
        {
            var request = new UpdateFinishedPackagingRequest
            {
                PackagingDate = date,
                Shift = cache.Shift,
                Operator = cache.Operator,
                // 主生产批号不可改：一律以库内批号为准
                ProductionBatchNo = item.ProductionBatchNo,
                AdditionalBatchNos = cache.AdditionalBatchNos,
                PackagingDestination = cache.PackagingDestination,
                Quantity = cache.Quantity,
                Weight = cache.Weight,
                PackageRemark = cache.PackageRemark,
                HeatNo = cache.HeatNo,
                PlantGrade = cache.PlantGrade,
                Specification = cache.Specification,
                ActualSpecification = cache.ActualSpecification,
                ManufacturingStatus = cache.ManufacturingStatus,
                ManufacturingStatusAppendix = cache.ManufacturingStatusAppendix,
                LengthStatus = item.LengthStatus,
                Meters = cache.Meters,
                TheoreticalWeight = cache.TheoreticalWeight,
                ForceSubmit = force,
                CutLines = cache.CutLines.Select(c => new CreateFinishedPackagingCutLineRequest
                {
                    Length = c.Length,
                    Quantity = c.Quantity
                }).ToList()
            };

            var result = await FinishedPackagingSvc.UpdateAsync(item.Id, request);
            if (result.Success && result.Data != null)
            {
                _editingIds.Remove(item.Id); _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
                await LoadFilterContextsAsync();
                Snackbar.Add("更新成功", Severity.Success);
            }
            else Snackbar.Add(result.Message ?? "更新失败", Severity.Error);
        }
        catch (Exception ex) { Snackbar.Add($"更新失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        finally { _isSaving = false; StateHasChanged(); }
    }

    // ========== 单元格渲染 ==========

    /// <summary>附加批次展示：排除主批号（主批号单独成列）</summary>
    private static string DisplayAdditionalBatchNos(FinishedPackagingDto item)
    {
        if (string.IsNullOrWhiteSpace(item.AdditionalBatchNos)) return "";
        var parts = item.AdditionalBatchNos
            .Split('；', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.Equals(p, item.ProductionBatchNo, StringComparison.OrdinalIgnoreCase));
        return string.Join("；", parts);
    }

    private RenderFragment RenderCell(FinishedPackagingDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;
        var isFixedFamily = item.LengthStatus.IsFixedFamily();

        switch (col.Key)
        {
            case "PackagingDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.PackagingDate);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.PackagingDate = v));
                    builder.AddAttribute(3, "Class", "compact-input"); builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.PackagingDate.ToString("yyyy-MM-dd"));
                break;
            case "PackagingNo": builder.AddContent(0, item.PackagingNo); break;
            case "Shift":
                if (isEditing && cache != null)
                    RenderShift(builder, cache);
                else builder.AddContent(0, item.Shift.HasValue ? DisplayHelper.GetShiftTypeText(item.Shift.Value) : "");
                break;
            case "Operator":
                if (isEditing && cache != null)
                    RenderOperatorField(builder, cache);
                else builder.AddContent(0, item.Operator);
                break;
            // 主生产批号不可改；点击弹「批次执行进度」（数据缺失时自动降级为纯文本）
            case "ProductionBatchNo": ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo); break;
            case "AdditionalBatchNos": RenderStr(builder, isEditing, cache?.AdditionalBatchNos, v => { if (cache != null) cache.AdditionalBatchNos = v; }, DisplayAdditionalBatchNos(item)); break;
            case "PackagingDestination":
                if (isEditing && cache != null) RenderDestination(builder, cache, item);
                else builder.AddContent(0, DisplayHelper.GetPackagingDestinationText(item.PackagingDestination));
                break;
            case "Quantity":
                // 定尺族支数只读（子表驱动）；非定尺族可手工改
                if (isEditing && !isFixedFamily)
                    RenderInt(builder, true, cache?.Quantity ?? item.Quantity, v => { if (cache != null) cache.Quantity = v; }, item.Quantity);
                else builder.AddContent(0, item.Quantity?.ToString());
                break;
            case "Weight":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<decimal>>(0);
                    builder.AddAttribute(1, "Value", cache.Weight);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal>(this, v => cache.Weight = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, DisplayHelper.FormatWeight1(item.Weight));
                break;
            case "PackageRemark": RenderStr(builder, isEditing, cache?.PackageRemark, v => { if (cache != null) cache.PackageRemark = v; }, item.PackageRemark); break;
            // 填充组：成品库仅炉号/实际规格可改（其余由生产批次覆写），备料库均可改
            case "HeatNo": RenderStr(builder, isEditing, cache?.HeatNo, v => { if (cache != null) cache.HeatNo = v; }, item.HeatNo); break;
            // 工单号 → 弹「工单进度树」（缺订单号时自动降级为纯文本）
            case "WorkOrderNo": ProgressLinkHelper.RenderWorkOrder(builder, item.WorkOrderNo, item.SalesOrderNo); break;
            case "PlantGrade":
                if (isEditing && cache != null && IsStockEdit(cache))
                    RenderStr(builder, true, cache.PlantGrade, v => cache.PlantGrade = v, item.PlantGrade);
                else builder.AddContent(0, item.PlantGrade);
                break;
            case "Specification":
                if (isEditing && cache != null && IsStockEdit(cache))
                    RenderStr(builder, true, cache.Specification, v => cache.Specification = v, item.Specification);
                else builder.AddContent(0, item.Specification);
                break;
            case "ActualSpecification": RenderStr(builder, isEditing, cache?.ActualSpecification, v => { if (cache != null) cache.ActualSpecification = v; }, item.ActualSpecification); break;
            case "ManufacturingStatus":
                if (isEditing && cache != null && IsStockEdit(cache))
                    RenderDictSelect(builder, cache.ManufacturingStatus, v => cache.ManufacturingStatus = v, _manufacturingStatusOptions);
                else builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.ManufacturingStatus));
                break;
            case "ManufacturingStatusAppendix":
                if (isEditing && cache != null && IsStockEdit(cache))
                    RenderDictSelect(builder, cache.ManufacturingStatusAppendix, v => cache.ManufacturingStatusAppendix = v, _statusAppendixOptions);
                else builder.AddContent(0, item.ManufacturingStatusAppendix);
                break;
            case "LengthStatus": builder.AddContent(0, DisplayHelper.GetLengthStatusText(item.LengthStatus)); break;
            case "Meters":
                // 定尺族米数只读（子表驱动）；非定尺族可手工改
                if (isEditing && !isFixedFamily)
                {
                    builder.OpenComponent<MudNumericField<decimal?>>(0);
                    builder.AddAttribute(1, "Value", cache?.Meters ?? item.Meters);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v => { if (cache != null) cache.Meters = v; }));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.Meters?.ToString("G29"));
                break;
            case "TheoreticalWeight":
                // 定尺族由服务端按公式重算（只读）；非定尺族可手工改
                if (isEditing && !isFixedFamily)
                {
                    builder.OpenComponent<MudNumericField<decimal?>>(0);
                    builder.AddAttribute(1, "Value", cache?.TheoreticalWeight ?? item.TheoreticalWeight);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v => { if (cache != null) cache.TheoreticalWeight = v; }));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.TheoreticalWeight.HasValue
                    ? MES.Blazor.Helpers.DisplayHelper.FormatWeight1(item.TheoreticalWeight.Value)
                    : "");
                break;
            case "CutLineCount":
                {
                    // 明细条数：点开只读查看本行定尺明细（列表投影不带明细，需现取完整记录）
                    builder.OpenComponent<MudIconButton>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Icon", Icons.Material.Filled.TableRows);
                    builder.AddAttribute(3, "Title", item.CutLineCount > 0 ? $"查看定尺明细（{item.CutLineCount} 条）" : "查看定尺明细");
                    builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowCutLinesAsync(item)));
                    builder.CloseComponent();
                    builder.AddContent(5, item.CutLineCount.ToString());
                }
                break;
            case "AttachmentCount":
                {
                    builder.OpenComponent<MudIconButton>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Icon", Icons.Material.Filled.PhotoCamera);
                    builder.AddAttribute(3, "Title", item.AttachmentCount > 0 ? $"照片（{item.AttachmentCount} 张）" : "照片");
                    builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowPhotosAsync(item)));
                    builder.CloseComponent();
                    builder.AddContent(5, item.AttachmentCount.ToString());
                }
                break;
            case "DataSource": builder.AddContent(0, DisplayHelper.GetDataSourceText(item.DataSource)); break;
            case "UpdatedTime": builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")); break;
            default: builder.AddContent(0, ""); break;
        }
    };

    /// <summary>
    /// 操作人多选：MudSelect&lt;EmployeeDto&gt; MultiSelection（一包可多人同时包装）。
    /// ⚠️ MudBlazor 6.19.1 MudAutocomplete 不支持 MultiSelection（误传会 unboxing 崩溃），故用 MudSelect 原生多选；
    /// 与 FinishedPackagingCreate 页同款实现。
    /// </summary>
    private void RenderOperatorField(RenderTreeBuilder builder, EditCache cache)
    {
        builder.OpenComponent<MudSelect<EmployeeDto>>(0);
        builder.AddAttribute(1, "Value", ParseOperators(cache.Operator).FirstOrDefault());
        builder.AddAttribute(2, "MultiSelection", true);
        builder.AddAttribute(3, "Dense", true);
        builder.AddAttribute(4, "Class", "compact-input");
        builder.AddAttribute(5, "SelectedValues", ParseOperators(cache.Operator));
        builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<EmployeeDto>>(this,
            list => cache.Operator = FormatOperators(list)));
        builder.AddAttribute(7, "ToStringFunc", (Func<EmployeeDto, string>)(e => e?.Name ?? ""));
        builder.AddAttribute(8, "ChildContent", (RenderFragment)(b =>
        {
            var idx = 9;
            foreach (var opt in GetRowOperatorOptions(cache.Operator))
            {
                b.OpenComponent<MudSelectItem<EmployeeDto>>(idx++);
                b.AddAttribute(idx++, "Value", opt);
                b.AddAttribute(idx++, "ChildContent", (RenderFragment)(ic => ic.AddContent(0, $"{opt.Name}({opt.Code})")));
                b.CloseComponent();
            }
        }));
        builder.CloseComponent();
    }

    private void RenderStr(RenderTreeBuilder builder, bool isEditing, string? cacheVal, Action<string?> setter, string? display)
    {
        if (isEditing)
        {
            builder.OpenComponent<MudTextField<string>>(0);
            builder.AddAttribute(1, "Value", cacheVal);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, setter));
            builder.AddAttribute(3, "Class", "compact-input");
            builder.CloseComponent();
        }
        else builder.AddContent(0, display);
    }

    private void RenderInt(RenderTreeBuilder builder, bool isEditing, int? cacheVal, Action<int?> setter, int? display)
    {
        if (isEditing)
        {
            builder.OpenComponent<MudNumericField<int?>>(0);
            builder.AddAttribute(1, "Value", cacheVal);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, setter));
            builder.AddAttribute(3, "Class", "compact-input"); builder.AddAttribute(4, "HideSpinButtons", true);
            builder.CloseComponent();
        }
        else builder.AddContent(0, display?.ToString());
    }

    /// <summary>编辑态是否备料库（决定工厂牌号/名义规格/制造状态/制态附录是否可改）</summary>
    private static bool IsStockEdit(EditCache cache) => cache.PackagingDestination == PackagingDestination.FinishedStock;

    /// <summary>字典下拉（备料库手改制造状态 / 制态附录）</summary>
    private void RenderDictSelect(RenderTreeBuilder builder, string? cacheVal, Action<string?> setter, List<(string Value, string Text)> options)
    {
        builder.OpenComponent<MudSelect<string>>(0);
        builder.AddAttribute(1, "Value", cacheVal);
        builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string?>(this, setter));
        builder.AddAttribute(3, "Class", "compact-input");
        builder.AddAttribute(4, "Dense", true);
        builder.AddAttribute(5, "ToStringFunc", (Func<string, string>)(v =>
            options.FirstOrDefault(o => string.Equals(o.Value, v, StringComparison.OrdinalIgnoreCase)).Text ?? v));
        builder.AddAttribute(6, "ChildContent", (RenderFragment)(b =>
        {
            var idx = 0;
            b.OpenComponent<MudSelectItem<string>>(idx);
            b.AddAttribute(idx + 1, "Value", (string?)null);
            b.AddAttribute(idx + 2, "ChildContent", (RenderFragment)(c => c.AddContent(0, "（无）")));
            b.CloseComponent();
            idx += 10;
            foreach (var opt in options)
            {
                b.OpenComponent<MudSelectItem<string>>(idx);
                b.AddAttribute(idx + 1, "Value", opt.Value);
                b.AddAttribute(idx + 2, "ChildContent", (RenderFragment)(c => c.AddContent(0, opt.Text)));
                b.CloseComponent();
                idx += 10;
            }
        }));
        builder.CloseComponent();
    }

    private void RenderShift(RenderTreeBuilder builder, EditCache cache)
    {
        builder.OpenComponent<MudSelect<ShiftType?>>(0);
        builder.AddAttribute(1, "Value", cache.Shift);
        builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<ShiftType?>(this, v => cache.Shift = v));
        builder.AddAttribute(3, "Class", "compact-input");
        builder.AddAttribute(4, "Dense", true);
        builder.AddAttribute(5, "ChildContent", (RenderFragment)(b =>
        {
            b.OpenComponent<MudSelectItem<ShiftType?>>(0);
            b.AddAttribute(1, "Value", (ShiftType?)null);
            b.AddAttribute(2, "ChildContent", (RenderFragment)(c => c.AddContent(0, "（无）")));
            b.CloseComponent();
            foreach (var s in new[] { ShiftType.DayShift, ShiftType.MiddleShift, ShiftType.NightShift })
            {
                b.OpenComponent<MudSelectItem<ShiftType?>>(10);
                b.AddAttribute(11, "Value", (ShiftType?)s);
                b.AddAttribute(12, "ChildContent", (RenderFragment)(c => c.AddContent(0, DisplayHelper.GetShiftTypeText(s))));
                b.CloseComponent();
            }
        }));
        builder.CloseComponent();
    }

    /// <summary>入库向下拉（仅编辑态）：对外加工批次锁定对外库、备料批次或无正式工单的批次锁定备料库并置灰。</summary>
    private void RenderDestination(RenderTreeBuilder builder, EditCache cache, FinishedPackagingDto item)
    {
        // 对外加工批次强制对外库；备料成品不属于某个工单：归属工单为空即锁定备料库
        var entrusted = cache.PackagingDestination == PackagingDestination.EntrustedFinished;
        var locked = entrusted || string.IsNullOrWhiteSpace(item.WorkOrderNo);
        builder.OpenComponent<MudSelect<PackagingDestination>>(0);
        builder.AddAttribute(1, "Value", cache.PackagingDestination);
        builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<PackagingDestination>(this, v => cache.PackagingDestination = v));
        builder.AddAttribute(3, "Class", "compact-input");
        builder.AddAttribute(4, "Dense", true);
        builder.AddAttribute(5, "Disabled", locked);
        builder.AddAttribute(6, "ChildContent", (RenderFragment)(b =>
        {
            var options = entrusted
                ? new[] { PackagingDestination.EntrustedFinished }
                : new[] { PackagingDestination.FinishedGoods, PackagingDestination.FinishedStock };
            var idx = 0;
            foreach (var d in options)
            {
                b.OpenComponent<MudSelectItem<PackagingDestination>>(idx);
                b.AddAttribute(idx + 1, "Value", d);
                b.AddAttribute(idx + 2, "ChildContent", (RenderFragment)(c => c.AddContent(0, DisplayHelper.GetPackagingDestinationText(d))));
                b.CloseComponent();
                idx += 10;
            }
        }));
        builder.CloseComponent();
    }

    // ========== 打印（列 = 页面当前可见列；定尺明细展开为「长度×支数」文本） ==========

    private List<PrintColumnDef> GetPrintColumnDefs()
        => _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    private async Task PrintSelected()
    {
        if (selectedIds.Count == 0)
        {
            Snackbar.Add("请先选择要打印的成品包装记录", Severity.Warning);
            return;
        }
        try
        {
            var request = new FinishedPackagingPrintBatchRequest
            {
                Ids = selectedIds.ToArray(),
                Columns = GetPrintColumnDefs()
            };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.FinishedPackaging}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            Snackbar.Add("正在生成PDF...", Severity.Info);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 分组渲染 ==========

    private class GroupHeaderInfo
    {
        public int GroupKey { get; init; }
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public int ColumnCount { get; init; }
        public string CssClass { get; init; } = "";
    }

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();

        // 选择列占位（40px），对齐表格最左侧的 checkbox 列
        result.Add(new GroupHeaderInfo
        {
            GroupKey = 0,
            GroupName = "",
            TotalWidth = 40,
            ColumnCount = 0,
            CssClass = ""
        });

        int? lastKey = null;
        var totalWidth = 0;
        var groupKey = 0;
        var groupName = "";
        var count = 0;

        foreach (var col in _visibleColumns)
        {
            var gk = col.GroupKey ?? 0;
            if (lastKey.HasValue && gk != lastKey.Value)
            {
                if (count > 0)
                {
                    result.Add(new GroupHeaderInfo
                    {
                        GroupKey = groupKey,
                        GroupName = groupName,
                        TotalWidth = totalWidth,
                        ColumnCount = count,
                        CssClass = GetHeaderGroupCss(groupKey, true)
                    });
                }
                totalWidth = 0;
                count = 0;
            }

            groupKey = gk;
            groupName = col.GroupName ?? "";
            totalWidth += int.TryParse(col.Width, out var w) ? w : 100;
            count++;
            lastKey = gk;
        }
        if (count > 0)
        {
            result.Add(new GroupHeaderInfo
            {
                GroupKey = groupKey,
                GroupName = groupName,
                TotalWidth = totalWidth,
                ColumnCount = count,
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }

        // 「操作」列占位（表格最末，90px）
        result.Add(new GroupHeaderInfo
        {
            GroupKey = 0,
            GroupName = "",
            TotalWidth = 90,
            ColumnCount = 0,
            CssClass = ""
        });

        return result;
    }

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g3",
            2 => "col-g4",
            3 => "col-g5",
            4 => "col-g6",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g3-cell",
            2 => "col-g4-cell",
            3 => "col-g5-cell",
            4 => "col-g6-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    private int TotalTableWidth => _visibleColumns.Sum(c => int.TryParse(c.Width, out var w) ? w : 100) + 90 + 40;

    // ========== 子表 / 照片入口 ==========

    /// <summary>行内入口：查看本行定尺明细（列表投影不带明细，先取完整记录）</summary>
    private async Task ShowCutLinesAsync(FinishedPackagingDto item)
    {
        var full = await FinishedPackagingSvc.GetByIdAsync(item.Id);
        if (!full.Success || full.Data == null)
        {
            Snackbar.Add(full.Message ?? "加载定尺明细失败", Severity.Error);
            return;
        }

        var lines = full.Data.CutLines
            .OrderBy(c => c.SequenceNumber)
            .Select(c => new FinishedPackagingCutLineSummaryDto
            {
                RecordId = item.Id,
                ProductionBatchNo = full.Data.ProductionBatchNo,
                PackagingDate = full.Data.PackagingDate,
                SequenceNumber = c.SequenceNumber,
                PackagingNo = c.PackagingNo,
                Length = c.Length,
                Quantity = c.Quantity,
                Weight = c.Weight
            }).ToList();

        var parameters = new DialogParameters<FinishedPackagingCutLinesDialog>
        {
            { x => x.CutLines, lines },
            { x => x.ShowRecordInfo, false },
            { x => x.Title, "定尺明细" },
            { x => x.BatchLabel, item.ProductionBatchNo }
        };
        await DialogService.ShowAsync<FinishedPackagingCutLinesDialog>("定尺明细", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
    }

    /// <summary>页面级入口：全库定尺明细汇总（只读平铺）</summary>
    private async Task ShowAllCutLinesAsync()
    {
        var result = await FinishedPackagingSvc.GetAllCutLinesAsync();
        if (!result.Success)
        {
            Snackbar.Add(result.Message ?? "加载明细汇总失败", Severity.Error);
            return;
        }

        var parameters = new DialogParameters<FinishedPackagingCutLinesDialog>
        {
            { x => x.CutLines, result.Data ?? new List<FinishedPackagingCutLineSummaryDto>() },
            { x => x.ShowRecordInfo, true },
            { x => x.Title, "定尺明细汇总" }
        };
        await DialogService.ShowAsync<FinishedPackagingCutLinesDialog>("定尺明细汇总", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true });
    }

    /// <summary>打开「照片」弹窗（查看 / 补拍 / 删除）；关闭后刷新当前页照片张数</summary>
    private async Task ShowPhotosAsync(FinishedPackagingDto item)
    {
        var parameters = new DialogParameters<FinishedPackagingPhotoDialog>
        {
            { x => x.RecordId, item.Id },
            { x => x.ProductionBatchNo, item.ProductionBatchNo },
            { x => x.MaxCount, ProductionRecordPhotoLimits.PerRecord },
            // 仅行处于编辑态时可补拍/删除，非编辑态点「照片」只读查看
            { x => x.ReadOnly, !_editingIds.Contains(item.Id) }
        };
        var dialog = await DialogService.ShowAsync<FinishedPackagingPhotoDialog>("成品包装照片", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
        await dialog.Result;

        if (table != null) await table.ReloadServerData();
    }

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        await PageState.SaveAsync("finished-packaging", new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        });
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/quality/finished-packaging/create");

    private async Task DeleteItem(FinishedPackagingDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 的成品包装记录吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dr = await dialog.Result;
        if (!dr.Canceled)
        {
            try
            {
                var result = await FinishedPackagingSvc.DeleteAsync(item.Id);
                if (result.Success)
                {
                    Snackbar.Add("删除成功", Severity.Success);
                    if (table != null) await table.ReloadServerData();
                    await LoadFilterContextsAsync();
                }
                else Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
            }
            catch (Exception ex) { Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        }
    }
}
