using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

public partial class Employees
{
    [Inject] private HttpClient Http { get; set; } = null!;
    private MudTable<EmployeeDto>? table;
    private List<EmployeeDto> _pageItems = new();
    private int _totalCount;
    private string _searchKeyword = string.Empty;
    private bool _isArrowNavSetup;
    private int _currentPage = 1;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private int _pageSize = 10;

    // 排序状态
    private string sortColumn = "Code";
    private bool sortDescending = false;

    // ========== ExcelFilter 列头筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 工段下拉选项（从参数表加载启用工段，失败降级为预置 39 键超集）
    private List<(string Key, string Text)> _sectionOptions = new();

    // 生产模式下拉选项（从生产模式定义加载启用生产模式，失败降级为预置 ProcessKeys）
    private List<(string Key, string Text)> _processOptions = new();

    // 报工职责下拉选项（从字典配置加载启用职责，失败降级为预置 ReportDutyKeys）
    private List<(string Key, string Text)> _dutyOptions = new();

    // ========== 工段多选辅助（SectionName 存逗号分隔英文 Key 串） ==========

    // 逗号串 → 多选列表（编辑态初值）
    private static List<string> SplitSections(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();

    // 逗号串 → 中文显示（"、 " 连接）
    private static string FormatSections(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join("、", value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => SectionDisplayHelper.GetSectionNameText(s.Trim())));

    // ========== 生产模式多选辅助（GroupName 存逗号分隔生产模式英文 Key 串） ==========

    // 逗号串 → 多选列表（编辑态初值）
    private static List<string> SplitProcesses(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();

    // 逗号串 → 中文显示（"、" 连接，显示名参数化）
    private static string FormatProcesses(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join("、", value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => ProcessDisplayHelper.GetProcessNameText(s.Trim())));

    // ========== 报工职责多选辅助（ReportDuties 存逗号分隔职责英文 Key 串） ==========

    private static List<string> SplitDuties(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();

    private static string FormatDuties(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join("、", value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => DictValueDisplayHelper.GetText(DictValueDefaults.ReportDutyKey, s.Trim()) ?? ReportDutyKeys.ToChinese(s.Trim()) ?? s.Trim()));

    // ========== 选择/打印 ==========
    private HashSet<int> selectedIds = new();
    private bool allSelected => _pageItems.Count > 0 && _pageItems.All(i => selectedIds.Contains(i.Id));

    private void OnSelectAllChanged(bool v)
    {
        selectedIds = v ? new HashSet<int>(_pageItems.Select(i => i.Id)) : new();
        StateHasChanged();
    }

    private void OnRowSelectionChanged(int id, bool v)
    {
        if (v) selectedIds.Add(id); else selectedIds.Remove(id);
        StateHasChanged();
    }

    private List<PrintColumnDef> GetPrintColumnDefs() =>
        _allColumns.Where(c => c.Visible).Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    private async Task PrintSelected()
    {
        if (!selectedIds.Any()) { Snackbar.Add("请先选择要打印的记录", Severity.Warning); return; }
        try
        {
            var request = new EmployeePrintBatchRequest { Ids = selectedIds.ToArray(), Columns = GetPrintColumnDefs() };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.Employee}/print-batch-file";
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, JsonSerializer.Serialize(request));
            Snackbar.Add("正在生成PDF...", Severity.Info);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 二维码打印 ==========

    private async Task PrintQrCodes()
    {
        var items = _pageItems.Where(i => selectedIds.Contains(i.Id)).ToList();
        if (items.Count == 0) return;
        var codes = items.Select(i => i.Code).ToList();
        await JS.InvokeVoidAsync("MES.printQrCodes", codes);
    }

    private async Task PrintSingleQrCode(EmployeeDto item)
    {
        await JS.InvokeVoidAsync("MES.printQrCodes", new List<string> { item.Code });
    }

    // ========== 列选择管理 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    // 默认列顺序=用户定稿（2026-09-01）：工号 姓名 生产工段 生产模式 启用 岗位类别 岗位 岗位备注（默认全显）
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "Code", Width = "60",          Label = "工号",         SortKey = "code",           FilterType = "string", IsRequired = true },
        new() { Key = "Name", Width = "60",          Label = "姓名",         SortKey = "name",           FilterType = "string", IsRequired = true },
        new() { Key = "SectionName", Width = "60",   Label = "工段",         SortKey = "sectionname",    FilterType = "string" },
        new() { Key = "GroupName", Width = "60",     Label = "生产模式",       SortKey = "groupname",      FilterType = "string" },
        new() { Key = "ReportDuties", Width = "60",  Label = "报工职责",     SortKey = "reportduties",   FilterType = "string" },
        new() { Key = "IsActive", Width = "60",      Label = "启用",         SortKey = "isactive",       FilterType = "boolean" },
        new() { Key = "Department", Width = "60",    Label = "岗位类别",     SortKey = "department",     FilterType = "string" },
        new() { Key = "Position", Width = "60",      Label = "岗位",         SortKey = "position",       FilterType = "string" },
        new() { Key = "PositionRemark", Width = "60", Label = "岗位备注",     SortKey = "positionremark", FilterType = "string" },
    };

    // ========== 服务端数据加载 ==========

    private async Task<TableData<EmployeeDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "code";

            // 首次加载覆盖页码
            if (_isFirstLoad)
            {
                state.Page = _restoredPageIndex;
                _isFirstLoad = false;
            }

            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }

