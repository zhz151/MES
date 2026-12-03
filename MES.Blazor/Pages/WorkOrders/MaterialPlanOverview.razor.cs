using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.WorkOrder;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.WorkOrders;

public partial class MaterialPlanOverview
{
    private MudTable<WorkOrderListDto>? table;
    private List<WorkOrderListDto> _pageItems = new();
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "TotalWeight", "TotalItemCount", "TotalQuantity",
        // 投料执行实况（2026-11-14 16 列）：10 个重量列可合计；两率/状态/核查列不合计。
        // 已投料总量 / 待投料总量 两汇总列也参与合计（与明细列各自独立求和，页面展示一致性由 DTO 计算属性保证）
        "TotalInputWeight", "NonBatchInputWeight", "UnplannedUsedWeight", "PlanMaterialInputWeight", "PendingInputTotalWeight",
        "UnplannedPendingWeight", "PlanUnpurchasedWeight", "OrderedPendingWeight", "ArrivedPendingBatchWeight", "DivertedPlanWeight"
    };
    private int _totalCount;
    private string errorMessage = string.Empty;

    // ========== 待投料量汇总卡片（复用原锁计划数据源） ==========
    private bool _showSummaryCard;              // 卡片显隐（默认折叠）
    private bool _summaryLoading;               // 防止并发重复加载
    private RawMaterialLockPendingSummaryDto? _pendingSummary;

    // ========== 卡片点击联动筛选（仿订单首页小表点击，覆盖式 + 提示条） ==========
    private MaterialPlanLinkFilterDto? _linkFilter;   // 联动筛选条件（null=未联动）
    private string? _linkLabel;                       // 联动提示条文案（卡片中文标签）
    // 矩阵行/列序 → 英文 Key（与后端 pending-summary 的行列序一致：拆行 6 行，紧急性排除 EPaused）
    // 2026-09-17 用户决策：本页卡片模式与报表总览 Tab3 对齐（完善档拆 未完整/已计划/部分采购；执行档按量拆 未购/在途），
    // 故行序取 RawMaterialLockMatrixRows.SplitRows 并传 splitRows: true（原锁计划页仍为基础 3 行）
    private static readonly string[] _matrixRemarkKeys = RawMaterialLockMatrixRows.SplitRows;
    private static readonly string[] _matrixUrgencyKeys = UrgencyLevelKeys.All.Where(k => k != UrgencyLevelKeys.EPaused).ToArray();

    /// <summary>
    /// 待投料矩阵渲染的行号（5 行 = <see cref="RawMaterialLockMatrixRows.PendingRows"/>）。
    /// ⚠️ 不含「完善·部分采购」：该行只表达外购成品（待投料格恒 0），只出现在成购矩阵。
    /// </summary>
    private static int[] PendingMatrixRowIndices
        => RawMaterialLockMatrixRows.PendingRows
            .Select(k => Array.IndexOf(_matrixRemarkKeys, k))
            .ToArray();

    /// <summary>
    /// 成购矩阵渲染的行号（= <see cref="RawMaterialLockMatrixRows.PurchaseRows"/> 的**四行**：
    /// 完善·部分采购 → 完善·已计划 → 执行·未购 → 执行·在途），其余各行恒为 0 不渲染
    /// （2026-09-10 用户决策，防止误读为「成购横跨多档」）。
    /// ⚠️ 2026-09-17 用户决策：成购由 1 行扩为四行，点击联动按行口径筛（<c>ApplyMaterialPlanLinkFilter</c>）。
    /// </summary>
    private static int[] PurchaseMatrixRowIndices
        => RawMaterialLockMatrixRows.PurchaseRows
            .Select(k => Array.IndexOf(_matrixRemarkKeys, k))
            .ToArray();
    // 选中状态
    private bool allSelected => _pageItems.Any() && _pageItems.All(i => selectedWorkOrderIds.Contains(i.Id));
    private HashSet<int> selectedWorkOrderIds = new();
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private bool _isArrowNavSetup;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _deliveryDateFrom = string.Empty;
    private string _deliveryDateTo = string.Empty;

    private string sortColumn = "CreatedTime";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 计划类型筛选（库存使用/库料改制已改为纯查询，不再属于用料范围，故不在此筛选）
    private bool includeSemi = true;
    private bool includeFinish = true;
    private bool includePiercing = true;
    private bool anyPlanTypeSelected => includeSemi || includeFinish || includePiercing;

    // ========== 列定义 ==========

    // 列偏好持久化 key（带版本号：列定义变更后自动丢弃旧偏好，强制采用新默认显隐/顺序）
    private const string ColumnPrefsKey = "materialPlanOverview_v20";

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ========== 1 基础数据 ==========
        new() { Key = "WorkOrderNo",        Label = "工单号",     SortKey = "WorkOrderNo", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "SalesOrderNo",       Label = "订单号",     SortKey = "SalesOrderNo", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "Salesman",           Label = "业务员",     SortKey = "Salesman", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "CustomerShortName",  Label = "客户简称",   SortKey = "CustomerShortName", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "MaterialName",       Label = "物料名称",   SortKey = "MaterialName", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<PipeManufacturingType>() },
        new() { Key = "SettlementMethod",   Label = "结算方式",   SortKey = "SettlementMethod", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<SettlementMethod>() },
        new() { Key = "DelayPenalty",       Label = "延期罚款",   SortKey = "DelayPenalty", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false,
            EnumOptions = DisplayHelper.GetBoolOptions() },
        new() { Key = "SignDate",           Label = "签订日期",   SortKey = "SignDate", FilterType = "date", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false },
        new() { Key = "DeliveryDate",       Label = "交货日期",   SortKey = "DeliveryDate", FilterType = "date", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "DeliveryState",      Label = "交货状态",   SortKey = "DeliveryState", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "DeliveryStateAppendix", Label = "交态附录", SortKey = "DeliveryStateAppendix", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "StandardGrade",      Label = "标准牌号",   SortKey = "StandardGrade", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false },
        new() { Key = "PlantGrade",         Label = "工厂牌号",   SortKey = "PlantGrade", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "Specification",      Label = "规格",       SortKey = "Specification", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "LengthStatus",       Label = "长度状态",   SortKey = "LengthStatus", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>() },
        new() { Key = "WallThicknessType",  Label = "壁厚类型",   SortKey = "WallThicknessType", FilterType = "enum", Width = "120", GroupKey = 1, GroupName = "基础数据", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<WallThicknessType>() },
        new() { Key = "TotalItemCount",     Label = "含项次数",   SortKey = "TotalItemCount", Width = "80", GroupKey = 1, GroupName = "基础数据", Visible = false },
        new() { Key = "MinLength",          Label = "最小长度",   HeaderLines = new[] { "最小", "长度" }, SortKey = "MinLength", Width = "70", GroupKey = 1, GroupName = "基础数据", Visible = false },
        new() { Key = "MaxLength",          Label = "最大长度",   HeaderLines = new[] { "最大", "长度" }, SortKey = "MaxLength", Width = "70", GroupKey = 1, GroupName = "基础数据", Visible = false },
        new() { Key = "TotalQuantity",      Label = "总支数",     SortKey = "TotalQuantity", Width = "80", GroupKey = 1, GroupName = "基础数据" },
        new() { Key = "TotalWeight",        Label = "总重量",     SortKey = "TotalWeight", Width = "80", GroupKey = 1, GroupName = "基础数据" },

        // ========== 2 工单现关注点（来源 WorkOrderExecutionSummary；原「主号-」前缀已取消，改按工单独立） ==========
        new() { Key = "ScheduleStage",          Label = "执行阶段",          SortKey = "ScheduleStage",          FilterType = "enum", Width = "90",
            EnumOptions = DisplayHelper.GetScheduleStageOptions(), GroupKey = 2, GroupName = "工单现关注点" },
        new() { Key = "RawMaterialLockRemark",  Label = "原锁类型",      HeaderLines = new[] { "原锁", "类型" }, SortKey = "RawMaterialLockRemark",  FilterType = "string", Width = "80",
            GroupKey = 2, GroupName = "工单现关注点" },
        new() { Key = "UrgencyLevel",           Label = "紧急性",        SortKey = "UrgencyLevel",           FilterType = "string", Width = "90",
            GroupKey = 2, GroupName = "工单现关注点" },

        // ========== 3 投料执行实况（2026-11-14 重排为 16 列，并整体前移至「用料计划」组之前） ==========
        // ⚠️ 值取 WorkOrderExecutionSummary 读模型（不门控口径），仅供用料计划者参考；明细列仍保留在查询工单执行 G4。
        // 顺序（用户指定，满足率/流转比口径）：总料状态 / 总料满足率 → 已投料总量 / 已投料流转比 / 已投量-非批次 /
        //   已投量-有批次非计划 / 已投量-有批次计划内 → 待投料总量 / 待投料流转比 / 待投料-非计划料 /
        //   待投料-计划料未购量 / 待投料-计划料已购未至 / 待投料-计划料已至未投 → 被挪用-原计划料 / 现批次料状态 / 核查用投料
        // 恒等式：已投料总量 = 已投量-非批次 + 有批次非计划 + 有批次计划内；待投料总量 = 非计划料 + 未购量 + 已购未至 + 已至未投。
        // ⚠️ 旧「批次料流转比」「非批次料流转比」两列已并入「已投料流转比」，删列。
        new() { Key = "EstimatedInputStatus",      Label = "总料状态",         HeaderLines = new[] { "总料", "状态" }, SortKey = "EstimatedInputStatus",      Width = "80", GroupKey = 3, GroupName = "投料执行实况",
            FilterType = "enum", EnumOptions = DisplayHelper.GetMaterialPlanStatusOptions() },
        new() { Key = "EstimatedInputRatio",       Label = "总料满足率",       HeaderLines = new[] { "总料", "满足率" }, SortKey = "EstimatedInputRatio",       Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "TotalInputWeight",          Label = "已投料总量",       HeaderLines = new[] { "已投料", "总量" }, SortKey = "TotalInputWeight",          Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "InputFlowRatio",            Label = "已投料流转比",     HeaderLines = new[] { "已投料", "流转比" }, SortKey = "InputFlowRatio",           Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "NonBatchInputWeight",       Label = "已投量-非批次",    HeaderLines = new[] { "已投量", "非批次" }, SortKey = "NonBatchInputWeight",       Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "UnplannedUsedWeight",       Label = "已投量-有批次非计划", HeaderLines = new[] { "已投量-", "有批次非计划" }, SortKey = "UnplannedUsedWeight",    Width = "110", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "PlanMaterialInputWeight",   Label = "已投量-有批次计划内", HeaderLines = new[] { "已投量-", "有批次计划内" }, SortKey = "PlanMaterialInputWeight", Width = "110", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "PendingInputTotalWeight",   Label = "待投料总量",       HeaderLines = new[] { "待投料", "总量" }, SortKey = "PendingInputTotalWeight",   Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "PendingFlowRatio",          Label = "待投料流转比",     HeaderLines = new[] { "待投料", "流转比" }, SortKey = "PendingFlowRatio",          Width = "90", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "UnplannedPendingWeight",    Label = "待投料-非计划料",  HeaderLines = new[] { "待投料-", "非计划料" }, SortKey = "UnplannedPendingWeight",    Width = "100", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "PlanUnpurchasedWeight",     Label = "待投料-计划料未购量", HeaderLines = new[] { "待投料-", "计划料未购量" }, SortKey = "PlanUnpurchasedWeight",  Width = "110", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "OrderedPendingWeight",      Label = "待投料-计划料已购未至", HeaderLines = new[] { "待投料-", "计划料已购未至" }, SortKey = "OrderedPendingWeight", Width = "120", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "ArrivedPendingBatchWeight", Label = "待投料-计划料已至未投", HeaderLines = new[] { "待投料-", "计划料已至未投" }, SortKey = "ArrivedPendingBatchWeight", Width = "120", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "DivertedPlanWeight",        Label = "被挪用-原计划料",  HeaderLines = new[] { "被挪用", "原计划料" }, SortKey = "DivertedPlanWeight",        Width = "100", GroupKey = 3, GroupName = "投料执行实况" },
        new() { Key = "FlowStatus",                Label = "现批次料状态",     HeaderLines = new[] { "现批次料", "状态" }, SortKey = "FlowStatus",                Width = "80", GroupKey = 3, GroupName = "投料执行实况",
            FilterType = "enum", EnumOptions = DisplayHelper.GetFlowStatusOptions() },
        new() { Key = "PlanInputConsistency",      Label = "核查用投料",       HeaderLines = new[] { "核查", "用投料" }, SortKey = "PlanInputConsistency",      Width = "90", GroupKey = 3, GroupName = "投料执行实况",
            FilterType = "enum", EnumOptions = DisplayHelper.GetPlanInputConsistencyOptions(), HighlightCssClass = " col-header-consistency" },

        // ========== 4 用料计划 ==========
        // 「订单-关联用料态」「关联用料态」两列已于 2026-10-13 删除：
        // 前者=订单级聚合（主号概念取消后不再需要），后者与「工单用料计划」恒等
        new() { Key = "MaterialPlanStatus",      Label = "用料计划状态",   HeaderLines = new[] { "用料计划", "状态" }, SortKey = "MaterialPlanStatus", FilterType = "enum", Width = "90", GroupKey = 4, GroupName = "用料计划",
            EnumOptions = DisplayHelper.GetMaterialPlanStatusOptions() },
        new() { Key = "MaterialPlanRate",        Label = "用料计划满足率",  HeaderLines = new[] { "用料计划", "满足率" }, SortKey = "MaterialPlanRate", Width = "90", GroupKey = 4, GroupName = "用料计划" },
        new() { Key = "LatestPlanDate",          Label = "计划日期",       SortKey = "LatestPlanDate", FilterType = "date", Width = "110", GroupKey = 4, GroupName = "用料计划" },
        new() { Key = "PlanProportion",          Label = "分类用料占比",   HeaderLines = new[] { "分类用料", "占比" }, SortKey = "MaterialPlanProportion", Width = "90", GroupKey = 4, GroupName = "用料计划" },
        new() { Key = "LatestRequiredDate",      Label = "要求到货日",    SortKey = "LatestRequiredDate", FilterType = "date", Width = "110", GroupKey = 4, GroupName = "用料计划" },
        new() { Key = "TheoreticalCutoffDate",  Label = "理论截止投料日", HeaderLines = new[] { "理论截止", "投料日" }, SortKey = "TheoreticalCutoffDate", FilterType = "date", Width = "110", GroupKey = 4, GroupName = "用料计划" },
        new() { Key = "MaxStandardCycle",       Label = "工单最大工艺周期", HeaderLines = new[] { "工单最大", "工艺周期" }, SortKey = "MaxStandardCycle", Width = "90", GroupKey = 4, GroupName = "用料计划", Visible = false },
        new() { Key = "CapacityWorkDays",       Label = "产能工量",       SortKey = "CapacityWorkDays", Width = "80", GroupKey = 4, GroupName = "用料计划", Visible = false },
    };

    // ========== 分页汇总 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;
        var props = typeof(WorkOrderListDto)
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
                    // 页脚口径 = 当前页每行「屏幕上显示的数值」逐行相加（与 RenderCell 严格一致）：
                    //   总重量：恒显示 (int)value
                    //   计划料/非计划重量：>0 显示 (int)value，否则显示 "-"（计 0）
                    //   计划料-被挪用：>0 显示 "-(int)value"，否则显示 "-"
                    var sum = _pageItems.Sum(item =>
                    {
                        var v = type == typeof(decimal)
                            ? (decimal)(prop.GetValue(item) ?? 0m)
                            : (decimal?)(prop.GetValue(item));
                        if (!v.HasValue) return 0;
                        if (col.Key == "TotalWeight") return (int)v.Value;
                        if (v.Value <= 0) return 0;
                        return col.Key == "DivertedPlanWeight" ? -(int)v.Value : (int)v.Value;
                    });
                    _pageSums[col.Key] = sum.ToString();
                }
            }
            catch { }
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        if (_pageSums.TryGetValue(col.Key, out var sum))
        {
            // 已至被挪用：求和阶段已逐行取负，此处直接输出负数串（0 仍按 "-" 与单元格一致）
            if (col.Key == "DivertedPlanWeight") return sum == "0" ? "-" : sum;
            return sum;
        }
        return "-";
    }

    /// <summary>单元格对齐：数值类字段居中，其它字段靠左</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "TotalItemCount" or "MinLength" or "MaxLength" or "TotalQuantity" or "TotalWeight" => "text-center",
        // 投料执行实况（G3）/ 用料计划（G4）数值列：右对齐 + 等宽数字，纵向成列（2026-11-14）
        "MaterialPlanRate" or
        "MaxStandardCycle" or "CapacityWorkDays" or
        "TotalInputWeight" or "NonBatchInputWeight" or "UnplannedUsedWeight" or "PlanMaterialInputWeight" or
        "PendingInputTotalWeight" or "UnplannedPendingWeight" or "PlanUnpurchasedWeight" or "OrderedPendingWeight" or
        "ArrivedPendingBatchWeight" or "DivertedPlanWeight" or
        "EstimatedInputRatio" or "InputFlowRatio" or "PendingFlowRatio" => "text-right",
        _ => ""
    };

    // ========== 服务端数据加载 ==========

    private async Task<TableData<WorkOrderListDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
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

        try
        {
            errorMessage = string.Empty;
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "CreatedTime";
            var filtersJson = SerializeFilters();
            var planTypeFilter = BuildPlanTypeFilter();

            var result = await WorkOrderService.GetPagedWithPlansAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                filters: filtersJson,
                planTypeFilter: planTypeFilter,
                signDateFrom: DateTime.TryParse(_dateFrom, out var dFrom) ? dFrom : null,
                signDateTo: DateTime.TryParse(_dateTo, out var dTo) ? dTo : null,
                deliveryDateStart: DateTime.TryParse(_deliveryDateFrom, out var ddf) ? ddf : null,
                deliveryDateEnd: DateTime.TryParse(_deliveryDateTo, out var ddt) ? ddt : null,
                linkFilter: _linkFilter
            );

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<WorkOrderListDto> { Items = _pageItems, TotalItems = _totalCount };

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
                errorMessage = result?.Message ?? "查询失败";
            }
        }
        catch (Exception ex)
        {
            errorMessage = $"加载异常: {ErrorMessageHelper.ToChinese(ex)}";
            Snackbar.Add(errorMessage, Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        ComputePageSums();
        await SavePageStateAsync();

        return new TableData<WorkOrderListDto>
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

    private string? BuildPlanTypeFilter()
    {
        var planTypes = new List<string>();
        if (includePiercing) planTypes.Add("piercing");
        if (includeSemi) planTypes.Add("semi");
        if (includeFinish) planTypes.Add("finish");
        return planTypes.Count < 3 ? string.Join(",", planTypes) : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await WorkOrderService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                _filterContextOptions.Clear();
                foreach (var kvp in result.Data)
                {
                    _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption
                    {
                        Value = v,
                        Display = kvp.Key switch
                        {
                            "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, v) ?? v,
                            "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, v) ?? v,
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

                // 补充布尔列筛选选项
                foreach (var col in _allColumns)
                {
                    if (col.FilterType == "boolean" && !_filterContextOptions.ContainsKey(col.Key))
                    {
                        _filterContextOptions[col.Key] = DisplayHelper.GetBoolFilterOptions(col);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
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

    private async Task OnDeliveryDateFromChanged(string value)
    {
        _deliveryDateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDeliveryDateToChanged(string value)
    {
        _deliveryDateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 计划类型筛选 ==========

    private async Task OnPlanTypeFilterChangedAsync(bool value, int planType)
    {
        switch (planType)
        {
            case 1: includeSemi = value; break;
            case 2: includeFinish = value; break;
            case 5: includePiercing = value; break;
        }
        selectedWorkOrderIds.Clear();
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync(ColumnPrefsKey, null, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();

        var saved = await ColumnPrefs.LoadAsync(ColumnPrefsKey, null);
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
        var savedState = await PageState.LoadAsync("materialplan");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "CreatedTime";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _dateFrom = savedState.Extras?.ContainsKey("dateFrom") == true ? savedState.Extras["dateFrom"] ?? string.Empty : string.Empty;
            _dateTo = savedState.Extras?.ContainsKey("dateTo") == true ? savedState.Extras["dateTo"] ?? string.Empty : string.Empty;
            _deliveryDateFrom = savedState.Extras?.ContainsKey("deliveryDateFrom") == true ? savedState.Extras["deliveryDateFrom"] ?? string.Empty : string.Empty;
            _deliveryDateTo = savedState.Extras?.ContainsKey("deliveryDateTo") == true ? savedState.Extras["deliveryDateTo"] ?? string.Empty : string.Empty;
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
            // 恢复计划类型筛选状态
            if (savedState.Extras?.ContainsKey("includePiercing") == true)
                bool.TryParse(savedState.Extras["includePiercing"], out includePiercing);
            if (savedState.Extras?.ContainsKey("includeSemi") == true)
                bool.TryParse(savedState.Extras["includeSemi"], out includeSemi);
            if (savedState.Extras?.ContainsKey("includeFinish") == true)
                bool.TryParse(savedState.Extras["includeFinish"], out includeFinish);
            // 恢复卡片点击联动筛选（若存在，则联动时已覆盖并清空其他搜索/日期/列筛选，保持一致）
            if (savedState.Extras?.ContainsKey("linkFilter") == true)
            {
                try
                {
                    _linkFilter = JsonSerializer.Deserialize<MaterialPlanLinkFilterDto>(savedState.Extras["linkFilter"]);
                    if (_linkFilter != null)
                    {
                        var parts = new List<string>();
                        if (!string.IsNullOrEmpty(_linkFilter.Remark))
                            parts.Add(RawMaterialLockRemarkKeys.ToChinese(_linkFilter.Remark) ?? _linkFilter.Remark);
                        if (!string.IsNullOrEmpty(_linkFilter.Urgency))
                            parts.Add(UrgencyLevelKeys.ToChinese(_linkFilter.Urgency) ?? _linkFilter.Urgency);
                        _linkLabel = _linkFilter.PurchaseOnly
                            ? string.Join("·", parts) + "(成购)"
                            : string.Join("·", parts);
                    }
                }
                catch { }
            }
        }

        // 默认视角：关注 = 原料锁定（档位 2）。仅当「关注」列筛选未持久化时套用，
        // 用户已持久化该列筛选（含查看全部）则以用户为准；用料计划工作台默认聚焦「待规划原料」工单
        if (!_columnFilters.ContainsKey("ScheduleStage"))
            _columnFilters["ScheduleStage"] = new HashSet<string> { "2" };

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文（ExcelFilter 下拉选项）
        await LoadFilterContextsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#material-plan-overview-list-table"))
                _isArrowNavSetup = false;
        }

        // 分组标题栏：测量实际列宽 + 同步滚动
        await JS.InvokeVoidAsync("initGroupHeaders", "#material-plan-overview-list-table");
    }

    // ========== 选中 ==========

    private void ToggleSelectWorkOrder(int id, bool selected)
    {
        if (selected)
            selectedWorkOrderIds.Add(id);
        else
            selectedWorkOrderIds.Remove(id);

        StateHasChanged();
    }

    // ========== 导航 ==========

    private void NavigateToMaterialPlan(int id)
    {
        Navigation.NavigateTo($"/workorders/{id}/material-plan");
    }

    // ========== 待投料量汇总卡片（复用原锁计划数据源） ==========

    private void ToggleSummaryCard()
    {
        _showSummaryCard = !_showSummaryCard;
        if (_showSummaryCard && _pendingSummary == null && !_summaryLoading)
            _ = LoadPendingSummaryAsync();
    }

    private async Task LoadPendingSummaryAsync()
    {
        _summaryLoading = true;
        try
        {
            // 拆行模式（6 行）：与报表总览 Tab3 卡片一致（2026-09-17 用户决策）
            var result = await RawMaterialLockPlanService.GetPendingSummaryAsync(splitRows: true);
            if (result.Success && result.Data != null)
                _pendingSummary = result.Data;
            else
                Snackbar.Add(result?.Message ?? "获取待投料量汇总失败", Severity.Error);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"获取待投料量汇总失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _summaryLoading = false;
            // fire-and-forget 加载（ToggleSummaryCard 里 _ = LoadPendingSummaryAsync()）完成后
            // 不会自动触发重新渲染，必须手动 StateHasChanged，否则卡片停留在「正在加载...」
            StateHasChanged();
        }
    }

    /// <summary>打印「待投料量汇总」卡片（前端 printRawHtml 打印待投料矩阵 + 成购矩阵两个 DOM 表格，不含截日）</summary>
    private async Task PrintSummaryTable()
    {
        try
        {
            var pending = await JS.InvokeAsync<string>("getTableHtml", "#mpol-summary-pending");
            var purchase = await JS.InvokeAsync<string>("getTableHtml", "#mpol-summary-purchase");
            if (string.IsNullOrEmpty(pending))
            {
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
                return;
            }
            var html = "<div style=\"font-weight:600; margin-bottom:4px;\">待投料</div>" + pending;
            if (!string.IsNullOrEmpty(purchase))
                html += "<div style=\"font-weight:600; margin:10px 0 4px;\">成购（外购成品）</div>" + purchase;
            await JS.InvokeVoidAsync("printRawHtml", html, "用料计划-待投料量汇总");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // 待投料矩阵（工单数 + 待投料吨）——⚠️ 计数口径是「工单数」，故文案显式写「工单」
    private static string FormatMatrixPending(int count, decimal weight)
        => count > 0 ? $"{count} 工单 / {weight / 1000m:F1}吨" : "-";
    private static string FormatMatrixPurchase(int count, decimal weight)
        => count > 0 ? $"{count} 工单 / {weight / 1000m:F1}吨" : "-";

    // ========== 卡片点击联动筛选（仿订单首页小表点击，覆盖式 + 提示条） ==========

    /// <summary>联动核心：设置条件、覆盖现有筛选、重载主表。由各卡片点击方法调用。</summary>
    private async Task ApplyLinkCoreAsync()
    {
        // 覆盖现有搜索/签订日期/交货日期/列筛选/计划类型筛选
        _searchKeyword = string.Empty;
        _dateFrom = string.Empty;
        _dateTo = string.Empty;
        _deliveryDateFrom = string.Empty;
        _deliveryDateTo = string.Empty;
        _columnFilters.Clear();
        includeSemi = includeFinish = includePiercing = true;
        _resetToFirstPage = true;

        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
        Snackbar.Add($"已按「{_linkLabel}」联动筛选工单列表", Severity.Info);
    }

    /// <summary>矩阵单元格/行/列点击：按备注×紧急性联动筛选下方工单列表（严格限定原料锁定，后端 linkFilter 生效）。
    /// purchaseOnly=true 为成购矩阵联动（「包含」口径）。
    /// 「单一成品采购」排除口径**按行判定**（与矩阵口径逐行对齐）：按量分流的四行
    /// （完善·已计划 + 完善·部分采购 + 执行未购/在途）的矩阵格**不排除**该批工单，其余行排除。</summary>
    private async Task ApplyMatrixLink(string? remarkKey, string? urgencyKey, bool purchaseOnly = false)
    {
        if (remarkKey == null && urgencyKey == null) return;

        var isQuantitySplitRow = remarkKey is RawMaterialLockMatrixRows.ImprovePlanPlanned
                                          or RawMaterialLockMatrixRows.ImprovePlanPartialPurchase
                                          or RawMaterialLockMatrixRows.ExecutePlanUnpurchased
                                          or RawMaterialLockMatrixRows.ExecutePlanInTransit;

        _linkFilter = new MaterialPlanLinkFilterDto
        {
            Remark = remarkKey,
            Urgency = urgencyKey,
            PurchaseOnly = purchaseOnly,
            ExcludeSingleFinishPurchase = !purchaseOnly && !isQuantitySplitRow,
        };

        // 提示条文案：用卡片显示中文（矩阵标签），避免重复查字典；成购联动附加「成购缺口」标识
        var parts = new List<string>();
        if (remarkKey != null)
        {
            var ri = Array.IndexOf(_matrixRemarkKeys, remarkKey);
            parts.Add(_pendingSummary != null && ri >= 0 && ri < _pendingSummary.MatrixRowLabels.Count
                ? _pendingSummary.MatrixRowLabels[ri]
                : (RawMaterialLockRemarkKeys.ToChinese(remarkKey) ?? remarkKey));
        }
        if (urgencyKey != null)
        {
            var ci = Array.IndexOf(_matrixUrgencyKeys, urgencyKey);
            parts.Add(_pendingSummary != null && ci >= 0 && ci < _pendingSummary.MatrixColumnLabels.Count
                ? _pendingSummary.MatrixColumnLabels[ci]
                : (UrgencyLevelKeys.ToChinese(urgencyKey) ?? urgencyKey));
        }
        _linkLabel = purchaseOnly
            ? string.Join("·", parts) + "(成购)"
            : string.Join("·", parts);

        await ApplyLinkCoreAsync();
    }


    /// <summary>点击矩阵行（备注）：该行有数据才联动（「单一成品采购」排除口径见 <see cref="ApplyMatrixLink"/>）</summary>
    private async Task OnMatrixRowClick(int remarkIndex)
    {
        if (_pendingSummary == null || remarkIndex < 0 || remarkIndex >= _pendingSummary.MatrixRows.Count) return;
        if (_pendingSummary.MatrixRows[remarkIndex].RowCount <= 0) return;
        await ApplyMatrixLink(_matrixRemarkKeys[remarkIndex], null);
    }

    /// <summary>点击矩阵列（紧急性）：该列有数据才联动（列不区分行，按待投料口径滤除「单一成品采购」工单）</summary>
    private async Task OnMatrixColumnClick(int urgencyIndex)
    {
        if (_pendingSummary == null || urgencyIndex < 0 || urgencyIndex >= _pendingSummary.MatrixColumnTotals.Count) return;
        if (_pendingSummary.MatrixColumnTotals[urgencyIndex].Count <= 0) return;
        await ApplyMatrixLink(null, _matrixUrgencyKeys[urgencyIndex]);
    }

    /// <summary>点击矩阵单元格（备注×紧急性）：该单元格有数据才联动</summary>
    private async Task OnMatrixCellClick(int remarkIndex, int urgencyIndex)
    {
        if (_pendingSummary == null || remarkIndex < 0 || remarkIndex >= _pendingSummary.MatrixRows.Count) return;
        var cell = _pendingSummary.MatrixRows[remarkIndex].Cells.ElementAtOrDefault(urgencyIndex);
        if (cell == null || (cell.Count <= 0 && cell.PendingWeight <= 0 && cell.PurchaseCount <= 0 && cell.PurchaseWeight <= 0)) return;
        await ApplyMatrixLink(_matrixRemarkKeys[remarkIndex], _matrixUrgencyKeys[urgencyIndex]);
    }

    // ========== 成购（外购成品）矩阵联动：语义=筛成品采购计划量 > 0 的工单（含单一成品采购），与待投料联动共用备注/紧急性 ==========
    // ⚠️ 2026-09-17 成购拆两行后，行/格点击传**拆行伪键** + purchaseOnly：后端按**成品口径**过滤
    //    （未购行 = 成品未购量 > 0、在途行 = 成品在途量 > 0），与格内数字逐一对应。

    /// <summary>点击成购矩阵行（备注）：该行有成购数据才联动（按行伪键 → 后端成品口径）</summary>
    private async Task OnPurchaseMatrixRowClick(int remarkIndex)
    {
        if (_pendingSummary == null || remarkIndex < 0 || remarkIndex >= _pendingSummary.MatrixRows.Count) return;
        if (_pendingSummary.MatrixRows[remarkIndex].RowPurchaseCount <= 0) return;
        await ApplyMatrixLink(_matrixRemarkKeys[remarkIndex], null, purchaseOnly: true);
    }

    /// <summary>点击成购矩阵列（紧急性）：该列有成购数据才联动</summary>
    private async Task OnPurchaseMatrixColumnClick(int urgencyIndex)
    {
        if (_pendingSummary == null || urgencyIndex < 0 || urgencyIndex >= _pendingSummary.MatrixColumnTotals.Count) return;
        if (_pendingSummary.MatrixColumnTotals[urgencyIndex].PurchaseCount <= 0) return;
        await ApplyMatrixLink(null, _matrixUrgencyKeys[urgencyIndex], purchaseOnly: true);
    }

    /// <summary>点击成购矩阵单元格（备注×紧急性）：该单元格有成购数据才联动（按行伪键 → 后端成品口径）</summary>
    private async Task OnPurchaseMatrixCellClick(int remarkIndex, int urgencyIndex)
    {
        if (_pendingSummary == null || remarkIndex < 0 || remarkIndex >= _pendingSummary.MatrixRows.Count) return;
        var cell = _pendingSummary.MatrixRows[remarkIndex].Cells.ElementAtOrDefault(urgencyIndex);
        if (cell == null || cell.PurchaseCount <= 0) return;
        await ApplyMatrixLink(_matrixRemarkKeys[remarkIndex], _matrixUrgencyKeys[urgencyIndex], purchaseOnly: true);
    }

    /// <summary>清除联动筛选，恢复全量列表</summary>
    private async Task ClearLinkFilter()
    {
        _linkFilter = null;
        _linkLabel = null;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 辅助方法 ==========

    private Color GetStatusColor(MaterialPlanStatus status)
    {
        return status switch
        {
            MaterialPlanStatus.NotPlanned => Color.Default,
            MaterialPlanStatus.Partial => Color.Warning,
            MaterialPlanStatus.Satisfied => Color.Success,
            MaterialPlanStatus.Excess => Color.Default,
            _ => Color.Default
        };
    }

    private string GetStatusText(MaterialPlanStatus status) => DisplayHelper.GetMaterialPlanStatusText(status);

    /// <summary>用投料核查两档：0=「-」正常(默认色) 1=疑问(橙)</summary>
    private static Color GetPlanInputConsistencyColor(int consistency) => consistency switch
    {
        1 => Color.Warning,
        _ => Color.Default
    };

    // "超量"采用深色底白字 Chip（其余档位默认色）
    private static string GetStatusChipClass(MaterialPlanStatus status)
        => status == MaterialPlanStatus.Excess ? "chip-dark" : "";

    // ========== 单元格原始值/显示值 ==========

    private string? GetCellRawValue(WorkOrderListDto item, string key) => key switch
    {
        // 各列显示口径与 RenderCell 一致（0 值防视觉污染显示 "-"、枚举/字典走中文、周期带「天」）
        // 投料执行实况（2026-11-14 16 列）：重量 0 显示 "-"；被挪用按负数（与 RenderCell 一致）；状态走中文；比率 F1%
        "TotalInputWeight" => item.TotalInputWeight.HasValue && item.TotalInputWeight.Value > 0 ? ((int)item.TotalInputWeight.Value).ToString() : "-",
        "NonBatchInputWeight" => item.NonBatchInputWeight.HasValue && item.NonBatchInputWeight.Value > 0 ? ((int)item.NonBatchInputWeight.Value).ToString() : "-",
        "UnplannedUsedWeight" => item.UnplannedUsedWeight.HasValue && item.UnplannedUsedWeight.Value > 0 ? ((int)item.UnplannedUsedWeight.Value).ToString() : "-",
        "PlanMaterialInputWeight" => item.PlanMaterialInputWeight.HasValue && item.PlanMaterialInputWeight.Value > 0 ? ((int)item.PlanMaterialInputWeight.Value).ToString() : "-",
        "PendingInputTotalWeight" => item.PendingInputTotalWeight.HasValue && item.PendingInputTotalWeight.Value > 0 ? ((int)item.PendingInputTotalWeight.Value).ToString() : "-",
        "UnplannedPendingWeight" => item.UnplannedPendingWeight.HasValue && item.UnplannedPendingWeight.Value > 0 ? ((int)item.UnplannedPendingWeight.Value).ToString() : "-",
        "PlanUnpurchasedWeight" => item.PlanUnpurchasedWeight.HasValue && item.PlanUnpurchasedWeight.Value > 0 ? ((int)item.PlanUnpurchasedWeight.Value).ToString() : "-",
        "OrderedPendingWeight" => item.OrderedPendingWeight.HasValue && item.OrderedPendingWeight.Value > 0 ? ((int)item.OrderedPendingWeight.Value).ToString() : "-",
        "ArrivedPendingBatchWeight" => item.ArrivedPendingBatchWeight.HasValue && item.ArrivedPendingBatchWeight.Value > 0 ? ((int)item.ArrivedPendingBatchWeight.Value).ToString() : "-",
        "DivertedPlanWeight" => item.DivertedPlanWeight.HasValue && item.DivertedPlanWeight.Value > 0 ? "-" + ((int)item.DivertedPlanWeight.Value).ToString() : "-",
        "EstimatedInputRatio" => item.EstimatedInputRatio.HasValue && item.EstimatedInputRatio.Value > 0 ? $"{item.EstimatedInputRatio.Value:F1}%" : "-",
        "EstimatedInputStatus" => item.EstimatedInputStatus.HasValue ? DisplayHelper.GetMaterialPlanStatusText((MaterialPlanStatus)item.EstimatedInputStatus.Value) : "-",
        "FlowStatus" => item.FlowStatusText ?? "-",
        "InputFlowRatio" => item.InputFlowRatio.HasValue && item.InputFlowRatio.Value > 0 ? $"{item.InputFlowRatio.Value:F1}%" : "-",
        "PendingFlowRatio" => item.PendingFlowRatio.HasValue && item.PendingFlowRatio.Value > 0 ? $"{item.PendingFlowRatio.Value:F1}%" : "-",
        "PlanInputConsistency" => item.PlanInputConsistencyText ?? "-",
        "WorkOrderNo" => item.WorkOrderNo,
        "SalesOrderNo" => item.SalesOrderNo,
        "SignDate" => item.SignDate.ToString("yyyy-MM-dd"),
        "Salesman" => item.Salesman,
        "CustomerShortName" => item.CustomerShortName,
        "DeliveryDate" => item.DeliveryDate.ToString("yyyy-MM-dd"),
        "DelayPenalty" => DisplayHelper.GetYesNoText(item.DelayPenalty),
        "SettlementMethod" => DisplayHelper.GetSettlementMethodText(item.SettlementMethod),
        "PlantGrade" => item.PlantGrade,
        "Specification" => item.Specification,
        "MaterialName" => DisplayHelper.GetPipeManufacturingTypeText(item.PipeManufacturingType),
        "LengthStatus" => DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus, item.MinLength, item.MaxLength),
        "MaxLength" => item.MaxLength?.ToString("G29"),
        "MinLength" => item.MinLength?.ToString("G29"),
        "TotalQuantity" => item.TotalQuantity.ToString("G29"),
        "TotalWeight" => ((int)item.TotalWeight).ToString(),
        "DeliveryState" => DisplayHelper.GetDeliveryStateText(item.DeliveryState),
        "DeliveryStateAppendix" => item.DeliveryStateAppendix,
        "StandardGrade" => item.StandardGrade,
        "WallThicknessType" => DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType),
        "TotalItemCount" => item.TotalItemCount.ToString("G29"),
        "ScheduleStage" => item.ScheduleStage.HasValue ? IntStatusDisplayHelper.GetScheduleStageText(item.ScheduleStage) : "-",
        "UrgencyLevel" => string.IsNullOrEmpty(item.UrgencyLevel) ? "-" : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel) ?? "-"),
        "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, item.RawMaterialLockRemark) ?? "-",
        "LatestPlanDate" => item.LatestPlanDate?.ToString("yyyy-MM-dd"),
        "MaterialPlanStatus" => DisplayHelper.GetMaterialPlanStatusText(item.MaterialPlanStatus),
        "MaterialPlanRate" => $"{item.MaterialPlanRate:F1}%",
        "PlanProportion" => string.IsNullOrEmpty(item.PlanProportionText) ? "-" : item.PlanProportionText,
        "MaxStandardCycle" => item.MaxStandardCycle > 0 ? $"{item.MaxStandardCycle}天" : "-",
        "LatestRequiredDate" => item.LatestRequiredDate?.ToString("yyyy-MM-dd"),
        "CapacityWorkDays" => item.CapacityWorkDays.HasValue ? $"{item.CapacityWorkDays}天" : "-",
        "TheoreticalCutoffDate" => item.TheoreticalCutoffDate?.ToString("yyyy-MM-dd"),
        _ => null
    };

    private string? GetCellDisplayText(WorkOrderListDto item, string key) => key switch
    {
        "DelayPenalty" => DisplayHelper.GetYesNoText(item.DelayPenalty),
        "SettlementMethod" => DisplayHelper.GetSettlementMethodText(item.SettlementMethod),
        "MaterialName" => DisplayHelper.GetPipeManufacturingTypeText(item.PipeManufacturingType),
        "LengthStatus" => DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus, item.MinLength, item.MaxLength),
        "DeliveryState" => DisplayHelper.GetDeliveryStateText(item.DeliveryState),
        "WallThicknessType" => DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType),
        "MaterialPlanStatus" => DisplayHelper.GetMaterialPlanStatusText(item.MaterialPlanStatus),
        _ => GetCellRawValue(item, key) ?? ""
    };

    // ========== 分组标题栏 ==========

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
            if (gk != lastKey && lastKey.HasValue)
            {
                result.Add(new GroupHeaderInfo
                {
                    GroupKey = groupKey,
                    GroupName = groupName,
                    TotalWidth = totalWidth,
                    ColumnCount = count,
                    CssClass = GetHeaderGroupCss(groupKey, true)
                });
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
        return result;
    }

    // ========== 分组 CSS class ==========

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1",
            2 => "col-g2",
            3 => "col-g3",
            4 => "col-g4",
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
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    // ========== 单元格渲染 ==========

    // ========== 单元格渲染小工具（2026-11-14：投料执行实况 / 用料计划 去色块、提可读性） ==========

    /// <summary>数值单元格：纯文本 + 等宽数字（tabular-nums），脱离 Chip 后可纵向对齐。</summary>
    private static void AddNumCell(RenderTreeBuilder builder, string cssClass, string text)
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", cssClass);
        builder.AddContent(2, text);
        builder.CloseElement();
    }

    /// <summary>纯文本单元格（日期等），带轻量分组配色。</summary>
    private static void AddTextCell(RenderTreeBuilder builder, string text, string cssClass)
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", cssClass);
        builder.AddContent(2, text);
        builder.CloseElement();
    }

    /// <summary>比率单元格：≥100% 绿 / &lt;100% 橙；无值或 0 显示浅灰「-」。</summary>
    private static void AddRatioCell(RenderTreeBuilder builder, decimal? ratio)
    {
        if (!ratio.HasValue || ratio.Value <= 0)
        {
            AddNumCell(builder, "mp-num mp-zero", "-");
            return;
        }
        AddNumCell(builder, ratio.Value >= 100m ? "mp-num mp-pct-ok" : "mp-num mp-pct-low", $"{ratio.Value:F1}%");
    }

    private RenderFragment RenderCell(WorkOrderListDto wo, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "WorkOrderNo":
                builder.OpenComponent<MudLink>(0);
                builder.AddAttribute(1, "Typo", Typo.body2);
                builder.AddAttribute(2, "OnClick", EventCallback.Factory.Create<MouseEventArgs?>(this, () => NavigateToMaterialPlan(wo.Id)));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, wo.WorkOrderNo)));
                builder.CloseComponent();
                break;
            case "SalesOrderNo":
                builder.AddContent(0, wo.SalesOrderNo);
                break;
            case "SignDate":
                builder.AddContent(0, wo.SignDate.ToString("yyyy-MM-dd"));
                break;
            case "Salesman":
                builder.AddContent(0, wo.Salesman);
                break;
            case "CustomerShortName":
                builder.AddContent(0, wo.CustomerShortName ?? "-");
                break;
            case "DeliveryDate":
                builder.AddContent(0, wo.DeliveryDate.ToString("yyyy-MM-dd"));
                break;
            case "DelayPenalty":
                builder.AddContent(0, DisplayHelper.GetYesNoText(wo.DelayPenalty));
                break;
            case "SettlementMethod":
                builder.AddContent(0, DisplayHelper.GetSettlementMethodText(wo.SettlementMethod));
                break;
            case "PlantGrade":
                builder.AddContent(0, wo.PlantGrade);
                break;
            case "Specification":
                builder.AddContent(0, wo.Specification);
                break;
            case "MaterialName":
                builder.AddContent(0, DisplayHelper.GetPipeManufacturingTypeText(wo.PipeManufacturingType));
                break;
            case "LengthStatus":
                builder.AddContent(0, DisplayHelper.GetWorkOrderLengthStatusText(wo.LengthStatus, wo.MinLength, wo.MaxLength));
                break;
            case "MaxLength":
                builder.AddContent(0, wo.MaxLength?.ToString("G29") ?? "-");
                break;
            case "MinLength":
                builder.AddContent(0, wo.MinLength?.ToString("G29") ?? "-");
                break;
            case "TotalQuantity":
                builder.AddContent(0, wo.TotalQuantity);
                break;
            case "TotalWeight":
                builder.AddContent(0, ((int)wo.TotalWeight).ToString());
                break;
            case "DeliveryState":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(wo.DeliveryState));
                break;
            case "DeliveryStateAppendix":
                builder.AddContent(0, wo.DeliveryStateAppendix ?? "-");
                break;
            case "StandardGrade":
                builder.AddContent(0, wo.StandardGrade ?? "-");
                break;
            case "WallThicknessType":
                builder.AddContent(0, DisplayHelper.GetWallThicknessTypeText(wo.WallThicknessType));
                break;
            case "TotalItemCount":
                builder.AddContent(0, wo.TotalItemCount);
                break;
            case "ScheduleStage":
                if (wo.ScheduleStage.HasValue)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetScheduleStageColor(wo.ScheduleStage.Value));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, IntStatusDisplayHelper.GetScheduleStageText(wo.ScheduleStage))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "UrgencyLevel":
                if (!string.IsNullOrEmpty(wo.UrgencyLevel))
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetUrgencyColor(wo.UrgencyLevel));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, wo.UrgencyLevel))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "RawMaterialLockRemark":
                builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, wo.RawMaterialLockRemark) ?? "-");
                break;
            // ===== 投料执行实况（2026-11-14 16 列）=====
            case "TotalInputWeight":
            case "NonBatchInputWeight":
            case "PlanMaterialInputWeight":
            case "PendingInputTotalWeight":
            case "PlanUnpurchasedWeight":
            case "OrderedPendingWeight":
            case "ArrivedPendingBatchWeight":
            {
                // 已投/待投的重量列（含两汇总列）：纯文本 + 右对齐 + 等宽数字（去 Chip，纵向成列）；0 值浅灰「-」降噪
                decimal? weight = col.Key switch
                {
                    "TotalInputWeight" => wo.TotalInputWeight,
                    "NonBatchInputWeight" => wo.NonBatchInputWeight,
                    "PlanMaterialInputWeight" => wo.PlanMaterialInputWeight,
                    "PendingInputTotalWeight" => wo.PendingInputTotalWeight,
                    "PlanUnpurchasedWeight" => wo.PlanUnpurchasedWeight,
                    "OrderedPendingWeight" => wo.OrderedPendingWeight,
                    _ => wo.ArrivedPendingBatchWeight
                };
                AddNumCell(builder, weight.HasValue && weight.Value > 0 ? "mp-num" : "mp-num mp-zero",
                    weight.HasValue && weight.Value > 0 ? ((int)weight.Value).ToString() : "-");
                break;
            }
            case "UnplannedUsedWeight":
            case "UnplannedPendingWeight":
            {
                // 非计划（已投 / 待投）：橙字纯文本（与计划料区分来源，去 Chip 降噪）
                decimal? unplanned = col.Key == "UnplannedUsedWeight" ? wo.UnplannedUsedWeight : wo.UnplannedPendingWeight;
                AddNumCell(builder, unplanned.HasValue && unplanned.Value > 0 ? "mp-num mp-num-warn" : "mp-num mp-zero",
                    unplanned.HasValue && unplanned.Value > 0 ? ((int)unplanned.Value).ToString() : "-");
                break;
            }
            case "DivertedPlanWeight":
                // 被挪用-原计划料：红字 + 负数显示（值本身为正，仅显示取负，突出「料被别人占用」的损失语义）
                AddNumCell(builder, wo.DivertedPlanWeight.HasValue && wo.DivertedPlanWeight.Value > 0
                        ? "mp-num mp-num-loss" : "mp-num mp-zero",
                    wo.DivertedPlanWeight.HasValue && wo.DivertedPlanWeight.Value > 0
                        ? "-" + ((int)wo.DivertedPlanWeight.Value).ToString() : "-");
                break;
            case "EstimatedInputRatio":
                // 总料满足率：≥100% 绿 / <100% 橙，0 或无值「-」
                AddRatioCell(builder, wo.EstimatedInputRatio);
                break;
            case "InputFlowRatio":
                // 已投料流转比 = 批次料流转比(F) + 非批次料流转比(D+S)（≥100% 绿 / <100% 橙，同范式）
                AddRatioCell(builder, wo.InputFlowRatio);
                break;
            case "PendingFlowRatio":
                // 待投料流转比 = 剩余计划折算率(R) + 库料未开卡折算率(U)（恒 ≥ 0，≥100% 绿 / <100% 橙，同范式）
                AddRatioCell(builder, wo.PendingFlowRatio);
                break;
            case "EstimatedInputStatus":
                // 总料状态：与「用料计划状态」同色系 Chip（0 未计划/1 部分/2 满足/3 超量）
                if (wo.EstimatedInputStatus.HasValue)
                {
                    var estimatedStatus = (MaterialPlanStatus)wo.EstimatedInputStatus.Value;
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", GetStatusColor(estimatedStatus));
                    builder.AddAttribute(3, "Class", GetStatusChipClass(estimatedStatus));
                    builder.AddAttribute(4, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, GetStatusText(estimatedStatus))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "FlowStatus":
                // 现批次料状态（工单流转状态，0 未投料/1 部分/2 满足/3 超量）：与「查询工单执行」同色
                if (wo.FlowStatus.HasValue)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetInputStatusColor(wo.FlowStatus.Value));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetFlowStatusText(wo.FlowStatus.Value))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "PlanInputConsistency":
                // 核查-用投料：0「-」正常（默认色）/ 1 疑问（Warning）
                if (wo.PlanInputConsistency.HasValue)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", GetPlanInputConsistencyColor(wo.PlanInputConsistency.Value));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, wo.PlanInputConsistencyText ?? "-")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "LatestPlanDate":
                // 日期类去 Chip，与「要求到货日」「理论截止投料日」视觉统一
                AddTextCell(builder, wo.LatestPlanDate?.ToString("yyyy-MM-dd") ?? "-", "mp-text mp-g4-text");
                break;
            case "MaterialPlanStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetStatusColor(wo.MaterialPlanStatus));
                builder.AddAttribute(3, "Class", GetStatusChipClass(wo.MaterialPlanStatus));
                builder.AddAttribute(4, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, GetStatusText(wo.MaterialPlanStatus))));
                builder.CloseComponent();
                break;
            case "MaterialPlanRate":
                // 用料计划满足率：与总料满足率同范式（≥100% 绿 / <100% 橙）
                AddRatioCell(builder, wo.MaterialPlanRate);
                break;
            case "PlanProportion":
                if (!string.IsNullOrEmpty(wo.PlanProportionText))
                {
                    builder.OpenComponent<MudText>(0);
                    builder.AddAttribute(1, "Typo", Typo.caption);
                    builder.AddAttribute(2, "Class", "text-wrap mp-proportion");
                    builder.AddAttribute(3, "Style", "max-width:180px;");
                    builder.AddAttribute(4, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, wo.PlanProportionText)));
                    builder.CloseComponent();
                }
                else
                {
                    builder.OpenComponent<MudText>(0);
                    builder.AddAttribute(1, "Typo", Typo.caption);
                    builder.AddAttribute(2, "Color", Color.Secondary);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "-")));
                    builder.CloseComponent();
                }
                break;
            case "MaxStandardCycle":
                AddNumCell(builder, wo.MaxStandardCycle > 0 ? "mp-num mp-g4-num" : "mp-num mp-zero",
                    wo.MaxStandardCycle > 0 ? $"{wo.MaxStandardCycle}天" : "-");
                break;
            case "CapacityWorkDays":
                AddNumCell(builder, wo.CapacityWorkDays.HasValue ? "mp-num mp-g4-num" : "mp-num mp-zero",
                    wo.CapacityWorkDays.HasValue ? $"{wo.CapacityWorkDays}天" : "-");
                break;
            case "TheoreticalCutoffDate":
                // 日期类去 Chip（原 Warning 底块），与另两个日期列视觉统一
                AddTextCell(builder, wo.TheoreticalCutoffDate?.ToString("yyyy-MM-dd") ?? "-", "mp-text mp-g4-text");
                break;
            case "LatestRequiredDate":
                AddTextCell(builder, wo.LatestRequiredDate?.ToString("yyyy-MM-dd") ?? "-", "mp-text mp-g4-text");
                break;
        }
    };

    // ========== 批量打印 ==========

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据，复用工单列表打印端点）</summary>
    private async Task PrintSelectedList()
    {
        if (!selectedWorkOrderIds.Any())
        {
            Snackbar.Add("请先选择要打印的工单", Severity.Warning);
            return;
        }

        // 列过多时各列被压缩到单字符放不下的宽度 → QuestPDF 布局冲突；A4 可显示列数上限 35 列（与后端 TablePrintHelper.MaxPrintColumns 同步），超限提前拦截并页面内警示
        const int MaxPrintColumns = 35;
        if (_visibleColumns.Count > MaxPrintColumns)
        {
            Snackbar.Add($"当前可见列过多（{_visibleColumns.Count} 列，打印上限 {MaxPrintColumns} 列），请通过列显隐精简后再打印", Severity.Warning);
            return;
        }

        try
        {
            var selectedItems = _pageItems
                .Where(i => selectedWorkOrderIds.Contains(i.Id))
                .Select(item =>
                {
                    var dict = new Dictionary<string, object>();
                    foreach (var col in _visibleColumns)
                        dict[col.Key] = GetCellDisplayText(item, col.Key) ?? "";
                    return dict;
                }).ToList();

            var request = new WorkOrderPrintListRequest
            {
                Title = "用料计划-工单列表",
                Items = selectedItems,
                Columns = _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList()
            };
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.WorkOrder}/order-print-list-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印选中计划（按用料计划类型勾选生成计划 PDF）</summary>
    private async Task PrintSelectedPlans()
    {
        if (!selectedWorkOrderIds.Any() || !anyPlanTypeSelected) return;

        var request = new MaterialPlanBatchPrintRequest
        {
            WorkOrderIds = selectedWorkOrderIds.ToArray(),
            IncludeSemi = includeSemi,
            IncludeFinish = includeFinish,
            IncludeRoundBarPiercing = includePiercing
        };

        try
        {
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.MaterialPlan}/print/batch";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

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
        extras["includePiercing"] = includePiercing.ToString();
        extras["includeSemi"] = includeSemi.ToString();
        extras["includeFinish"] = includeFinish.ToString();
        if (_linkFilter != null)
            extras["linkFilter"] = JsonSerializer.Serialize(_linkFilter);
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("materialplan", state);
    }
}
