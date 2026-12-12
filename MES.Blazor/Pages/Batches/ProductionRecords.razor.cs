using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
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
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;
using MES.Core.Constants;
using MES.Core.Enums;
using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Helpers;

namespace MES.Blazor.Pages.Batches;

public partial class ProductionRecords
{
    private MudTable<ProductionRecordDto>? table;
    private List<ProductionRecordDto> _pageItems = new();
    private int _totalCount;
    private int _pageSize = 10;
    private HashSet<int> selectedIds = new();
    private bool _isArrowNavSetup;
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
    private int _restoredPageIndex;
    private int _currentPageIndex;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;

    // 列偏好版本号：字段级默认显隐收敛后 +1，强制旧持久化失效（key=col_prefs_production-records_v5）
    // 2026-10-18：并入去油/酸洗行，新增「完工信息」列组 → v1 抬到 v2
    // 2026-10-19：定尺明细下沉子表，删除 9 个已删字段列，改「定尺明细」「切后支数合计」 → v2 抬到 v3
    // 2026-10-19：删除「定尺明细」文本列与「切后支数合计」列；改为「定尺子表」查看入口 + 新增「照片」列 → v3 抬到 v4
    // 2026-10-19：列分组重排（照片移入执行信息、备注移入产出数据、删除追溯信息组与「更新日期」列，
    //             工单号/设备名称/班次/操作人/备注由默认隐藏改为默认显示）= 5 列显隐翻转 → v4 抬到 v5
    // 2026-11-03：新增「数据来源」「完工来源」「更新日期」三列（均默认隐藏）→ v5 抬到 v6
    // 2026-11-12：新增「余料未切量」列（定尺子表之后，默认显示）→ v6 抬到 v7
    private const string ColumnPrefsVersion = "v7";

    [Inject] private EmployeeService EmployeeService { get; set; } = null!;
    [Inject] private EquipmentService EquipmentService { get; set; } = null!;

    // 设备台账候选（生产设备受控下拉数据源）
    private List<EquipmentOptionDto> _equipmentOptions = new();

    private async Task LoadEquipmentOptionsAsync()
    {
        var resp = await EquipmentService.GetOptionsAsync();
        _equipmentOptions = resp.Success && resp.Data != null ? resp.Data : new List<EquipmentOptionDto>();
    }

    /// <summary>生产设备候选：按本行「工段 + 生产模式」从设备台账过滤；无命中仍允许手填</summary>
    private Task<IEnumerable<string>> SearchEquipmentAsync(ProductionRecordDto item, string? keyword)
    {
        var names = EquipmentCandidateHelper.ResolveNames(_equipmentOptions, item.SectionName, item.ProcessName);
        return Task.FromResult(EquipmentCandidateHelper.Search(names, keyword));
    }

    // 操作人员工下拉（全量启用员工，实名制）
    private List<EmployeeDto> _allEmployees = new();
    private Dictionary<string, EmployeeDto> _empByDisplay = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按「姓名(工号)」或纯姓名反查员工；null 安全（Dictionary 键为 null 会抛 ArgumentNullException）</summary>
    private EmployeeDto? ResolveEmp(string? key)
        => key != null && _empByDisplay.TryGetValue(key, out var emp) ? emp : null;