            var query = new QueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = sortBy,
                IsDescending = sortDescending
            };

            // 列头 ExcelFilter 多选（in）
            var columnFiltersJson = SerializeFilters();
            if (columnFiltersJson != null)
            {
                var descriptors = JsonSerializer.Deserialize<List<FilterDescriptor>>(columnFiltersJson);
                if (descriptors is { Count: > 0 })
                    query.Filters = descriptors;
            }

            var result = await EmployeeService.GetPagedAsync(query);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<EmployeeDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        await SavePageStateAsync();
        return new TableData<EmployeeDto>
        {
            Items = _pageItems,
            TotalItems = _totalCount
        };
    }

    // ========== 排序和搜索 ==========

    private async Task ToggleSort(string sortKey)
    {
        if (sortColumn == sortKey)
            sortDescending = !sortDescending;
        else
        {
            sortColumn = sortKey;
            sortDescending = false;
        }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== ExcelFilter 筛选 ==========

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = new List<FilterDescriptor>();
        foreach (var kvp in _columnFilters)
        {
            if (kvp.Value.Count == 0) continue;
            descriptors.Add(new FilterDescriptor
            {
                Field = kvp.Key,
                Operator = "in",
                Values = kvp.Value.ToList()
            });
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await EmployeeService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                BuildFilterContextOptions(result.Data);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    private void BuildFilterContextOptions(Dictionary<string, List<string>> filterContexts)
    {
        _filterContextOptions.Clear();
        foreach (var kvp in filterContexts)
        {
            _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption
            {
                Value = v,
                Display = kvp.Key switch
                {
                    "SectionName" => SectionDisplayHelper.GetSectionNameText(v),
                    "GroupName" => FormatProcesses(v),
                    "ReportDuties" => DictValueDisplayHelper.GetText(DictValueDefaults.ReportDutyKey, v) ?? ReportDutyKeys.ToChinese(v) ?? v,
                    "IsActive" => v == "True" ? "启用" : "停用",
                    _ => v
                },
                Count = 0
            }).ToList();
        }
    }

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    // 版本化列偏好 key：列顺序/默认显隐调整后，已保存过 localStorage 的用户也能看到新默认
    private const string ColumnPrefsVersion = "v7";

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("employees", ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    // ========== 初始化 ==========

    // 加载启用工段下拉（从参数表，失败降级为预置 39 键超集）
    private async Task LoadSectionOptionsAsync()
    {
        var r = await StandardWorkDayService.GetEnabledSectionsAsync();
        if (r.Success && r.Data != null)
            // 按「工段定义」的显示顺序（DisplayOrder 升序）呈现，便于选择；后端已排序，此处显式再排一次作顺序契约防御
            _sectionOptions = r.Data
                .OrderBy(x => x.DisplayOrder)
                .Select(x => (x.SectionKey, SectionDisplayHelper.GetSectionNameText(x.SectionKey)))
                .ToList();
        else
            _sectionOptions = SectionKeys.All.Select(k => (k, SectionDisplayHelper.GetSectionNameText(k))).ToList();
    }

    // 加载启用生产模式下拉（从生产模式定义，失败降级为预置 ProcessKeys）；
    // 显示文本一律取配置表「生产模式名称」ProcessName，不得回退硬编码中文（如 ColdRoll50 应显示 LG50 而非 50冷轧）
    private async Task LoadProcessOptionsAsync()
    {
        var r = await ProcessDefinitionService.GetEnabledProcessesAsync();
        if (r.Success && r.Data is { Count: > 0 })
        {
            _processOptions = r.Data
                .Select(x => (x.ProcessKey, string.IsNullOrWhiteSpace(x.ProcessName) ? x.ProcessKey : x.ProcessName))
                .ToList();
            // 顺带把配置表名称并入全局映射，保证多选闭合框（ToStringFunc）与只读列不回退硬编码中文
            ProcessOptionsHelper.MergeProcessNameMap(r.Data);
        }
        else
            _processOptions = ProcessKeys.All.Select(k => (k, ProcessKeys.ToChinese(k) ?? k)).ToList();
    }

    // 加载报工职责下拉（字典配置优先，失败降级为预置 ReportDutyKeys）
    private async Task LoadDutyOptionsAsync()
    {
        var r = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.ReportDutyKey);
        if (r.Success && r.Data is { Count: > 0 })
            _dutyOptions = r.Data.Select(x => (x.Value, x.DisplayName)).ToList();
        else
            _dutyOptions = ReportDutyKeys.All.Select(k => (k, ReportDutyKeys.ToChinese(k) ?? k)).ToList();
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadSectionOptionsAsync();
        await LoadProcessOptionsAsync();
        await LoadDutyOptionsAsync();
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("employees", ColumnPrefsVersion);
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

        // 恢复排序/搜索状态
        var savedState = await PageState.LoadAsync("employees");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "Code";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);
            if (savedState.Extras?.ContainsKey("columnFilters") == true)
            {
                try
                {
                    var raw = savedState.Extras["columnFilters"];
                    var dict = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(raw);
                    if (dict != null)
                        _columnFilters = dict.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value));
                }
                catch { }
            }
        }

        // 加载筛选上下文（ExcelFilter 下拉选项）
        await LoadFilterContextsAsync();

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#employees-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 新增 ==========

    private async Task AddNew()
    {
        var hash = DateTime.Now.Ticks.GetHashCode();
        var newId = hash < 0 ? hash : -hash - 1;
        var newItem = new EmployeeDto
        {
            Id = newId,
            Code = "",
            Name = "",
            IsActive = true
        };

        if (_currentPage == 1)
        {
            _pageItems.Insert(0, newItem);
            StartEdit(newItem);
            await InvokeAsync(StateHasChanged);
        }
        else
        {
            _currentPage = 1;
            _restoredPageIndex = 0;
            _isFirstLoad = true;
            if (table != null) await table.ReloadServerData();
            Snackbar.Add("请在首页点击\"新建\"添加记录", Severity.Info);
        }
    }

    // ========== 添加委外单位（从启用委外单位档案选一条自动建员工 + 自动建号） ==========

    private async Task AddVendorEmployee()
    {
        try
        {
            // 1. 启用委外单位档案（排除本厂车间 IsWorkshop）
            var vendorResp = await OutsourceVendorService.GetActiveAsync();
            if (!vendorResp.Success || vendorResp.Data == null)
            {
                Snackbar.Add(vendorResp.Message ?? "加载委外单位失败", Severity.Error);
                return;
            }
            var vendors = vendorResp.Data.Where(v => !v.IsWorkshop).ToList();
            if (vendors.Count == 0)
            {
                Snackbar.Add("暂无启用的委外单位档案（本厂车间除外）", Severity.Warning);
                return;
            }

            // 2. 现有员工工号（用于弹窗标记「已添加」，工号=VendorCode）
            var empResp = await EmployeeService.GetPagedAsync(new QueryParams { PageIndex = 1, PageSize = 5000, SortBy = "Code" });
            var existingCodes = empResp.Success && empResp.Data != null
                ? new HashSet<string>(empResp.Data.Items
                    .Where(e => !string.IsNullOrWhiteSpace(e.Code))
                    .Select(e => e.Code.Trim()), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var dialog = DialogService.Show<OutsourceVendorPickerDialog>("添加委外单位", new DialogParameters
            {
                ["Vendors"] = vendors,
                ["ExistingCodes"] = existingCodes
            }, new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });

            var dialogResult = await dialog.Result;
            if (dialogResult.Canceled || dialogResult.Data is not OutsourceVendorProfileDto picked) return;

            // 3. 仅填基本信息（工号=编码、姓名=单位简称、岗位类别=委外单位）；权限由操作人后续在用户管理配置
            var saveResult = await EmployeeService.SaveAsync(new EmployeeDto
            {
                Code = picked.VendorCode,
                Name = picked.VendorName,
                Department = "委外单位",
                IsActive = true
            });
            if (saveResult.Success)
            {
                InspectorAutocomplete.ClearCache();
                Snackbar.Add($"已添加委外单位「{picked.VendorName}」（工号 {picked.VendorCode}）；登录账号已自动创建（用户名=工号，初始密码 123456），权限请到用户管理配置", Severity.Success);
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(saveResult.Message ?? "添加失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"添加失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Department { get; set; }
        public string? Position { get; set; }
        public string? PositionRemark { get; set; }
        public string? SectionName { get; set; }
        public string? GroupName { get; set; }
        public string? ReportDuties { get; set; }
        public bool IsActive { get; set; } = true;
    }

    private bool IsNewItem(int id) => id < 0;

    private void StartEdit(EmployeeDto item)
    {
        if (!_editingIds.Add(item.Id)) return;
        _editCache[item.Id] = new EditCache
        {
            Code = item.Code,
            Name = item.Name,
            Department = item.Department,
            Position = item.Position,
            PositionRemark = item.PositionRemark,
            SectionName = item.SectionName,
            GroupName = item.GroupName,
            ReportDuties = item.ReportDuties,
            IsActive = item.IsActive
        };
    }

    private void CancelEdit(EmployeeDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);

        if (IsNewItem(item.Id))
        {
            _pageItems.Remove(item);
            StateHasChanged();
        }
    }

    private async Task SaveEdit(EmployeeDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(cache.Code)) errors.Add("工号不能为空");
        if (string.IsNullOrWhiteSpace(cache.Name)) errors.Add("姓名不能为空");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _isSaving = true;
        StateHasChanged();

        try
        {
            var dto = new EmployeeDto
            {
                Id = IsNewItem(item.Id) ? 0 : item.Id,
                Code = cache.Code,
                Name = cache.Name,
                Department = cache.Department,
                Position = cache.Position,
                PositionRemark = cache.PositionRemark,
                SectionName = cache.SectionName,
                GroupName = cache.GroupName,
                ReportDuties = cache.ReportDuties,
                IsActive = cache.IsActive
            };

            var result = await EmployeeService.SaveAsync(dto);
            if (result.Success)
            {
                InspectorAutocomplete.ClearCache();
                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                Snackbar.Add("保存成功", Severity.Success);
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "保存失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"保存失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    // ========== 删除 ==========

    private async Task DeleteItem(EmployeeDto item)
    {
        if (IsNewItem(item.Id))
        {
            _pageItems.Remove(item);
            StateHasChanged();
            return;
        }

        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除员工 \"{item.Name}({item.Code})\" 吗？",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await EmployeeService.DeleteAsync(item.Id);
                if (result.Success)
                {
                    InspectorAutocomplete.ClearCache();
                    Snackbar.Add("删除成功", Severity.Success);
                    if (table != null) await table.ReloadServerData();
                }
                else
                {
                    Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
                }
            }
            catch (Exception ex)
            {
                Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            }
        }
    }

    // ========== 一键补齐登录账号 ==========

    private bool _isSyncing;

    private async Task SyncAccounts()
    {
        var dialog = DialogService.Show<ConfirmDialog>("补齐登录账号", new DialogParameters
        {
            ["ContentText"] = "将为所有启用员工自动创建登录账号（用户名=工号、密码=123456、仅最小扫码权限），已存在的账号自动跳过。是否继续？",
            ["ConfirmText"] = "开始补齐",
            ["Color"] = Color.Primary
        });
        var dialogResult = await dialog.Result;
        if (dialogResult.Canceled) return;

        _isSyncing = true;
        StateHasChanged();
        try
        {
            var result = await EmployeeService.SyncAccountsAsync();
            if (result.Success)
                Snackbar.Add(result.Message ?? $"已补齐 {result.Data} 个登录账号", Severity.Success);
            else
                Snackbar.Add(result.Message ?? "补齐账号失败", Severity.Error);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"补齐账号失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSyncing = false;
            StateHasChanged();
        }
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("employees", state);
    }
}
