using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Core.Enums;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Quality;

public partial class MetallographicTests
{
    private MudTable<MetallographicTestDto>? table;
    private List<MetallographicTestDto> _pageItems = new();
    private int _totalCount;
    private int _currentPage = 1, _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty, _dateFrom = string.Empty, _dateTo = string.Empty;
    private string sortColumn = "inspectiondate";
    private bool sortDescending = true;

    // ========== 打印选中 ==========
    private HashSet<int> selectedIds = new();
    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedIds.Contains(i.Id));
        set
        {
            if (value) { foreach (var item in _pageItems) selectedIds.Add(item.Id); }
            else { selectedIds.Clear(); }
            StateHasChanged();
        }
    }

    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // ========== 数值列（试样编号/铁素体含量，数据格居中） ==========
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    { "SampleNo", "FerriteContent" };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);
    // 列偏好版本号：默认列显隐收敛后 +1，强制旧持久化失效（key=col_prefs_metallographic-test_v2）
    // v2：检验标准移到试样编号/试样尺寸之前
    private const string ColumnPrefsVersion = "v2";


    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "InspectionDate",     Label = "检验日期",         SortKey = "inspectiondate", FilterType = "date", Width = "110" },
        new() { Key = "Inspector",          Label = "检验员",           SortKey = "inspector", FilterType = "string", Width = "80" },
        new() { Key = "ProductionBatchNo",          Label = "生产批号",         SortKey = "productionbatchno", FilterType = "string", Width = "100" },
        new() { Key = "Grade",              Label = "牌号",             SortKey = "grade", FilterType = "string", Width = "100" },
        new() { Key = "Specification",      Label = "规格",             SortKey = "specification", FilterType = "string", Width = "100" },
        new() { Key = "InspectionStandard", Label = "检验标准",         SortKey = "inspectionstandard", FilterType = "string", Width = "120" },
        new() { Key = "SampleNo",           Label = "试样编号",         SortKey = "sampleno", Width = "80" },
        new() { Key = "SampleSize",         Label = "试样尺寸(mm)",     SortKey = "samplesize", FilterType = "string", Width = "120" },
        new() { Key = "EtchingMethod",      Label = "浸蚀方式",         SortKey = "etchingmethod", FilterType = "string", Width = "100" },
        new() { Key = "ElectrolyticVoltage",Label = "电解电压",         SortKey = "electrolyticvoltage", FilterType = "string", Width = "80" },
        new() { Key = "ElectrolyticTime",   Label = "电解时间",         SortKey = "electrolytictime", FilterType = "string", Width = "80" },
        new() { Key = "Magnification",      Label = "检测观察倍数",     SortKey = "magnification", FilterType = "string", Width = "100" },
        new() { Key = "FerriteContent",     Label = "铁素体含量(%)",   SortKey = "ferritecontent", Width = "100" },
        new() { Key = "Judgment",           Label = "判定",             SortKey = "judgment", FilterType = "string", Width = "80" },
        new() { Key = "UpdatedTime",        Label = "更新日期",         SortKey = "updatedtime", Width = "120", Visible = false },
    };

    private async Task<TableData<MetallographicTestDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            if (_isFirstLoad) { state.Page = _restoredPageIndex; _isFirstLoad = false; }
            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "inspectiondate";
            DateTime? df = DateTime.TryParse(_dateFrom, out var d) ? d : null;
            DateTime? dt = DateTime.TryParse(_dateTo, out var dd) ? dd : null;
            var result = await MetallographicTestService.GetAllAsync(
                pageIndex: state.Page + 1, pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy, isDescending: sortDescending,
                inspectionDateFrom: df, inspectionDateTo: dt,
                filters: SerializeFilters());
            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<MetallographicTestDto> { Items = _pageItems, TotalItems = _totalCount };
            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items; _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
                await LoadPhotoCountsAsync(_pageItems);
            }
            else { _pageItems = new(); _totalCount = 0; }
        }
        catch { _pageItems = new(); _totalCount = 0; }
        return new TableData<MetallographicTestDto> { Items = _pageItems, TotalItems = _totalCount };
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
            var result = await MetallographicTestService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                _filterContextOptions.Clear();
                foreach (var kvp in result.Data)
                    _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption { Value = v, Display = v, Count = 0 }).ToList();
                foreach (var col in _allColumns.Where(c => c.FilterType == "enum" && c.EnumOptions != null && !_filterContextOptions.ContainsKey(c.Key)))
                    _filterContextOptions[col.Key] = col.EnumOptions!.Select(e => new ExcelFilterOption { Value = e.Value, Display = e.Display, Count = 0 }).ToList();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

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

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync("metallographic-test", ColumnPrefsVersion, _allColumns);
    private async Task ResetColumnDisplay()
    { _allColumns = GetAllColumnDefs(); await SaveColumnPrefs(); }
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("metallographic-test", ColumnPrefsVersion);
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
        var ss = await PageState.LoadAsync("metallographic-test");
        if (ss != null)
        {
            sortColumn = ss.SortBy ?? "inspectiondate"; sortDescending = ss.IsDescending;
            _searchKeyword = ss.Keyword ?? string.Empty; _restoredPageIndex = Math.Max(0, ss.PageIndex - 1);
            if (ss.Extras?.ContainsKey("dateFrom") == true) _dateFrom = ss.Extras["dateFrom"];
            if (ss.Extras?.ContainsKey("dateTo") == true) _dateTo = ss.Extras["dateTo"];
            if (ss.Extras?.ContainsKey("columnFilters") == true)
                try { _columnFilters = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ss.Extras["columnFilters"])?.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)) ?? new(); } catch { }
        }
        if (ss != null && table != null) await table.ReloadServerData();
        await LoadFilterContextsAsync();
    }

    // ========== 内联编辑 ==========
    // ========== 照片（通用附件表 QualityTestAttachment） ==========
    private Dictionary<int, int> _photoCounts = new();
    private int GetPhotoCount(int id) => _photoCounts.GetValueOrDefault(id);

    private async Task LoadPhotoCountsAsync(List<MetallographicTestDto> items)
    {
        _photoCounts.Clear();
        if (items.Count == 0) return;
        try
        {
            var r = await AttachmentService.GetCountsAsync(QualityTestType.MetallographicTest, items.Select(i => i.Id).ToList());
            if (r.Success && r.Data != null)
                foreach (var kv in r.Data) _photoCounts[kv.Key] = kv.Value;
        }
        catch { }
    }

    private async Task OpenPhotosAsync(MetallographicTestDto item)
    {
        var parameters = new DialogParameters
        {
            { nameof(QualityTestPhotoDialog.TestType), QualityTestType.MetallographicTest },
            { nameof(QualityTestPhotoDialog.RecordId), item.Id },
            { nameof(QualityTestPhotoDialog.ProductionBatchNo), item.ProductionBatchNo },
            { nameof(QualityTestPhotoDialog.Title), "金相检验照片" },
            { nameof(QualityTestPhotoDialog.ReadOnly), !_editingIds.Contains(item.Id) },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true };
        var dialog = await DialogService.ShowAsync<QualityTestPhotoDialog>("金相检验照片", parameters, options);
        await dialog.Result;
        await LoadPhotoCountsAsync(_pageItems);
        StateHasChanged();
    }

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string InspectionDate { get; set; } = "";
        public string? Inspector { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? Grade { get; set; }
        public string? Specification { get; set; }
        public int? SampleNo { get; set; }
        public string? SampleSize { get; set; }
        public string? InspectionStandard { get; set; }
        public string? EtchingMethod { get; set; }
        public string? ElectrolyticVoltage { get; set; }
        public string? ElectrolyticTime { get; set; }
        public string? Magnification { get; set; }
        public decimal? FerriteContent { get; set; }
        public string? Judgment { get; set; }
    }

    private void StartEdit(MetallographicTestDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            InspectionDate = item.InspectionDate.ToString("yyyy-MM-dd"),
            Inspector = item.Inspector,
            ProductionBatchNo = item.ProductionBatchNo,
            Grade = item.Grade,
            Specification = item.Specification,
            SampleNo = item.SampleNo,
            SampleSize = item.SampleSize,
            InspectionStandard = item.InspectionStandard,
            EtchingMethod = item.EtchingMethod,
            ElectrolyticVoltage = item.ElectrolyticVoltage,
            ElectrolyticTime = item.ElectrolyticTime,
            Magnification = item.Magnification,
            FerriteContent = item.FerriteContent,
            Judgment = item.Judgment
        };
    }

    private void CancelEdit(MetallographicTestDto item)
    { _editingIds.Remove(item.Id); _editCache.Remove(item.Id); }

    private async Task SaveEdit(MetallographicTestDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;
        if (!DateTime.TryParse(cache.InspectionDate, out var date)) { Snackbar.Add("检验日期格式无效", Severity.Error); return; }
        _isSaving = true; StateHasChanged();
        try
        {
            var result = await MetallographicTestService.UpdateAsync(item.Id, new UpdateMetallographicTestRequest
            {
                InspectionDate = date,
                Inspector = cache.Inspector,
                ProductionBatchNo = cache.ProductionBatchNo,
                Grade = cache.Grade,
                Specification = cache.Specification,
                SampleNo = cache.SampleNo,
                SampleSize = cache.SampleSize,
                InspectionStandard = cache.InspectionStandard,
                EtchingMethod = cache.EtchingMethod,
                ElectrolyticVoltage = cache.ElectrolyticVoltage,
                ElectrolyticTime = cache.ElectrolyticTime,
                Magnification = cache.Magnification,
                FerriteContent = cache.FerriteContent,
                Judgment = cache.Judgment
            });
            if (result.Success && result.Data != null)
            {
                item.InspectionDate = result.Data.InspectionDate; item.Inspector = result.Data.Inspector;
                item.ProductionBatchNo = result.Data.ProductionBatchNo; item.Grade = result.Data.Grade;
                item.Specification = result.Data.Specification; item.SampleNo = result.Data.SampleNo;
                item.SampleSize = result.Data.SampleSize; item.InspectionStandard = result.Data.InspectionStandard;
                item.EtchingMethod = result.Data.EtchingMethod; item.ElectrolyticVoltage = result.Data.ElectrolyticVoltage;
                item.ElectrolyticTime = result.Data.ElectrolyticTime; item.Magnification = result.Data.Magnification;
                item.FerriteContent = result.Data.FerriteContent;
                item.Judgment = result.Data.Judgment; item.UpdatedTime = result.Data.UpdatedTime;
                _editingIds.Remove(item.Id); _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
                Snackbar.Add("更新成功", Severity.Success);
            }
            else Snackbar.Add(result.Message ?? "更新失败", Severity.Error);
        }
        catch (Exception ex) { Snackbar.Add($"更新失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        finally { _isSaving = false; StateHasChanged(); }
    }

    // ========== 单元格渲染 ==========
    private RenderFragment RenderCell(MetallographicTestDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;
        switch (col.Key)
        {
            case "InspectionDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.InspectionDate);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.InspectionDate = v));
                    builder.AddAttribute(3, "Class", "compact-input"); builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.InspectionDate.ToString("yyyy-MM-dd"));
                break;
            case "Inspector":
                if (isEditing && cache != null)
                    RenderStr(builder, true, cache?.Inspector, v => { if (cache != null) cache.Inspector = v; }, item.Inspector);
                else builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.Inspector));
                break;
            case "ProductionBatchNo": RenderStr(builder, isEditing, cache?.ProductionBatchNo, v => { if (cache != null) cache.ProductionBatchNo = v; }, item.ProductionBatchNo); break;
            case "Grade": RenderStr(builder, isEditing, cache?.Grade, v => { if (cache != null) cache.Grade = v; }, item.Grade); break;
            case "Specification": RenderStr(builder, isEditing, cache?.Specification, v => { if (cache != null) cache.Specification = v; }, item.Specification); break;
            case "SampleNo": RenderInt(builder, isEditing, cache?.SampleNo, v => { if (cache != null) cache.SampleNo = v; }, item.SampleNo); break;
            case "SampleSize": RenderStr(builder, isEditing, cache?.SampleSize, v => { if (cache != null) cache.SampleSize = v; }, item.SampleSize); break;
            case "InspectionStandard": RenderStr(builder, isEditing, cache?.InspectionStandard, v => { if (cache != null) cache.InspectionStandard = v; }, item.InspectionStandard); break;
            case "EtchingMethod": RenderStr(builder, isEditing, cache?.EtchingMethod, v => { if (cache != null) cache.EtchingMethod = v; }, item.EtchingMethod); break;
            case "ElectrolyticVoltage": RenderStr(builder, isEditing, cache?.ElectrolyticVoltage, v => { if (cache != null) cache.ElectrolyticVoltage = v; }, item.ElectrolyticVoltage); break;
            case "ElectrolyticTime": RenderStr(builder, isEditing, cache?.ElectrolyticTime, v => { if (cache != null) cache.ElectrolyticTime = v; }, item.ElectrolyticTime); break;
            case "Magnification": RenderStr(builder, isEditing, cache?.Magnification, v => { if (cache != null) cache.Magnification = v; }, item.Magnification); break;
            case "FerriteContent": RenderDecimal(builder, isEditing, cache?.FerriteContent, v => { if (cache != null) cache.FerriteContent = v; }, item.FerriteContent, "F0", DisplayHelper.FormatDecimalIntRounded); break;
            case "Judgment": RenderStr(builder, isEditing, cache?.Judgment, v => { if (cache != null) cache.Judgment = v; }, item.Judgment); break;
            case "UpdatedTime": builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")); break;
            default: builder.AddContent(0, ""); break;
        }
    };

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

    private void RenderDecimal(RenderTreeBuilder builder, bool isEditing, decimal? cacheVal, Action<decimal?> setter, decimal? display, string format, Func<decimal?, string> formatter)
    {
        if (isEditing)
        {
            builder.OpenComponent<MudNumericField<decimal?>>(0);
            builder.AddAttribute(1, "Value", cacheVal);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, setter));
            builder.AddAttribute(3, "Class", "compact-input"); builder.AddAttribute(4, "HideSpinButtons", true);
            builder.AddAttribute(5, "Format", format);
            builder.CloseComponent();
        }
        else builder.AddContent(0, formatter(display));
    }

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        await PageState.SaveAsync("metallographic-test", new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        });
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/quality/metallographic-test/create");

    private async Task DeleteItem(MetallographicTestDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 的金相检验记录吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dr = await dialog.Result;
        if (!dr.Canceled)
        {
            try
            {
                var result = await MetallographicTestService.DeleteAsync(item.Id);
                if (result.Success) { Snackbar.Add("删除成功", Severity.Success); if (table != null) await table.ReloadServerData(); await LoadFilterContextsAsync(); }
                else Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
            }
            catch (Exception ex) { Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        }
    }

    // ========== 打印 ==========

    private List<PrintColumnDef> GetPrintColumnDefs() =>
        _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    private async Task PrintSelected()
    {
        if (!selectedIds.Any()) return;
        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.MetallographicTest}/print-batch-file";
        var request = new MetallographicTestPrintBatchRequest { Ids = selectedIds.ToArray(), Columns = GetPrintColumnDefs() };
        var json = JsonSerializer.Serialize(request);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
    }

}