    /// <summary>加载全量启用员工（不做工段过滤，避免过度收窄阻断录入）；登记「姓名(工号)」与纯姓名两种回显键</summary>
    private async Task LoadOperatorsAsync()
    {
        var resp = await EmployeeService.GetBySectionAsync(null);
        _allEmployees = resp.Success && resp.Data != null ? resp.Data : new();
        _empByDisplay = new Dictionary<string, EmployeeDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _allEmployees)
        {
            if (!string.IsNullOrWhiteSpace(e.Name))
            {
                _empByDisplay[$"{e.Name}({e.Code})"] = e;
                if (!_empByDisplay.ContainsKey(e.Name))
                    _empByDisplay[e.Name] = e;
            }
        }
    }

    /// <summary>
    /// 操作人下拉选项：按当前行「工段 + 生产模式」双条件过滤；员工生产模式空=通配；双条件无候选回退仅工段（防阻断）。
    /// ⚠️ 该行已选人员必须始终并入候选——MudSelect 多选只能靠下拉里再点一次取消，候选里没有就永远清不掉。
    /// </summary>
    private List<EmployeeDto> GetRowOperatorOptions(string? sectionName, string? processName, string? operatorText = null)
    {
        var bySection = string.IsNullOrWhiteSpace(sectionName)
            ? _allEmployees
            : _allEmployees.Where(e => OperatorMatchHelper.MatchesSection(e, sectionName)).ToList();
        var options = string.IsNullOrWhiteSpace(processName)
            ? bySection.ToList()
            : bySection.Where(e => OperatorMatchHelper.MatchesProcessGroup(e, processName)).ToList();
        if (!string.IsNullOrWhiteSpace(processName) && options.Count == 0)
            options = bySection.ToList();

        // 已选人员无条件保留在候选内，保证可取消
        foreach (var selected in ParseOperators(operatorText))
        {
            if (!options.Contains(selected))
                options.Add(selected);
        }
        return options;
    }

    /// <summary>把「姓名(工号)、姓名(工号)」字符串反查为员工列表（多人，后端以「、」分隔）</summary>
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
    private string? FormatOperators(IEnumerable<EmployeeDto> list)
    {
        var arr = list.Where(e => e != null)
            .Select(e => $"{e.Name}({e.Code})")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return arr.Count == 0 ? null : string.Join("、", arr);
    }

    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    // 排序
    private string sortColumn = "createdtime";
    private bool sortDescending = true;

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    // ========== 产量统计（近日/月度生产量数据，折叠卡片，口径与批次计划页一致） ==========
    private bool _showRecentSummaryCard;
    private bool _showMonthlySummaryCard;
    private List<BatchPlanSummaryRowDto> _recentSummaryRows = new();
    private List<BatchPlanMonthlySummaryRowDto> _monthlySummaryRows = new();
    private List<string> _monthlyLabels = new();
    private bool _isLoadingRecentSummary;
    private bool _isLoadingMonthlySummary;

    /// <summary>汇总卡片当前筛选的工段（两卡共用；null=全部工段）</summary>
    private string? _selectedSummarySection;

    /// <summary>汇总卡片当前筛选的生产模式（两卡共用；null=全部生产模式）</summary>
    private string? _selectedSummaryProcess;

    /// <summary>汇总行生产模式显示（Key → 配置表中文；空值显示「-」）。</summary>
    private static string FormatSummaryProcess(string? processName)
        => string.IsNullOrWhiteSpace(processName) ? "-" : ProcessDisplayHelper.GetProcessNameText(processName);

    /// <summary>当前筛选下的「近日生产量」可见行（两卡共用筛选；排除后端合计行）</summary>
    private List<BatchPlanSummaryRowDto> GetVisibleRecentRows()
        => _recentSummaryRows.Where(r => MatchSummaryFilter(r.SectionName, r.ProcessName)).ToList();

    /// <summary>当前筛选下的「月度生产量」可见行（两卡共用筛选；排除后端合计行）</summary>
    private List<BatchPlanMonthlySummaryRowDto> GetVisibleMonthlyRows()
        => _monthlySummaryRows.Where(r => MatchSummaryFilter(r.SectionName, r.ProcessName)).ToList();

    /// <summary>行是否命中「工段 + 生产模式」筛选（排除后端「合计」行）</summary>
    private bool MatchSummaryFilter(string? sectionName, string? processName)
    {
        if (string.Equals(sectionName, "合计", StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedSummarySection != null
            && !string.Equals(sectionName ?? string.Empty, _selectedSummarySection, StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedSummaryProcess != null
            && !string.Equals(processName ?? string.Empty, _selectedSummaryProcess, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>点击工段：筛选该工段的全部生产模式（并清掉生产模式筛选），再点取消</summary>
    private void ToggleSummarySectionFilter(string? sectionName)
    {
        var target = sectionName ?? string.Empty;
        var same = _selectedSummarySection != null
            && string.Equals(_selectedSummarySection, target, StringComparison.OrdinalIgnoreCase);
        _selectedSummarySection = same ? null : target;
        _selectedSummaryProcess = null;
    }

    /// <summary>清除工段与生产模式筛选（返回全部组合行）</summary>
    private void ClearSummarySectionFilter()
    {
        _selectedSummarySection = null;
        _selectedSummaryProcess = null;
    }

    /// <summary>点击生产模式：同一模式再次点击=取消，否则筛选该模式（工段筛选保留，可继续下钻）</summary>
    private void ToggleSummaryProcessFilter(string? processName)
    {
        var target = processName ?? string.Empty;
        _selectedSummaryProcess = _selectedSummaryProcess != null
            && string.Equals(_selectedSummaryProcess, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    /// <summary>清除生产模式筛选（保留工段筛选）</summary>
    private void ClearSummaryProcessFilter() => _selectedSummaryProcess = null;

    /// <summary>数据重载后筛选值已不存在则自动清除，避免卡片恒空</summary>
    private void ResetSummaryFilterIfNoMatch()
    {
        if (_selectedSummarySection != null)
        {
            var anySection = _recentSummaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.SectionName ?? string.Empty, _selectedSummarySection, StringComparison.OrdinalIgnoreCase))
                || _monthlySummaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.SectionName ?? string.Empty, _selectedSummarySection, StringComparison.OrdinalIgnoreCase));
            if (!anySection) _selectedSummarySection = null;
        }

        if (_selectedSummaryProcess != null)
        {
            var anyProcess = _recentSummaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.ProcessName ?? string.Empty, _selectedSummaryProcess, StringComparison.OrdinalIgnoreCase))
                || _monthlySummaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.ProcessName ?? string.Empty, _selectedSummaryProcess, StringComparison.OrdinalIgnoreCase));
            if (!anyProcess) _selectedSummaryProcess = null;
        }
    }

    /// <summary>工段单元格样式（点击筛选）</summary>
    private string GetSummarySectionCellStyle(string? sectionName)
    {
        var isSelected = _selectedSummarySection != null
            && string.Equals(_selectedSummarySection, sectionName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    /// <summary>生产模式单元格样式（常态加粗；被筛选的模式加下划线）</summary>
    private string GetSummaryModeCellStyle(string? processName)
    {
        var isSelected = _selectedSummaryProcess != null
            && string.Equals(_selectedSummaryProcess, processName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:700;";
    }

    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "Quantity", "Weight",
    };

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    /// <summary>
    /// 表头 / 数据行 / 合计行的渲染序列：在第一个可见的「酸洗去油完工信息」组（GroupKey=5）列之前
    /// 插入 null 占位（渲染为「操作」列）；该组无可见列时追加在数据列末尾。
    /// 「完工」列不进入本序列，始终渲染在表格最末。
    /// </summary>
    private List<ColumnDef?> GetRenderColumns()
    {
        var columns = _visibleColumns;
        var insertIndex = columns.FindIndex(c => c.GroupKey == 5);
        if (insertIndex < 0) insertIndex = columns.Count;

        var result = new List<ColumnDef?>(columns.Count + 1);
        for (var i = 0; i < columns.Count; i++)
        {
            if (i == insertIndex) result.Add(null);
            result.Add(columns[i]);
        }
        if (insertIndex >= columns.Count) result.Add(null);
        return result;
    }

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== Group 1: 执行信息 =====
        new() { Key = "ExecDate",          Label = "执行日期",   SortKey = "execdate", FilterType = "date", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "ProductionBatchNo",           Label = "生产批号",   SortKey = "productionbatchno",           FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "TagNo",             Label = "挂牌号",     SortKey = "tagno",             FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "WorkOrderNo",       Label = "工单号",     SortKey = "workorderno",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "SalesOrderNo",      Label = "订单号",     SortKey = "salesorderno",      FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "ProcessName",       Label = "生产模式",   SortKey = "processname",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "SectionName",       Label = "工段名称",   SortKey = "sectionname",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "PlantGrade",        Label = "工厂牌号",   SortKey = "plantgrade",        FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "ManufacturingSpec", Label = "制造规格",   SortKey = "manufacturingspec", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "AttachmentCount",   Label = "照片",       Width = "80", GroupKey = 1, GroupName = "执行信息" },
        new() { Key = "SequenceNumber",    Label = "执行序号",   SortKey = "sequencenumber", Width = "45", GroupKey = 1, GroupName = "执行信息", Visible = false },
        // 2026-11-03：记录来源（入缸环节，扫码/手工）+ 系统更新时间，默认隐藏、可筛选
        new() { Key = "DataSource",        Label = "数据来源",   SortKey = "datasource",        FilterType = "enum", Width = "80", GroupKey = 1, GroupName = "执行信息", Visible = false,
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
        new() { Key = "UpdatedTime",       Label = "更新日期",   SortKey = "updatedtime",       FilterType = "date", Width = "130", GroupKey = 1, GroupName = "执行信息", Visible = false },

        // ===== Group 2: 产出数据 =====
        new() { Key = "EquipmentName",     Label = "设备名称",   SortKey = "equipmentname",     FilterType = "string", Width = "120", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "Shift",             Label = "班次",       SortKey = "shift",             FilterType = "string", Width = "120", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "Operator",          Label = "操作人",     SortKey = "operator",          FilterType = "string", Width = "160", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "Quantity",          Label = "加工支数",   SortKey = "quantity", Width = "80", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "Weight",            Label = "加工重量",   SortKey = "weight", Width = "80", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "ProductStatus",      Label = "产类",       SortKey = "productstatus",         FilterType = "string", Width = "80", GroupKey = 2, GroupName = "产出数据" },
        new() { Key = "Remark",            Label = "备注",       SortKey = "remark",            FilterType = "string", Width = "120", GroupKey = 2, GroupName = "产出数据" },
        // 定尺子表：行内按钮打开只读弹窗（成品长度 / 切后支数 / 预成切 / 备注）；录入/编辑在「生产记录编辑页」维护
        new() { Key = "CutLines",          Label = "定尺子表",   Width = "90", GroupKey = 2, GroupName = "产出数据" },
        // 2026-11-12：余料未切量（仅「定尺」工段有值；纯标识文本，不参与任何判定）
        new() { Key = "UncutRemainderRemark", Label = "余料未切量", SortKey = "uncutremainderremark", FilterType = "string", Width = "140", GroupKey = 2, GroupName = "产出数据" },

        // ===== Group 5: 酸洗去油完工信息（仅去油/酸洗行，入缸-出缸 1:1） =====
        new() { Key = "OutTankStatus",       Label = "出缸状态",   SortKey = "outtankstatus",     FilterType = "enum", Width = "90", GroupKey = 5, GroupName = "酸洗去油完工信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<PicklingStatus>() },
        new() { Key = "CompletedDate",       Label = "完工日期",   SortKey = "completeddate",     FilterType = "date", Width = "110", GroupKey = 5, GroupName = "酸洗去油完工信息" },
        new() { Key = "CompletedShift",      Label = "完工班次",   SortKey = "completedshift",    FilterType = "string", Width = "80", GroupKey = 5, GroupName = "酸洗去油完工信息", Visible = false },
        new() { Key = "CompletedOperator",   Label = "完工操作人", SortKey = "completedoperator", FilterType = "string", Width = "140", GroupKey = 5, GroupName = "酸洗去油完工信息" },
        new() { Key = "CompletedRemark",     Label = "完工备注",   SortKey = "completedremark",   FilterType = "string", Width = "120", GroupKey = 5, GroupName = "酸洗去油完工信息", Visible = false },
        // 2026-11-03：完工（出缸）来源与记录来源相互独立（手工入缸 + 扫码出缸 是合法组合）
        new() { Key = "CompletedDataSource", Label = "完工来源",   SortKey = "completeddatasource", FilterType = "enum", Width = "80", GroupKey = 5, GroupName = "酸洗去油完工信息", Visible = false,
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(ProductionRecordDto)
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
                else if (type == typeof(decimal))
                {
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal?))
                {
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

    private async Task<TableData<ProductionRecordDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;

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

        try
        {
            var filtersJson = SerializeFilters();

            // sortColumn 来自 ToggleSort(col.Key)，按 c.Key == sortColumn 匹配
            var sortCol = _allColumns.FirstOrDefault(c => c.Key == sortColumn);
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "createdtime";

            var result = await ProductionRecordService.GetAllProductionRecordsAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                execDateFrom: DateTime.TryParse(_dateFrom, out var df) ? df : null,
                execDateTo: DateTime.TryParse(_dateTo, out var dt) ? dt : null,
                filters: filtersJson
            );

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<ProductionRecordDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = state.Page + 1;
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

        // 持久化当前页码
        await SavePageStateAsync();

        return new TableData<ProductionRecordDto>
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
            var result = await ProductionRecordService.GetFilterContextsAsync();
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
                    "SectionName" or "CurrentSectionName" or "NextSectionName" or "PendingSectionName" => SectionDisplayHelper.GetSectionNameText(v),
                    "ProcessName" or "ProcessGroupName" or "CurrentGroupName" or "NextProcess" => ProcessDisplayHelper.GetProcessNameText(v),
                    "ProductStatus" => DisplayHelper.GetProductStatusText(v),
                    "LengthStatus" => DisplayHelper.GetLengthStatusText(v),
                    "Shift" => DisplayHelper.GetShiftTypeText(v),
                    _ => v
                },
                Count = 0
            }).ToList();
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
            sortDescending = true;
        }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        _resetToFirstPage = true;
        selectedIds.Clear();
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

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string ExecDate { get; set; } = "";
        public string? EquipmentName { get; set; }
        public string? Operator { get; set; }
        public string? SectionName { get; set; }
        public ShiftType? Shift { get; set; }
        public int? Quantity { get; set; }
        public decimal? Weight { get; set; }
        /// <summary>本次编辑中用户手工改过重量（改支数时不再覆盖）</summary>
        public bool WeightManual { get; set; }
        public string? TagNo { get; set; }
        public string? PlantGrade { get; set; }
        public string? Remark { get; set; }
        /// <summary>余料未切量（仅「定尺」工段有值；纯标识文本）</summary>
        public string? UncutRemainderRemark { get; set; }
    }

    private void StartEdit(ProductionRecordDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            ExecDate = item.ExecDate.ToString("yyyy-MM-dd"),
            EquipmentName = item.EquipmentName,
            Operator = item.Operator,
            SectionName = item.SectionName,
            Shift = item.Shift,
            Quantity = item.Quantity,
            Weight = item.Weight,
            TagNo = item.TagNo,
            PlantGrade = item.PlantGrade,
            Remark = item.Remark,
            UncutRemainderRemark = item.UncutRemainderRemark
        };
    }

    private void CancelEdit(ProductionRecordDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    /// <summary>
    /// 内联编辑：改支数后刷新重量 —— 同一「下生产模式」内全部工段优先取坯料称重重量，无称重才取本生产模式理论重量；
    /// 用户本次已手工改过重量则不覆盖。
    /// </summary>
    private async Task ApplyEditAutoWeightAsync(ProductionRecordDto item, EditCache cache)
    {
        if (cache.WeightManual || !cache.Quantity.HasValue) return;

        var result = await ProductionRecordService.GetInspectionDefaultsAsync(item.ProductionBatchId, item.ProcessGroupId);
        if (!result.Success || result.Data is not { } defaults) return;

        decimal? weight = defaults.WeighingWeight is > 0 ? defaults.WeighingWeight
                        : defaults.TheoreticalSectionWeight is > 0 ? defaults.TheoreticalSectionWeight
                        : null;
        if (!weight.HasValue) return;

        cache.Weight = weight;
        StateHasChanged();
    }

    private async Task SaveEdit(ProductionRecordDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        if (!DateTime.TryParse(cache.ExecDate, out var execDate))
        {
            Snackbar.Add("执行日期格式无效", Severity.Error);
            return;
        }
        if (string.IsNullOrWhiteSpace(cache.PlantGrade))
        {
            Snackbar.Add("工厂牌号不能为空", Severity.Error);
            return;
        }

        _isSaving = true;
        StateHasChanged();

        try
        {
            var request = new UpdateProductionRecordRequest
            {
                ExecDate = execDate,
                EquipmentName = cache.EquipmentName,
                Operator = cache.Operator,
                Shift = cache.Shift,
                Quantity = cache.Quantity,
                Weight = cache.Weight,
                TagNo = cache.TagNo,
                PlantGrade = cache.PlantGrade,
                Remark = cache.Remark,
                UncutRemainderRemark = cache.UncutRemainderRemark
            };

            var result = await ProductionRecordService.UpdateProductionRecordAsync(item.Id, request);
            if (result.Success && result.Data != null)
            {
                item.ExecDate = result.Data.ExecDate;
                item.EquipmentName = result.Data.EquipmentName;
                item.Operator = result.Data.Operator;
                item.Shift = result.Data.Shift;
                item.Quantity = result.Data.Quantity;
                item.Weight = result.Data.Weight;
                item.ProductStatus = result.Data.ProductStatus;
                item.CutLines = result.Data.CutLines;
                item.TagNo = result.Data.TagNo;
                item.PlantGrade = result.Data.PlantGrade;
                item.Remark = result.Data.Remark;
                item.UncutRemainderRemark = result.Data.UncutRemainderRemark;
                item.UpdatedTime = result.Data.UpdatedTime;

                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
                Snackbar.Add("更新成功", Severity.Success);
            }
            else
            {
                Snackbar.Add(result.Message ?? "更新失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"更新失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("production-records", ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await SaveColumnPrefs();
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

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        await LoadOperatorsAsync();
        await LoadEquipmentOptionsAsync();
        var saved = await ColumnPrefs.LoadAsync("production-records", ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                    match.Visible = s.Visible;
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

        // 从 PageState 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("productionrecords");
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
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文（ExcelFilter 下拉选项），完成后由表格触发首次数据加载
        await LoadFilterContextsAsync();
    }

    // ========== 产量统计加载/打印 ==========

    /// <summary>切换「近日生产数据」折叠卡片（首次展开时懒加载）</summary>
    private async Task ToggleRecentSummaryCard()
    {
        _showRecentSummaryCard = !_showRecentSummaryCard;
        if (_showRecentSummaryCard && _recentSummaryRows.Count == 0)
            await LoadRecentSummaryAsync();
    }

    /// <summary>切换「月度生产数据」折叠卡片（首次展开时懒加载）</summary>
    private async Task ToggleMonthlySummaryCard()
    {
        _showMonthlySummaryCard = !_showMonthlySummaryCard;
        if (_showMonthlySummaryCard && _monthlySummaryRows.Count == 0)
            await LoadMonthlySummaryAsync();
    }

    private async Task LoadRecentSummaryAsync()
    {
        try
        {
            _isLoadingRecentSummary = true;
            StateHasChanged();
            _recentSummaryRows = await ProductionSummarySvc.GetRecentSummaryAsync();
            ResetSummaryFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"近日生产数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingRecentSummary = false;
            StateHasChanged();
        }
    }

    private async Task LoadMonthlySummaryAsync()
    {
        try
        {
            _isLoadingMonthlySummary = true;
            StateHasChanged();
            _monthlySummaryRows = await ProductionSummarySvc.GetMonthlySummaryAsync();
            _monthlyLabels = Enumerable.Range(1, 12)
                .Select(m => new DateTime(DateTime.Today.Year, m, 1).ToString("yyyy-MM"))
                .ToList();
            ResetSummaryFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"月度生产数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingMonthlySummary = false;
            StateHasChanged();
        }
    }

    /// <summary>打印「近日生产数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintRecentSummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#production-records-recent-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "近日生产数据");
            else
                Snackbar.Add("未找到可打印的近日生产数据表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印「月度生产数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintMonthlySummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#production-records-monthly-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "月度生产数据");
            else
                Snackbar.Add("未找到可打印的月度生产数据表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", new object[] { "#production-records-list-table" }))
                _isArrowNavSetup = false;
        }

        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#production-records-list-table");
        }
        catch { }
    }

    // ========== 导航 ==========

    private void NavigateToCreate() => Navigation.NavigateTo("/production-records/create");

    private void ViewBatch(int batchId) => Navigation.NavigateTo($"/batches/{batchId}");

    /// <summary>去油/酸洗工段判定（入库-完工 1:1 共用同一行）</summary>
    private static bool IsPicklingSection(string? sectionName)
        => string.Equals(sectionName, SectionKeys.Degrease, StringComparison.OrdinalIgnoreCase)
        || string.Equals(sectionName, SectionKeys.Pickle, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 去油/酸洗完工弹窗：未完工 = 完工登记；已完工 = 查看/更正完工信息（可撤销完工）。
    /// 入口：操作列绿色勾按钮、「出缸状态」Chip。
    /// </summary>
    private async Task OpenCompleteDialog(ProductionRecordDto item)
    {
        var isEdit = item.CompletedDate != null;
        var parameters = new DialogParameters
        {
            { "PicklingInRecordId", item.Id },
            { "ProductionBatchNo", item.ProductionBatchNo ?? "" },
            { "SectionName", item.SectionName },
            { "InDate", item.ExecDate },
            { "IsEdit", isEdit },
            { "CompletedDate", item.CompletedDate },
            { "CompletedShift", item.CompletedShift },
            { "CompletedOperator", item.CompletedOperator },
            { "CompletedRemark", item.CompletedRemark }
        };
        var dialog = await DialogService.ShowAsync<PicklingCompleteDialog>(isEdit ? "完工信息" : "完工登记", parameters);
        var result = await dialog.Result;
        if (!result.Canceled && table != null)
            await table.ReloadServerData();
    }

    // ========== 删除 ==========

    private async Task DeleteItem(ProductionRecordDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产模式 \"{ProcessDisplayHelper.GetProcessNameText(item.ProcessName)}\" 的生产记录吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await ProductionRecordService.DeleteProductionRecordAsync(item.Id);
                if (result.Success)
                {
                    Snackbar.Add("删除成功", Severity.Success);
                    if (table != null) await table.ReloadServerData();
                    await LoadFilterContextsAsync();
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

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(ProductionRecordDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;

        switch (col.Key)
        {
            case "ProductionBatchNo":
                builder.OpenComponent<MudLink>(0);
                builder.AddAttribute(1, "Typo", Typo.body2);
                builder.AddAttribute(2, "OnClick", EventCallback.Factory.Create<MouseEventArgs?>(this, () => ViewBatch(item.ProductionBatchId)));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ProductionBatchNo)));
                builder.CloseComponent();
                break;
            case "WorkOrderNo":
                builder.AddContent(0, item.WorkOrderNo);
                break;
            case "SalesOrderNo":
                builder.AddContent(0, item.SalesOrderNo);
                break;
            case "ProcessName":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                break;
            case "ManufacturingSpec":
                builder.AddContent(0, DisplayHelper.FormatSpecification(item.ManufacturingSpec ?? ""));
                break;
            case "SectionName":
                builder.AddContent(0, SectionDisplayHelper.GetSectionNameText(item.SectionName));
                break;
            case "SequenceNumber":
                builder.AddContent(0, item.SequenceNumber);
                break;
            case "ExecDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.ExecDate);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.ExecDate = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.ExecDate.ToString("yyyy-MM-dd"));
                }
                break;
            case "EquipmentName":
                if (isEditing && cache != null)
                {
                    // 生产设备受控下拉：候选按本行「关联工段 + 关联生产模式」从设备台账过滤，无命中仍可手填
                    builder.OpenComponent<MudAutocomplete<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "CoerceValue", true);
                    builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                    builder.AddAttribute(6, "MaxItems", int.MaxValue);
                    builder.AddAttribute(7, "Class", "compact-input");
                    builder.AddAttribute(8, "SearchFunc", (Func<string?, Task<IEnumerable<string>>>)(kw => SearchEquipmentAsync(item, kw)));
                    builder.AddAttribute(9, "Value", cache.EquipmentName);
                    builder.AddAttribute(10, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.EquipmentName = v));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.EquipmentName);
                }
                break;
            case "Operator":
                if (isEditing && cache != null)
                {
                    // 操作工多选：MudSelect<EmployeeDto> MultiSelection（checkbox 一次勾选多人）。
                    // ⚠️ MudBlazor 6.19.1 MudAutocomplete 不支持 MultiSelection（误传会 unboxing 崩溃），
                    // 故用 MudSelect 原生多选 + PopoverClass 宽下拉；显示只显姓名，存储仍「姓名(工号)」。
                    builder.OpenComponent<MudSelect<EmployeeDto>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "MultiSelection", true);
                    builder.AddAttribute(5, "SelectedValues", ParseOperators(cache.Operator));
                    builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<EmployeeDto>>(this, list => cache.Operator = FormatOperators(list)));
                    builder.AddAttribute(7, "ToStringFunc", (Func<EmployeeDto, string>)(e => e?.Name ?? ""));
                    builder.AddAttribute(8, "PopoverClass", "operator-select-popover");
                    builder.AddAttribute(9, "Class", "compact-input operator-input");
                    builder.AddAttribute(10, "Placeholder", "选择操作工");
                    builder.AddAttribute(11, "MultiSelectionDelimiter", "、");
                    builder.AddAttribute(12, "ChildContent", (RenderFragment)(b =>
                    {
                        foreach (var opt in GetRowOperatorOptions(cache.SectionName, item.ProcessName, cache.Operator))
                        {
                            b.OpenComponent<MudSelectItem<EmployeeDto>>(0);
                            b.AddAttribute(1, "Value", opt);
                            b.AddAttribute(2, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, opt.Name)));
                            b.CloseComponent();
                        }
                    }));
                    builder.CloseComponent();
                }
                else
                {
                    // 非编辑态只显纯姓名（去掉工号）
                    builder.AddContent(0, OperatorNameHelper.ToNamesOnly(item.Operator));
                }
                break;
            case "Shift":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudSelect<ShiftType>>(0);
                    builder.AddAttribute(1, "Value", cache.Shift ?? default(ShiftType));
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<ShiftType>(this, v => cache.Shift = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "ChildContent", (RenderFragment)(b =>
                    {
                        foreach (var opt in DisplayHelper.GetEnumOptions<ShiftType>())
                        {
                            b.OpenComponent<MudSelectItem<ShiftType>>(0);
                            b.AddAttribute(1, "Value", Enum.Parse<ShiftType>(opt.Value));
                            b.AddAttribute(2, "Text", opt.Display);
                            b.AddAttribute(3, "ChildContent", (RenderFragment)(b2 =>
                                b2.AddContent(0, opt.Display)));
                            b.CloseComponent();
                        }
                    }));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.GetShiftTypeText(item.Shift));
                }
                break;
            case "Quantity":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.Quantity);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, async v =>
                    {
                        cache.Quantity = v;
                        // 支数失焦后刷新重量：优先取「坯料称重」实测值，无称重取本生产模式理论重量
                        await ApplyEditAutoWeightAsync(item, cache);
                    }));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableIntZeroAsEmpty(item.Quantity));
                }
                break;
            case "Weight":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<decimal?>>(0);
                    builder.AddAttribute(1, "Value", cache.Weight);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v =>
                    {
                        cache.Weight = v;
                        cache.WeightManual = true;
                    }));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableDecimalAsIntZeroAsEmpty(item.Weight));
                }
                break;
            case "CutLines":
                // 定尺行始终可点（子表为空时也要能录入）；非定尺行仅有存量明细时只读查看
                if (item.SectionName == SectionKeys.CutToLength || item.CutLines.Count > 0)
                {
                    builder.OpenElement(0, "div");
                    builder.AddAttribute(1, "class", "d-flex align-center justify-center");
                    builder.AddAttribute(2, "style", "gap:4px;");
                    builder.OpenComponent<MudIconButton>(3);
                    builder.AddAttribute(4, "Size", Size.Small);
                    builder.AddAttribute(5, "Icon", Icons.Material.Filled.TableRows);
                    builder.AddAttribute(6, "Title",
                        item.SectionName == SectionKeys.CutToLength ? "编辑定尺明细" : "查看定尺子表");
                    builder.AddAttribute(7, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowCutLinesAsync(item)));
                    builder.CloseComponent();
                    if (item.CutLines.Count > 0)
                    {
                        builder.OpenComponent<MudText>(8);
                        builder.AddAttribute(9, "Typo", Typo.body2);
                        builder.AddAttribute(10, "Color", Color.Secondary);
                        builder.AddAttribute(11, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, $"{item.CutLines.Count} 条")));
                        builder.CloseComponent();
                    }
                    builder.CloseElement();
                }
                break;
            case "AttachmentCount":
                builder.OpenComponent<MudIconButton>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Icon", Icons.Material.Filled.PhotoCamera);
                builder.AddAttribute(3, "Title", item.AttachmentCount > 0 ? $"照片（{item.AttachmentCount} 张）" : "照片");
                builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowPhotosAsync(item)));
                builder.CloseComponent();
                if (item.AttachmentCount > 0)
                    builder.AddContent(5, item.AttachmentCount.ToString());
                break;
            case "ProductStatus":
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetProductStatusColor(item.ProductStatus));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetProductStatusText(item.ProductStatus))));
                    builder.CloseComponent();
                }
                break;
            case "TagNo":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.TagNo);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.TagNo = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.TagNo);
                }
                break;
            case "PlantGrade":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.PlantGrade);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.PlantGrade = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.PlantGrade);
                }
                break;
            case "Remark":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.Remark);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.Remark = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.Remark);
                }
                break;
            case "UncutRemainderRemark":
                // 余料未切量：仅「定尺」工段可填（纯标识文本，不参与任何判定）；非定尺行显示「—」
                if (item.SectionName == SectionKeys.CutToLength && isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.UncutRemainderRemark);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.UncutRemainderRemark = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "MaxLength", 200);
                    builder.CloseComponent();
                }
                else if (item.SectionName == SectionKeys.CutToLength)
                {
                    builder.AddContent(0, item.UncutRemainderRemark);
                }
                else
                {
                    builder.AddContent(0, "—");
                }
                break;
            // ===== 酸洗去油完工信息（仅去油/酸洗行） =====
            case "OutTankStatus":
                if (item.OutTankStatus == PicklingStatus.Completed)
                {
                    // 已完工：点击查看/更正完工信息，并可撤销完工
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "Style", "cursor:pointer;");
                    builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, _ => OpenCompleteDialog(item)));
                    builder.AddAttribute(5, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "已完工")));
                    builder.CloseComponent();
                }
                else if (item.OutTankStatus == PicklingStatus.Soaking)
                {
                    // 浸泡中：点击直接登记完工
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Warning);
                    builder.AddAttribute(3, "Style", "cursor:pointer;");
                    builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, _ => OpenCompleteDialog(item)));
                    builder.AddAttribute(5, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "浸泡中")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "");
                }
                break;
            case "CompletedDate":
                builder.AddContent(0, item.CompletedDate?.ToString("yyyy-MM-dd") ?? "");
                break;
            case "CompletedShift":
                builder.AddContent(0, DisplayHelper.GetShiftTypeText(item.CompletedShift));
                break;
            case "CompletedOperator":
                builder.AddContent(0, OperatorNameHelper.ToNamesOnly(item.CompletedOperator));
                break;
            case "CompletedRemark":
                builder.AddContent(0, item.CompletedRemark);
                break;
            // ===== 数据来源（记录/完工两环节各自独立）+ 系统更新时间 =====
            case "DataSource":
                builder.AddContent(0, item.DataSource == null ? "-" : DisplayHelper.GetDataSourceText(item.DataSource));
                break;
            case "CompletedDataSource":
                builder.AddContent(0, item.CompletedDataSource == null ? "-" : DisplayHelper.GetDataSourceText(item.CompletedDataSource));
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    // ========== 打印方法 ==========

    private List<PrintColumnDef> GetPrintColumnDefs()
    {
        return _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();
    }

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的生产记录", Severity.Warning);
            return;
        }
        try
        {
            var ids = selectedIds.ToArray();
            var cols = GetPrintColumnDefs();
            var request = new ProductionRecordPrintBatchRequest { Ids = ids, Columns = cols };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.ProductionRecord}/print-batch-file";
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
        int totalWidth = 0;
        var groupKey = 0;
        var groupName = "";
        var count = 0;
        var operationInserted = false;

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

            // 「操作」列位于酸洗去油完工信息组之前（与表头、数据行插入位置保持一致）
            if (!operationInserted && gk == 5)
            {
                result.Add(new GroupHeaderInfo
                {
                    GroupKey = 0,
                    GroupName = "",
                    TotalWidth = 90,
                    ColumnCount = 0,
                    CssClass = ""
                });
                operationInserted = true;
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

        // 无可见的完工信息列时，「操作」列追加在数据列末尾
        if (!operationInserted)
        {
            result.Add(new GroupHeaderInfo
            {
                GroupKey = 0,
                GroupName = "",
                TotalWidth = 90,
                ColumnCount = 0,
                CssClass = ""
            });
        }

        // 「完工」列占位（表格最末）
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

    /// <summary>单元格对齐：数值类字段数据格居中，文本类字段靠左（表头保持原样）。</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "Quantity" or "Weight" or "CutLines" or "AttachmentCount" or "SequenceNumber" => "text-center",
        _ => ""
    };

    // ========== 定尺子表 / 照片弹窗 ==========

    // 工单定尺长度集合缓存（工单号 → 升序长度集合），同一工单多次编辑不重复请求
    private readonly Dictionary<string, List<decimal>> _fixedLengthCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取工单定尺长度集合（空集合 = 工单非定尺或定尺明细缺失），按工单号缓存</summary>
    private async Task<List<decimal>> GetFixedLengthsAsync(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return new List<decimal>();
        if (_fixedLengthCache.TryGetValue(workOrderNo, out var cached)) return cached;

        var result = await ProductionRecordService.GetWorkOrderFixedLengthsAsync(workOrderNo);
        var lengths = result.Success && result.Data != null ? result.Data : new List<decimal>();
        _fixedLengthCache[workOrderNo] = lengths;
        return lengths;
    }

    /// <summary>
    /// 打开「定尺子表」弹窗：定尺行走编辑弹窗（可增删行 / 改数据），
    /// 确定后经专用端点整组替换明细；非定尺行（仅存量数据）仍只读查看。
    /// </summary>
    private async Task ShowCutLinesAsync(ProductionRecordDto item)
    {
        if (item.SectionName != SectionKeys.CutToLength)
        {
            var viewParameters = new DialogParameters<ProductionRecordCutLinesDialog>
            {
                { x => x.CutLines, item.CutLines },
                { x => x.ProductionBatchNo, item.ProductionBatchNo }
            };
            await DialogService.ShowAsync<ProductionRecordCutLinesDialog>("定尺子表", viewParameters,
                new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
            return;
        }

        var editParameters = new DialogParameters<ProductionRecordCutLinesEditDialog>
        {
            {
                x => x.CutLines,
                item.CutLines
                    .OrderBy(c => c.SortOrder)
                    .Select(c => new SaveProductionRecordCutLineRequest
                    {
                        FinishedCutLength = c.FinishedCutLength,
                        PostCutQuantity = c.PostCutQuantity,
                        IsPreCut = c.IsPreCut,
                        SortOrder = c.SortOrder,
                        Remark = c.Remark
                    })
                    .ToList()
            },
            { x => x.ProductionBatchNo, item.ProductionBatchNo },
            { x => x.SectionName, item.SectionName }
        };
        var dialog = await DialogService.ShowAsync<ProductionRecordCutLinesEditDialog>("定尺明细", editParameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
        var result = await dialog.Result;
        if (result.Canceled || result.Data is not List<SaveProductionRecordCutLineRequest> lines) return;

        // 定尺长度校验（2026-12-07 改为只认工单）：不符合工单定尺集合直接阻断
        var lengthErrors = await CollectCutLineLengthIssuesAsync(item, lines);
        if (lengthErrors.Any())
        {
            Snackbar.Add(string.Join("；", lengthErrors), Severity.Error);
            return;
        }

        try
        {
            var response = await ProductionRecordService.UpdateCutLinesAsync(item.Id, lines);
            if (!response.Success || response.Data == null)
            {
                Snackbar.Add(response.Message ?? "更新定尺明细失败", Severity.Error);
                return;
            }

            item.CutLines = response.Data.CutLines;
            item.Quantity = response.Data.Quantity;
            if (table != null) await table.ReloadServerData();
            Snackbar.Add("定尺明细已更新", Severity.Success);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"更新定尺明细失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>
    /// 定尺明细长度校验（2026-12-07 改为只认工单）：
    /// 预成切行不校验；非预成切行的成品切割长度必须属于该批次工单的定尺长度集合。
    /// 工单无定尺明细 / 长度不属于工单 → 硬错误。
    /// 「非工单」批次（或工单号为空）→ 无可比对源，不校验（与服务端同口径）。
    /// </summary>
    private async Task<List<string>> CollectCutLineLengthIssuesAsync(
        ProductionRecordDto item, List<SaveProductionRecordCutLineRequest> lines)
    {
        var errors = new List<string>();
        if (lines.Count == 0) return errors;

        // 无真实工单（空 / 「非工单」）→ 无可比对源，不校验
        if (string.IsNullOrWhiteSpace(item.WorkOrderNo)
            || string.Equals(item.WorkOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            return errors;

        // 全是预成切行 → 不做任何校验
        if (!lines.Any(c => c.IsPreCut != true && c.FinishedCutLength > 0)) return errors;

        var workOrderLengths = await GetFixedLengthsAsync(item.WorkOrderNo);

        // 硬错误：工单无定尺明细
        if (workOrderLengths.Count == 0)
        {
            errors.Add($"工单({item.WorkOrderNo})无定尺长度明细，不允许提交定尺长度");
            return errors;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var c = lines[i];
            if (c.IsPreCut == true || c.FinishedCutLength <= 0) continue;
            // 必须属于该批次工单的定尺长度
            if (workOrderLengths.Contains(c.FinishedCutLength)) continue;

            var lengthText = c.FinishedCutLength.ToString("G29");
            errors.Add($"第{i + 1}条定尺明细：成品切割长度({lengthText}mm)不符合工单({item.WorkOrderNo})的定尺长度");
        }

        return errors;
    }

    /// <summary>打开「照片」弹窗（查看 / 补拍 / 删除）；关闭后刷新当前页附件张数</summary>
    private async Task ShowPhotosAsync(ProductionRecordDto item)
    {
        var parameters = new DialogParameters<ProductionRecordPhotoDialog>
        {
            { x => x.RecordId, item.Id },
            { x => x.ProductionBatchNo, item.ProductionBatchNo },
            { x => x.MaxCount, ProductionRecordPhotoLimits.PerRecord },
            // 仅行处于编辑态时可补拍/删除，非编辑态点「照片」只读查看
            { x => x.ReadOnly, !_editingIds.Contains(item.Id) }
        };
        var dialog = await DialogService.ShowAsync<ProductionRecordPhotoDialog>("生产记录照片", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
        await dialog.Result;

        // 照片增删后刷新当前页，让列表「照片」列张数即时同步
        if (table != null) await table.ReloadServerData();
    }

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
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync("productionrecords", state);
    }
}
