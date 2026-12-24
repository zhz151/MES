using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Components;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Scheduling;

public partial class ColdRollPlans
{
    private MudTable<ColdRollPlanRowDto>? table;
    private List<ColdRollPlanRowDto> _allItems = new();
    private List<ColdRollPlanRowDto> _rawAllItems = new(); // 明细原始数据（简化视图展开排程用）
    private List<ColdRollPlanRowDto> _pageItems = new();
    private int _totalCount;
    private int _restoredPageIndex;
    private int _currentPageIndex = 1;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private bool _isSimplifiedView = false;
    private int _pageSize = 10;
    private string _searchKeyword = string.Empty;

    // ========== 排序状态 ==========
    private string sortColumn = "ShortDisplay";
    private bool sortDescending = false;

    // ========== 排程模式 ==========
    private bool _isSchedulingMode = false;
    private bool _scheduleDataLoaded = false;
    private DateTime? _scheduleUpdatedTime;
    private readonly Dictionary<string, ScheduleEditData> _scheduleEdits = new();

    // ========== 排程汇总 ==========
    private bool _showScheduleSummary = false;
    private List<ColdRollPlanSummaryDto> _scheduleSummaryData = new();
    private bool _summaryLoading = false;
    private int? _summaryMaxDiff = null; // null=全部(待轧近), 2=近2天, 4=近4天
    private int _summaryNearDays = SchedulingThresholdKeys.ResolveColdRollNearDays(null); // 近 N 天窗口（SchedulingThreshold/ColdRollNearDays）

    // ========== 排机估算 ==========
    private bool _showMachineEstimate = false;
    private bool _estimateLoading = false;
    private List<ColdRollMachineEstimateDto> _estimateRows = new();

    // ========== 排程建议 ==========
    private bool _showSuggestion = false;
    private bool _suggestionLoading = false;
    private bool _suggestionApplying = false;
    private List<ColdRollScheduleSuggestionDto> _suggestionRows = new();

    // ========== 列筛选 ==========
    private readonly Dictionary<string, HashSet<string>> _columnFilters = new();
    private readonly Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    private class ScheduleEditData
    {
        public string MachineNo { get; set; } = "";
        public decimal? DailyOutput { get; set; }
        public string CompletionType { get; set; } = "None";
        public string RollType { get; set; } = "None";
    }

    // ========== 工段筛选（配置驱动：冷轧/冷拔生产模式选项动态加载） ==========
    private string? _selectedSection;
    private List<SectionTab> _sectionTabs = new()
    {
        new SectionTab { Key = "", Display = "全部" }
    };

    private class SectionTab
    {
        public string Key { get; init; } = "";
        public string Display { get; init; } = "";
    }

    /// <summary>
    /// 加载冷轧/冷拔生产模式选项（配置表 ProcessDefinitions，仅启用的 IsEnabled=true），
    /// 填充机型下拉与工段 Tab；同时校验持久化恢复的 _selectedSection 是否悬空（配置已删/禁用生产模式 → 置 null）。
    /// </summary>
    private async Task LoadMachineTypeOptionsAsync()
    {
        var result = await ProcessDefSvc.GetColdRollOptionsAsync();
        if (!result.Success || result.Data == null)
        {
            // 选项加载失败时保持"全部"占位（降级为无 Tab）
            _machineTypeOptions = new List<ProcessInfoDto>();
            _sectionTabs = new List<SectionTab> { new SectionTab { Key = "", Display = "全部" } };
            return;
        }
        _machineTypeOptions = result.Data;
        // 顺带把配置表名称并入全局映射，保证单元格/弹窗里的生产模式名不回退硬编码中文
        ProcessOptionsHelper.MergeProcessNameMap(result.Data);
        _sectionTabs = new List<SectionTab> { new SectionTab { Key = "", Display = "全部" } };
        _sectionTabs.AddRange(result.Data.Select(p => new SectionTab
        {
            Key = p.ProcessKey,
            Display = string.IsNullOrWhiteSpace(p.ProcessName) ? p.ProcessKey : p.ProcessName
        }));
        if (_selectedSection != null && !_sectionTabs.Any(t => t.Key == _selectedSection))
            _selectedSection = null;
    }

    // ========== Tab 汇总数据 ==========
    private int _tabSpecCount;
    private decimal _tabTotalWeight;

    // ========== 列定义 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns
    {
        get => _allColumns.Where(c => c.Visible).ToList();
    }

    /// <summary>根据当前视图重建列定义</summary>
    private void RebuildColumnDefs()
    {
        _allColumns = _isSimplifiedView ? GetSimplifiedColumnDefs() : GetDetailColumnDefs();
        foreach (var col in _allColumns)
            col.Visible = true;
    }

    // ========== 视图切换 ==========
    private async Task OnSimplifiedViewChanged(bool val)
    {
        _isSimplifiedView = val;
        RebuildColumnDefs();
        await RestoreColumnVisibilityAsync();
        sortColumn = "ShortDisplay";
        sortDescending = false;
        _scheduleDataLoaded = false; // 切换视图后重新加载排程数据（key 不同）
        _scheduleEdits.Clear();
        if (table != null)
            await table.ReloadServerData();
    }

    /// <summary>
    /// 简化视图聚合：按 (ProcessType, ShortDisplay, ProductStatus) 分组汇总
    /// </summary>
    private List<ColdRollPlanRowDto> BuildSimplifiedView()
    {
        return _allItems
            .GroupBy(x => new { x.ProcessType, x.ShortDisplay, x.ProductStatus })
            .Select(g =>
            {
                var productStatus = g.Key.ProductStatus;
                var row = new ColdRollPlanRowDto
                {
                    ProcessType = g.Key.ProcessType,
                    ShortDisplay = g.Key.ShortDisplay,
                    ProductStatus = productStatus,
                    MergeDisplay = $"{g.Key.ShortDisplay}-{GetProductStatusText(productStatus)}",
                    BatchCount = g.Sum(x => x.BatchCount),
                    WeightProd = g.Sum(x => x.WeightProd),
                    WeightProdUrgent = g.Sum(x => x.WeightProdUrgent),
                    WeightProdUrgentSub = g.Sum(x => x.WeightProdUrgentSub),
                    WeightProdUrgentOther = g.Sum(x => x.WeightProdUrgentOther),
                    WeightWaitNearUrgent = g.Sum(x => x.WeightWaitNearUrgent),
                    WeightWaitNearBackUrgent = g.Sum(x => x.WeightWaitNearBackUrgent),
                    WeightWaitNearOtherUrgent = g.Sum(x => x.WeightWaitNearOtherUrgent),
                    WeightToday = g.Sum(x => x.WeightToday),
                    WeightTomorrow = g.Sum(x => x.WeightTomorrow),
                    WeightDayAfter = g.Sum(x => x.WeightDayAfter),
                    WeightExt3 = g.Sum(x => x.WeightExt3),
                    WeightExt4 = g.Sum(x => x.WeightExt4),
                    WeightExt5 = g.Sum(x => x.WeightExt5),
                    WeightDistant = g.Sum(x => x.WeightDistant),
                    ProdTierMatched = g.Any(x => x.ProdTierMatched),
                    WaitTierMatched = g.Any(x => x.WaitTierMatched),
                };
                row.WeightWaitNear = row.WeightToday + row.WeightTomorrow + row.WeightDayAfter
                    + row.WeightExt3 + row.WeightExt4 + row.WeightExt5;
                row.WeightTotal = row.WeightProd + row.WeightWaitNear + row.WeightDistant;
                return row;
            })
            .ToList();
    }

