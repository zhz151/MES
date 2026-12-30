using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Shared.Constants;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Shared;
using System.Text.Json;

namespace MES.Blazor.Pages.Materials;

public partial class SubcontractOrders : IAsyncDisposable
{
    private MudTable<SubcontractOrderDto>? table;
    private List<SubcontractOrderDto> _pageItems = new();
    private int _totalCount;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private HashSet<int> selectedIds = new();
    private bool _isArrowNavSetup;
    private bool _isAdmin;

    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedIds.Contains(i.Id));
        set
        {
            if (value)
            {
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
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;

    // 日期范围搜索
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    // B33: 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "OutQuantity", "OutWeight", "ActualOutboundWeight", "Unprocessed", "Returned", "ReturnQuantity", "TotalAmount",
    };

    private string sortColumn = "OrderDate";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    private List<ProcurementStatusDto> procurementItems = new();
    private bool showProcurementStatus = false;
    private List<OrderMismatchInfo> mismatchItems = new();

    // ========== 衔接异常通知关闭状态（localStorage + 内容指纹：异常内容变化后自动重新提示） ==========
    private const string MismatchDismissedStorageKey = "subcontract_orders_mismatch_dismissed";
    private bool _mismatchDismissed;

    // ========== 状态面板定时轮询 ==========
    private CancellationTokenSource? _pollingCts;

    private static List<EnumOption> GetMaterialCategoryOptions() => DisplayHelper.GetEnumFilterOptions<MaterialForm>();

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "OrderNo",             Label = "委外单号",     SortKey = "OrderNo",             FilterType = "string",   Width = "60" },
        new() { Key = "OrderDate",           Label = "下单日期",     SortKey = "OrderDate",           FilterType = "date",     Width = "60" },
        new() { Key = "ProcessType",         Label = "加工类型",     SortKey = "ProcessType",         Width = "60" },
        new() { Key = "OutMaterialCategory", Label = "物料分类",     SortKey = "OutMaterialCategory", FilterType = "enum",   Width = "60", EnumOptions = GetMaterialCategoryOptions() },
        new() { Key = "StandardGrade",       Label = "标准牌号",     SortKey = "StandardGrade",       FilterType = "string",   Width = "60" },
        new() { Key = "OutPlantGrade",       Label = "工厂牌号",     SortKey = "OutPlantGrade",       FilterType = "string",   Width = "60" },
        new() { Key = "OutSpecification",    Label = "圆钢规格",     SortKey = "OutSpecification",    FilterType = "string",   Width = "60" },
        new() { Key = "OutQuantity",         Label = "计划发出支数", SortKey = "OutQuantity",                                  Width = "60"  },
        new() { Key = "OutWeight",           Label = "计划发出重量", SortKey = "OutWeight",                                    Width = "60"  },
        new() { Key = "ReturnDeadline",      Label = "收回期限",     SortKey = "ReturnDeadline",      FilterType = "date",     Width = "60" },
        new() { Key = "RequiredRecoveryRate",Label = "要求回收率(%)", SortKey = "requiredrecoveryrate",                         Width = "60" },
        new() { Key = "SupplierName",        Label = "供应商",       SortKey = "SupplierName",        FilterType = "string",   Width = "60" },
        new() { Key = "Status",              Label = "状态",         SortKey = "Status",              FilterType = "enum",     Width = "60",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<SubcontractOrderStatus>() },
        new() { Key = "ActualOutboundWeight",Label = "实发量",                                                                 Width = "60"  },
        new() { Key = "Unprocessed",         Label = "圆棒未加工",                                                             Width = "60" },
        new() { Key = "Returned",            Label = "荒管已回收",                                                             Width = "60" },
        new() { Key = "ReturnQuantity",      Label = "荒管已退货",                                                             Width = "60" },
        new() { Key = "TotalAmount",         Label = "估算金额(元)",                                                           Width = "60" },
        new() { Key = "CreatedBy",           Label = "创建人",     SortKey = "createdby",   FilterType = "string", Width = "60", Visible = false },
        new() { Key = "CreatedTime",         Label = "创建时间",   SortKey = "createdtime",  FilterType = "date",   Width = "60", Visible = false },
        new() { Key = "UpdatedBy",           Label = "更新人",     SortKey = "updatedby",   FilterType = "string", Width = "60", Visible = false },
    };

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("subcontract_orders_v2", null, _allColumns);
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

    // ========== 分页汇总 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(SubcontractOrderDto)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .ToDictionary(p => p.Name, p => p);

        foreach (var col in _visibleColumns.Where(c => _summableColumnKeys.Contains(c.Key)))
        {
            // 特殊处理: "Unprocessed" 列对应 圆棒未加工（镜像单元格「x支/y kg」形）
            if (col.Key == "Unprocessed")
            {
                var qtySum = _pageItems.Sum(item => item.UnprocessedQuantity);
                var wgtSum = _pageItems.Sum(item => (int)item.UnprocessedWeight);
                _pageSums[col.Key] = $"{qtySum}支/{wgtSum}kg";
                continue;
            }

            // 特殊处理: "Returned" 列对应 Machined（荒管已回收）
            if (col.Key == "Returned")
            {
                var qtySum = _pageItems.Sum(item => item.MachinedQuantity);
                // 单元格重量按 (int) 截断显示，页脚须逐行截断后累加
                var wgtSum = _pageItems.Sum(item => (int)item.MachinedWeight);
                _pageSums[col.Key] = $"{qtySum}支/{wgtSum}kg";
                continue;
            }

            // 特殊处理: "ReturnQuantity" 列汇总支数+重量
            if (col.Key == "ReturnQuantity")
            {
                var qtySum = _pageItems.Sum(item => item.ReturnQuantity);
                var wgtSum = _pageItems.Sum(item => (int)item.ReturnWeight);
                _pageSums[col.Key] = qtySum == 0 && wgtSum == 0 ? "-" : $"{qtySum}支/{wgtSum}kg";
                continue;
            }

            // 特殊处理: "ActualOutboundWeight" 列汇总支数+重量（未实发行的单元格为 "-"，不计入）
            if (col.Key == "ActualOutboundWeight")
            {
                var qtySum = _pageItems.Sum(item => item.ActualOutboundQuantity ?? 0);
                var wgtSum = _pageItems.Sum(item => item.ActualOutboundQuantity.HasValue
                    ? (int)(item.ActualOutboundWeight ?? 0m)
                    : 0);
                _pageSums[col.Key] = $"{qtySum}支/{wgtSum}kg";
                continue;
            }

            if (!props.TryGetValue(col.Key, out var prop)) continue;

            var type = prop.PropertyType;
            try
            {
                if (type == typeof(int))
                {
                    var sum = _pageItems.Sum(item => (int)(prop.GetValue(item) ?? 0));
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal))
                {
                    // 发出重量按 (int) 显示，页脚须逐行截断后累加
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal?))
                {
                    // 估算金额按 G29 全精度显示（按实发重量折算后的页内合计）
                    _pageSums[col.Key] = col.Key == "TotalAmount"
                        ? _pageItems.Sum(item => item.EstimatedAmount ?? 0m).ToString("G29")
                        : PageSumHelper.SumTruncatedInt(_pageItems, prop);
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

    private async Task<TableData<SubcontractOrderDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "OrderDate";
            var filtersJson = SerializeFilters();

            // 恢复持久化的页码（MudTable 初始化时始终传 page=0）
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
            if (filtersJson != null)
            {
                query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson);
            }

            DateTime? dateFrom = DateTime.TryParse(_dateFrom, out var dFrom) ? dFrom : null;
            DateTime? dateTo = DateTime.TryParse(_dateTo, out var dTo) ? dTo : null;

            var result = await SubcontractService.GetPagedAsync(query, status: null, dateFrom: dateFrom, dateTo: dateTo);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<SubcontractOrderDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
                ComputePageSums();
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

        return new TableData<SubcontractOrderDto>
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
            descriptors.Add(new FilterDescriptor
            {
                Field = kvp.Key,
                Operator = "in",
                Values = kvp.Value.ToList()
            });
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await SubcontractService.GetFilterContextsAsync();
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
                Display = v,
                Count = 0
            }).ToList();
        }

        // Status 列显示中文
        if (_filterContextOptions.TryGetValue("Status", out var statusOptions))
        {
            foreach (var opt in statusOptions)
            {
                opt.Display = GetStatusText(Enum.TryParse<SubcontractOrderStatus>(opt.Value, out var s) ? s : SubcontractOrderStatus.Sent);
            }
        }

        // OutMaterialCategory 列显示中文
        if (_filterContextOptions.TryGetValue("OutMaterialCategory", out var categoryOptions))
        {
            foreach (var opt in categoryOptions)
            {
                opt.Display = DisplayHelper.GetMaterialFormText(opt.Value);
            }
        }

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

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }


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


    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(SubcontractOrderDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "OrderNo":
                builder.AddContent(0, item.OrderNo);
                break;
            case "OrderDate":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", Color.Info);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.OrderDate.ToString("yyyy-MM-dd"))));
                builder.CloseComponent();
                break;
            case "ProcessType":
                builder.AddContent(0, "穿孔");
                break;
            case "OutMaterialCategory":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.OutMaterialCategory));
                break;
            case "StandardGrade":
                builder.AddContent(0, item.StandardGrade ?? "");
                break;
            case "OutPlantGrade":
                builder.AddContent(0, item.OutPlantGrade);
                break;
            case "OutSpecification":
                builder.AddContent(0, item.OutSpecification);
                break;
            case "OutQuantity":
                builder.AddContent(0, item.OutQuantity.ToString());
                break;
            case "OutWeight":
                builder.AddContent(0, ((int)item.OutWeight).ToString());
                break;
            case "ReturnDeadline":
                builder.AddContent(0, item.ReturnDeadline?.ToString("yyyy-MM-dd"));
                break;
            case "RequiredRecoveryRate":
                builder.AddContent(0, item.RequiredRecoveryRate.ToString("0.0") + "%");
                break;
            case "SupplierName":
                builder.AddContent(0, item.SupplierName);
                break;
            case "Status":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetStatusColor(item.Status));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, GetStatusText(item.Status))));
                builder.CloseComponent();
                break;
            case "ActualOutboundWeight":
                builder.AddContent(0, item.ActualOutboundQuantity.HasValue
                    ? $"{item.ActualOutboundQuantity.Value}支/{((int)(item.ActualOutboundWeight ?? 0)).ToString()}kg"
                    : "-");
                break;
            case "Unprocessed":
                builder.AddContent(0, $"{item.UnprocessedQuantity}支/{((int)item.UnprocessedWeight).ToString()}kg");
                break;
            case "Returned":
                builder.AddContent(0, $"{item.MachinedQuantity}支/{((int)item.MachinedWeight).ToString()}kg");
                break;
            case "ReturnQuantity":
                builder.AddContent(0, $"{item.ReturnQuantity}支/{((int)item.ReturnWeight).ToString()}kg");
                break;
            case "TotalAmount":
                builder.AddContent(0, item.EstimatedAmount?.ToString("G29") ?? "-");
                break;
            case "CreatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.CreatedBy) ? "-" : item.CreatedBy);
                break;
            case "CreatedTime":
                builder.AddContent(0, item.CreatedTime == default ? "-" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "UpdatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.UpdatedBy) ? "-" : item.UpdatedBy);
                break;
        }
    };

    /// <summary>当前可见列 → 打印列定义（Key/Label 对应当前列显隐与顺序）</summary>
    private List<PrintColumnDef> GetPrintColumnDefs() =>
        _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    /// <summary>按列取表格显示文本（复用 RenderCell 各分支口径，保证打印列表与页面单元格一致）</summary>
    private string? GetCellDisplayText(SubcontractOrderDto item, string key) => key switch
    {
        "OrderNo" => item.OrderNo,
        "OrderDate" => item.OrderDate.ToString("yyyy-MM-dd"),
        "ProcessType" => "穿孔",
        "OutMaterialCategory" => DisplayHelper.GetMaterialFormText(item.OutMaterialCategory),
        "StandardGrade" => item.StandardGrade ?? "",
        "OutPlantGrade" => item.OutPlantGrade,
        "OutSpecification" => item.OutSpecification,
        "OutQuantity" => item.OutQuantity.ToString(),
        "OutWeight" => ((int)item.OutWeight).ToString(),
        "ReturnDeadline" => item.ReturnDeadline?.ToString("yyyy-MM-dd"),
        "RequiredRecoveryRate" => item.RequiredRecoveryRate.ToString("0.0") + "%",
        "SupplierName" => item.SupplierName,
        "Status" => GetStatusText(item.Status),
        "ActualOutboundWeight" => item.ActualOutboundQuantity.HasValue
            ? $"{item.ActualOutboundQuantity.Value}支/{((int)(item.ActualOutboundWeight ?? 0)).ToString()}kg"
            : "-",
        "Unprocessed" => $"{item.UnprocessedQuantity}支/{((int)item.UnprocessedWeight).ToString()}kg",
        "Returned" => $"{item.MachinedQuantity}支/{((int)item.MachinedWeight).ToString()}kg",
        "ReturnQuantity" => $"{item.ReturnQuantity}支/{((int)item.ReturnWeight).ToString()}kg",
        "TotalAmount" => item.EstimatedAmount?.ToString("G29") ?? "-",
        "CreatedBy" => string.IsNullOrEmpty(item.CreatedBy) ? "-" : item.CreatedBy,
        "CreatedTime" => item.CreatedTime == default ? "-" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        "UpdatedBy" => string.IsNullOrEmpty(item.UpdatedBy) ? "-" : item.UpdatedBy,
        _ => null
    };

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        var authState = await AuthProvider.GetAuthenticationStateAsync();
        var user = authState.User;
        _isAdmin = user.Claims.Any(c => c.Type == "role" && c.Value == "Admin")
                || user.IsInRole(Roles.Admin);

        await LoadProcurementStatus();
        await LoadOrderMismatches();

        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("subcontract_orders_v2", null);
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

        // 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("subcontractorders");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "OrderDate";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);
            if (savedState.Extras?.ContainsKey("dateFrom") == true)
                _dateFrom = savedState.Extras["dateFrom"];
            if (savedState.Extras?.ContainsKey("dateTo") == true)
                _dateTo = savedState.Extras["dateTo"];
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

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();

        // 启动状态面板定时轮询（后台运行，不阻塞初始化）
        _ = StartPollingAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#subcontract-orders-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 采购状态 ==========

    private async Task LoadProcurementStatus()
    {
        try
        {
            var result = await SubcontractService.GetProcurementStatusAsync();
            if (result.Success && result.Data != null)
                procurementItems = result.Data;
            else if (!result.Success)
                Snackbar.Add($"加载圆棒穿孔计划执行状态失败: {result.Message}", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载圆棒穿孔计划执行状态异常: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void ToggleProcurementStatus() => showProcurementStatus = !showProcurementStatus;

    private async Task LoadOrderMismatches()
    {
        try
        {
            var result = await SubcontractService.GetMismatchedOrdersAsync();
            if (result.Success && result.Data != null)
            {
                mismatchItems = result.Data;
            }
            else
                mismatchItems.Clear();
        }
        catch
        {
            mismatchItems.Clear();
        }
        await ApplyMismatchDismissStateAsync();
    }

    /// <summary>
    /// 按 localStorage 记录的「已关闭指纹」决定当前通知是否隐藏：
    /// 当前异常指纹与已关闭指纹相同 → 隐藏；不同（新增/变更/清空后又出现）→ 重新提示。
    /// </summary>
    private async Task ApplyMismatchDismissStateAsync()
    {
        try
        {
            var current = BuildMismatchFingerprint();
            var dismissed = await LocalStorage.GetItemAsync<string>(MismatchDismissedStorageKey);
            _mismatchDismissed = mismatchItems.Count > 0
                && string.Equals(dismissed, current, StringComparison.Ordinal);
        }
        catch
        {
            _mismatchDismissed = false;
        }
    }

    /// <summary>点 × 关闭当前衔接异常通知：记住本次异常内容指纹。</summary>
    private async Task DismissMismatch()
    {
        _mismatchDismissed = true;
        try
        {
            await LocalStorage.SetItemAsync(MismatchDismissedStorageKey, BuildMismatchFingerprint());
        }
        catch
        {
            // localStorage 不可用（隐私模式等）时仅本次隐藏，不做持久化
        }
    }

    /// <summary>当前衔接异常的稳定指纹（单号 + 逐条问题文案，排序后拼接）。</summary>
    private string BuildMismatchFingerprint()
    {
        if (mismatchItems.Count == 0)
            return string.Empty;

        var lines = new List<string>();
        foreach (var item in mismatchItems)
        {
            if (item.Issues.Count > 0)
            {
                foreach (var issue in item.Issues)
                    lines.Add($"{item.OrderNo}|{issue}");
            }
            else
            {
                lines.Add($"{item.OrderNo}|{string.Join("；", item.MismatchedWorkOrderNos)}");
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return string.Join("\n", lines);
    }

    // ========== 打印 ==========

    private async Task PrintSelected(bool includeAmounts = true)
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的委外单", Severity.Warning);
            return;
        }
        try
        {
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var ids = selectedIds.ToArray();
            var request = new OrderPrintBatchRequest { Ids = ids, IncludeAmounts = includeAmounts };
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.Subcontract}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    private async Task PrintSelectedList()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的委外单", Severity.Warning);
            return;
        }
        try
        {
            // 列过多时各列被压缩到单字符放不下的宽度 → QuestPDF 布局冲突；A4 可显示列数上限 32 列（与后端 TablePrintHelper.MaxPrintColumns 同步），超限提前拦截并页面内警示
            const int MaxPrintColumns = 32;
            var visible = _visibleColumns;
            if (visible.Count > MaxPrintColumns)
            {
                Snackbar.Add($"当前可见列过多（{visible.Count} 列，打印上限 {MaxPrintColumns} 列），请通过列显隐精简后再打印", Severity.Warning);
                return;
            }

            var selectedItems = _pageItems
                .Where(o => selectedIds.Contains(o.Id))
                .Select(item =>
                {
                    var dict = new Dictionary<string, object>();
                    foreach (var col in visible)
                        dict[col.Key] = GetCellDisplayText(item, col.Key) ?? "-";
                    return dict;
                }).ToList();

            var request = new SubcontractOrderPrintListRequest
            {
                Title = "圆棒穿孔",
                Items = selectedItems,
                Columns = GetPrintColumnDefs()
            };
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.Subcontract}/print-list-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 取消订单 ==========

    private async Task CancelOrder(SubcontractOrderDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters { ["ContentText"] = $"确定要取消委外单 \"{item.OrderNo}\" 吗？", ["ConfirmText"] = "确认取消", ["Color"] = Color.Error });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await SubcontractService.DeleteAsync(item.Id);
                if (result.Success) { Snackbar.Add("取消成功", Severity.Success); if (table != null) await table.ReloadServerData(); await LoadProcurementStatus(); await LoadFilterContextsAsync(); }
                else { Snackbar.Add(result.Message ?? "取消失败", Severity.Error); }
            }
            catch (Exception ex) { Snackbar.Add($"取消失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        }
    }

    // ========== 辅助方法 ==========

    private static Color GetStatusColor(SubcontractOrderStatus status) => status switch { SubcontractOrderStatus.Sent => Color.Info, SubcontractOrderStatus.PartialReturned => Color.Warning, SubcontractOrderStatus.Completed => Color.Success, _ => Color.Default };
    private static string GetStatusText(SubcontractOrderStatus status) => DisplayHelper.GetSubcontractOrderStatusText(status);

    private void NavigateToCreate() => Navigation.NavigateTo("/subcontract-orders/create");
    private void NavigateToEdit(int id) => Navigation.NavigateTo($"/subcontract-orders/{id}");
    /// <summary>子项查询（原三级菜单项，2026-12-31 改为页头图标入口）</summary>
    private void NavigateToReturnItems() => Navigation.NavigateTo("/subcontract-return-items");

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("subcontractorders", state);
    }

    // ========== 状态面板定时轮询（每 2 分钟） ==========

    private async Task StartPollingAsync()
    {
        _pollingCts = new CancellationTokenSource();
        try
        {
            while (!_pollingCts.Token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(2), _pollingCts.Token);
                try
                {
                    await InvokeAsync(async () =>
                    {
                        await LoadProcurementStatus();
                        if (table != null) await table.ReloadServerData();
                        StateHasChanged();
                    });
                }
                catch
                {
                    // 单次轮询异常不影响下一轮
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 组件销毁时正常取消
        }
    }

    public ValueTask DisposeAsync()
    {
        _pollingCts?.Cancel();
        _pollingCts?.Dispose();
        return ValueTask.CompletedTask;
    }
}
