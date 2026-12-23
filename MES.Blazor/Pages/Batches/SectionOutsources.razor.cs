using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Constants;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Rendering;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Batches;

public partial class SectionOutsources
{
    private MudTable<SectionOutsourceDto>? table;
    private List<SectionOutsourceDto> _pageItems = new();

    // 启用中的委外单位档案全量（active，小表）：行内编辑委外单位下拉候选（按行工段过滤）
    private List<OutsourceVendorProfileDto> _activeVendors = new();

    // 发出人候选（报工职责=委外经办；无人配置该职责时回退全员；搜索并入全部启用员工）
    private List<string> _operatorNames = new();
    private List<string> _allActiveNames = new();

    private async Task LoadOperatorCandidatesAsync()
    {
        var all = await EmployeeService.GetAllActiveAsync();
        var allEmp = all.Success && all.Data != null ? all.Data : new List<EmployeeDto>();
        _allActiveNames = allEmp
            .Select(e => e.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var r = await EmployeeService.GetByDutyAsync(ReportDutyKeys.OutsourceHandling);
        var list = r.Success && r.Data is { Count: > 0 } ? r.Data : allEmp;
        _operatorNames = list
            .Select(e => e.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Task<IEnumerable<string>> SearchOperatorAsync(string? value)
    {
        var term = value?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return Task.FromResult<IEnumerable<string>>(_operatorNames);
        var filtered = _operatorNames
            .Where(n => n.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // 下拉打开时 value 就是当前已保存姓名：精确命中本人一项时仍返回全部候选，便于改选职责内其他人
        if (filtered.Count == 1 && string.Equals(filtered[0], term, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<IEnumerable<string>>(_operatorNames);
        // 关键字再并入全部启用员工命中项（允许临时支援的非本职责人员被搜到）
        var seen = filtered.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _allActiveNames)
        {
            if (n.Contains(term, StringComparison.OrdinalIgnoreCase) && seen.Add(n))
                filtered.Add(n);
        }
        // 原值为档案外姓名时过滤为空，仍展示全部候选，保证可重新选人
        return Task.FromResult<IEnumerable<string>>(filtered.Count > 0 ? filtered : _operatorNames);
    }

    // 行内编辑截止区间：按批次懒加载生产模式清单（截止生模/截止工段下拉 + 制造规格派生预览）
    private readonly Dictionary<int, List<ProcessGroupDto>> _batchProcessGroups = new();

    private int _totalCount;
    private HashSet<int> selectedIds = new();
    private bool _isArrowNavSetup;
    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedIds.Contains(i.Id));
        set
        {
            if (value)
            {
                // 厂内（虚拟发外）记录同样允许登记回收（与扫码端一致），参与全选
                foreach (var item in _pageItems)
                    selectedIds.Add(item.Id);
            }
            else
            {
                selectedIds.Clear();
            }
            StateHasChanged();
        }
    }
    private int _currentPageIndex;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _recoveryDateFrom = string.Empty;
    private string _recoveryDateTo = string.Empty;

    private string sortColumn = "createdtime";
    private bool sortDescending = true;

    // ========== 客户端排序（聚合字段无法后端排序）==========

    private static readonly HashSet<string> _clientSortableKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "totalrecoveredquantity", "totalrecoveredweight",
        "totalunprocessedquantity", "totalunprocessedweight",
        "actualrecoverydate", "recoveryremark"
    };

    private void ApplyClientSideSort()
    {
        var key = sortColumn.ToLower();
        if (!_clientSortableKeys.Contains(key)) return;

        _pageItems = key switch
        {
            "totalrecoveredquantity" => sortDescending
                ? _pageItems.OrderByDescending(i => i.TotalRecoveredQuantity ?? 0).ToList()
                : _pageItems.OrderBy(i => i.TotalRecoveredQuantity ?? 0).ToList(),
            "totalrecoveredweight" => sortDescending
                ? _pageItems.OrderByDescending(i => i.TotalRecoveredWeight ?? 0).ToList()
                : _pageItems.OrderBy(i => i.TotalRecoveredWeight ?? 0).ToList(),
            "totalunprocessedquantity" => sortDescending
                ? _pageItems.OrderByDescending(i => i.TotalUnprocessedQuantity ?? 0).ToList()
                : _pageItems.OrderBy(i => i.TotalUnprocessedQuantity ?? 0).ToList(),
            "totalunprocessedweight" => sortDescending
                ? _pageItems.OrderByDescending(i => i.TotalUnprocessedWeight ?? 0).ToList()
                : _pageItems.OrderBy(i => i.TotalUnprocessedWeight ?? 0).ToList(),
            "actualrecoverydate" => sortDescending
                ? _pageItems.OrderByDescending(i => i.ActualRecoveryDate ?? DateTime.MinValue).ToList()
                : _pageItems.OrderBy(i => i.ActualRecoveryDate ?? DateTime.MinValue).ToList(),
            "recoveryremark" => sortDescending
                ? _pageItems.OrderByDescending(i => i.RecoveryRemark ?? "").ToList()
                : _pageItems.OrderBy(i => i.RecoveryRemark ?? "").ToList(),
            _ => _pageItems
        };
    }

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "SendQuantity", "SendWeight",
        "TotalRecoveredQuantity", "TotalRecoveredWeight",
        "TotalUnprocessedQuantity", "TotalUnprocessedWeight",
    };

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 空值筛选哨兵（与 ExcelFilter 组件/后端 QueryableExtensions 约定一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    // ========== 列定义 ==========

    /// <summary>列偏好版本键：改默认列显隐后 +1，使旧 localStorage 偏好失效一次以应用新默认（2026-09-09 收敛升 v3 加计价三列；同日二调 v4 计价三列默认隐藏；多工段 v5 加截止生产模式/截止工段；v6 加发出人；v7 重排列序与默认显隐；v8 加标准牌号列；v9 重排委外信息列序与默认显隐）</summary>
    private const string ColumnPrefsVersion = "v9";

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "SendOutDate",         Label = "发出日期",     SortKey = "sendoutdate",         FilterType = "date", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "OperatorName",        Label = "发出人",       SortKey = "operatorname",        FilterType = "string", Width = "90", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "ProductionBatchNo",   Label = "生产批号",     SortKey = "productionbatchno",   FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "TagNo",               Label = "挂牌号",       SortKey = "tagno",               FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "WorkOrderNo",         Label = "工单号",       SortKey = "workorderno",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SalesOrderNo",        Label = "订单号",       SortKey = "salesorderno",        FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "StandardGrade",       Label = "标准牌号",     SortKey = "standardgrade",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "PlantGrade",          Label = "工厂牌号",     SortKey = "plantgrade",          FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "OutsourceSpec",       Label = "委外规格",     SortKey = "outsourcespec",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SendQuantity",        Label = "发出支数",     SortKey = "sendquantity",        Width = "80", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SendWeight",          Label = "发出重量",     SortKey = "sendweight",          Width = "80", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "Status",              Label = "状态",         SortKey = "status",              FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "委外信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<SectionOutsourceStatus>() },
        new() { Key = "OutsourceVendor",     Label = "委外单位",     SortKey = "outsourcevendor",     FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "IsInternal",          Label = "厂内",         SortKey = "isinternal",          FilterType = "boolean", BoolTrueLabel = "是", BoolFalseLabel = "否", Width = "60", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "ManufacturingSpec",   Label = "制造规格",     SortKey = "manufacturingspec",   FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "ProductStatus",       Label = "产类",         SortKey = "productstatus",       FilterType = "string", Width = "80", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "SequenceNumber",      Label = "执行序号",     SortKey = "sequencenumber",      Width = "45", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "ProcessName",         Label = "生产模式",     SortKey = "processname",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SectionName",         Label = "工段名称",     SortKey = "sectionname",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "EndProcessName",      Label = "截止生模",     SortKey = "endprocessname",      FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "EndSectionName",      Label = "截止工段",     SortKey = "endsectionname",      FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "ExpectedReturnDate",  Label = "要求回期",     SortKey = "expectedreturndate",  FilterType = "date", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "IsUrgent",            Label = "紧急",         SortKey = "isurgent",            FilterType = "boolean", BoolTrueLabel = "是", BoolFalseLabel = "否", Width = "60", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "PricingUnit",         Label = "计价单位",     SortKey = "pricingunit",         Width = "90", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "UnitPrice",           Label = "单价(元)",     SortKey = "unitprice",           Width = "100", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "TotalAmount",         Label = "估算总价(元)", SortKey = "totalamount",         Width = "110", GroupKey = 1, GroupName = "委外信息", Visible = false },
        new() { Key = "Remark",              Label = "备注",         SortKey = "remark",              FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "DataSource",          Label = "数据来源",     SortKey = "datasource",          FilterType = "enum", Width = "80", GroupKey = 1, GroupName = "委外信息",
            EnumOptions = DisplayHelper.GetDataSourceOptions(), Visible = false },
        new() { Key = "UpdatedTime",         Label = "更新时间",     SortKey = "updatedtime",         Width = "120", GroupKey = 1, GroupName = "委外信息", Visible = false },
        // ===== 回收信息 =====
        new() { Key = "ActualRecoveryDate",  Label = "实际回收日期", SortKey = "actualrecoverydate",  FilterType = "date", Width = "120", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "TotalRecoveredQuantity",     Label = "正常回收(支)",  SortKey = "totalrecoveredquantity", Width = "80", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "TotalRecoveredWeight",       Label = "正常回收(重)",  SortKey = "totalrecoveredweight", Width = "80", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "TotalUnprocessedQuantity",   Label = "非正常回收(支)", SortKey = "totalunprocessedquantity", Width = "80", GroupKey = 2, GroupName = "回收信息", Visible = false },
        new() { Key = "TotalUnprocessedWeight",     Label = "非正常回收(重)", SortKey = "totalunprocessedweight", Width = "80", GroupKey = 2, GroupName = "回收信息", Visible = false },
        new() { Key = "RecoveryRemark",      Label = "回收备注",     FilterType = "string", Width = "120", GroupKey = 2, GroupName = "回收信息", Visible = false },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(SectionOutsourceDto)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .ToDictionary(p => p.Name, p => p);

        foreach (var col in _visibleColumns.Where(c => _summableColumnKeys.Contains(c.Key)))
        {
            if (!props.TryGetValue(col.Key, out var prop)) continue;

            var type = prop.PropertyType;
            try
            {
                if (type == typeof(int))
                {
                    var sum = _pageItems.Sum(item => (int)(prop.GetValue(item) ?? 0));
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal) || type == typeof(decimal?))
                {
                    // 页脚 = 当前页每行显示值（逐行向零截断为整数）相加
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
                }
            }
            catch
            {
                // ignore individual column sum errors
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        if (_pageSums.TryGetValue(col.Key, out var sum))
            return sum;
        return "-";
    }

    // ========== 服务端数据加载 ==========

    // 部分回收禁止流转通知（数据实时派生，不可手动消除）
    private List<PartialRecoveryAlertDto> _partialRecoveryAlerts = new();

    // 异常回收禁止流转通知（数据实时派生，不可手动消除）
    private List<AbnormalRecoveryAlertDto> _abnormalRecoveryAlerts = new();

    private async Task LoadPartialRecoveryAlertsAsync()
    {
        try
        {
            var result = await SectionOutsourceService.GetPartialRecoveryAlertsAsync();
            if (result.Success && result.Data != null)
                _partialRecoveryAlerts = result.Data;
            else
                _partialRecoveryAlerts.Clear();
        }
        catch
        {
            _partialRecoveryAlerts.Clear();
        }
    }

    private async Task LoadAbnormalRecoveryAlertsAsync()
    {
        try
        {
            var result = await SectionOutsourceService.GetAbnormalRecoveryAlertsAsync();
            if (result.Success && result.Data != null)
                _abnormalRecoveryAlerts = result.Data;
            else
                _abnormalRecoveryAlerts.Clear();
        }
        catch
        {
            _abnormalRecoveryAlerts.Clear();
        }
    }

    private async Task<TableData<SectionOutsourceDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            // 首次加载覆盖页码（MudTable 初始化时始终传 page=0）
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

            var sortCol = _allColumns.FirstOrDefault(c => c.Key == sortColumn);
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "createdtime";
            var filtersJson = SerializeFilters();

            var query = new QueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = sortBy,
                IsDescending = sortDescending
            };