    // B33: 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "WeightProd", "WeightProdUrgent", "WeightProdUrgentSub", "WeightProdUrgentOther", "WeightWaitNear", "WeightWaitNearUrgent",
        "WeightWaitNearBackUrgent", "WeightWaitNearOtherUrgent",
        "WeightToday", "WeightTomorrow", "WeightDayAfter",
        "WeightExt3", "WeightExt4", "WeightExt5",
        "WeightDistant", "WeightTotal",
    };

    [Inject] private ColdRollPlanService ColdRollSvc { get; set; } = default!;
    [Inject] private ColdRollSpecScheduleService ScheduleSvc { get; set; } = default!;
    [Inject] private ColdRollMachineConfigService MachineConfigSvc { get; set; } = default!;
    [Inject] private ProcessDefinitionService ProcessDefSvc { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private PageStateService PageState { get; set; } = default!;
    [Inject] private ConfigParameterService ConfigSvc { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    protected override async Task OnInitializedAsync()
    {
        RebuildColumnDefs();

        await LoadSummaryNearDaysAsync();
        await LoadMachineTypeOptionsAsync();
        await LoadDailyOutputFallbackAsync();

        var savedState = await PageState.LoadAsync("coldrollplans");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "ShortDisplay";
            sortDescending = savedState.IsDescending;
            _restoredPageIndex = savedState.PageIndex;
            _searchKeyword = savedState.Keyword ?? string.Empty;

            if (savedState.Extras?.ContainsKey("columnVisibility") == true)
            {
                try
                {
                    var raw = savedState.Extras["columnVisibility"];
                    var visibleKeys = JsonSerializer.Deserialize<List<string>>(raw);
                    if (visibleKeys != null)
                    {
                        var visibleSet = new HashSet<string>(visibleKeys);
                        foreach (var col in _allColumns)
                            col.Visible = visibleSet.Contains(col.Key);
                    }
                }
                catch { }
            }

            if (savedState.Extras?.ContainsKey("isSimplifiedView") == true)
            {
                _isSimplifiedView = savedState.Extras["isSimplifiedView"] == "true";
                if (_isSimplifiedView)
                    RebuildColumnDefs();
            }

            RestoreColumnWidths(savedState.Extras);

            if (savedState.Extras?.ContainsKey("selectedSection") == true)
            {
                var savedSection = savedState.Extras["selectedSection"];
                _selectedSection = savedSection == "全部" ? null : savedSection;
                // 悬空校验：配置表已删该生产模式 → 置 null 防筛选无结果（LoadMachineTypeOptionsAsync 亦兜底）
                if (_selectedSection != null && !_sectionTabs.Any(t => t.Key == _selectedSection))
                    _selectedSection = null;
            }

            if (savedState.Extras?.ContainsKey("columnFilters") == true)
            {
                try
                {
                    var raw = savedState.Extras["columnFilters"];
                    var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
                    if (dict != null)
                    {
                        foreach (var kvp in dict)
                            _columnFilters[kvp.Key] = new HashSet<string>(kvp.Value.Split(',', StringSplitOptions.RemoveEmptyEntries));
                    }
                }
                catch { }
            }

        }

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    // 分组标题栏：测量实际列宽 + 同步滚动（每次渲染同步，JS 内部防重复注册）
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await JS.InvokeVoidAsync("initGroupHeaders", "#crp-list-table");
    }

    // ========== 打印选中 ==========
    private readonly HashSet<string> selectedRowKeys = new();

    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedRowKeys.Contains(CurRowKey(i)));
        set
        {
            if (value)
            {
                foreach (var item in _pageItems) selectedRowKeys.Add(CurRowKey(item));
            }
            else
            {
                selectedRowKeys.Clear();
            }
            StateHasChanged();
        }
    }

    private string CurRowKey(ColdRollPlanRowDto row)
        => _isSimplifiedView ? GetSimplifiedRowKey(row) : GetRowKey(row);

    private async Task PrintSelected()
    {
        var rows = _pageItems.Where(i => selectedRowKeys.Contains(CurRowKey(i))).ToList();
        if (rows.Count == 0)
        {
            Snackbar.Add("请先选择要打印的冷轧排程", Severity.Warning);
            return;
        }
        try
        {
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var cols = _visibleColumns;
            var items = new List<Dictionary<string, object>>();
            foreach (var item in rows)
            {
                var edit = _isSchedulingMode ? GetEdit(item) : null;
                var dict = new Dictionary<string, object>();
                foreach (var col in cols)
                {
                    if (_isSchedulingMode && edit != null && col.Key == "CompletionType")
                        dict[col.Key] = GetCompletionTypeEditDisplay(edit.CompletionType);
                    else if (_isSchedulingMode && edit != null && col.Key == "RollType")
                        dict[col.Key] = GetRollTypeEditDisplay(edit.RollType);
                    else if (_isSchedulingMode && edit != null && col.Key == "SchedMachineNo")
                        dict[col.Key] = edit.MachineNo ?? "";
                    else if (_isSchedulingMode && edit != null && col.Key == "DailyOutput")
                        dict[col.Key] = (edit.DailyOutput ?? GetDailyOutputFallback(item.ProcessType))?.ToString("G29") ?? "";
                    else
                        dict[col.Key] = RenderCell(item, col) ?? "";
                }
                items.Add(dict);
            }
            var request = new OrderPrintListRequest
            {
                Title = "冷轧排程计划",
                Items = items,
                Columns = cols.Select(c => c.ToPrintColumnDef()).ToList(),
            };
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.ColdRollPlan}/print-list-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印页脚时间（仅打印可见，点「打印排程汇总」时刷新为当前时间；文案由「系统-打印配置」统一页脚开关决定）</summary>
    private DateTime _printDate = DateTime.Now;

    private async Task OnPrintSummary()
    {
        // 打印排程汇总：克隆 #crp-summary-print-area → 另开纯 HTML 窗口打印（所见即所得、横版）
        // ⚠️ 2026-12-19 由就地 window.print() 迁移：Edge × Debug WASM 下就地打印会触发 media_size 缺陷
        try
        {
            _printDate = DateTime.Now;
            StateHasChanged();
            await Task.Yield();   // 让页脚时间先落到 DOM，再取 HTML
            var html = await JS.InvokeAsync<string>("getElementHtml", "#crp-summary-print-area");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtmlWithStyles", html, "冷轧排程汇总", "landscape");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 排机估算 ==========

    private async Task ToggleMachineEstimate()
    {
        _showMachineEstimate = !_showMachineEstimate;
        if (_showMachineEstimate)
        {
            // 展开时总是重载（后端 60 秒缓存命中则快速返回，避免折叠再展开仍显示旧数据）
            // ⚠️ 必须 await：async 事件处理器每次 await 恢复后自动 StateHasChanged，
            // 否则 fire-and-forget 加载完成后数据不渲染，需等下一次交互才显示（曾误以为依赖排程汇总）
            await LoadMachineEstimateAsync();
        }
    }

    private async Task LoadMachineEstimateAsync()
    {
        try
        {
            _estimateLoading = true;
            _estimateRows = await ColdRollSvc.GetMachineEstimateAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载排机估算失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _estimateLoading = false;
            StateHasChanged();
        }
    }

    private async Task PrintMachineEstimate()
    {
        var html = await JS.InvokeAsync<string>("getTableHtml", "#crp-machine-estimate-table");
        await JS.InvokeVoidAsync("printRawHtml", html, "冷轧排程排机估算");
    }

    // ========== 排程建议 ==========

    private async Task ToggleSuggestion()
    {
        _showSuggestion = !_showSuggestion;
        if (_showSuggestion)
        {
            // 展开时总是重载（后端 60 秒缓存命中则快速返回，避免折叠再展开仍显示旧数据）
            await LoadSuggestionAsync();
        }
    }

    private async Task LoadSuggestionAsync()
    {
        try
        {
            _suggestionLoading = true;
            _suggestionRows = await ColdRollSvc.GetScheduleSuggestionAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载排程建议失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _suggestionLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>排程建议档位显示：None 无计划显"-"，其余走标准中文</summary>
    private static string SuggestionTierText(string v)
        => v == "None" ? "-" : DisplayHelper.GetCompletionTypeText(v);

    /// <summary>组建议流转档显示：5060 拆档显示 [在制 X；成品 Y]，其余显示建议档名（已含中文，如 优先急/顺位急/待料急）</summary>
    private static string SuggestionTierDisplay(ColdRollScheduleSuggestionDto group)
        => group.InProdTier != null && group.FinishedTier != null
            ? $"[在制 {SuggestionTierText(group.InProdTier)}；成品 {SuggestionTierText(group.FinishedTier)}]"
            : group.SuggestedTier;

    /// <summary>重量(kg) → 吨显示（保留 1 位小数，与全站吨位口径一致）</summary>
    private static string TonsText(decimal kg) => (kg / 1000m).ToString("F1");

    /// <summary>
    /// 一键采用排程建议：suggestion Items（suggested 档位 + 保留 MachineNo/DailyOutput/MergeDisplay/Remark）
    /// 转 ColdRollSpecScheduleDto → 与未被覆盖的现有排程行合并 → SaveAllAsync（复用既有保存合并逻辑）
    /// </summary>
    private async Task ApplySuggestionAsync()
    {
        if (!_suggestionRows.Any())
        {
            Snackbar.Add("暂无排程建议可采用", Severity.Info);
            return;
        }

        try
        {
            _suggestionApplying = true;

            var toSaveList = new List<ColdRollSpecScheduleDto>();
            foreach (var group in _suggestionRows)
            {
                foreach (var item in group.Items)
                {
                    // 实际档两侧均为空 = 该规格不在本次流转计划（计划量 0 且非锁定）→ 跳过，由下方合并保留存量行
                    if (string.IsNullOrEmpty(item.ActualCompletionTier) && string.IsNullOrEmpty(item.ActualRollTier)) continue;

                    toSaveList.Add(new ColdRollSpecScheduleDto
                    {
                        ProcessType = item.ProcessType,
                        BilletSpec = item.BilletSpec,
                        RollingSpec = item.RollingSpec,
                        ProductStatus = item.ProductStatus,
                        MachineNo = item.MachineNo,
                        DailyOutput = item.DailyOutput,
                        CompletionType = string.IsNullOrEmpty(item.ActualCompletionTier) ? "None" : item.ActualCompletionTier,
                        RollType = string.IsNullOrEmpty(item.ActualRollTier) ? "None" : item.ActualRollTier,
                        MergeDisplay = item.MergeDisplay,
                        Remark = item.Remark,
                    });
                }
            }

            // 合并未被覆盖的现有排程行（保 save-all 不删未建议维度）
            var existingAll = await ScheduleSvc.GetAllAsync();
            var editedKeys = new HashSet<string>(toSaveList.Select(e =>
                $"{e.ProcessType}|{e.BilletSpec}|{e.RollingSpec}|{e.ProductStatus}"),
                StringComparer.OrdinalIgnoreCase);
            foreach (var existing in existingAll)
            {
                var key = $"{existing.ProcessType}|{existing.BilletSpec}|{existing.RollingSpec}|{existing.ProductStatus}";
                if (!editedKeys.Contains(key))
                    toSaveList.Add(existing);
            }

            await ScheduleSvc.SaveAllAsync(toSaveList);

            _scheduleUpdatedTime = DateTime.Now;
            _scheduleDataLoaded = false; // 保存后重新加载排程数据
            _scheduleEdits.Clear();
            Snackbar.Add("排程建议已采用", Severity.Success);
            if (table != null)
                await table.ReloadServerData();
            if (_showScheduleSummary)
                _scheduleSummaryData = await ColdRollSvc.GetScheduleSummaryAsync(null, _summaryMaxDiff);
            if (_showMachineEstimate)
                await LoadMachineEstimateAsync();
            // 排程建议展开状态同步刷新（建议引擎缓存已被后端失效）
            await LoadSuggestionAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"采用排程建议失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _suggestionApplying = false;
        }
    }

    // ========== 机台数配置（内嵌卡片：排程人员随时维护机台数参数） ==========

    private bool _showMachineConfig = false;
    private bool _machineConfigLoading = false;
    private bool _machineConfigSaving = false;
    private List<ColdRollMachineConfigDto> _machineConfigRows = new();

    // 「单机单日量」显示兜底（仅显示、不落库）：排程未填数据时按冷轧类型取机台数配置的「估算单机日产」
    private Dictionary<string, decimal> _dailyOutputFallbackMap = new(StringComparer.OrdinalIgnoreCase);

    private async Task LoadDailyOutputFallbackAsync()
    {
        try
        {
            var result = await MachineConfigSvc.GetAllAsync();
            if (result.Success && result.Data != null)
            {
                _machineConfigRows = result.Data;
                RebuildDailyOutputFallbackMap();
            }
        }
        catch { /* 兜底数据非关键，静默失败 */ }
    }

    private void RebuildDailyOutputFallbackMap()
    {
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var cfg in _machineConfigRows)
        {
            if (!string.IsNullOrWhiteSpace(cfg.ProcessType) && cfg.EstimatedDailyOutput is > 0)
                map[cfg.ProcessType] = cfg.EstimatedDailyOutput.Value;
        }
        _dailyOutputFallbackMap = map;
    }

    private decimal? GetDailyOutputFallback(string? processType)
        => !string.IsNullOrWhiteSpace(processType) && _dailyOutputFallbackMap.TryGetValue(processType, out var v)
            ? v
            : null;

    private readonly HashSet<int> _machineConfigEditingIds = new();
    private readonly Dictionary<int, MachineConfigEditCache> _machineConfigCache = new();

    /// <summary>机型选项（配置驱动：ProcessDefinitions 冷轧/冷拔生产模式，LoadMachineTypeOptionsAsync 加载）</summary>
    private List<ProcessInfoDto> _machineTypeOptions = new();

    private class MachineConfigEditCache
    {
        public string ProcessType { get; set; } = string.Empty;
        public int OwnedCount { get; set; }
        public int MinMachines { get; set; }
        public int MaxMachines { get; set; }
        public decimal? EstimatedDailyOutput { get; set; }
        public string? Remark { get; set; }
    }

    private static bool IsNewMachineConfig(int id) => id < 0;

    private async Task ToggleMachineConfig()
    {
        _showMachineConfig = !_showMachineConfig;
        if (_showMachineConfig)
        {
            // 展开时重载（后端无缓存，直接查库，改动即时可见）
            await LoadMachineConfigAsync();
        }
    }

    private async Task LoadMachineConfigAsync()
    {
        try
        {
            _machineConfigLoading = true;
            var result = await MachineConfigSvc.GetAllAsync();
            if (result.Success && result.Data != null)
            {
                _machineConfigRows = result.Data;
                RebuildDailyOutputFallbackMap();
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载机台数配置失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载机台数配置失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _machineConfigLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>保存/删除后重载列表，并刷新已展开的排机估算/排程建议（后端已失效对应缓存）</summary>
    private async Task RefreshMachineConfigAsync()
    {
        await LoadMachineConfigAsync();
        ApplyScheduleToItems();
        if (_showMachineEstimate)
            await LoadMachineEstimateAsync();
        if (_showSuggestion)
            await LoadSuggestionAsync();
    }

    private void AddMachineConfigNew()
    {
        var hash = DateTime.Now.Ticks.GetHashCode();
        var newId = hash < 0 ? hash : -hash - 1;
        var newItem = new ColdRollMachineConfigDto
        {
            Id = newId,
            ProcessType = _machineTypeOptions.FirstOrDefault()?.ProcessKey ?? "",
            OwnedCount = 0,
            MinMachines = 0,
            MaxMachines = 0,
        };
        _machineConfigRows.Insert(0, newItem);
        StartMachineConfigEdit(newItem);
        StateHasChanged();
    }

    private void StartMachineConfigEdit(ColdRollMachineConfigDto item)
    {
        if (!_machineConfigEditingIds.Add(item.Id)) return;
        _machineConfigCache[item.Id] = new MachineConfigEditCache
        {
            ProcessType = item.ProcessType,
            OwnedCount = item.OwnedCount,
            MinMachines = item.MinMachines,
            MaxMachines = item.MaxMachines,
            EstimatedDailyOutput = item.EstimatedDailyOutput,
            Remark = item.Remark,
        };
    }

    private void CancelMachineConfigEdit(ColdRollMachineConfigDto item)
    {
        _machineConfigEditingIds.Remove(item.Id);
        _machineConfigCache.Remove(item.Id);
        if (IsNewMachineConfig(item.Id))
            _machineConfigRows.Remove(item);
        StateHasChanged();
    }

    private async Task SaveMachineConfigEdit(ColdRollMachineConfigDto item)
    {
        if (!_machineConfigCache.TryGetValue(item.Id, out var cache)) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(cache.ProcessType)) errors.Add("机型不能为空");
        if (cache.OwnedCount < 0 || cache.MinMachines < 0 || cache.MaxMachines < 0) errors.Add("机台数不能为负");
        if (cache.MinMachines > cache.MaxMachines) errors.Add("最小机台数不能大于最大机台数");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _machineConfigSaving = true;
        StateHasChanged();

        try
        {
            var dto = new ColdRollMachineConfigDto
            {
                Id = IsNewMachineConfig(item.Id) ? 0 : item.Id,
                ProcessType = cache.ProcessType,
                OwnedCount = cache.OwnedCount,
                MinMachines = cache.MinMachines,
                MaxMachines = cache.MaxMachines,
                EstimatedDailyOutput = cache.EstimatedDailyOutput,
                Remark = cache.Remark,
            };

            var result = await MachineConfigSvc.SaveAsync(dto);
            if (result.Success)
            {
                _machineConfigEditingIds.Remove(item.Id);
                _machineConfigCache.Remove(item.Id);
                Snackbar.Add("机台数配置已保存", Severity.Success);
                await RefreshMachineConfigAsync();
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
            _machineConfigSaving = false;
            StateHasChanged();
        }
    }

    private async Task DeleteMachineConfigEdit(ColdRollMachineConfigDto item)
    {
        if (IsNewMachineConfig(item.Id))
        {
            _machineConfigRows.Remove(item);
            StateHasChanged();
            return;
        }

        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除机型 \"{ProcessDisplayHelper.GetProcessNameText(item.ProcessType)}\" 的机台数配置吗？",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error,
        });
        var dialogResult = await dialog.Result;
        if (dialogResult.Canceled) return;

        try
        {
            var result = await MachineConfigSvc.DeleteAsync(item.Id);
            if (result.Success)
            {
                Snackbar.Add("机台数配置已删除", Severity.Success);
                await RefreshMachineConfigAsync();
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

    // ========== 列显隐 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SavePageStateAsync();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SavePageStateAsync();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await SavePageStateAsync();
    }

    private async Task ResetColumnDisplay()
    {
        // 重置只恢复显隐与顺序，保留用户列宽（2026-12-24）
        var prevWidths = _allColumns
            .Where(c => !string.IsNullOrWhiteSpace(c.UserWidth))
            .ToDictionary(c => c.Key, c => c.UserWidth!, StringComparer.OrdinalIgnoreCase);
        RebuildColumnDefs(); // 全列可见（保持当前视图：明细/简化）
        foreach (var col in _allColumns)
        {
            if (prevWidths.TryGetValue(col.Key, out var w))
                col.UserWidth = w;
        }
        var savedState = await PageState.LoadAsync("coldrollplans");
        if (savedState != null)
        {
            savedState.Extras?.Remove("columnVisibility");
            savedState.Extras?.Remove("columnWidths");
            if (savedState.Extras != null && prevWidths.Count > 0)
                savedState.Extras["columnWidths"] = JsonSerializer.Serialize(prevWidths);
            await PageState.SaveAsync("coldrollplans", savedState);
        }
        if (table != null)
            await table.ReloadServerData();
    }

    private async Task RestoreColumnVisibilityAsync()
    {
        var savedState = await PageState.LoadAsync("coldrollplans");
        if (savedState?.Extras?.ContainsKey("columnVisibility") == true)
        {
            try
            {
                var raw = savedState.Extras["columnVisibility"];
                var visibleKeys = JsonSerializer.Deserialize<List<string>>(raw);
                if (visibleKeys != null)
                {
                    var visibleSet = new HashSet<string>(visibleKeys);
                    foreach (var col in _allColumns)
                        col.Visible = visibleSet.Contains(col.Key);
                }
            }
            catch { }
        }
        RestoreColumnWidths(savedState?.Extras);
    }

    private void RestoreColumnWidths(Dictionary<string, string>? extras)
    {
        if (extras?.ContainsKey("columnWidths") != true) return;
        try
        {
            var widths = JsonSerializer.Deserialize<Dictionary<string, string>>(extras["columnWidths"]);
            if (widths == null) return;
            foreach (var col in _allColumns)
            {
                if (widths.TryGetValue(col.Key, out var w) && !string.IsNullOrWhiteSpace(w))
                    col.UserWidth = w;
            }
        }
        catch { }
    }

    // ========== 排程模式 ==========

    /// <summary>获取行唯一键（明细模式）</summary>
    private static string GetRowKey(ColdRollPlanRowDto row)
        => $"{row.ProcessType}|{row.BilletSpec}|{row.RollingSpec}|{row.ProductStatus}";

    /// <summary>获取行唯一键（简化模式）</summary>
    private static string GetSimplifiedRowKey(ColdRollPlanRowDto row)
        => $"{row.ProcessType}|{row.ShortDisplay}|{row.ProductStatus}";

    /// <summary>获取行排程编辑数据（自动创建条目到字典，确保 @bind-Value 绑定稳定）</summary>
    private ScheduleEditData GetEdit(ColdRollPlanRowDto row)
    {
        var key = _isSimplifiedView ? GetSimplifiedRowKey(row) : GetRowKey(row);
        if (!_scheduleEdits.TryGetValue(key, out var edit))
        {
            edit = new ScheduleEditData { MachineNo = "" };
            _scheduleEdits[key] = edit;
        }
        return edit;
    }

    /// <summary>加载已有排程数据到 _scheduleEdits</summary>
    private async Task LoadExistingScheduleDataAsync(List<ColdRollPlanRowDto> items)
    {
        if (!items.Any()) return;

        _scheduleEdits.Clear();

        var existing = await ScheduleSvc.GetAllAsync();
        _scheduleUpdatedTime = existing.Count > 0
            ? existing.Max(e => e.UpdatedTime)
            : DateTime.Now;
        var existingLookup = existing.ToDictionary(
            e => $"{e.ProcessType}|{e.BilletSpec}|{e.RollingSpec}|{e.ProductStatus}",
            StringComparer.OrdinalIgnoreCase);

        if (_isSimplifiedView)
        {
            foreach (var item in items)
            {
                var simKey = GetSimplifiedRowKey(item);
                var matchingDetails = _rawAllItems
                    .Where(x => GetSimplifiedRowKey(x) == simKey).ToList();

                ScheduleEditData? edit = null;
                foreach (var detail in matchingDetails)
                {
                    var dk = GetRowKey(detail);
                    if (existingLookup.TryGetValue(dk, out var sched))
                    {
                        edit = new ScheduleEditData
                        {
                            MachineNo = item.WeightWaitNear > 0 && !string.IsNullOrEmpty(sched.RollType) && sched.RollType != "None"
                                ? (sched.MachineNo ?? "")
                                : "",
                            DailyOutput = sched.DailyOutput,
                            CompletionType = (item.WeightProd > 0 || item.WeightWaitNear > 0) ? sched.CompletionType : "None",
                            RollType = item.WeightWaitNear > 0 ? sched.RollType : "None",
                        };
                        break;
                    }
                }
                _scheduleEdits[simKey] = edit ?? new ScheduleEditData
                {
                    MachineNo = "",
                };
            }
        }
        else
        {
            foreach (var item in items)
            {
                var key = GetRowKey(item);
                if (existingLookup.TryGetValue(key, out var schedule))
                {
                    _scheduleEdits[key] = new ScheduleEditData
                    {
                        MachineNo = item.WeightWaitNear > 0 && !string.IsNullOrEmpty(schedule.RollType) && schedule.RollType != "None"
                            ? (schedule.MachineNo ?? "")
                            : "",
                        DailyOutput = schedule.DailyOutput,
                        CompletionType = (item.WeightProd > 0 || item.WeightWaitNear > 0) ? schedule.CompletionType : "None",
                        RollType = item.WeightWaitNear > 0 ? schedule.RollType : "None",
                    };
                }
                else
                {
                    _scheduleEdits[key] = new ScheduleEditData
                    {
                        MachineNo = "",
                    };
                }
            }
        }
    }

    /// <summary>将排程值回填到 DTO 项（支持排序/筛选/文本显示）</summary>
    private void ApplyScheduleToItems()
    {
        foreach (var item in _allItems)
        {
            var key = _isSimplifiedView ? GetSimplifiedRowKey(item) : GetRowKey(item);
            if (_scheduleEdits.TryGetValue(key, out var edit))
            {
                item.CompletionType = edit.CompletionType;
                item.RollType = edit.RollType;
                item.SchedMachineNo = edit.MachineNo;
                // 仅显示兜底：排程未填单机单日量 → 按冷轧类型取机台数配置「估算单机日产」显示（不落库）
                item.DailyOutput = edit.DailyOutput ?? GetDailyOutputFallback(item.ProcessType);
            }
            else
            {
                item.DailyOutput ??= GetDailyOutputFallback(item.ProcessType);
            }
        }
    }

    /// <summary>进入排程模式</summary>
    private async Task EnterSchedulingModeAsync()
    {
        if (!_allItems.Any()) return;

        if (_scheduleEdits.Count == 0)
            await LoadExistingScheduleDataAsync(_allItems);

        _isSchedulingMode = true;
        StateHasChanged();
    }

    /// <summary>保存排程</summary>
    private async Task SaveScheduleAsync()
    {
        if (!_scheduleEdits.Any())
        {
            _isSchedulingMode = false;
            return;
        }

        try
        {
            // 简化模式：展开到明细级别
            var toSave = _scheduleEdits;
            if (_isSimplifiedView)
            {
                toSave = new Dictionary<string, ScheduleEditData>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in _scheduleEdits)
                {
                    var parts = kvp.Key.Split('|');
                    var simProcessType = parts[0];
                    var simShortDisplay = parts[1];
                    var simProductStatus = parts[2];

                    var matchingDetails = _rawAllItems.Where(x =>
                        x.ProcessType == simProcessType &&
                        x.ShortDisplay == simShortDisplay &&
                        string.Equals(x.ProductStatus, simProductStatus, StringComparison.OrdinalIgnoreCase)).ToList();

                    foreach (var detail in matchingDetails)
                    {
                        toSave[GetRowKey(detail)] = kvp.Value;
                    }
                }
            }

            var toSaveList = new List<ColdRollSpecScheduleDto>();

            // 1. 加载全部现有排程记录（保留未在当前视图中的排程数据，避免 Tab 筛选导致数据丢失）
            var existingAll = await ScheduleSvc.GetAllAsync();
            var existingKeys = new HashSet<string>(existingAll.Select(e =>
                $"{e.ProcessType}|{e.BilletSpec}|{e.RollingSpec}|{e.ProductStatus}"),
                StringComparer.OrdinalIgnoreCase);

            // 2. 当前编辑的视图数据
            var editedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in toSave)
            {
                editedKeys.Add(kvp.Key);
                var parts = kvp.Key.Split('|');
                toSaveList.Add(new ColdRollSpecScheduleDto
                {
                    ProcessType = parts[0],
                    BilletSpec = parts[1],
                    RollingSpec = parts[2],
                    ProductStatus = parts[3],
                    MachineNo = string.IsNullOrWhiteSpace(kvp.Value.MachineNo) ? null : kvp.Value.MachineNo,
                    DailyOutput = kvp.Value.DailyOutput,
                    CompletionType = kvp.Value.CompletionType,
                    RollType = kvp.Value.RollType,
                });
            }

            // 3. 合并未编辑的现有记录（不在编辑范围内的保留原值）
            foreach (var existing in existingAll)
            {
                var key = $"{existing.ProcessType}|{existing.BilletSpec}|{existing.RollingSpec}|{existing.ProductStatus}";
                if (!editedKeys.Contains(key))
                    toSaveList.Add(existing);
            }

            await ScheduleSvc.SaveAllAsync(toSaveList);

            _scheduleUpdatedTime = DateTime.Now;
            _isSchedulingMode = false;
            _scheduleEdits.Clear();
            _scheduleDataLoaded = false; // 保存后重新加载排程数据
            Snackbar.Add("排程已保存", Severity.Success);
            if (table != null)
                await table.ReloadServerData();
            if (_showScheduleSummary)
            {
                _scheduleSummaryData = await ColdRollSvc.GetScheduleSummaryAsync(null, _summaryMaxDiff);
            }
            // 排程变更会失效后端排机估算缓存，展开状态下同步刷新
            if (_showMachineEstimate)
            {
                await LoadMachineEstimateAsync();
            }
            // 排程建议展开状态同步刷新
            if (_showSuggestion)
            {
                await LoadSuggestionAsync();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"保存排程失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>取消排程</summary>
    private void CancelSchedule()
    {
        _isSchedulingMode = false;
        _scheduleEdits.Clear();
        StateHasChanged();
    }

    // ========== 排程编辑 ==========

    /// <summary>在轧要求下拉闭合显示：无计划显示"-"，其余走标准中文</summary>
    private static string GetCompletionTypeEditDisplay(string v)
        => v == "None" ? "-" : DisplayHelper.GetCompletionTypeText(v);

    /// <summary>待轧要求下拉闭合显示：无计划显示"-"，其余走标准中文</summary>
    private static string GetRollTypeEditDisplay(string v)
        => v == "None" ? "-" : DisplayHelper.GetRollTypeText(v);

    private void OnCompletionTypeEdit(ScheduleEditData edit, string value)
    {
        edit.CompletionType = value;
    }

    private void OnRollTypeEdit(ScheduleEditData edit, string value)
    {
        edit.RollType = value;
    }

    // ========== 排程汇总 ==========

    /// <summary>排程汇总始终按全部工段计算，显示时按当前工段过滤</summary>
    private List<ColdRollPlanSummaryDto> _displaySummaryData =>
        string.IsNullOrEmpty(_selectedSection)
            ? _scheduleSummaryData
            : _scheduleSummaryData.Where(x => x.ProcessType == (ProcessKeys.ToKey(_selectedSection) ?? _selectedSection)).ToList();

    /// <summary>排程汇总重量显示：0 不显示（视觉降噪），其余取整</summary>
    private static string WeightText(decimal v) => v == 0m ? "" : ((int)v).ToString();

    /// <summary>排机估算流转总量显示：总量（在轧；待轧），如 137518（在37518；待100000）；0 不显示</summary>
    private static string FlowTotalText(ColdRollMachineEstimateDto r)
    {
        if (r.FlowTotalWeight == 0m) return "";
        return $"{((int)r.FlowTotalWeight)}（在{((int)r.InRollWeight)}；待{((int)r.WaitRollWeight)}）";
    }

    private async Task ToggleScheduleSummaryAsync()
    {
        if (_showScheduleSummary)
        {
            _showScheduleSummary = false;
            return;
        }

        try
        {
            _summaryLoading = true;
            // 始终传 null（全部工段），显示时按当前工段过滤
            _scheduleSummaryData = await ColdRollSvc.GetScheduleSummaryAsync(null, _summaryMaxDiff);
            _showScheduleSummary = true;
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载排程汇总失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _summaryLoading = false;
        }
    }


    private async Task OnSummaryMaxDiffChanged(int? maxDiff)
    {
        _summaryMaxDiff = maxDiff;
        if (_showScheduleSummary)
        {
            _summaryLoading = true;
            // 始终传 null（全部工段）
            _scheduleSummaryData = await ColdRollSvc.GetScheduleSummaryAsync(null, _summaryMaxDiff);
            _summaryLoading = false;
        }
    }

    /// <summary>加载排程窗口天数（SchedulingThreshold/ColdRollNearDays，默认 6）</summary>
    private async Task LoadSummaryNearDaysAsync()
    {
        try
        {
            var r = await ConfigSvc.GetConfigMapAsync(SchedulingThresholdKeys.Category);
            if (r.Success && r.Data != null
                && r.Data.TryGetValue(SchedulingThresholdKeys.ColdRollNearDaysKey, out var v))
            {
                _summaryNearDays = SchedulingThresholdKeys.ResolveColdRollNearDays(v);
            }
        }
        catch
        {
            // 读取失败保持默认 6 天
        }
    }

    /// <summary>完工要求中文显示（无计划时返回空）</summary>
    private static string GetCompletionTypeText(string ct) => DisplayHelper.GetCompletionTypeText(ct);

    /// <summary>排程类型中文显示（无计划时返回空）</summary>
    private static string GetRollTypeText(string rollType) => DisplayHelper.GetRollTypeText(rollType);

    // ========== Tab 切换 ==========
    private async Task OnSectionTabChanged(string? section)
    {
        _selectedSection = section;
        _scheduleDataLoaded = false;
        _scheduleEdits.Clear();
        if (table != null)
            await table.ReloadServerData();
        // 排程汇总打开时无需重新请求，_displaySummaryData 自动按当前工段过滤
    }

    // ========== 排序 ==========
    private async Task ToggleSort(string key)
    {
        if (sortColumn == key)
            sortDescending = !sortDescending;
        else
        {
            sortColumn = key;
            sortDescending = false;
        }
        await SavePageStateAsync();
        if (table != null)
            await table.ReloadServerData();
    }

    // ========== 模糊搜索 ==========
    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null)
            await table.ReloadServerData();
    }

    /// <summary>模糊搜索：对列表展示文本做不区分大小写包含匹配</summary>
    private static bool MatchesKeyword(ColdRollPlanRowDto item, string keyword)
    {
        var texts = new[]
        {
            item.ProcessType,
            ProcessDisplayHelper.GetProcessNameText(item.ProcessType),
            item.BilletSpec,
            item.RollingSpec,
            item.ProductStatus,
            GetProductStatusText(item.ProductStatus),
            item.MergeDisplay,
            item.ShortDisplay,
            item.MachineNo,
            item.SchedMachineNo,
            item.ProdTierMatched ? GetCompletionTypeText(item.CompletionType) : "",
            item.WaitTierMatched ? GetRollTypeText(item.RollType) : "",
        };
        return texts.Any(t => !string.IsNullOrEmpty(t) && t.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    // ========== 筛选和排序 ==========
    private void ApplyFiltersAndSort()
    {
        var filtered = _allItems.AsEnumerable();

        // ExcelFilter 列筛选
        foreach (var kvp in _columnFilters)
        {
            var filterValues = kvp.Value;
            if (filterValues.Count == 0) continue;
            filtered = filtered.Where(x => filterValues.Contains(GetFilterValue(x, kvp.Key)));
        }

        // 模糊搜索（匹配列表展示文本）
        var keyword = _searchKeyword?.Trim();
        if (!string.IsNullOrEmpty(keyword))
            filtered = filtered.Where(x => MatchesKeyword(x, keyword));

        // 内存排序
        filtered = sortColumn switch
        {
            "ProcessType" => sortDescending
                ? filtered.OrderByDescending(x => x.ProcessType)
                : filtered.OrderBy(x => x.ProcessType),
            "BilletSpec" => sortDescending
                ? filtered.OrderByDescending(x => x.BilletSpec)
                : filtered.OrderBy(x => x.BilletSpec),
            "RollingSpec" => sortDescending
                ? filtered.OrderByDescending(x => x.RollingSpec)
                : filtered.OrderBy(x => x.RollingSpec),
            "ProductStatus" => sortDescending
                ? filtered.OrderByDescending(x => x.ProductStatus)
                : filtered.OrderBy(x => x.ProductStatus),
            "MergeDisplay" => sortDescending
                ? filtered.OrderByDescending(x => x.MergeDisplay)
                : filtered.OrderBy(x => x.MergeDisplay),
            "ShortDisplay" => sortDescending
                ? filtered.OrderByDescending(x => x.ShortDisplay)
                : filtered.OrderBy(x => x.ShortDisplay),
            "WeightProd" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightProd)
                : filtered.OrderBy(x => x.WeightProd),
            "WeightProdUrgent" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightProdUrgent)
                : filtered.OrderBy(x => x.WeightProdUrgent),
            "WeightProdUrgentSub" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightProdUrgentSub)
                : filtered.OrderBy(x => x.WeightProdUrgentSub),
            "WeightWaitNear" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightWaitNear)
                : filtered.OrderBy(x => x.WeightWaitNear),
            "WeightWaitNearUrgent" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightWaitNearUrgent)
                : filtered.OrderBy(x => x.WeightWaitNearUrgent),
            "WeightToday" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightToday)
                : filtered.OrderBy(x => x.WeightToday),
            "WeightTomorrow" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightTomorrow)
                : filtered.OrderBy(x => x.WeightTomorrow),
            "WeightDayAfter" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightDayAfter)
                : filtered.OrderBy(x => x.WeightDayAfter),
            "WeightExt3" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightExt3)
                : filtered.OrderBy(x => x.WeightExt3),
            "WeightExt4" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightExt4)
                : filtered.OrderBy(x => x.WeightExt4),
            "WeightExt5" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightExt5)
                : filtered.OrderBy(x => x.WeightExt5),
            "WeightDistant" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightDistant)
                : filtered.OrderBy(x => x.WeightDistant),
            "WeightTotal" => sortDescending
                ? filtered.OrderByDescending(x => x.WeightTotal)
                : filtered.OrderBy(x => x.WeightTotal),
            "MachineNo" => sortDescending
                ? filtered.OrderByDescending(x => x.MachineNo ?? "")
                : filtered.OrderBy(x => x.MachineNo ?? ""),
            "CompletionType" => sortDescending
                ? filtered.OrderByDescending(x => x.CompletionType ?? "")
                : filtered.OrderBy(x => x.CompletionType ?? ""),
            "RollType" => sortDescending
                ? filtered.OrderByDescending(x => x.RollType ?? "")
                : filtered.OrderBy(x => x.RollType ?? ""),
            "SchedMachineNo" => sortDescending
                ? filtered.OrderByDescending(x => x.SchedMachineNo ?? "")
                : filtered.OrderBy(x => x.SchedMachineNo ?? ""),
            "DailyOutput" => sortDescending
                ? filtered.OrderByDescending(x => x.DailyOutput)
                : filtered.OrderBy(x => x.DailyOutput),
            _ => filtered.OrderBy(x => x.ProcessType)
        };

        _pageItems = filtered.ToList();
    }

    // ========== 加载数据 ==========
    private async Task<TableData<ColdRollPlanRowDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;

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
            var data = await ColdRollSvc.GetPlanAsync(_selectedSection);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<ColdRollPlanRowDto> { Items = _pageItems, TotalItems = _totalCount };

            _rawAllItems = data;     // 保存原始明细数据（简化排程展开用）
            _allItems = data;

            // 简化视图时按外径跨度聚合
            if (_isSimplifiedView)
                _allItems = BuildSimplifiedView();

            // 首次加载时预填排程数据
            if (!_scheduleDataLoaded && _allItems.Any())
            {
                await LoadExistingScheduleDataAsync(_allItems);
                _scheduleDataLoaded = true;
            }

            // 将排程值回填到 DTO 项（支持排序/筛选）
            ApplyScheduleToItems();

            // 构建筛选上下文
            BuildFilterOptionsFromData();

            ApplyFiltersAndSort();

            // 统计数据
            _tabSpecCount = _allItems.Count;
            _tabTotalWeight = _allItems.Sum(r => r.WeightTotal);

            // 客户端分页
            _totalCount = _pageItems.Count;
            var skip = state.Page * state.PageSize;
            var pageData = _pageItems.Skip(skip).Take(state.PageSize).ToList();
            _pageItems = pageData;
            _currentPageIndex = state.Page + 1;
            selectedRowKeys.Clear();

            // 计算页脚小计（当前页）
            ComputePageSums();

            await SavePageStateAsync();

            return new TableData<ColdRollPlanRowDto>
            {
                Items = _pageItems,
                TotalItems = _totalCount,
            };
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载冷轧计划数据失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            return new TableData<ColdRollPlanRowDto>
            {
                Items = new List<ColdRollPlanRowDto>(),
                TotalItems = 0,
            };
        }
    }

    // ========== 列定义 ==========
    private static List<ColumnDef> GetDetailColumnDefs()
    {
        var g1 = new List<ColumnDef>
        {
            new() { Key = "ShortDisplay",  Label = "简化",       Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "ProcessType",   Label = "冷轧类型",   Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "BilletSpec",    Label = "轧坯规格",   Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "RollingSpec",   Label = "轧制规格",   Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "ProductStatus", Label = "产类",       Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "MergeDisplay",  Label = "合并",       Width = "60", GroupKey = 1, GroupName = "规格信息" },
        };

        var g2 = new List<ColumnDef>
        {
            new() { Key = "MachineNo",          Label = "在轧单位或设备",     Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProd",         Label = "在轧",        Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgent",   Label = "在轧(优先急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgentSub",  Label = "在轧(顺位急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgentOther", Label = "在轧(待料急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
        };

        var g3 = new List<ColumnDef>
        {
            new() { Key = "WeightWaitNear",          Label = "近日待轧",          Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearUrgent",    Label = "近日待轧(优先急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearBackUrgent", Label = "近日待轧(顺位急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearOtherUrgent", Label = "近日待轧(待料急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
        };

        var g4 = new List<ColumnDef>
        {
            new() { Key = "WeightToday",    Label = "待轧今日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightTomorrow", Label = "待轧明日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightDayAfter", Label = "待轧后日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt3",     Label = "待轧延3",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt4",     Label = "待轧延4",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt5",     Label = "待轧延5",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightDistant",  Label = "远日量",    Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
        };

        var g5 = new List<ColumnDef>
        {
            new() { Key = "WeightTotal",    Label = "工艺总量",  Width = "60", GroupKey = 5, GroupName = "合计" },
        };

        var g6 = new List<ColumnDef>
        {
            new() { Key = "CompletionType", Label = "在轧要求", Width = "60",  GroupKey = 6, GroupName = "排程设置", FilterType = "enum", EnumOptions = DisplayHelper.GetCompletionTypeOptions() },
            new() { Key = "RollType",       Label = "待轧要求", Width = "60",  GroupKey = 6, GroupName = "排程设置", FilterType = "enum", EnumOptions = DisplayHelper.GetRollTypeOptions() },
            new() { Key = "SchedMachineNo", Label = "待轧单位或设备", Width = "60", GroupKey = 6, GroupName = "排程设置", FilterType = "string" },
            new() { Key = "DailyOutput",    Label = "单机日量kg/天", Width = "60", GroupKey = 6, GroupName = "排程设置" },
        };

        return g1.Concat(g2).Concat(g3).Concat(g4).Concat(g5).Concat(g6).ToList();
    }

    private static List<ColumnDef> GetSimplifiedColumnDefs()
    {
        var g1 = new List<ColumnDef>
        {
            new() { Key = "ShortDisplay",  Label = "外径跨度",  Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "ProcessType",   Label = "冷轧类型",  Width = "60", GroupKey = 1, GroupName = "规格信息" },
            new() { Key = "ProductStatus", Label = "产类",      Width = "60", GroupKey = 1, GroupName = "规格信息" },
        };

        var g2 = new List<ColumnDef>
        {
            new() { Key = "MachineNo",          Label = "在轧单位或设备",     Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProd",         Label = "在轧",        Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgent",   Label = "在轧(优先急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgentSub",  Label = "在轧(顺位急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
            new() { Key = "WeightProdUrgentOther", Label = "在轧(待料急)", Width = "60", GroupKey = 2, GroupName = "近日在轧" },
        };

        var g3 = new List<ColumnDef>
        {
            new() { Key = "WeightWaitNear",          Label = "近日待轧",          Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearUrgent",    Label = "近日待轧(优先急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearBackUrgent", Label = "近日待轧(顺位急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
            new() { Key = "WeightWaitNearOtherUrgent", Label = "近日待轧(待料急)", Width = "60", GroupKey = 3, GroupName = "近日待轧" },
        };

        var g4 = new List<ColumnDef>
        {
            new() { Key = "WeightToday",    Label = "待轧今日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightTomorrow", Label = "待轧明日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightDayAfter", Label = "待轧后日", Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt3",     Label = "待轧延3",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt4",     Label = "待轧延4",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightExt5",     Label = "待轧延5",  Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
            new() { Key = "WeightDistant",  Label = "远日量",    Width = "60",  GroupKey = 4, GroupName = "待轧分布" },
        };

        var g5 = new List<ColumnDef>
        {
            new() { Key = "WeightTotal",    Label = "工艺总量",  Width = "60", GroupKey = 5, GroupName = "合计" },
        };

        var g6 = new List<ColumnDef>
        {
            new() { Key = "CompletionType", Label = "在轧要求", Width = "60",  GroupKey = 6, GroupName = "排程设置", FilterType = "enum", EnumOptions = DisplayHelper.GetCompletionTypeOptions() },
            new() { Key = "RollType",       Label = "待轧要求", Width = "60",  GroupKey = 6, GroupName = "排程设置", FilterType = "enum", EnumOptions = DisplayHelper.GetRollTypeOptions() },
            new() { Key = "SchedMachineNo", Label = "待轧单位或设备", Width = "60", GroupKey = 6, GroupName = "排程设置", FilterType = "string" },
            new() { Key = "DailyOutput",    Label = "单机日量kg/天", Width = "60", GroupKey = 6, GroupName = "排程设置" },
        };

        return g1.Concat(g2).Concat(g3).Concat(g4).Concat(g5).Concat(g6).ToList();
    }

    // ========== 单元格渲染 ==========
    private string RenderCell(ColdRollPlanRowDto item, ColumnDef col)
    {
        // 在轧/待轧要求仅在实际批次命中排程档位（在档）时显示，否则留空——人工可区分哪些规格在本次排程计划内
        if (col.Key == "CompletionType") return item.ProdTierMatched ? GetCompletionTypeText(item.CompletionType) : "";
        if (col.Key == "RollType") return item.WaitTierMatched ? GetRollTypeText(item.RollType) : "";
        if (col.Key == "SchedMachineNo") return item.SchedMachineNo ?? "";
        if (col.Key == "DailyOutput") return item.DailyOutput?.ToString("G29") ?? "";

        return col.Key switch
        {
            "ProductStatus" => GetProductStatusText(item.ProductStatus),
            "WeightProd" or "WeightProdUrgent" or "WeightProdUrgentSub" or "WeightProdUrgentOther" or "WeightWaitNear" or "WeightWaitNearUrgent"
                or "WeightWaitNearBackUrgent" or "WeightWaitNearOtherUrgent"
                or "WeightToday" or "WeightTomorrow" or "WeightDayAfter"
                or "WeightExt3" or "WeightExt4" or "WeightExt5"
                or "WeightDistant" or "WeightTotal" => GetWeightDisplay(col, item),
            _ => GetStringValue(item, col.Key),
        };
    }

    /// <summary>产类 Key → 显示文本（成品/在制品）</summary>
    private static string GetProductStatusText(string status) => status switch
    {
        ProductStatuses.Finished => "成品",
        ProductStatuses.InProgress => "在制品",
        _ => "-",
    };

    private static string GetCellExtraClass(ColumnDef col)
    {
        return col.Key switch
        {
            "WeightProdUrgent" or "WeightProdUrgentSub" or "WeightProdUrgentOther" or "WeightWaitNearUrgent" or "WeightWaitNearBackUrgent" or "WeightWaitNearOtherUrgent" => "urgent-cell",
            _ => "",
        };
    }

    private static string GetWeightDisplay(ColumnDef col, ColdRollPlanRowDto item)
    {
        var val = col.Key switch
        {
            "WeightProd" => item.WeightProd,
            "WeightProdUrgent" => item.WeightProdUrgent,
            "WeightProdUrgentSub" => item.WeightProdUrgentSub,
            "WeightProdUrgentOther" => item.WeightProdUrgentOther,
            "WeightWaitNear" => item.WeightWaitNear,
            "WeightWaitNearUrgent" => item.WeightWaitNearUrgent,
            "WeightWaitNearBackUrgent" => item.WeightWaitNearBackUrgent,
            "WeightWaitNearOtherUrgent" => item.WeightWaitNearOtherUrgent,
            "WeightToday" => item.WeightToday,
            "WeightTomorrow" => item.WeightTomorrow,
            "WeightDayAfter" => item.WeightDayAfter,
            "WeightExt3" => item.WeightExt3,
            "WeightExt4" => item.WeightExt4,
            "WeightExt5" => item.WeightExt5,
            "WeightDistant" => item.WeightDistant,
            "WeightTotal" => item.WeightTotal,
            _ => 0m,
        };
        return val == 0 ? "" : ((int)val).ToString();
    }

    private static string GetStringValue(ColdRollPlanRowDto item, string key)
    {
        return key switch
        {
            "ProcessType" => ProcessDisplayHelper.GetProcessNameText(item.ProcessType),
            "BilletSpec" => item.BilletSpec,
            "RollingSpec" => item.RollingSpec,
            "MergeDisplay" => item.MergeDisplay,
            "ShortDisplay" => item.ShortDisplay,
            "MachineNo" => item.MachineNo ?? "",
            _ => "",
        };
    }

    // ========== 分组标题 ==========
    private List<(string GroupName, int TotalWidth, string CssClass)> GetGroupHeaders()
    {
        var groups = new List<(string GroupName, int TotalWidth, string CssClass)>();
        // 选择列占位（40px），对齐表格最左侧的 checkbox 列（打印选中引入；参照 ProductionRecords）
        groups.Add(("", 40, ""));
        var currentGroup = (Name: "", Width: 0, GroupKey: (int?)null);

        foreach (var col in _visibleColumns)
        {
            if (col.GroupKey == null) continue;
            var colWidth = col.GetEffectiveWidthPx(60);
            var groupName = col.GroupName ?? "";

            if (groupName != currentGroup.Name)
            {
                if (currentGroup.Width > 0)
                {
                    groups.Add((currentGroup.Name, currentGroup.Width, GetHeaderGroupCss(currentGroup.GroupKey, true)));
                }
                currentGroup = (groupName, colWidth, col.GroupKey);
            }
            else
            {
                currentGroup.Width += colWidth;
            }
        }

        if (currentGroup.Width > 0)
        {
            groups.Add((currentGroup.Name, currentGroup.Width, GetHeaderGroupCss(currentGroup.GroupKey, true)));
        }

        return groups;
    }

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1",
            2 => "col-g2",
            3 => "col-g3",
            4 => "col-g4",
            5 => "col-g5",
            6 => "col-g6",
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
            3 => "col-g3-cell",
            4 => "col-g4-cell",
            5 => "col-g5-cell",
            6 => "col-g6-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }


    // ========== 页脚汇总 ==========
    private void ComputePageSums()
    {
        _pageSums = new Dictionary<string, string>();
        if (_pageItems.Count == 0) return;

        foreach (var key in _summableColumnKeys)
        {
            // 逐行按单元格显示口径（(int) 截断、0 显示空）累加，避免「先求和再截断」与显示不一致
            int sum = 0;
            foreach (var item in _pageItems)
            {
                var val = key switch
                {
                    "WeightProd" => item.WeightProd,
                    "WeightProdUrgent" => item.WeightProdUrgent,
                    "WeightProdUrgentSub" => item.WeightProdUrgentSub,
                    "WeightProdUrgentOther" => item.WeightProdUrgentOther,
                    "WeightWaitNear" => item.WeightWaitNear,
                    "WeightWaitNearUrgent" => item.WeightWaitNearUrgent,
                    "WeightWaitNearBackUrgent" => item.WeightWaitNearBackUrgent,
                    "WeightWaitNearOtherUrgent" => item.WeightWaitNearOtherUrgent,
                    "WeightToday" => item.WeightToday,
                    "WeightTomorrow" => item.WeightTomorrow,
                    "WeightDayAfter" => item.WeightDayAfter,
                    "WeightExt3" => item.WeightExt3,
                    "WeightExt4" => item.WeightExt4,
                    "WeightExt5" => item.WeightExt5,
                    "WeightDistant" => item.WeightDistant,
                    "WeightTotal" => item.WeightTotal,
                    _ => 0m,
                };
                sum += (int)val;
            }
            _pageSums[key] = sum == 0 ? "" : sum.ToString();
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        return _pageSums.GetValueOrDefault(col.Key, "");
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        extras["columnVisibility"] = JsonSerializer.Serialize(_allColumns.Where(c => c.Visible).Select(c => c.Key).ToList());
        extras["columnWidths"] = JsonSerializer.Serialize(_allColumns.Where(c => !string.IsNullOrWhiteSpace(c.UserWidth)).ToDictionary(c => c.Key, c => c.UserWidth!));
        extras["isSimplifiedView"] = _isSimplifiedView ? "true" : "false";
        extras["selectedSection"] = _selectedSection ?? "全部";

        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(
                _columnFilters.ToDictionary(k => k.Key, k => string.Join(",", k.Value)));

        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync("coldrollplans", state);
    }

    // ========== ExcelFilter 筛选 ==========

    /// <summary>从全量数据构建每列的筛选上下文选项</summary>
    private void BuildFilterOptionsFromData()
    {
        _filterContextOptions.Clear();
        foreach (var col in _visibleColumns.Where(c => c.FilterType != null))
        {
            // 有 EnumOptions 的列直接使用预设选项
            if (col.EnumOptions?.Any() == true)
            {
                _filterContextOptions[col.Key] = col.EnumOptions.Select(e => new ExcelFilterOption
                {
                    Value = e.Value,
                    Display = e.Display,
                }).ToList();
                continue;
            }

            // 普通列从数据中提取唯一值
            var values = new HashSet<string>();
            foreach (var item in _allItems)
            {
                var val = GetFilterValue(item, col.Key);
                if (!string.IsNullOrEmpty(val))
                    values.Add(val);
            }
            _filterContextOptions[col.Key] = values
                .OrderBy(x => x)
                .Select(v => new ExcelFilterOption { Value = v, Display = v })
                .ToList();
        }
    }

    /// <summary>获取列筛选值（返回原始枚举值，与 EnumOptions 的 Value 匹配）</summary>
    private static string GetFilterValue(ColdRollPlanRowDto item, string key)
    {
        return key switch
        {
            "CompletionType" => item.CompletionType ?? "",
            "RollType" => item.RollType ?? "",
            "SchedMachineNo" => item.SchedMachineNo ?? "",
            "DailyOutput" => item.DailyOutput?.ToString("G29") ?? "",
            _ => "",
        };
    }

    /// <summary>列筛选变更处理</summary>
    private async Task OnColumnFilterChanged(string fieldKey, IEnumerable<string>? selectedValues)
    {
        if (selectedValues == null || !selectedValues.Any())
            _columnFilters.Remove(fieldKey);
        else
            _columnFilters[fieldKey] = new HashSet<string>(selectedValues);

        await SavePageStateAsync();
        if (table != null)
            await table.ReloadServerData();
    }
}
