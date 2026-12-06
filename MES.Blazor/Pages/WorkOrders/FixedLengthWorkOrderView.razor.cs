using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Enums;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.WorkOrder;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.WorkOrders;

/// <summary>
/// 定尺工单定尺数据（联通视图，列表模式，按工单号 + 长度实时聚合）
/// </summary>
public partial class FixedLengthWorkOrderView
{
    /// <summary>点工单号/订单号 → 就地弹订单进度树</summary>
    [Inject] private IDialogService DialogService { get; set; } = null!;
    [Inject] private OrderProgressService OrderProgressService { get; set; } = null!;

    private MudTable<FixedLengthWorkOrderListDto>? table;
    private List<FixedLengthWorkOrderListDto> _allItems = new();
    private List<FixedLengthWorkOrderListDto> _filteredItems = new();
    private bool _isLoading;

    // 打印选中集合
    private HashSet<FixedLengthWorkOrderListDto> _selectedItems = new();

    // 分页汇总（按当前页显示行求和）
    // G3 定尺工单盈亏预算 / G4 工单批次定尺为工单级值（同工单多长度行数值一致），参与求和会重复计数 → 不汇总。
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        // G1 基础数据
        "PlannedQuantity",
        // G5 成品定尺
        "CutQuantity", "CutSurplus",
        // G6 成品表检数据
        "ArrivedQuantity", "DefectQuantity", "QualifiedQuantity", "QualifiedSurplus",
        // G7 成品入库
        "InboundQuantity", "InboundSurplus"
    };

    // 汇总缓存标记：分页导航/页大小切换/筛选后仅重算一次
    private int _lastSummedPage = -1;
    private int _lastSummedCount = -1;
    private int _lastSummedPageSize = -1;

    private int _pageSize = 10;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _deliveryDateFrom = string.Empty;
    private string _deliveryDateTo = string.Empty;

    // 排序状态
    private string sortColumn = "WorkOrderNo";
    private bool sortDescending = false;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========
    // 列显隐默认布局版本：调整默认显隐后须递增，使已持久化列偏好失效、新默认立即生效（2026-10-16）
    private const string ColumnPrefsVersion = "v6";

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs()
    {
        var deliveryStateOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>();

        // G1: 基础数据（2026-12-06：默认仅显示 工单号/订单号/工厂牌号/规格/长度/需求支数，其余隐藏）
        var g1 = new List<ColumnDef>
        {
            new() { Key = "WorkOrderNo",        Label = "工单号",       SortKey = "WorkOrderNo",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Salesman",           Label = "业务员",       SortKey = "Salesman",          FilterType = "string", Width = "90",  GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "CustomerShortName",  Label = "客户简称",     SortKey = "CustomerShortName", FilterType = "string", Width = "90",  GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "SignDate",           Label = "订单日期",     SortKey = "SignDate",          Width = "100", GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "DeliveryDate",       Label = "交货日期",     SortKey = "DeliveryDate",      Width = "100", GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "SalesOrderNo",       Label = "订单号",       SortKey = "SalesOrderNo",      FilterType = "string", Width = "110", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryState",      Label = "交货状态",     SortKey = "DeliveryState",     FilterType = "enum", Width = "90",  EnumOptions = deliveryStateOptions, GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "DeliveryStateAppendix", Label = "交态附录",  SortKey = "DeliveryStateAppendix", FilterType = "string", Width = "90", GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "StandardGrade",      Label = "标准牌号",     SortKey = "StandardGrade",     FilterType = "string", Width = "90",  GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "PlantGrade",         Label = "工厂牌号",     SortKey = "PlantGrade",        FilterType = "string", Width = "80",  GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Specification",      Label = "规格",         SortKey = "Specification",     FilterType = "string", Width = "80",  GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "WallThicknessType",  Label = "壁厚类型",     SortKey = "WallThicknessType", FilterType = "enum", Width = "90",  EnumOptions = DisplayHelper.GetEnumFilterOptions<WallThicknessType>(), GroupKey = 1, GroupName = "基础数据", Visible = false },
            new() { Key = "Length",             Label = "长度(mm)",     SortKey = "Length",            Width = "70",  GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "PlannedQuantity",    Label = "需求支数",     SortKey = "PlannedQuantity",   Width = "70",  GroupKey = 1, GroupName = "基础数据" },
        };

        // G2: 实时关注（按工单号）
        var g2 = new List<ColumnDef>
        {
            new() { Key = "OrderScheduleStage", Label = "订单阶段",     SortKey = "OrderScheduleStage", FilterType = "enum", Width = "90", EnumOptions = DisplayHelper.GetOrderScheduleStageOptions(), GroupKey = 2, GroupName = "实时关注" },
            new() { Key = "OrderWorkOrderDistribution", Label = "订单工单分布", Width = "110", GroupKey = 2, GroupName = "实时关注" },
            new() { Key = "ScheduleStage",      Label = "工单执行阶段", SortKey = "ScheduleStage",     FilterType = "enum", Width = "90", EnumOptions = DisplayHelper.GetScheduleStageOptions(), GroupKey = 2, GroupName = "实时关注" },
            new() { Key = "UrgencyLevel",       Label = "紧急性",       SortKey = "UrgencyLevel",      FilterType = "string", Width = "80", GroupKey = 2, GroupName = "实时关注" },
        };

        // G3: 定尺工单盈亏预算（工单级；同一工单多长度行数值一致）
        var g3 = new List<ColumnDef>
        {
            new() { Key = "TotalRequirement",  Label = "工单需求总支",   HeaderLines = new[] { "工单需求", "总支" },   SortKey = "TotalRequirement",  Width = "90", GroupKey = 3, GroupName = "定尺工单盈亏预算", Level = ColumnLevel.MainNo },
            new() { Key = "RealtimeOutputQty", Label = "工单实时成品支", HeaderLines = new[] { "工单实时", "成品支" }, SortKey = "RealtimeOutputQty", Width = "90", GroupKey = 3, GroupName = "定尺工单盈亏预算", Level = ColumnLevel.MainNo },
            new() { Key = "RealtimePreLossQty",Label = "工单实时预损支", HeaderLines = new[] { "工单实时", "预损支" }, SortKey = "RealtimePreLossQty",Width = "90", GroupKey = 3, GroupName = "定尺工单盈亏预算", Level = ColumnLevel.MainNo },
            new() { Key = "BudgetSurplus",     Label = "预算盈亏支数",   HeaderLines = new[] { "预算盈亏", "支数" },   SortKey = "BudgetSurplus",     Width = "90", GroupKey = 3, GroupName = "定尺工单盈亏预算", Level = ColumnLevel.MainNo },
            new() { Key = "BudgetSurplusStatus", Label = "预算盈亏状态", HeaderLines = new[] { "预算盈亏", "状态" },   SortKey = "BudgetSurplusStatus", FilterType = "enum", Width = "90", EnumOptions = new() { new("合理","合理"), new("缺少","缺少"), new("略","略") }, GroupKey = 3, GroupName = "定尺工单盈亏预算", Level = ColumnLevel.MainNo },
        };

        // G4: 工单批次定尺（工单级；同一工单多长度行数值一致）
        var g4 = new List<ColumnDef>
        {
            new() { Key = "PendingCutBatchCount",    Label = "待定尺批数",     HeaderLines = new[] { "待定尺", "批数" },     SortKey = "PendingCutBatchCount",    Width = "80",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
            new() { Key = "PendingCutBatchQty",      Label = "待定尺批成支",   HeaderLines = new[] { "待定尺", "批成支" },   SortKey = "PendingCutBatchQty",      Width = "90",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
            new() { Key = "CutBatchCount",           Label = "已定尺批数",     HeaderLines = new[] { "已定尺", "批数" },     SortKey = "CutBatchCount",           Width = "80",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
            new() { Key = "CutBatchTheoreticalQty",  Label = "已定尺批理论成支", HeaderLines = new[] { "已定尺批", "理论成支" }, SortKey = "CutBatchTheoreticalQty", Width = "90",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
            new() { Key = "CutBatchActualQty",       Label = "已定尺批实际成支", HeaderLines = new[] { "已定尺批", "实际成支" }, SortKey = "CutBatchActualQty",      Width = "90",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
            new() { Key = "CutBatchSurplus",         Label = "实切盈缺",       HeaderLines = new[] { "实切", "盈缺" },       SortKey = "CutBatchSurplus",        Width = "80",  GroupKey = 4, GroupName = "工单批次定尺", Level = ColumnLevel.MainNo },
        };

        // G5: 成品定尺（工单号+长度级；排除预成切）
        var g5 = new List<ColumnDef>
        {
            new() { Key = "CutDeadline",        Label = "切割截止日",   HeaderLines = new[] { "切割", "截止日" }, SortKey = "CutDeadline",       Width = "100", GroupKey = 5, GroupName = "成品定尺" },
            new() { Key = "CutQuantity",        Label = "切后支数",     HeaderLines = new[] { "切后", "支数" },   SortKey = "CutQuantity",       Width = "70",  GroupKey = 5, GroupName = "成品定尺" },
            new() { Key = "CutSurplus",         Label = "切后盈缺",     HeaderLines = new[] { "切后", "盈缺" },   SortKey = "CutSurplus",        Width = "80",  GroupKey = 5, GroupName = "成品定尺" },
        };

        // G6: 成品表检数据（工单号+长度级；表检工段 且 产类=成品）
        var g6 = new List<ColumnDef>
        {
            new() { Key = "InspectionDeadline", Label = "成表检截止日", HeaderLines = new[] { "成表检", "截止日" }, SortKey = "InspectionDeadline", Width = "100", GroupKey = 6, GroupName = "成品表检数据" },
            new() { Key = "ArrivedQuantity",    Label = "定尺到料支",   HeaderLines = new[] { "定尺", "到料支" },   SortKey = "ArrivedQuantity",    Width = "90",  GroupKey = 6, GroupName = "成品表检数据" },
            new() { Key = "QualifiedQuantity",  Label = "合格支数",     HeaderLines = new[] { "合格", "支数" },     SortKey = "QualifiedQuantity",  Width = "70",  GroupKey = 6, GroupName = "成品表检数据" },
            new() { Key = "DefectQuantity",     Label = "次品支数",     HeaderLines = new[] { "次品", "支数" },     SortKey = "DefectQuantity",     Width = "70",  GroupKey = 6, GroupName = "成品表检数据" },
            new() { Key = "QualifiedSurplus",   Label = "合格盈缺",     HeaderLines = new[] { "合格", "盈缺" },     SortKey = "QualifiedSurplus",   Width = "80",  GroupKey = 6, GroupName = "成品表检数据" },
        };

        // G7: 成品入库（工单号+长度级；2026-12-06 起默认显示）
        var g7 = new List<ColumnDef>
        {
            new() { Key = "InboundDeadline",  Label = "入库截止日",   HeaderLines = new[] { "入库", "截止日" }, SortKey = "InboundDeadline",  Width = "100", GroupKey = 7, GroupName = "成品入库" },
            new() { Key = "InboundQuantity",  Label = "入库支数",     HeaderLines = new[] { "入库", "支数" },   SortKey = "InboundQuantity",  Width = "70",  GroupKey = 7, GroupName = "成品入库" },
            new() { Key = "InboundSurplus",   Label = "入库盈缺",     HeaderLines = new[] { "入库", "盈缺" },   SortKey = "InboundSurplus",   Width = "80",  GroupKey = 7, GroupName = "成品入库" },
            new() { Key = "InboundDoubt",     Label = "入库存疑",     HeaderLines = new[] { "入库", "存疑" },   SortKey = "InboundDoubt",     FilterType = "enum", Width = "80", EnumOptions = new() { new("正常","正常"), new("疑问","疑问") }, GroupKey = 7, GroupName = "成品入库" },
        };

        var all = new List<ColumnDef>();
        all.AddRange(g1);
        all.AddRange(g2);
        all.AddRange(g3);
        all.AddRange(g4);
        all.AddRange(g5);
        all.AddRange(g6);
        all.AddRange(g7);
        return all;
    }

    // ========== 分页汇总 ==========

    /// <summary>
    /// 渲染期惰性重算当前页汇总。⚠️ MudBlazor 6.19.1 没有 CurrentPageChanged 事件（旧绑定被
    /// CaptureUnmatchedValues 静默吞掉、永不触发）；翻页只触发 MudTable 自身 StateHasChanged，
    /// 不触发父组件 OnAfterRenderAsync。故在 FooterContent 渲染时按「页码/每页行数/数据量」签名惰性重算，
    /// 保证页脚汇总与实际显示行一致。
    /// </summary>
    private void EnsurePageSumsComputed()
    {
        var page = table?.CurrentPage ?? 0;
        var rowsPerPage = table?.RowsPerPage ?? _pageSize;
        if (rowsPerPage <= 0) rowsPerPage = _pageSize;
        var count = _filteredItems.Count;
        if (page == _lastSummedPage && count == _lastSummedCount && rowsPerPage == _lastSummedPageSize)
            return;
        _lastSummedPage = page;
        _lastSummedCount = count;
        _lastSummedPageSize = rowsPerPage;
        ComputePageSums();
    }

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_filteredItems.Count == 0) return;

        // 按当前页显示行汇总（Items 模式，取 MudTable 当前页切片）
        var page = table?.CurrentPage ?? 0;
        var rowsPerPage = table?.RowsPerPage ?? _pageSize;
        if (rowsPerPage <= 0) rowsPerPage = _pageSize;
        var pageItems = _filteredItems.Skip(page * rowsPerPage).Take(rowsPerPage).ToList();
        if (pageItems.Count == 0) return;

        var props = typeof(FixedLengthWorkOrderListDto)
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
                    var sum = pageItems.Sum(item => (int)(prop.GetValue(item) ?? 0));
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal))
                {
                    var sum = pageItems.Sum(item => (decimal)(prop.GetValue(item) ?? 0m));
                    _pageSums[col.Key] = ((int)sum).ToString();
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

    // ========== 数据加载 ==========

    private async Task LoadDataAsync()
    {
        _isLoading = true;
        StateHasChanged();
        try
        {
            var result = await WorkOrderExecutionService.GetFixedLengthListAsync();
            if (result.Success && result.Data != null)
            {
                _allItems = result.Data;
            }
            else
            {
                _allItems = new();
                Snackbar.Add(result?.Message ?? "获取数据失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _allItems = new();
        }
        finally
        {
            _isLoading = false;
        }

        BuildFilterContextOptions();
        ApplyFiltersAndSort();
    }

    // ========== 筛选上下文构建 ==========

    private void BuildFilterContextOptions()
    {
        _filterContextOptions.Clear();

        foreach (var col in _allColumns)
        {
            if (col.FilterType == "string")
            {
                var options = _allItems
                    .Select(item => GetFilterValue(item, col.Key))
                    .Where(v => v != null)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x)
                    .Select(val => new ExcelFilterOption
                    {
                        Value = val!,
                        Display = col.Key switch
                        {
                            "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, val) ?? val!,
                            _ => val!
                        },
                        Count = _allItems.Count(x => string.Equals(GetFilterValue(x, col.Key), val, StringComparison.OrdinalIgnoreCase))
                    })
                    .ToList();
                _filterContextOptions[col.Key] = options;
            }
            else if (col.FilterType == "enum")
            {
                if (col.EnumOptions != null)
                {
                    _filterContextOptions[col.Key] = col.EnumOptions.Select(e => new ExcelFilterOption
                    {
                        Value = e.Value,
                        Display = e.Display,
                        Count = _allItems.Count(x => string.Equals(GetFilterValue(x, col.Key), e.Value, StringComparison.OrdinalIgnoreCase))
                    }).ToList();
                }
            }
        }
    }

    private static string? GetFilterValue(FixedLengthWorkOrderListDto item, string key) => key switch
    {
        "WorkOrderNo" => item.WorkOrderNo,
        "Salesman" => item.Salesman,
        "CustomerShortName" => item.CustomerShortName,
        "SalesOrderNo" => item.SalesOrderNo,
        "PlantGrade" => item.PlantGrade,
        "Specification" => item.Specification,
        "DeliveryStateAppendix" => item.DeliveryStateAppendix,
        "StandardGrade" => item.StandardGrade,
        "WallThicknessType" => item.WallThicknessType.ToString(),
        "DeliveryState" => item.DeliveryState.ToString(),
        "OrderScheduleStage" => item.OrderScheduleStage?.ToString() ?? "",
        "OrderWorkOrderDistribution" => item.OrderWorkOrderDistribution,
        "ScheduleStage" => item.ScheduleStage.ToString(),
        "UrgencyLevel" => item.UrgencyLevel,
        "InboundDoubt" => item.InboundDoubt,
        "BudgetSurplusStatus" => item.BudgetSurplusStatus,
        _ => null
    };

    // ========== 搜索/筛选/排序 ==========

    private void ApplyFiltersAndSort()
    {
        var query = _allItems.AsEnumerable();

        // 关键字搜索
        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            var kw = _searchKeyword.Trim();
            query = query.Where(x =>
                (x.WorkOrderNo?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.SalesOrderNo?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.Salesman?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.CustomerShortName?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.PlantGrade?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.Specification?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.DeliveryStateAppendix?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.StandardGrade?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (DisplayHelper.GetWallThicknessTypeText(x.WallThicknessType).Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.DeliveryStateDisplay.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.OrderScheduleStageText.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.OrderWorkOrderDistribution?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.ScheduleStageText.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.UrgencyLevel?.Contains(kw, StringComparison.OrdinalIgnoreCase) == true) ||
                (x.BudgetSurplusStatus.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.InboundDoubt.Contains(kw, StringComparison.OrdinalIgnoreCase)));
        }

        // 签订日期范围筛选
        if (DateTime.TryParse(_dateFrom, out var sdFrom))
            query = query.Where(x => x.SignDate.Date >= sdFrom.Date);
        if (DateTime.TryParse(_dateTo, out var sdTo))
            query = query.Where(x => x.SignDate.Date <= sdTo.Date);

        // 交货日期范围筛选
        if (DateTime.TryParse(_deliveryDateFrom, out var ddFrom))
            query = query.Where(x => x.DeliveryDate.Date >= ddFrom.Date);
        if (DateTime.TryParse(_deliveryDateTo, out var ddTo))
            query = query.Where(x => x.DeliveryDate.Date <= ddTo.Date);

        // 列筛选
        foreach (var kvp in _columnFilters)
        {
            if (kvp.Value.Count == 0) continue;

            var col = _allColumns.FirstOrDefault(c => c.Key == kvp.Key);
            if (col == null) continue;

            if (col.FilterType == "string" || col.FilterType == "enum")
            {
                query = query.Where(x =>
                {
                    var val = GetFilterValue(x, kvp.Key);
                    return val != null && kvp.Value.Contains(val, StringComparer.OrdinalIgnoreCase);
                });
            }
        }

        // 排序
        query = sortColumn switch
        {
            "WorkOrderNo" => sortDescending ? query.OrderByDescending(x => x.WorkOrderNo) : query.OrderBy(x => x.WorkOrderNo),
            "Length" => sortDescending ? query.OrderByDescending(x => x.Length) : query.OrderBy(x => x.Length),
            "PlannedQuantity" => sortDescending ? query.OrderByDescending(x => x.PlannedQuantity) : query.OrderBy(x => x.PlannedQuantity),
            "Salesman" => sortDescending ? query.OrderByDescending(x => x.Salesman) : query.OrderBy(x => x.Salesman),
            "CustomerShortName" => sortDescending ? query.OrderByDescending(x => x.CustomerShortName) : query.OrderBy(x => x.CustomerShortName),
            "SignDate" => sortDescending ? query.OrderByDescending(x => x.SignDate) : query.OrderBy(x => x.SignDate),
            "DeliveryDate" => sortDescending ? query.OrderByDescending(x => x.DeliveryDate) : query.OrderBy(x => x.DeliveryDate),
            "SalesOrderNo" => sortDescending ? query.OrderByDescending(x => x.SalesOrderNo) : query.OrderBy(x => x.SalesOrderNo),
            "DeliveryState" => sortDescending ? query.OrderByDescending(x => x.DeliveryState) : query.OrderBy(x => x.DeliveryState),
            "PlantGrade" => sortDescending ? query.OrderByDescending(x => x.PlantGrade) : query.OrderBy(x => x.PlantGrade),
            "Specification" => sortDescending ? query.OrderByDescending(x => x.Specification) : query.OrderBy(x => x.Specification),
            "DeliveryStateAppendix" => sortDescending ? query.OrderByDescending(x => x.DeliveryStateAppendix) : query.OrderBy(x => x.DeliveryStateAppendix),
            "StandardGrade" => sortDescending ? query.OrderByDescending(x => x.StandardGrade) : query.OrderBy(x => x.StandardGrade),
            "WallThicknessType" => sortDescending ? query.OrderByDescending(x => x.WallThicknessType) : query.OrderBy(x => x.WallThicknessType),
            "OrderScheduleStage" => sortDescending ? query.OrderByDescending(x => x.OrderScheduleStage ?? 99) : query.OrderBy(x => x.OrderScheduleStage ?? 99),
            "ScheduleStage" => sortDescending ? query.OrderByDescending(x => x.ScheduleStage) : query.OrderBy(x => x.ScheduleStage),
            "UrgencyLevel" => sortDescending ? query.OrderByDescending(x => x.UrgencyLevel) : query.OrderBy(x => x.UrgencyLevel),
            // G3 定尺工单盈亏预算（工单级）
            "TotalRequirement" => sortDescending ? query.OrderByDescending(x => x.TotalRequirement) : query.OrderBy(x => x.TotalRequirement),
            "RealtimeOutputQty" => sortDescending ? query.OrderByDescending(x => x.RealtimeOutputQty) : query.OrderBy(x => x.RealtimeOutputQty),
            "RealtimePreLossQty" => sortDescending ? query.OrderByDescending(x => x.RealtimePreLossQty) : query.OrderBy(x => x.RealtimePreLossQty),
            "BudgetSurplus" => sortDescending ? query.OrderByDescending(x => x.BudgetSurplus) : query.OrderBy(x => x.BudgetSurplus),
            "BudgetSurplusStatus" => sortDescending ? query.OrderByDescending(x => BudgetSurplusStatusRank(x.BudgetSurplusStatus)) : query.OrderBy(x => BudgetSurplusStatusRank(x.BudgetSurplusStatus)),
            // G4 工单批次定尺（工单级）
            "PendingCutBatchCount" => sortDescending ? query.OrderByDescending(x => x.PendingCutBatchCount) : query.OrderBy(x => x.PendingCutBatchCount),
            "PendingCutBatchQty" => sortDescending ? query.OrderByDescending(x => x.PendingCutBatchQty) : query.OrderBy(x => x.PendingCutBatchQty),
            "CutBatchCount" => sortDescending ? query.OrderByDescending(x => x.CutBatchCount) : query.OrderBy(x => x.CutBatchCount),
            "CutBatchTheoreticalQty" => sortDescending ? query.OrderByDescending(x => x.CutBatchTheoreticalQty) : query.OrderBy(x => x.CutBatchTheoreticalQty),
            "CutBatchActualQty" => sortDescending ? query.OrderByDescending(x => x.CutBatchActualQty) : query.OrderBy(x => x.CutBatchActualQty),
            "CutBatchSurplus" => sortDescending ? query.OrderByDescending(x => x.CutBatchSurplus) : query.OrderBy(x => x.CutBatchSurplus),
            // G5 成品定尺（工单+长度）
            "CutDeadline" => sortDescending ? query.OrderByDescending(x => x.CutDeadline) : query.OrderBy(x => x.CutDeadline),
            "CutQuantity" => sortDescending ? query.OrderByDescending(x => x.CutQuantity) : query.OrderBy(x => x.CutQuantity),
            "CutSurplus" => sortDescending ? query.OrderByDescending(x => x.CutSurplus) : query.OrderBy(x => x.CutSurplus),
            // G6 成品表检数据（工单+长度）
            "InspectionDeadline" => sortDescending ? query.OrderByDescending(x => x.InspectionDeadline) : query.OrderBy(x => x.InspectionDeadline),
            "ArrivedQuantity" => sortDescending ? query.OrderByDescending(x => x.ArrivedQuantity) : query.OrderBy(x => x.ArrivedQuantity),
            "DefectQuantity" => sortDescending ? query.OrderByDescending(x => x.DefectQuantity) : query.OrderBy(x => x.DefectQuantity),
            "QualifiedQuantity" => sortDescending ? query.OrderByDescending(x => x.QualifiedQuantity) : query.OrderBy(x => x.QualifiedQuantity),
            "QualifiedSurplus" => sortDescending ? query.OrderByDescending(x => x.QualifiedSurplus) : query.OrderBy(x => x.QualifiedSurplus),
            // G7 成品入库（工单+长度）
            "InboundDeadline" => sortDescending ? query.OrderByDescending(x => x.InboundDeadline) : query.OrderBy(x => x.InboundDeadline),
            "InboundQuantity" => sortDescending ? query.OrderByDescending(x => x.InboundQuantity) : query.OrderBy(x => x.InboundQuantity),
            "InboundSurplus" => sortDescending ? query.OrderByDescending(x => x.InboundSurplus) : query.OrderBy(x => x.InboundSurplus),
            "InboundDoubt" => sortDescending ? query.OrderByDescending(x => InboundDoubtRank(x.InboundDoubt)) : query.OrderBy(x => InboundDoubtRank(x.InboundDoubt)),
            _ => sortDescending ? query.OrderByDescending(x => x.WorkOrderNo) : query.OrderBy(x => x.WorkOrderNo)
        };

        _filteredItems = query.ToList();

        // 筛选/排序/搜索后回到第一页，避免停留在旧页码产生空页
        if (table != null)
            table.NavigateTo(0);

        ComputePageSums();
    }

    // ========== ExcelFilter 事件 ==========

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    // ========== 列显隐事件 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SavePageStateAsync();
        await SaveColumnPrefs();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        var idx = _allColumns.IndexOf(col);
        if (idx > 0)
        {
            _allColumns.RemoveAt(idx);
            _allColumns.Insert(idx - 1, col);
        }
        await SavePageStateAsync();
        await SaveColumnPrefs();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        var idx = _allColumns.IndexOf(col);
        if (idx < _allColumns.Count - 1)
        {
            _allColumns.RemoveAt(idx);
            _allColumns.Insert(idx + 1, col);
        }
        await SavePageStateAsync();
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("fixedlengthview", ColumnPrefsVersion, _allColumns);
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
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await SaveColumnPrefs();
        await SavePageStateAsync();
        ApplyFiltersAndSort();
        StateHasChanged();
    }

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    private async Task OnDeliveryDateFromChanged(string value)
    {
        _deliveryDateFrom = value ?? string.Empty;
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    private async Task OnDeliveryDateToChanged(string value)
    {
        _deliveryDateTo = value ?? string.Empty;
        ApplyFiltersAndSort();
        await SavePageStateAsync();
    }

    // ========== 分组 CSS ==========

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
            7 => "col-g7",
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
            7 => "col-g7-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    // ========== 分组标题栏 ==========

    private class GroupHeaderInfo
    {
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public string CssClass { get; init; } = "";
    }

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();

        // 选择列占位（40px），对齐表格最左侧的 checkbox 列
        result.Add(new GroupHeaderInfo { TotalWidth = 40 });

        int? lastKey = null;
        int totalWidth = 0;
        var groupKey = 0;
        var groupName = "";

        foreach (var col in _visibleColumns)
        {
            var gk = col.GroupKey ?? 0;
            if (gk != lastKey && lastKey.HasValue)
            {
                result.Add(new GroupHeaderInfo
                {
                    GroupName = groupName,
                    TotalWidth = totalWidth,
                    CssClass = GetHeaderGroupCss(groupKey, true)
                });
                totalWidth = 0;
            }
            groupKey = gk;
            groupName = col.GroupName ?? "";
            totalWidth += int.TryParse(col.Width, out var w) ? w : 100;
            lastKey = gk;
        }
        if (totalWidth > 0)
        {
            result.Add(new GroupHeaderInfo
            {
                GroupName = groupName,
                TotalWidth = totalWidth,
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }
        return result;
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();

        // 从 ColumnPrefsService 恢复列顺序和显隐
        var savedPrefs = await ColumnPrefs.LoadAsync("fixedlengthview", ColumnPrefsVersion);
        if (savedPrefs.Count > 0)
        {
            foreach (var s in savedPrefs)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                    match.Visible = s.Visible;
            }
            var reordered = new List<ColumnDef>();
            foreach (var s in savedPrefs)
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
        var savedState = await PageState.LoadAsync("fixedlengthview");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "WorkOrderNo";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _dateFrom = savedState.Extras?.ContainsKey("dateFrom") == true ? savedState.Extras["dateFrom"] ?? string.Empty : string.Empty;
            _dateTo = savedState.Extras?.ContainsKey("dateTo") == true ? savedState.Extras["dateTo"] ?? string.Empty : string.Empty;
            _deliveryDateFrom = savedState.Extras?.ContainsKey("deliveryDateFrom") == true ? savedState.Extras["deliveryDateFrom"] ?? string.Empty : string.Empty;
            _deliveryDateTo = savedState.Extras?.ContainsKey("deliveryDateTo") == true ? savedState.Extras["deliveryDateTo"] ?? string.Empty : string.Empty;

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

        await LoadDataAsync();
    }

    // ========== 分组标题栏同步 ==========

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await JS.InvokeVoidAsync("initGroupHeaders", "#fixed-length-work-order-list-table");

        // 分页导航/页大小切换后重算当前页汇总（pager 操作只改 CurrentPage/RowsPerPage，不触发 ApplyFiltersAndSort）
        if (table != null && !_isLoading && _filteredItems.Count > 0)
        {
            var page = table.CurrentPage;
            var count = _filteredItems.Count;
            var rowsPerPage = table.RowsPerPage;
            if (page != _lastSummedPage || count != _lastSummedCount || rowsPerPage != _lastSummedPageSize)
            {
                _lastSummedPage = page;
                _lastSummedCount = count;
                _lastSummedPageSize = rowsPerPage;
                ComputePageSums();
                StateHasChanged();
            }
        }
    }

    // ========== 单元格渲染 ==========

    /// <summary>点工单号/订单号 → 就地弹订单进度树（复用「工单执行」页同款入口）</summary>
    private Task ShowOrderProgressAsync(string? salesOrderNo, string? workOrderNo)
        => OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressService, Snackbar, salesOrderNo, workOrderNo);

    /// <summary>可点击单元格渲染（与「工单执行」页 cell-link 样式一致）</summary>
    private RenderFragment RenderLinkCell(string? salesOrderNo, string? workOrderNo, string? text) => builder =>
    {
        builder.OpenElement(0, "a");
        builder.AddAttribute(1, "class", "cell-link");
        builder.AddAttribute(2, "style", "cursor:pointer;color:var(--mud-palette-primary);text-decoration:underline");
        builder.AddAttribute(3, "onclick",
            EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowOrderProgressAsync(salesOrderNo, workOrderNo)));
        builder.AddContent(4, text);
        builder.CloseElement();
    };

    private RenderFragment RenderCell(FixedLengthWorkOrderListDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            // G1 基础数据
            case "WorkOrderNo":
                builder.AddContent(0, RenderLinkCell(item.SalesOrderNo, item.WorkOrderNo, item.WorkOrderNo ?? "-"));
                break;
            case "Length":
                builder.AddContent(0, item.Length.ToString("G29"));
                break;
            case "PlannedQuantity":
                builder.AddContent(0, FormatQuantity(item.PlannedQuantity));
                break;
            case "Salesman":
                builder.AddContent(0, item.Salesman);
                break;
            case "CustomerShortName":
                builder.AddContent(0, item.CustomerShortName);
                break;
            case "SignDate":
                builder.AddContent(0, item.SignDate.ToString("yyyy-MM-dd"));
                break;
            case "DeliveryDate":
                builder.AddContent(0, item.DeliveryDate.ToString("yyyy-MM-dd"));
                break;
            case "SalesOrderNo":
                builder.AddContent(0, RenderLinkCell(item.SalesOrderNo, item.WorkOrderNo, item.SalesOrderNo ?? "-"));
                break;
            case "DeliveryState":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.DeliveryState));
                break;
            case "DeliveryStateAppendix":
                builder.AddContent(0, item.DeliveryStateAppendix ?? "-");
                break;
            case "StandardGrade":
                builder.AddContent(0, item.StandardGrade ?? "-");
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "Specification":
                builder.AddContent(0, item.Specification);
                break;
            case "WallThicknessType":
                builder.AddContent(0, DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType));
                break;

            // G2 实时关注
            case "OrderScheduleStage":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.OrderScheduleStage.HasValue ? DisplayHelper.GetScheduleStageColor(item.OrderScheduleStage.Value) : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.OrderScheduleStageText)));
                builder.CloseComponent();
                break;
            case "OrderWorkOrderDistribution":
                builder.AddContent(0, item.OrderWorkOrderDistribution ?? "-");
                break;
            case "ScheduleStage":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetScheduleStageColor(item.ScheduleStage));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ScheduleStageText)));
                builder.CloseComponent();
                break;
            case "UrgencyLevel":
                builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel) ?? "-");
                break;

            // G3 定尺工单盈亏预算（工单级）
            case "TotalRequirement":
                builder.AddContent(0, FormatQuantity(item.TotalRequirement));
                break;
            case "RealtimeOutputQty":
                builder.AddContent(0, FormatQuantity(item.RealtimeOutputQty));
                break;
            case "RealtimePreLossQty":
                builder.AddContent(0, FormatQuantity(item.RealtimePreLossQty));
                break;
            case "BudgetSurplus":
                builder.AddContent(0, FormatSurplus(item.BudgetSurplus));
                break;
            case "BudgetSurplusStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetSurplusStatusColor(item.BudgetSurplusStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.BudgetSurplusStatus)));
                builder.CloseComponent();
                break;

            // G4 工单批次定尺（工单级）
            case "PendingCutBatchCount":
                builder.AddContent(0, FormatQuantity(item.PendingCutBatchCount));
                break;
            case "PendingCutBatchQty":
                builder.AddContent(0, FormatQuantity(item.PendingCutBatchQty));
                break;
            case "CutBatchCount":
                builder.AddContent(0, FormatQuantity(item.CutBatchCount));
                break;
            case "CutBatchTheoreticalQty":
                builder.AddContent(0, FormatQuantity(item.CutBatchTheoreticalQty));
                break;
            case "CutBatchActualQty":
                builder.AddContent(0, FormatQuantity(item.CutBatchActualQty));
                break;
            case "CutBatchSurplus":
                builder.AddContent(0, FormatSurplus(item.CutBatchSurplus));
                break;

            // G5 成品定尺（工单+长度）
            case "CutDeadline":
                builder.AddContent(0, item.CutDeadline?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "CutQuantity":
                builder.AddContent(0, FormatQuantity(item.CutQuantity));
                break;
            case "CutSurplus":
                builder.AddContent(0, FormatSurplus(item.CutSurplus));
                break;

            // G6 成品表检数据（工单+长度）
            case "InspectionDeadline":
                builder.AddContent(0, item.InspectionDeadline?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "ArrivedQuantity":
                builder.AddContent(0, FormatQuantity(item.ArrivedQuantity));
                break;
            case "QualifiedQuantity":
                builder.AddContent(0, FormatQuantity(item.QualifiedQuantity));
                break;
            case "DefectQuantity":
                builder.AddContent(0, FormatQuantity(item.DefectQuantity));
                break;
            case "QualifiedSurplus":
                builder.AddContent(0, FormatSurplus(item.QualifiedSurplus));
                break;

            // G7 成品入库
            case "InboundDeadline":
                builder.AddContent(0, item.InboundDeadline?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "InboundQuantity":
                builder.AddContent(0, FormatQuantity(item.InboundQuantity));
                break;
            case "InboundSurplus":
                builder.AddContent(0, FormatSurplus(item.InboundSurplus));
                break;
            case "InboundDoubt":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetInboundDoubtColor(item.InboundDoubt));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.InboundDoubt)));
                builder.CloseComponent();
                break;
        }
    };

    // ========== 显示辅助 ==========

    /// <summary>中文状态列业务排序秩（避免拼音序）：预算盈亏状态 合理→缺少→略</summary>
    private static int BudgetSurplusStatusRank(string? v) => v switch
    {
        "合理" => 0,
        "缺少" => 1,
        "略" => 2,
        _ => 3
    };

    /// <summary>中文状态列业务排序秩（避免拼音序）：入库存疑 正常→疑问</summary>
    private static int InboundDoubtRank(string? v) => v switch
    {
        "正常" => 0,
        "疑问" => 1,
        _ => 2
    };

    /// <summary>
    /// 关键数值单元格强调样式：已定尺批实际成支=蓝字加粗（实际切割产出）；
    /// 工单需求总支 与 预算盈亏支数=琥珀底加粗（供需对比对，同款强调便于并排比较）；其余数值无强调。
    /// </summary>
    private static string GetValueEmphClass(ColumnDef col) => col.Key switch
    {
        "CutBatchActualQty" => "flwo-emph-actual",
        "TotalRequirement" => "flwo-emph-compare",
        "BudgetSurplus" => "flwo-emph-compare",
        _ => ""
    };

    /// <summary>单元格对齐：数值类字段居中，其它字段靠左</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "Length" or "PlannedQuantity" or
        "TotalRequirement" or "RealtimeOutputQty" or "RealtimePreLossQty" or "BudgetSurplus" or
        "PendingCutBatchCount" or "PendingCutBatchQty" or "CutBatchCount" or
        "CutBatchTheoreticalQty" or "CutBatchActualQty" or "CutBatchSurplus" or
        "CutQuantity" or "CutSurplus" or
        "ArrivedQuantity" or "QualifiedQuantity" or "DefectQuantity" or "QualifiedSurplus" or
        "InboundQuantity" or "InboundSurplus" => "text-center",
        _ => ""
    };

    /// <summary>执行量类数值显示：0 表示该环节未发生，显示 "-" 减少视觉污染</summary>
    private static string FormatQuantity(int value) => value == 0 ? "-" : value.ToString();

    /// <summary>盈缺支数显示（正数 +N，负数 -N，零显示 0）</summary>
    private static string FormatSurplus(int value) => value > 0 ? $"+{value}" : value.ToString();

    private static Color GetSurplusStatusColor(string status) => status switch
    {
        "合理" => Color.Success,
        "缺少" => Color.Error,
        "略" => Color.Default,
        _ => Color.Default
    };

    private static Color GetInboundDoubtColor(string status) => status switch
    {
        "正常" => Color.Success,
        "疑问" => Color.Warning,
        _ => Color.Default
    };

    // ========== 选择列 ==========

    private void SelectAllItems(bool selected)
    {
        var pageItems = CurrentPageItems();
        if (selected)
        {
            // 只勾选当前页显示的行（与其它列表页表头全选作用域一致：本页全选）
            foreach (var item in pageItems)
                _selectedItems.Add(item);
        }
        else
        {
            _selectedItems.Clear();
        }
    }

    /// <summary>当前页显示的行（Items 模式前端分页：MudTable CurrentPage 0-based × RowsPerPage 切片）</summary>
    private List<FixedLengthWorkOrderListDto> CurrentPageItems()
    {
        if (table == null || _filteredItems.Count == 0) return new();
        var rowsPerPage = table.RowsPerPage > 0 ? table.RowsPerPage : _pageSize;
        return _filteredItems.Skip(table.CurrentPage * rowsPerPage).Take(rowsPerPage).ToList();
    }

    /// <summary>当前页是否全部被选中（表头全选勾选态，按本页行判定）</summary>
    private bool AllSelectedOnPage
    {
        get
        {
            var pageItems = CurrentPageItems();
            return pageItems.Count > 0 && pageItems.All(r => _selectedItems.Contains(r));
        }
    }

    private void ToggleSelection(FixedLengthWorkOrderListDto item, bool selected)
    {
        if (selected)
            _selectedItems.Add(item);
        else
            _selectedItems.Remove(item);
    }

    // ========== 打印 ==========

    /// <summary>打印选中行</summary>
    private async Task PrintSelected()
    {
        if (_selectedItems.Count == 0)
        {
            Snackbar.Add("请先选择要打印的行", Severity.Warning);
            return;
        }
        await PrintItems(_selectedItems.ToList(), "定尺工单定尺");
    }

    private async Task PrintItems(List<FixedLengthWorkOrderListDto> items, string title)
    {
        try
        {
            var printColumns = _visibleColumns
                .Select(c => new PrintColumnDef
                {
                    Key = c.Key,
                    Label = c.Label,
                    Width = int.TryParse(c.Width, out var w) ? w : 100
                })
                .ToList();

            // DTO → 字典，枚举字段预先解析为中文显示文本（Mode B ⓪）
            var printItems = items.Select(item =>
            {
                var dict = new Dictionary<string, object>();
                foreach (var col in _visibleColumns)
                    dict[col.Key] = ResolvePrintValue(item, col.Key);
                return dict;
            }).ToList();

            var request = new FixedLengthWorkOrderPrintRequest
            {
                Title = title,
                Items = printItems,
                Columns = printColumns
            };

            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.FixedLengthWorkOrder}/print-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private static object ResolvePrintValue(FixedLengthWorkOrderListDto item, string key) => key switch
    {
        // 枚举/状态字段 → 中文显示文本
        "DeliveryState" => item.DeliveryStateDisplay,
        "WallThicknessType" => DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType),
        "OrderScheduleStage" => item.OrderScheduleStageText,
        "OrderWorkOrderDistribution" => item.OrderWorkOrderDistribution ?? "",
        "ScheduleStage" => item.ScheduleStageText,
        "BudgetSurplusStatus" => item.BudgetSurplusStatus,
        "InboundDoubt" => item.InboundDoubt,
        // 其余字段原样输出（TablePrintHelper 自动处理 decimal→G29、DateTime→yyyy-MM-dd 等）
        _ => GetRawPropertyValue(item, key)!
    };

    private static object? GetRawPropertyValue(FixedLengthWorkOrderListDto item, string key) => key switch
    {
        // G1 基础数据
        "WorkOrderNo" => item.WorkOrderNo ?? "",
        "Length" => item.Length,
        "PlannedQuantity" => item.PlannedQuantity,
        "Salesman" => item.Salesman ?? "",
        "CustomerShortName" => item.CustomerShortName ?? "",
        "SignDate" => item.SignDate,
        "DeliveryDate" => item.DeliveryDate,
        "SalesOrderNo" => item.SalesOrderNo ?? "",
        "PlantGrade" => item.PlantGrade ?? "",
        "Specification" => item.Specification ?? "",
        "DeliveryStateAppendix" => item.DeliveryStateAppendix ?? "",
        "StandardGrade" => item.StandardGrade ?? "",
        // G2 计划状态
        "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel) ?? "",
        // G3 定尺工单盈亏预算（工单级）
        "TotalRequirement" => item.TotalRequirement,
        "RealtimeOutputQty" => item.RealtimeOutputQty,
        "RealtimePreLossQty" => item.RealtimePreLossQty,
        "BudgetSurplus" => item.BudgetSurplus,
        // G4 工单批次定尺（工单级）
        "PendingCutBatchCount" => item.PendingCutBatchCount,
        "PendingCutBatchQty" => item.PendingCutBatchQty,
        "CutBatchCount" => item.CutBatchCount,
        "CutBatchTheoreticalQty" => item.CutBatchTheoreticalQty,
        "CutBatchActualQty" => item.CutBatchActualQty,
        "CutBatchSurplus" => item.CutBatchSurplus,
        // G5 成品定尺（工单+长度）
        "CutDeadline" => item.CutDeadline,
        "CutQuantity" => item.CutQuantity,
        "CutSurplus" => item.CutSurplus,
        // G6 成品表检数据（工单+长度）
        "InspectionDeadline" => item.InspectionDeadline,
        "ArrivedQuantity" => item.ArrivedQuantity,
        "QualifiedQuantity" => item.QualifiedQuantity,
        "DefectQuantity" => item.DefectQuantity,
        "QualifiedSurplus" => item.QualifiedSurplus,
        // G7 成品入库
        "InboundDeadline" => item.InboundDeadline,
        "InboundQuantity" => item.InboundQuantity,
        "InboundSurplus" => item.InboundSurplus,
        _ => ""
    };

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrWhiteSpace(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrWhiteSpace(_dateTo)) extras["dateTo"] = _dateTo;
        if (!string.IsNullOrWhiteSpace(_deliveryDateFrom)) extras["deliveryDateFrom"] = _deliveryDateFrom;
        if (!string.IsNullOrWhiteSpace(_deliveryDateTo)) extras["deliveryDateTo"] = _deliveryDateTo;

        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = 1,
            Extras = extras
        };
        await PageState.SaveAsync("fixedlengthview", state);
    }
}