            if (!string.IsNullOrEmpty(filtersJson))
            {
                try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson); }
                catch { }
            }

            var result = await SectionOutsourceService.GetPagedAsync(
                pageIndex: query.PageIndex,
                pageSize: query.PageSize,
                keyword: query.Keyword,
                sortBy: query.SortBy,
                isDescending: query.IsDescending,
                sendOutDateFrom: DateTime.TryParse(_dateFrom, out var df) ? df : null,
                sendOutDateTo: DateTime.TryParse(_dateTo, out var dt) ? dt : null,
                actualRecoveryDateFrom: DateTime.TryParse(_recoveryDateFrom, out var arf) ? arf : null,
                actualRecoveryDateTo: DateTime.TryParse(_recoveryDateTo, out var art) ? art : null,
                filters: filtersJson);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<SectionOutsourceDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = result.Data.PageIndex;
                ApplyClientSideSort();
                ComputePageSums();
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
            }

            await SavePageStateAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        // 部分回收 / 异常回收禁止流转通知（随列表刷新重新派生）
        await LoadPartialRecoveryAlertsAsync();
        await LoadAbnormalRecoveryAlertsAsync();
        await InvokeAsync(StateHasChanged);

        return new TableData<SectionOutsourceDto>
        {
            Items = _pageItems,
            TotalItems = _totalCount
        };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = new List<FilterDescriptor>();
        foreach (var kvp in _columnFilters)
        {
            if (kvp.Value.Count == 0) continue;
            // 空值哨兵 → IncludeNull=true 生成 OR IS NULL；仅勾选空值时用 isnull 操作符
            var hasNull = kvp.Value.Contains(FilterNull);
            var actualValues = kvp.Value.Where(v => v != FilterNull).ToList();
            if (hasNull)
            {
                descriptors.Add(actualValues.Count > 0
                    ? new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = actualValues, IncludeNull = true }
                    : new FilterDescriptor { Field = kvp.Key, Operator = "isnull", IncludeNull = true });
            }
            else
            {
                descriptors.Add(new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = actualValues });
            }
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await SectionOutsourceService.GetFilterContextsAsync();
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
                    "SectionName" or "EndSectionName" or "CurrentSectionName" or "NextSectionName" or "PendingSectionName" => SectionDisplayHelper.GetSectionNameText(v),
                    "ProcessName" or "EndProcessName" or "ProcessGroupName" or "CurrentGroupName" or "NextProcess" => ProcessDisplayHelper.GetProcessNameText(v),
                    "ProductStatus" => DisplayHelper.GetProductStatusText(v),
                    _ => v
                },
                Count = 0
            }).ToList();
        }

        // IsUrgent 列显示中文
        if (_filterContextOptions.TryGetValue("IsUrgent", out var isUrgentOptions))
        {
            foreach (var opt in isUrgentOptions)
            {
                opt.Display = opt.Value == "True" ? "是" : "否";
            }
        }

        // 人员列补「空值」选项（历史数据多未填写，后端 DISTINCT 会过滤掉 NULL）
        if (!_filterContextOptions.TryGetValue("OperatorName", out var operatorOptions))
        {
            operatorOptions = new List<ExcelFilterOption>();
            _filterContextOptions["OperatorName"] = operatorOptions;
        }
        if (operatorOptions.All(o => o.Value != FilterNull))
            operatorOptions.Add(new ExcelFilterOption { Value = FilterNull, Display = "空值", Count = 0 });

        // 补充枚举列筛选选项（后端不返回枚举列 DISTINCT 值）
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "enum" && col.EnumOptions != null && !_filterContextOptions.ContainsKey(col.Key))
            {
                _filterContextOptions[col.Key] = col.EnumOptions.Select(e => new ExcelFilterOption
                {
                    Value = e.Value,
                    Display = e.Display,
                    Count = 0
                }).ToList();
            }
        }

        // 补充布尔列筛选选项
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "boolean" && !_filterContextOptions.ContainsKey(col.Key))
            {
                _filterContextOptions[col.Key] = DisplayHelper.GetBoolFilterOptions(col);
            }
        }
    }

    // ========== ExcelFilter 事件 ==========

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

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues?.Any() == true)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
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

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnRecoveryDateFromChanged(string value)
    {
        _recoveryDateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnRecoveryDateToChanged(string value)
    {
        _recoveryDateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列显示管理 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await ColumnPrefs.SaveAsync("section-outsources", ColumnPrefsVersion, _allColumns);
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await ColumnPrefs.SaveAsync("section-outsources", ColumnPrefsVersion, _allColumns);
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await ColumnPrefs.SaveAsync("section-outsources", ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await ColumnPrefs.SaveAsync("section-outsources", ColumnPrefsVersion, _allColumns);
        if (table != null) await table.ReloadServerData();
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        await LoadOperatorCandidatesAsync();

        var vendorResult = await OutsourceVendorService.GetActiveAsync();
        if (vendorResult.Success && vendorResult.Data != null)
            _activeVendors = vendorResult.Data;

        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("section-outsources", ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            var reordered = new List<ColumnDef>();
            foreach (var savedCol in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == savedCol.Key);
                if (match != null)
                {
                    match.Visible = savedCol.Visible;
                    reordered.Add(match);
                }
            }
            foreach (var col in _allColumns)
            {
                if (!reordered.Any(c => c.Key == col.Key))
                    reordered.Add(col);
            }
            _allColumns = reordered;
        }

        // 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("sectionoutsources");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "createdtime";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = savedState.PageIndex;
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
            if (savedState.Extras?.TryGetValue("dateFrom", out var dateFrom) == true)
                _dateFrom = dateFrom ?? string.Empty;
            if (savedState.Extras?.TryGetValue("dateTo", out var dateTo) == true)
                _dateTo = dateTo ?? string.Empty;
            if (savedState.Extras?.TryGetValue("recoveryDateFrom", out var recoveryDateFrom) == true)
                _recoveryDateFrom = recoveryDateFrom ?? string.Empty;
            if (savedState.Extras?.TryGetValue("recoveryDateTo", out var recoveryDateTo) == true)
                _recoveryDateTo = recoveryDateTo ?? string.Empty;
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#section-outsources-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#section-outsources-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public int? SendQuantity { get; set; }
        public decimal? SendWeight { get; set; }
        public string? SendOutDateText { get; set; }
        public string? OutsourceVendor { get; set; }
        public string? ExpectedReturnDateText { get; set; }
        public bool IsUrgent { get; set; }
        public bool IsInternal { get; set; }
        // ========== 截止加工位置（多工段区间）==========
        public int? EndProcessGroupId { get; set; }
        public string? EndSectionName { get; set; }
        /// <summary>制造规格预览（= 产出规格，随截止生产模式派生，服务端保存时同口径重算）</summary>
        public string? ManufacturingSpec { get; set; }
        // ========== 计价三字段（厂内 IsInternal=true 行无价，均为 null） ==========
        public PricingUnit? PricingUnit { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? TotalAmount { get; set; }
        public string? OperatorName { get; set; }
        public string? Remark { get; set; }
    }

    private RenderFragment RenderCell(SectionOutsourceDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;
        var key = col.Key;

        switch (key)
        {
            case "ProductionBatchNo":
                // 生产批号 → 弹「批次执行进度」（不跳批次详情页）
                ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo);
                break;
            case "WorkOrderNo":
                // 工单号 → 弹「工单进度树」（缺订单号时自动降级为纯文本）
                ProgressLinkHelper.RenderWorkOrder(builder, item.WorkOrderNo, item.SalesOrderNo);
                break;
            case "SalesOrderNo":
                // 订单号 → 弹「订单进度树」
                ProgressLinkHelper.RenderSalesOrder(builder, item.SalesOrderNo);
                break;
            case "ProcessName":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                break;
            case "ManufacturingSpec":
                // 制造规格为产出规格派生值（随截止区间变化）：编辑态只读显示派生预览
                var mfgSpecText = isEditing && cache != null ? cache.ManufacturingSpec : item.ManufacturingSpec;
                builder.AddContent(0, DisplayHelper.FormatSpecification(mfgSpecText ?? ""));
                break;
            case "SectionName":
                builder.AddContent(0, SectionDisplayHelper.GetSectionNameText(item.SectionName));
                break;
            case "EndSectionName":
                if (isEditing && cache != null)
                    RenderEditEndSectionField(builder, item, cache);
                else
                    // 单工段（截止=起始）不重复显示，留空
                    builder.AddContent(0, item.IsMultiSection
                        ? SectionDisplayHelper.GetSectionNameText(item.EndSectionName)
                        : "");
                break;
            case "EndProcessName":
                if (isEditing && cache != null)
                    RenderEditEndProcessGroupField(builder, item, cache);
                else
                    builder.AddContent(0, item.IsMultiSection
                        ? ProcessDisplayHelper.GetProcessNameText(item.EndProcessName)
                        : "");
                break;
            case "SequenceNumber":
                builder.AddContent(0, item.SequenceNumber);
                break;

            case "OutsourceVendor":
                if (isEditing && cache != null)
                {
                    RenderEditVendorField(builder, cache.OutsourceVendor ?? "", item.SectionName, v =>
                    {
                        cache.OutsourceVendor = v;
                        // 厂内由委外单位档案 IsWorkshop 派生（服务端同口径）：选中单位命中本工段档案时同步预览，
                        // 让「厂内」列与计价三字段的显隐实时跟随，避免填完保存才被清空
                        var profile = _activeVendors.FirstOrDefault(p =>
                            p.IsActive
                            && string.Equals(p.VendorName, v?.Trim(), StringComparison.OrdinalIgnoreCase)
                            && string.Equals(p.SectionName, item.SectionName, StringComparison.OrdinalIgnoreCase));
                        if (profile != null) cache.IsInternal = profile.IsWorkshop;
                        StateHasChanged();
                    });
                }
                else
                    builder.AddContent(0, item.OutsourceVendor);
                break;

            case "IsInternal":
                // 厂内由委外单位档案(本厂车间)派生，不可直接在行内编辑；编辑态跟随所选委外单位实时预览
                builder.AddContent(0, DisplayHelper.GetYesNoText(isEditing && cache != null ? cache.IsInternal : item.IsInternal));
                break;

            case "SendOutDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Value", cache.SendOutDateText);
                    builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.SendOutDateText = v));
                    builder.AddAttribute(5, "Class", "compact-input");
                    builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else
                    builder.AddContent(0, item.SendOutDate.ToString("yyyy-MM-dd"));
                break;

            case "OperatorName":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudAutocomplete<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "CoerceValue", true);
                    builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                    builder.AddAttribute(6, "Class", "compact-input");
                    builder.AddAttribute(7, "SearchFunc", (Func<string?, Task<IEnumerable<string>>>)SearchOperatorAsync);
                    builder.AddAttribute(8, "Value", cache.OperatorName);
                    builder.AddAttribute(9, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.OperatorName = v));
                    builder.CloseComponent();
                }
                else
                    builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.OperatorName));
                break;

            case "SendQuantity":
                if (isEditing && cache != null)
                    RenderEditIntField(builder, cache.SendQuantity, v => cache.SendQuantity = v);
                else
                    builder.AddContent(0, DisplayHelper.FormatNullableInt(item.SendQuantity));
                break;

            case "SendWeight":
                if (isEditing && cache != null)
                    RenderEditDecimalField(builder, cache.SendWeight, v => cache.SendWeight = v);
                else
                    builder.AddContent(0, $"{(int)(item.SendWeight ?? 0)}");
                break;

            case "PricingUnit":
                if (isEditing && cache != null && !cache.IsInternal)
                {
                    builder.OpenComponent<MudSelect<PricingUnit>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "ToStringFunc", (Func<PricingUnit, string>)(u => DisplayHelper.GetPriceUnitText(u))); // 选中值中文兜底
                    builder.AddAttribute(5, "Class", "compact-input");
                    builder.AddAttribute(6, "Value", cache.PricingUnit ?? PricingUnit.PerKg);
                    builder.AddAttribute(7, "ValueChanged", EventCallback.Factory.Create<PricingUnit>(this, v => cache.PricingUnit = v));
                    builder.AddAttribute(8, "ChildContent", (RenderFragment)(b =>
                    {
                        foreach (var opt in DisplayHelper.GetEnumOptions<PricingUnit>())
                        {
                            b.OpenComponent<MudSelectItem<PricingUnit>>(0);
                            b.AddAttribute(1, "Value", Enum.Parse<PricingUnit>(opt.Value));
                            b.AddAttribute(2, "Text", opt.Display);
                            b.AddAttribute(3, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, opt.Display))); // 展开选项中文
                            b.CloseComponent();
                        }
                    }));
                    builder.CloseComponent();
                }
                else
                    builder.AddContent(0, DisplayHelper.GetPriceUnitText(item.PricingUnit));
                break;

            case "UnitPrice":
                if (isEditing && cache != null)
                {
                    if (cache.IsInternal)
                        builder.AddContent(0, "");
                    else
                        RenderEditDecimalField(builder, cache.UnitPrice, v => cache.UnitPrice = v);
                }
                else
                    builder.AddContent(0, item.UnitPrice?.ToString("G29") ?? "");
                break;

            case "TotalAmount":
                if (isEditing && cache != null)
                {
                    if (cache.IsInternal)
                        builder.AddContent(0, "");
                    else
                        RenderEditDecimalField(builder, cache.TotalAmount, v => cache.TotalAmount = v);
                }
                else
                    builder.AddContent(0, item.TotalAmount?.ToString("G29") ?? "");
                break;

            case "Status":
                var statusColor = DisplayHelper.GetSectionOutsourceStatusColor(item.Status);
                var statusText = DisplayHelper.GetSectionOutsourceStatusText(item.Status);
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", statusColor);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, statusText)));
                builder.CloseComponent();
                break;

            case "TagNo":
                builder.AddContent(0, item.TagNo ?? "");
                break;
            case "StandardGrade":
                builder.AddContent(0, item.StandardGrade ?? "");
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade ?? "");
                break;

            case "OutsourceSpec":
                // 委外规格随发出物料确定，编辑时不可修改
                builder.AddContent(0, item.OutsourceSpec ?? "");
                break;

            case "ExpectedReturnDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Value", cache.ExpectedReturnDateText);
                    builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.ExpectedReturnDateText = v));
                    builder.AddAttribute(5, "Class", "compact-input");
                    builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.ExpectedReturnDate?.ToString("yyyy-MM-dd") ?? "");
                }
                break;

            case "IsUrgent":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudCheckBox<bool>>(0);
                    builder.AddAttribute(1, "Value", cache.IsUrgent);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<bool>(this, v => cache.IsUrgent = v));
                    builder.AddAttribute(3, "Dense", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.GetYesNoText(item.IsUrgent));
                }
                break;

            case "ProductStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetProductStatusColor(item.ProductStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetProductStatusText(item.ProductStatus))));
                builder.CloseComponent();
                break;

            case "TotalRecoveredQuantity":
                builder.AddContent(0, item.TotalRecoveredQuantity ?? 0);
                break;
            case "TotalRecoveredWeight":
                builder.AddContent(0, $"{(int)(item.TotalRecoveredWeight ?? 0)}");
                break;
            case "TotalUnprocessedQuantity":
                builder.AddContent(0, item.TotalUnprocessedQuantity ?? 0);
                break;
            case "TotalUnprocessedWeight":
                builder.AddContent(0, $"{(int)(item.TotalUnprocessedWeight ?? 0)}");
                break;

            case "ActualRecoveryDate":
                builder.AddContent(0, item.ActualRecoveryDate?.ToString("yyyy-MM-dd") ?? "");
                break;

            case "RecoveryRemark":
                builder.AddContent(0, item.RecoveryRemark ?? "");
                break;

            case "Remark":
                if (isEditing && cache != null)
                    RenderEditTextField(builder, cache.Remark ?? "", v => cache.Remark = v);
                else
                    builder.AddContent(0, item.Remark ?? "");
                break;

            case "DataSource":
                builder.AddContent(0, DisplayHelper.GetDataSourceText(item.DataSource));
                break;

            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;

            default:
                builder.AddContent(0, "");
                break;
        }
    };

    private void RenderEditTextField(RenderTreeBuilder builder, string value, Action<string> onChanged)
    {
        builder.OpenComponent<MudTextField<string>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Value", value);
        builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string>(this, onChanged));
        builder.AddAttribute(5, "Class", "compact-input");
        builder.CloseComponent();
    }

    /// <summary>
    /// 行内编辑委外单位：仅从委外单位档案下拉（启用中 + 按行工段过滤），禁手输造新；
    /// 历史档外单位名不在启用档案中时作为首项保留（不改动可保存，服务端仅当改名才强制命中档案）
    /// </summary>
    private void RenderEditVendorField(RenderTreeBuilder builder, string current, string sectionName, Action<string> onChanged)
    {
        builder.OpenComponent<MudAutocomplete<string>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Size", Size.Small);
        builder.AddAttribute(4, "Class", "compact-input");
        builder.AddAttribute(5, "Value", current);
        builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<string>(this, onChanged));
        builder.AddAttribute(7, "SearchFunc", (Func<string, Task<IEnumerable<string>>>)(search =>
        {
            var pool = _activeVendors
                .Where(p => p.IsActive
                    && string.Equals(p.SectionName, sectionName, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.VendorName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!string.IsNullOrWhiteSpace(current)
                && !pool.Contains(current.Trim(), StringComparer.OrdinalIgnoreCase))
                pool.Insert(0, current.Trim());
            IEnumerable<string> result = string.IsNullOrWhiteSpace(search)
                ? pool
                : pool.Where(n => n.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            return Task.FromResult(result);
        }));
        builder.AddAttribute(8, "ToStringFunc", (Func<string, string>)(n => n ?? ""));
        builder.AddAttribute(9, "MinCharacters", 1);
        builder.AddAttribute(10, "CoerceValue", false);
        builder.AddAttribute(11, "DebounceInterval", 200);
        builder.CloseComponent();
    }

    private void RenderEditIntField(RenderTreeBuilder builder, int? value, Action<int?> onChanged)
    {
        builder.OpenComponent<MudNumericField<int?>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Value", value);
        builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<int?>(this, onChanged));
        builder.AddAttribute(5, "Class", "compact-input");
        builder.AddAttribute(6, "HideSpinButtons", true);
        builder.CloseComponent();
    }

    private void RenderEditDecimalField(RenderTreeBuilder builder, decimal? value, Action<decimal?> onChanged)
    {
        builder.OpenComponent<MudNumericField<decimal?>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Value", value);
        builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, onChanged));
        builder.AddAttribute(5, "Class", "compact-input");
        builder.AddAttribute(6, "HideSpinButtons", true);
        builder.AddAttribute(7, "Format", "G29");
        builder.CloseComponent();
    }

    // ========== 行内编辑：截止区间（多工段）辅助 ==========
    // MES.Blazor 仅引用 MES.Core / MES.Shared，无法复用 MES.Services 的 ProcessGroupExtensions，
    // 故按与新建页同一口径（生产模式行序 + 各工段步骤号）处理区间候选与制造规格派生。

    private async Task EnsureBatchProcessGroupsAsync(int batchId)
    {
        if (_batchProcessGroups.ContainsKey(batchId)) return;
        var resp = await BatchService.GetByIdAsync(batchId);
        _batchProcessGroups[batchId] = resp.Success && resp.Data != null
            ? (resp.Data.ProcessGroups ?? new List<ProcessGroupDto>())
            : new List<ProcessGroupDto>();
    }

    private List<ProcessGroupDto> GetRowProcessGroups(SectionOutsourceDto item)
        => _batchProcessGroups.TryGetValue(item.ProductionBatchId, out var pgs) ? pgs : new List<ProcessGroupDto>();

    private static ProcessGroupDto? FindProcessGroup(List<ProcessGroupDto> pgs, int? id)
        => id.HasValue ? pgs.FirstOrDefault(p => p.Id == id.Value) : null;

    /// <summary>取生产模式某工段的步骤号（入参先归一为稳定 Key）</summary>
    private static int? GetSectionSeq(ProcessGroupDto? pg, string? sectionName)
    {
        if (pg == null) return null;
        var key = SectionKeys.ToKey(sectionName);
        if (key == null) return null;
        return key switch
        {
            SectionKeys.ColdRolling => pg.ColdRolling,
            SectionKeys.OilPipeCut => pg.OilPipeCut,
            SectionKeys.Degrease => pg.Degrease,
            SectionKeys.EmulsionWash => pg.EmulsionWash,
            SectionKeys.UltrasonicWash => pg.UltrasonicWash,
            SectionKeys.ClothPolish => pg.ClothPolish,
            SectionKeys.BrightAnnealing => pg.BrightAnnealing,
            SectionKeys.Solution => pg.Solution,
            SectionKeys.Straighten => pg.Straighten,
            SectionKeys.CutToLength => pg.CutToLength,
            SectionKeys.ThicknessMeasure => pg.ThicknessMeasure,
            SectionKeys.Pickle => pg.Pickle,
            SectionKeys.OuterPolish => pg.OuterPolish,
            SectionKeys.InnerPolish => pg.InnerPolish,
            SectionKeys.InnerGrinding => pg.InnerGrinding,
            SectionKeys.OuterSpotGrinding => pg.OuterSpotGrinding,
            SectionKeys.SandBlasting => pg.SandBlasting,
            SectionKeys.ShotBlasting => pg.ShotBlasting,
            SectionKeys.Inspection => pg.Inspection,
            SectionKeys.WeldingHead => pg.WeldingHead,
            SectionKeys.Welding => pg.Welding,
            SectionKeys.Lubrication => pg.Lubrication,
            SectionKeys.Packing => pg.Packing,
            SectionKeys.Warehouse => pg.Warehouse,
            SectionKeys.Extra1 => pg.Extra1,
            SectionKeys.Extra2 => pg.Extra2,
            SectionKeys.ColdDraw => pg.ColdDraw,
            SectionKeys.EndCutting => pg.EndCutting,
            SectionKeys.InspectionSpare1 => pg.InspectionSpare1,
            SectionKeys.InspectionSpare2 => pg.InspectionSpare2,
            SectionKeys.Chamfering => pg.Chamfering,
            SectionKeys.OtherDeformation => pg.OtherDeformation,
            SectionKeys.PMIInspection => pg.PMIInspection,
            SectionKeys.Endoscopy => pg.Endoscopy,
            SectionKeys.HydrostaticPressure => pg.HydrostaticPressure,
            SectionKeys.UnderwaterPneumatic => pg.UnderwaterPneumatic,
            SectionKeys.EddyCurrent => pg.EddyCurrent,
            SectionKeys.Ultrasonic => pg.Ultrasonic,
            SectionKeys.PortColoring => pg.PortColoring,
            _ => null
        };
    }

    /// <summary>生产模式内非空工段（按步骤号升序）</summary>
    private static List<(string Key, int Seq)> GetPgSections(ProcessGroupDto? pg)
    {
        var list = new List<(string Key, int Seq)>();
        if (pg == null) return list;
        foreach (var key in SectionDefs.PropertyNames)
        {
            var seq = GetSectionSeq(pg, key);
            if (seq.HasValue) list.Add((key, seq.Value));
        }
        return list.OrderBy(x => x.Seq).ToList();
    }

    /// <summary>截止生产模式候选（批内、按生产模式行序，自起始生产模式起）</summary>
    private List<ProcessGroupDto> GetEndProcessGroupOptions(SectionOutsourceDto item)
    {
        var pgs = GetRowProcessGroups(item).OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id).ToList();
        var startIdx = pgs.FindIndex(p => p.Id == item.ProcessGroupId);
        return startIdx < 0 ? pgs : pgs.Skip(startIdx).ToList();
    }

    /// <summary>截止工段候选（所选截止生产模式内的非空工段，按步骤号升序）</summary>
    private List<(string Key, string Text)> GetEndSectionOptions(SectionOutsourceDto item, EditCache cache)
        => GetPgSections(FindProcessGroup(GetRowProcessGroups(item), cache.EndProcessGroupId))
            .Select(s => (s.Key, SectionDisplayHelper.GetSectionNameText(s.Key)))
            .ToList();

    private static string GetProcessGroupDisplayText(ProcessGroupDto pg)
        => $"{ProcessDisplayHelper.GetProcessNameText(pg.ProcessName)}（{DisplayHelper.FormatSpecification(pg.ManufacturingSpec ?? "")}）";

    /// <summary>当前区间是否多工段（截止 ≠ 起始）</summary>
    private static bool IsEditMultiSection(SectionOutsourceDto item, EditCache cache)
        => cache.EndProcessGroupId != item.ProcessGroupId
           || !string.Equals(SectionKeys.ToKey(item.SectionName), SectionKeys.ToKey(cache.EndSectionName), StringComparison.OrdinalIgnoreCase);

    /// <summary>制造规格派生预览：多工段取截止生产模式规格，单工段取起始生产模式规格（与新建页/服务端同口径）</summary>
    private void SyncEditManufacturingSpec(SectionOutsourceDto item, EditCache cache)
    {
        var pgs = GetRowProcessGroups(item);
        var specPgId = IsEditMultiSection(item, cache) ? cache.EndProcessGroupId : item.ProcessGroupId;
        cache.ManufacturingSpec = FindProcessGroup(pgs, specPgId)?.ManufacturingSpec;
    }

    /// <summary>
    /// 截止生产模式变更：截止工段仍在该模式内则保留；否则改选生产模式 → 取该模式末工段（区间到该模式末），
    /// 选回起始生产模式 → 回到起始工段（即单工段）。随后重算制造规格预览。
    /// </summary>
    private void OnEditEndProcessGroupChanged(SectionOutsourceDto item, EditCache cache, int? pgId)
    {
        cache.EndProcessGroupId = pgId;
        var sections = GetPgSections(FindProcessGroup(GetRowProcessGroups(item), pgId));
        var endKeyStillValid = sections.Any(s => string.Equals(s.Key, SectionKeys.ToKey(cache.EndSectionName), StringComparison.OrdinalIgnoreCase));
        if (!endKeyStillValid)
        {
            if (pgId == item.ProcessGroupId)
                cache.EndSectionName = item.SectionName;
            else
                cache.EndSectionName = sections.Count > 0 ? sections[^1].Key : null;
        }
        SyncEditManufacturingSpec(item, cache);
        StateHasChanged();
    }

    /// <summary>截止工段变更：重算制造规格预览</summary>
    private void OnEditEndSectionChanged(SectionOutsourceDto item, EditCache cache, string? sectionKey)
    {
        cache.EndSectionName = sectionKey;
        SyncEditManufacturingSpec(item, cache);
        StateHasChanged();
    }

    private void RenderEditEndProcessGroupField(RenderTreeBuilder builder, SectionOutsourceDto item, EditCache cache)
    {
        var options = GetEndProcessGroupOptions(item);
        builder.OpenComponent<MudSelect<int?>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Size", Size.Small);
        builder.AddAttribute(4, "Class", "compact-input");
        builder.AddAttribute(5, "Value", cache.EndProcessGroupId);
        builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => OnEditEndProcessGroupChanged(item, cache, v)));
        builder.AddAttribute(7, "ToStringFunc", (Func<int?, string>)(id =>
        {
            var pg = FindProcessGroup(GetRowProcessGroups(item), id);
            return pg == null ? "" : ProcessDisplayHelper.GetProcessNameText(pg.ProcessName);
        }));
        builder.AddAttribute(8, "ChildContent", (RenderFragment)(b =>
        {
            foreach (var pg in options)
            {
                b.OpenComponent<MudSelectItem<int?>>(0);
                b.AddAttribute(1, "Value", (int?)pg.Id);
                b.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, GetProcessGroupDisplayText(pg))));
                b.CloseComponent();
            }
        }));
        builder.CloseComponent();
    }

    private void RenderEditEndSectionField(RenderTreeBuilder builder, SectionOutsourceDto item, EditCache cache)
    {
        var options = GetEndSectionOptions(item, cache);
        builder.OpenComponent<MudSelect<string>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Size", Size.Small);
        builder.AddAttribute(4, "Class", "compact-input");
        builder.AddAttribute(5, "Value", cache.EndSectionName ?? "");
        builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<string>(this, v => OnEditEndSectionChanged(item, cache, v)));
        builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(key => SectionDisplayHelper.GetSectionNameText(key)));
        builder.AddAttribute(8, "ChildContent", (RenderFragment)(b =>
        {
            foreach (var opt in options)
            {
                b.OpenComponent<MudSelectItem<string>>(0);
                b.AddAttribute(1, "Value", opt.Key);
                b.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, opt.Text)));
                b.CloseComponent();
            }
        }));
        builder.CloseComponent();
    }

    private async Task StartEdit(SectionOutsourceDto item)
    {
        await EnsureBatchProcessGroupsAsync(item.ProductionBatchId);
        _editingIds.Add(item.Id);
        var cache = new EditCache
        {
            SendQuantity = item.SendQuantity,
            SendWeight = item.SendWeight,
            SendOutDateText = item.SendOutDate.ToString("yyyy-MM-dd"),
            OutsourceVendor = item.OutsourceVendor,
            ExpectedReturnDateText = item.ExpectedReturnDate?.ToString("yyyy-MM-dd"),
            IsUrgent = item.IsUrgent,
            IsInternal = item.IsInternal,
            EndProcessGroupId = item.EndProcessGroupId,
            EndSectionName = item.EndSectionName,
            PricingUnit = item.PricingUnit,
            UnitPrice = item.UnitPrice,
            TotalAmount = item.TotalAmount,
            OperatorName = item.OperatorName,
            Remark = item.Remark
        };
        SyncEditManufacturingSpec(item, cache);
        _editCache[item.Id] = cache;
        StateHasChanged();
    }

    private void CancelEdit(SectionOutsourceDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    private async Task SaveEdit(SectionOutsourceDto item)
    {
        _isSaving = true;
        try
        {
            var cache = _editCache.GetValueOrDefault(item.Id);
            if (cache == null) return;

            var request = new UpdateSectionOutsourceRequest
            {
                SendQuantity = cache.SendQuantity,
                SendWeight = cache.SendWeight,
                SendOutDate = DateTime.TryParse(cache.SendOutDateText, out var sod) ? sod : null,
                EndProcessGroupId = cache.EndProcessGroupId,
                EndSectionName = cache.EndSectionName,
                OutsourceVendor = cache.OutsourceVendor,
                ExpectedReturnDate = DateTime.TryParse(cache.ExpectedReturnDateText, out var erd) ? erd : null,
                IsUrgent = cache.IsUrgent,
                PricingUnit = cache.PricingUnit,
                UnitPrice = cache.UnitPrice,
                TotalAmount = cache.TotalAmount,
                OperatorName = cache.OperatorName,
                Remark = cache.Remark
            };

            var result = await SectionOutsourceService.UpdateAsync(item.Id, request);
            if (result.Success)
            {
                Snackbar.Add("更新成功", Severity.Success);
                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message, Severity.Error);
            }
        }
        finally
        {
            _isSaving = false;
        }
    }

    // ========== 删除 ==========

    private async Task DeleteItem(SectionOutsourceDto item)
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("确认删除", new DialogParameters
        {
            ["ContentText"] = $"确定要删除 \"{item.OutsourceVendor} - {ProcessDisplayHelper.GetProcessNameText(item.ProcessName)}/{SectionDisplayHelper.GetSectionNameText(item.SectionName)}\" 的委外记录吗？",
            ["ConfirmText"] = "删除"
        });

        var result = await dialog.Result;
        if (result.Canceled) return;

        var response = await SectionOutsourceService.DeleteAsync(item.Id);
        if (response.Success)
        {
            Snackbar.Add("删除成功", Severity.Success);
            if (table != null) await table.ReloadServerData();
            await LoadFilterContextsAsync();
        }
        else
        {
            Snackbar.Add(response.Message, Severity.Error);
        }
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的记录", Severity.Warning);
            return;
        }

        var columns = _visibleColumns
            .Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label })
            .ToList();

        var request = new SectionOutsourcePrintBatchRequest { Ids = selectedIds.ToArray(), Columns = columns };
        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.SectionOutsource}/print-selected-file";
        var json = JsonSerializer.Serialize(request);
        Snackbar.Add("正在生成PDF...", Severity.Info);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
    }

    // ========== 实时委外在产 / 月度委外数据 折叠卡片 ==========

    private bool _showPendingCard;
    private bool _isLoadingPending;
    private List<SectionOutsourcePendingRowDto> _pendingRows = new();
    private bool _showMonthlyCard;
    private bool _isLoadingMonthly;
    private List<SectionOutsourceMonthlyRowDto> _monthlyRows = new();
    private List<string> _monthlyLabels = new();
    private Dictionary<string, int> _vendorRowspans = new(StringComparer.OrdinalIgnoreCase);

    private void NavigateToCreate() => Navigation.NavigateTo("/section-outsources/create");

    private void NavigateToBatchRecovery()
    {
        // 厂内（虚拟发外）记录同样允许登记回收（与扫码端一致；有回收未达阈值转「部分回收」）
        var pendingIds = selectedIds.Where(id => _pageItems.Any(i => i.Id == id)).ToList();
        if (!pendingIds.Any())
        {
            Snackbar.Add("请先选择需要登记回收的委外记录", Severity.Warning);
            return;
        }
        var ids = string.Join(",", pendingIds);
        Navigation.NavigateTo($"/section-outsources/create-recovery?ids={ids}");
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
        int totalWidth = 0;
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

        // 操作列占位，对齐表格最右侧的操作按钮列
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
            1 => "col-g1",
            2 => "col-g2",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1-cell",
            2 => "col-g2-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    /// <summary>单元格对齐：数值类字段数据格居中，文本类字段靠左（表头保持原样）。</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "SequenceNumber" or "SendQuantity" or "SendWeight" or
        "TotalRecoveredQuantity" or "TotalRecoveredWeight" or
        "TotalUnprocessedQuantity" or "TotalUnprocessedWeight" => "text-center",
        _ => ""
    };

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        if (!string.IsNullOrEmpty(_recoveryDateFrom)) extras["recoveryDateFrom"] = _recoveryDateFrom;
        if (!string.IsNullOrEmpty(_recoveryDateTo)) extras["recoveryDateTo"] = _recoveryDateTo;
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync("sectionoutsources", state);
    }

    // ========== 实时委外在产折叠卡片（懒加载，仿批次计划页） ==========

    /// <summary>切换「实时委外在产」折叠卡片（首次展开时懒加载）</summary>
    private async Task TogglePendingCard()
    {
        _showPendingCard = !_showPendingCard;
        if (_showPendingCard && _pendingRows.Count == 0)
            await LoadPendingAsync();
    }

    private async Task LoadPendingAsync()
    {
        _isLoadingPending = true;
        StateHasChanged();
        try
        {
            // 扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序，厂内车间由后端单独成行，末行「合计」
            var data = (await SectionOutsourceService.GetPendingSummaryAsync()).Data ?? new SectionOutsourcePendingDto();
            _pendingRows = data.Rows;
        }
        catch (Exception ex)
        {
            Snackbar.Add($"实时委外在产加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingPending = false;
            StateHasChanged();
        }
    }

    /// <summary>打印「实时委外在产」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintPendingTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#section-outsources-pending-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "实时委外在产");
            else
                Snackbar.Add("未找到可打印的实时委外在产表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 月度委外数据折叠卡片（懒加载，仿生产记录月度表） ==========

    /// <summary>切换「月度委外数据」折叠卡片（首次展开时懒加载）</summary>
    private async Task ToggleMonthlyCard()
    {
        _showMonthlyCard = !_showMonthlyCard;
        if (_showMonthlyCard && _monthlyRows.Count == 0)
            await LoadMonthlyAsync();
    }

    private async Task LoadMonthlyAsync()
    {
        _isLoadingMonthly = true;
        StateHasChanged();
        try
        {
            _monthlyLabels = Enumerable.Range(1, 12)
                .Select(m => new DateTime(DateTime.Today.Year, m, 1).ToString("yyyy-MM"))
                .ToList();
            var result = await SectionOutsourceService.GetMonthlyOutsourceAsync();
            _monthlyRows = result.Success && result.Data != null
                ? result.Data
                : new List<SectionOutsourceMonthlyRowDto>();
            BuildVendorRowspans();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"月度委外数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingMonthly = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// 预计算同委外单位连续行数（后端已按单位总重量降序分组、组内工段规范序排序，同单位必相邻），
    /// 供「委外单位」列合并单元格 rowspan。
    /// </summary>
    private void BuildVendorRowspans()
    {
        _vendorRowspans.Clear();
        for (var i = 0; i < _monthlyRows.Count; i++)
        {
            var vendor = _monthlyRows[i].OutsourceVendor;
            var count = 1;
            while (i + count < _monthlyRows.Count
                   && string.Equals(_monthlyRows[i + count].OutsourceVendor, vendor, StringComparison.OrdinalIgnoreCase))
                count++;
            _vendorRowspans[vendor] = count;
            i += count - 1;
        }
    }

    /// <summary>
    /// 月度委外单元格「发/回/退」三合一格式化（kg /1000 显示 t，保留 1 位，0 值留空）：
    /// 发>0 显示「发X」、回>0 追加「/回Y」、退>0 追加「[退Z]」；全 0 留空。
    /// </summary>
    private static string FormatSendRecoverText(decimal send, decimal recover, decimal unprocessed)
    {
        if (send <= 0 && recover <= 0 && unprocessed <= 0) return string.Empty;
        var parts = new List<string>();
        if (send > 0) parts.Add("发" + (send / 1000m).ToString("F1"));
        if (recover > 0) parts.Add("回" + (recover / 1000m).ToString("F1"));
        if (unprocessed > 0) parts.Add("[退" + (unprocessed / 1000m).ToString("F1") + "]");
        return string.Join("/", parts);
    }

    /// <summary>
    /// 「现在产」列格式化（kg /1000 显示 t，保留 1 位，0 值留空）：
    /// 取该行当前未回收（发出未全部回收）的发出重量（NowInProduction），0 值留空。
    /// </summary>
    private static string FormatNowInProduction(decimal weight)
        => weight > 0 ? (weight / 1000m).ToString("F1") : string.Empty;

    /// <summary>打印「月度委外数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintMonthlyTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#section-outsources-monthly-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "月度委外数据");
            else
                Snackbar.Add("未找到可打印的月度委外数据表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }
}
