using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Shared;
using MES.Blazor.Models;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Blazor.Services;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Scheduling;

public partial class BatchPlans
{
    private MudTable<BatchPlanDto>? table;
    private List<BatchPlanDto> _filteredItems = new();
    private int _totalCount;
    private int _pageSize = 10;
    private string _searchKeyword = string.Empty;
    private bool _isPlanning;
    /// <summary>计划字段内联编辑权限（SchedulingEditor/Full/Admin）；无权限时只读展示</summary>
    private bool _canEdit;
    private HashSet<BatchPlanDto> _selectedItems = new();
    private List<BatchPlanDto> _filteredAllItems = new();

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
    private List<BatchPlanDto> CurrentPageItems()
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

    private void ToggleSelection(BatchPlanDto item, bool selected)
    {
        if (selected)
            _selectedItems.Add(item);
        else
            _selectedItems.Remove(item);
    }

    // 排序状态
    private string sortColumn = "ProductionBatchNo";
    private bool sortDescending = true;

    // ========== 工段筛选（配置驱动 Tab：冷轧冷拔生产模式 + 普通工段 + 固定检验） ==========
    // 多选并集：「全部」= 空集合；具体工段可叠加/取消，与「全部」互斥。
    private readonly HashSet<string> _selectedSections = new(StringComparer.OrdinalIgnoreCase);
    // 各 Tab 当前批次数（键 = Tab Key），用于隐藏无数据的 Tab 按钮；空字典 = 计数不可用，全部显示
    private Dictionary<string, int> _sectionTabCounts = new(StringComparer.Ordinal);
    // Tab Key=筛选传值（冷轧=ProcessKey、普通=SectionKey、检验=固定中文）、Display=显示名
    private List<BatchPlanSectionTabDto> _sectionTabs = new()
    {
        new BatchPlanSectionTabDto { Key = "", Display = "全部", Group = "fixed" }
    };

    /// <summary>
    /// 加载配置驱动工段 Tab 选项（后端按 ProcessDefinitions 冷轧冷拔启用生产模式 + StandardWorkDays 启用工段
    /// 扣除冷轧拔/表检 + 固定荒管检/在制检/成品检 组装）；失败降级仅"全部"。
    /// 同时剔除持久化恢复后已悬空的选择（选项被删/禁用）。
    /// </summary>
    private async Task LoadSectionTabOptionsAsync()
    {
        var options = await BatchPlanSvc.GetSectionTabOptionsAsync();
        var tabs = new List<BatchPlanSectionTabDto>
        {
            new BatchPlanSectionTabDto { Key = "", Display = "全部", Group = "fixed" }
        };
        if (options.Count > 0)
            tabs.AddRange(options);
        _sectionTabs = tabs;
        var validKeys = new HashSet<string>(_sectionTabs.Select(t => t.Key), StringComparer.OrdinalIgnoreCase);
        _selectedSections.RemoveWhere(k => !validKeys.Contains(k));
    }

    /// <summary>
    /// 刷新各 Tab 批次数（口径与点开该 Tab 的行数完全一致）：用于隐藏无数据的 Tab 按钮。
    /// 已选中的 Tab 若变为 0 条，则取消选择回退「全部」（不在此处触发数据重载，由调用方随后统一加载）。
    /// </summary>
    private async Task LoadSectionTabCountsAsync()
    {
        try
        {
            _sectionTabCounts = await BatchPlanSvc.GetSectionTabCountsAsync();
        }
        catch
        {
            _sectionTabCounts = new Dictionary<string, int>();
        }
        if (_sectionTabCounts.Count == 0)
            return; // 计数不可用时全部按钮保留
        _selectedSections.RemoveWhere(k =>
            !_sectionTabCounts.TryGetValue(k, out var count) || count <= 0);
    }

    /// <summary>Tab 按钮是否显示：全部常显；已选中项始终显示（避免选中的 Tab 因归零而消失）；其余按批次数 &gt; 0。</summary>
    private bool ShouldShowSectionTab(BatchPlanSectionTabDto tab)
    {
        if (tab.Key == "") return true;
        if (_selectedSections.Contains(tab.Key)) return true;
        if (_sectionTabCounts.Count == 0) return true;
        return _sectionTabCounts.TryGetValue(tab.Key, out var count) && count > 0;
    }

    // ========== Tab 汇总数据 ==========
    private int _tabBatchCount;
    private decimal _tabTotalWeight;
    private int _tabFlowBatchCount;
    private decimal _tabFlowBatchWeight;
    private int _tabKeyBatchCount;
    private decimal _tabKeyBatchWeight;

    // ========== 跨工段汇总卡片（仿原锁计划，默认折叠） ==========
    private bool _showSummaryCard;
    private bool _isLoadingSummary;
    private List<BatchPlanSummaryRowDto> _summaryRows = new();
    /// <summary>近日生产数据卡片：工段筛选（null=不筛选；含全部生产模式）</summary>
    private string? _selectedSummarySection;
    /// <summary>近日生产数据卡片：生产模式筛选（null=不筛选）</summary>
    private string? _selectedSummaryProcess;

    // ========== 近日检验数据卡片（独立卡片，复用质量上下文汇总） ==========
    private bool _showInspectionSummaryCard;
    private bool _isLoadingInspectionSummary;
    private List<QualityInspectionRecentSummaryRowDto> _inspectionSummaryRows = new();
    /// <summary>检验项目筛选（null=不筛选；含全部生产模式）</summary>
    private string? _selectedInspectionItem;
    /// <summary>生产模式筛选（null=不筛选）</summary>
    private string? _selectedInspectionProcess;

    // ========== 实时委外在产折叠卡片（按在产单位×工段二维表，懒加载） ==========
    private bool _showOutsourcePendingCard;
    private bool _isLoadingOutsourcePending;
    private SectionOutsourcePendingDto _outsourcePendingData = new();

    // ========== 段落流转分析折叠查询（纯表，无可持续天数字段，懒加载） ==========
    /// <summary>段落流转分析卡片入口开关（2026-12-29 暂时隐藏；恢复时改为 true）</summary>
    private static readonly bool ShowParagraphCardEntry = false;
    private bool _showParagraphCard;
    private bool _isLoadingParagraph;
    private List<SectionParagraphFlowAnalysisDto> _paragraphRows = new();

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // "空值"筛选哨兵（与排程计划页一致：GetFilterValue 对空值返回哨兵，筛选选项 Value=哨兵）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";
    // "非空"筛选哨兵（number 列筛选选项：非空/空）
    private const string FilterNotNull = "__EXCEL_FILTER_NOT_NULL__";

    /// <summary>状态跟踪组可空字符串列：筛选选项补充「空值」（null/空白统一归入空值）</summary>
    private static readonly HashSet<string> _nullableStringFilterKeys = new()
    {
        "CurrentGroupName", "CurrentSpec", "CurrentSectionName",
        "CurrentOutsource", "CurrentEquipmentName", "NextSectionName",
    };

    // ========== 列定义 ==========
    /// <summary>列显隐/顺序偏好版本（v16：当前设备默认显示；升版使已存旧偏好作废按新默认加载）</summary>
    private const string ColumnPrefsVersion = "v16";

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    // 全量数据缓存
    private List<BatchPlanDto> _allItems = new();

    // B33: 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "CurrentValidWeight", "MinLength", "MaxLength",
    };
    private int _lastSummedPage = -1;
    private int _lastSummedCount = -1;
    private int _lastSummedPageSize = -1;

    /// <summary>
    /// 永久隐藏列：冷轧排程维度列（本层/下层/下下层/实时）+ 匹配结果 + 批次基础多余字段
    /// （不在列显隐选择器显示，始终不显示；冷轧维度展示统一走 G11 判定结果 + G13 生产计划，2026-08-20 用户决策）
    /// </summary>
    private static readonly HashSet<string> _permanentlyHiddenColumnKeys = new()
    {
        // 冷轧排程(本层/下层/下下层/实时) 维度列
        "CurrentCR_ProcessType", "CurrentCR_BilletSpec", "CurrentCR_RollingSpec", "CurrentCR_ProductStatus", "CurrentCR_DeformedSeqCompleted",
        "NextCR_ProcessType", "NextCR_BilletSpec", "NextCR_RollingSpec", "NextCR_ProductStatus",
        "NextNextCR_ProcessType", "NextNextCR_BilletSpec", "NextNextCR_RollingSpec", "NextNextCR_ProductStatus",
        "RealTimeCR_ProcessType", "RealTimeCR_BilletSpec", "RealTimeCR_RollingSpec", "RealTimeCR_ProductStatus",
        // 冷轧排程(本层匹配)
        "CR_CompletionType",
        // 冷轧排程(下层匹配)
        "CR_RollType", "CR_SchedMachineNo",
        // 批次基础信息多余字段
        "MinLength", "MaxLength",
    };

    /// <summary>
    /// 获取可在列显隐选择器中切换的列（永久隐藏列不显示在列选择器）
    /// </summary>
    private List<ColumnDef> GetToggleableColumns() =>
        _allColumns.Where(c => !_permanentlyHiddenColumnKeys.Contains(c.Key)).ToList();

    private static List<ColumnDef> GetAllColumnDefs()
    {
        // G1: 批次基础信息（2026-12-21 用户指定顺序：挂牌号后接关联工单号等 6 字段；制造物品/制造状态移长度状态后；重量移制造状态后；原料钢号置成品规格前）
        var g1 = new List<ColumnDef>
        {
            new() { Key = "ProductionBatchNo",              Label = "生产批号",     SortKey = "ProductionBatchNo",              FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "TagNo",                Label = "挂牌号",       SortKey = "TagNo",                FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息", Visible = false },
            new() { Key = "WorkOrderNo",           Label = "关联工单号",   SortKey = "WorkOrderNo",           FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息", Visible = false },
            new() { Key = "SalesOrderNo",          Label = "订单号",       SortKey = "SalesOrderNo",          FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "Salesman",              Label = "业务员",       SortKey = "Salesman",              FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息", Visible = false },
            new() { Key = "CustomerShortName",     Label = "客户简称",     SortKey = "CustomerShortName",     FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "DeliveryState",         Label = "交货状态",     SortKey = "DeliveryState",         FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>(), GroupKey = 1, GroupName = "批次基础信息", DisplayConverter = v => v is DeliveryState dv ? DisplayHelper.GetDeliveryStateText(dv) : DisplayHelper.GetDeliveryStateText(v as string), Visible = false },
            new() { Key = "DeliveryDate",          Label = "交货日期",     SortKey = "DeliveryDate",          FilterType = "date", Width = "60", GroupKey = 1, GroupName = "批次基础信息", Visible = false },
            new() { Key = "ProductionType",        Label = "生产类型",     SortKey = "ProductionType",        FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<ProductionType>(), GroupKey = 1, GroupName = "批次基础信息", DisplayConverter = v => DisplayHelper.GetProductionTypeText(v?.ToString()), Visible = false },
            new() { Key = "PlantGrade",            Label = "原料钢号",     SortKey = "PlantGrade",            FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "Specification",         Label = "成品规格",     SortKey = "Specification",         FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "LengthStatus",          Label = "长度状态",     SortKey = "LengthStatus",          FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>(), GroupKey = 1, GroupName = "批次基础信息", DisplayConverter = v => v is LengthStatus ls ? DisplayHelper.GetLengthStatusText(ls) : DisplayHelper.GetLengthStatusText(v as string), Visible = false },
            new() { Key = "ManufacturingItem",     Label = "制造物品",     SortKey = "ManufacturingItem",     FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<OrderMatch>(), GroupKey = 1, GroupName = "批次基础信息", DisplayConverter = v => DisplayHelper.GetOrderMatchText(v?.ToString()), Visible = false },
            new() { Key = "ManufacturingStatus",   Label = "制造状态",     SortKey = "ManufacturingStatus",   FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>(), GroupKey = 1, GroupName = "批次基础信息", DisplayConverter = v => DisplayHelper.GetDeliveryStateText(v?.ToString()) },
            new() { Key = "CurrentValidWeight",    Label = "重量",         SortKey = "CurrentValidWeight",    FilterType = "number", Width = "60",  GroupKey = 1, GroupName = "批次基础信息" },
        };

        // G1 多余字段（用户决策：最小长度/最大长度 不显示，保留定义供搜索/筛选）
        var g1Hidden = new List<ColumnDef>
        {
            new() { Key = "MinLength",             Label = "最小长度",   SortKey = "MinLength",             FilterType = "number", Width = "60",  GroupKey = 1, GroupName = "批次基础信息" },
            new() { Key = "MaxLength",             Label = "最大长度",   SortKey = "MaxLength",             FilterType = "number", Width = "60",  GroupKey = 1, GroupName = "批次基础信息" },
        };

        // G3: 状态跟踪（照搬批次「现执行状态」组的原始字段口径 + 现执行序）
        var g3 = new List<ColumnDef>
        {
            new() { Key = "CurrentExecDate",        Label = "截止执行日",   SortKey = "CurrentExecDate",        FilterType = "date", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "CurrentGroupName",       Label = "当前道次",     SortKey = "CurrentGroupName",       FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "CurrentSpec",            Label = "当前规格",     SortKey = "CurrentSpec",            FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "CurrentSectionName",     Label = "当前工段",     SortKey = "CurrentSectionName",     FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "CurrentSectionCompleted", Label = "工段完工",    FilterType = "enum",   Width = "60", GroupKey = 3, GroupName = "状态跟踪",
                EnumOptions = new() { new("True", "完工"), new("False", "生产中") } },
            new() { Key = "CurrentOutsource",       Label = "当前委外",     SortKey = "CurrentOutsource",       FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "CurrentEquipmentName",   Label = "当前设备",     SortKey = "CurrentEquipmentName",   FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "NextSectionName",        Label = "下一工段",     SortKey = "NextSectionName",        FilterType = "string", Width = "60", GroupKey = 3, GroupName = "状态跟踪" },
            new() { Key = "ExecutionSequence",      Label = "现执行序",     SortKey = "ExecutionSequence",      FilterType = "number", Width = "60",  GroupKey = 3, GroupName = "状态跟踪" },
        };

        // G5: 冷轧排程（本层/下层/下下层维度明细可列显隐切换；匹配结果 CR_* 永久隐藏）
        var g5 = new List<ColumnDef>
        {
            new() { Key = "CurrentCR_ProcessType",  Label = "本层冷轧生产模式", FilterType = "string",  Width = "60", GroupKey = 5, GroupName = "冷轧排程(本层)" },
            new() { Key = "CurrentCR_BilletSpec",   Label = "本层来料规格", FilterType = "string",  Width = "60", GroupKey = 5, GroupName = "冷轧排程(本层)" },
            new() { Key = "CurrentCR_RollingSpec",  Label = "本层在轧规格", FilterType = "string",  Width = "60", GroupKey = 5, GroupName = "冷轧排程(本层)" },
            new() { Key = "CurrentCR_ProductStatus", Label = "本层产类",   FilterType = "string",  Width = "60",  GroupKey = 5, GroupName = "冷轧排程(本层)" },
            new() { Key = "CurrentCR_DeformedSeqCompleted", Label = "变形序完成", FilterType = "boolean", Width = "60", BoolTrueLabel = "完成", BoolFalseLabel = "否", GroupKey = 5, GroupName = "冷轧排程(本层)" },
            new() { Key = "NextCR_ProcessType",     Label = "下层冷轧生产模式", FilterType = "string",  Width = "60", GroupKey = 6, GroupName = "冷轧排程(下层)" },
            new() { Key = "NextCR_BilletSpec",      Label = "下层来料规格", FilterType = "string",  Width = "60", GroupKey = 6, GroupName = "冷轧排程(下层)" },
            new() { Key = "NextCR_RollingSpec",     Label = "下层在轧规格", FilterType = "string",  Width = "60", GroupKey = 6, GroupName = "冷轧排程(下层)" },
            new() { Key = "NextCR_ProductStatus",   Label = "下层产类",    FilterType = "string",  Width = "60",  GroupKey = 6, GroupName = "冷轧排程(下层)" },
            new() { Key = "NextNextCR_ProcessType", Label = "下下层冷轧生产模式", FilterType = "string", Width = "60", GroupKey = 9, GroupName = "冷轧排程(下下层)" },
            new() { Key = "NextNextCR_BilletSpec",  Label = "下下层来料规格", FilterType = "string", Width = "60", GroupKey = 9, GroupName = "冷轧排程(下下层)" },
            new() { Key = "NextNextCR_RollingSpec", Label = "下下层在轧规格", FilterType = "string", Width = "60", GroupKey = 9, GroupName = "冷轧排程(下下层)" },
            new() { Key = "NextNextCR_ProductStatus", Label = "下下层产类",  FilterType = "string",  Width = "60",  GroupKey = 9, GroupName = "冷轧排程(下下层)" },
            new() { Key = "RealTimeCR_ProcessType", Label = "冷轧生产模式",     FilterType = "string",  Width = "60", GroupKey = 12, GroupName = "冷轧排程(实时)" },
            new() { Key = "RealTimeCR_BilletSpec",  Label = "来料规格",     FilterType = "string",  Width = "60", GroupKey = 12, GroupName = "冷轧排程(实时)" },
            new() { Key = "RealTimeCR_RollingSpec", Label = "在轧规格",     FilterType = "string",  Width = "60", GroupKey = 12, GroupName = "冷轧排程(实时)" },
            new() { Key = "RealTimeCR_ProductStatus", Label = "产类",      FilterType = "string",  Width = "60",  GroupKey = 12, GroupName = "冷轧排程(实时)" },
            new() { Key = "CR_CompletionType",      Label = "在轧要求",    FilterType = "enum",   Width = "60",  GroupKey = 7, GroupName = "冷轧排程(本层匹配)", EnumOptions = DisplayHelper.GetCompletionTypeOptions(), DisplayConverter = v => DisplayHelper.GetCompletionTypeText(v as string) },
            new() { Key = "CR_RollType",            Label = "待轧要求",    FilterType = "enum",   Width = "60",  GroupKey = 8, GroupName = "冷轧排程(下层匹配)", EnumOptions = DisplayHelper.GetRollTypeOptions(), DisplayConverter = v => DisplayHelper.GetRollTypeText(v as string) },
            new() { Key = "CR_SchedMachineNo",      Label = "待轧设备号",   FilterType = "string", Width = "60", GroupKey = 8, GroupName = "冷轧排程(下层匹配)" },
        };

        // G4: 工单计划
        var g4 = new List<ColumnDef>
        {
            new() { Key = "UrgencyLevel",               Label = "工单紧急性",    SortKey = "UrgencyLevel",               FilterType = "string", Width = "60", GroupKey = 4, GroupName = "工单计划" },
            new() { Key = "ScheduleStage",               Label = "计划状态",     SortKey = "ScheduleStage",               FilterType = "enum", Width = "60", EnumOptions = new List<EnumOption> { new("-1","无此工单"), new("-2","非工单") }.Concat(DisplayHelper.GetPlanScheduleStageOptions()).ToList(), GroupKey = 4, GroupName = "工单计划", DisplayConverter = v => v is int s ? s switch { -1 => "无此工单", -2 => "非工单", _ => IntStatusDisplayHelper.GetPlanScheduleStageText(s) } : null },
            new() { Key = "AttentionProcess",             Label = "关注生产模式",   SortKey = "AttentionProcess",          FilterType = "string", Width = "60", GroupKey = 4, GroupName = "工单计划" },
            new() { Key = "AttentionProcessSectionSequence",    Label = "相应工段序",   SortKey = "AttentionProcessSectionSequence", FilterType = "number", Width = "60", GroupKey = 4, GroupName = "工单计划" },
            new() { Key = "ProductionFlowProperty",             Label = "生产流转性",    SortKey = "ProductionFlowProperty",           FilterType = "string", Width = "60", GroupKey = 4, GroupName = "工单计划" },
            new() { Key = "IsKeyBatch",                  Label = "重点生产批次",  FilterType = "boolean", Width = "60", GroupKey = 4, GroupName = "工单计划" },
        };

        // G10：需求调整（在工单管理页面编辑，批次页展示）
        var g10 = new List<ColumnDef>
        {
            new() { Key = "IsUrging",              Label = "催单",         FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 10, GroupName = "需求调整" },
            new() { Key = "IsBatchDelivery",       Label = "分批交货",     FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 10, GroupName = "需求调整" },
            new() { Key = "IsPaused",              Label = "暂停",         FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 10, GroupName = "需求调整" },
            new() { Key = "AdjustmentRemark",      Label = "调整备注",     FilterType = "string",  Width = "60", GroupKey = 10, GroupName = "需求调整" },
        };

        // G11：关联冷轧排程
        var g11 = new List<ColumnDef>
        {
            new() { Key = "IsFlow",                Label = "流转",        FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "FlowLevel",             Label = "等级",        FilterType = "enum",    Width = "60",  EnumOptions = DisplayHelper.GetScheduleTierOptions(), GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "TargetProcessType",     Label = "目标道次",    FilterType = "string",  Width = "60", GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "TargetSection",         Label = "目标工段",    FilterType = "string",  Width = "60",  GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "OuterDiameterSpan",     Label = "外径跨度",    FilterType = "string",  Width = "60",  GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "TargetExecSpec",        Label = "执行规格",    FilterType = "string",  Width = "60", GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "TargetSequence",        Label = "目标序",      FilterType = "number", Width = "60",  GroupKey = 11, GroupName = "关联冷轧排程" },
            new() { Key = "CompletionGoal",        Label = "完工目标",    FilterType = "enum",    Width = "60",  EnumOptions = new() { new("True", "完工"), new("False", "生产中") }, GroupKey = 11, GroupName = "关联冷轧排程" },
        };

        // G12：执行反馈（达标 + 序位差）
        var g12 = new List<ColumnDef>
        {
            new() { Key = "IsCompliant",         Label = "达标",       FilterType = "enum", Width = "60",  EnumOptions = new() { new("达标","达标"), new("未达标","未达标") }, GroupKey = 12, GroupName = "执行反馈", DisplayConverter = v => v as string },
            new() { Key = "SequenceDiff",        Label = "序位差",     SortKey = "SequenceDiff", FilterType = "number", Width = "60", GroupKey = 12, GroupName = "执行反馈" },
            new() { Key = "LastRecordTime",      Label = "延迟时间",   SortKey = "LastRecordTime", FilterType = "number", Width = "60", GroupKey = 12, GroupName = "执行反馈" },
        };

        // G13：生产计划（原「批次计划」薄表字段，持久化，内联编辑；外径跨度/执行规格/执行序/目标序 4 列不列入前端列）
        var g13 = new List<ColumnDef>
        {
            new() { Key = "PlanIsFlow",              Label = "流转",       FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanFlowLevel",           Label = "等级",       FilterType = "enum",    Width = "60",  EnumOptions = DisplayHelper.GetPlanFlowLevelOptions(), GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanFlowCRType",          Label = "目标道次",   FilterType = "string",  Width = "60", GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanFlowSection",         Label = "目标工段",   FilterType = "string",  Width = "60",  GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanCompletionGoal",      Label = "完工目标",   FilterType = "enum",    Width = "60", EnumOptions = new() { new("True", "完工"), new("False", "生产中") }, GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "IsGrabOrder",             Label = "抢单",       FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanIsPaused",            Label = "暂停",       FilterType = "boolean", Width = "60",  BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "生产计划" },
            new() { Key = "PlanRemark",              Label = "计划备注",   FilterType = "string",  Width = "60", GroupKey = 13, GroupName = "生产计划" },
        };

        var all = new List<ColumnDef>();
        all.AddRange(g5);
        all.AddRange(g4);   // 工单计划
        all.AddRange(g10);  // 需求调整（2026-12-21 移至「工单计划」组之后）
        all.AddRange(g11);
        all.AddRange(g1Hidden);
        all.AddRange(g1);   // 批次基础信息
        all.AddRange(g3);   // 状态跟踪（2026-12-21 移至生产计划组之前）
        all.AddRange(g13);  // 生产计划
        all.AddRange(g12);  // 执行反馈

        // 默认显示列白名单（2026-12-21 用户指定）；白名单之外一律默认隐藏，列显隐选择器仍可切换打开
        var defaultVisibleKeys = new HashSet<string>
        {
            // 工单计划
            "ScheduleStage",
            // 需求调整（催单/分批交货/暂停/调整备注 整组默认隐藏，2026-12-22 用户指定）
            // 批次基础信息（仅生产批号 + 关联工单号）
            "ProductionBatchNo", "WorkOrderNo",
            // 生产计划（G13 全 8 列默认显示）
            "PlanIsFlow", "PlanFlowLevel", "PlanFlowCRType", "PlanFlowSection",
            "PlanCompletionGoal", "IsGrabOrder", "PlanIsPaused", "PlanRemark",
            // 状态跟踪（截止执行日/当前道次/当前规格/当前工段/工段完工/当前委外/当前设备/下一工段）
            "CurrentExecDate", "CurrentGroupName", "CurrentSpec",
            "CurrentSectionName", "CurrentSectionCompleted", "CurrentOutsource",
            "CurrentEquipmentName", "NextSectionName",
            // 执行反馈（达标 + 序位差 默认显示）
            "IsCompliant", "SequenceDiff",
        };
        foreach (var c in all)
            c.Visible = defaultVisibleKeys.Contains(c.Key);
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

        var props = typeof(BatchPlanDto)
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
                else if (type == typeof(int?))
                {
                    var sum = pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal) || type == typeof(decimal?))
                {
                    // 页脚 = 当前页每行显示值（逐行向零截断为整数）相加
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(pageItems, prop);
                }
            }
            catch { }
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        if (_pageSums.TryGetValue(col.Key, out var sum))
            return sum;
        return "-";
    }

    // ========== 工段筛选 ==========

    private async Task OnSectionTabChanged(string? section)
    {
        if (string.IsNullOrEmpty(section))
        {
            // 「全部」：清空所有具体工段选择
            _selectedSections.Clear();
        }
        else if (!_selectedSections.Remove(section))
        {
            // 未选中 → 叠加；已选中 → 取消
            _selectedSections.Add(section);
        }
        _columnFilters.Clear();
        ResetInspectionDrillState();
        await SavePageStateAsync();
        await LoadDataAsync();
    }

    // ========== 数据加载（全量模式） ==========

    private async Task LoadDataAsync()
    {
        try
        {
            _allItems = await BatchPlanSvc.GetAllByTabsAsync(_selectedSections.Count == 0 ? null : _selectedSections);
            // 卡片下钻批号在最新列表中已不存在则自动清除（防列表恒空）
            if (_inspectionDrillBatchNos != null
                && !_allItems.Any(x => !string.IsNullOrWhiteSpace(x.ProductionBatchNo) && _inspectionDrillBatchNos.Contains(x.ProductionBatchNo)))
                ResetInspectionDrillState();
            UpdateTabSummary();
            BuildFilterOptionsFromData();
            if (table != null) { ApplyFiltersAndSort(); StateHasChanged(); }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _allItems = new();
            ClearTabSummaries();
        }
    }

    private void UpdateTabSummary()
    {
        _tabBatchCount = _allItems.Count;
        _tabTotalWeight = _allItems.Sum(x => x.CurrentValidWeight ?? 0m);
        var flowBatches = _allItems.Where(x => x.PlanIsFlow).ToList();
        _tabFlowBatchCount = flowBatches.Count;
        _tabFlowBatchWeight = flowBatches.Sum(x => x.CurrentValidWeight ?? 0m);
        // 重点批次 = 生产计划等级 == 优先急（PlanFlowLevel 1），与 G13 等级列口径一致
        var keyBatches = _allItems.Where(x => x.PlanFlowLevel == 1).ToList();
        _tabKeyBatchCount = keyBatches.Count;
        _tabKeyBatchWeight = keyBatches.Sum(x => x.CurrentValidWeight ?? 0m);
    }

    // ========== 跨工段汇总卡片（仿原锁计划，默认折叠，工具栏「近日生产数据」按钮切换显隐） ==========

    private void ToggleSummaryCard() => _showSummaryCard = !_showSummaryCard;

    // ========== 近日检验数据卡片（独立按钮切换显隐，与生产数据卡并排） ==========

    private void ToggleInspectionSummaryCard() => _showInspectionSummaryCard = !_showInspectionSummaryCard;

    private async Task LoadSummaryAsync()
    {
        try
        {
            _isLoadingSummary = true;
            StateHasChanged();
            _summaryRows = await BatchPlanSvc.GetSummaryAsync();
            ResetSummaryFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"汇总加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingSummary = false;
            StateHasChanged();
        }
    }

    /// <summary>当前筛选下的「近日生产数据」可见行（排除后端合计行）</summary>
    private List<BatchPlanSummaryRowDto> GetVisibleSummaryRows()
        => _summaryRows.Where(r => MatchSummaryFilter(r.SectionName, r.ProcessName)).ToList();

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
        if (_selectedSummarySection != null
            && !_summaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.SectionName ?? string.Empty, _selectedSummarySection, StringComparison.OrdinalIgnoreCase)))
            _selectedSummarySection = null;
        if (_selectedSummaryProcess != null
            && !_summaryRows.Any(r => !string.Equals(r.SectionName, "合计", StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.ProcessName ?? string.Empty, _selectedSummaryProcess, StringComparison.OrdinalIgnoreCase)))
            _selectedSummaryProcess = null;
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

    /// <summary>加载「近日检验数据」卡片（复用质量上下文汇总，按「检验项目+生产模式」）</summary>
    private async Task LoadInspectionSummaryAsync()
    {
        try
        {
            _isLoadingInspectionSummary = true;
            StateHasChanged();
            var result = await QualityInspectionSvc.GetRecentSummaryAsync();
            _inspectionSummaryRows = result?.Data ?? new();
            ResetInspectionFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"近日检验数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingInspectionSummary = false;
            StateHasChanged();
        }
    }

    /// <summary>当前筛选下的「近日检验数据」可见行</summary>
    private List<QualityInspectionRecentSummaryRowDto> GetVisibleInspectionRows()
        => _inspectionSummaryRows.Where(r =>
        {
            if (_selectedInspectionItem != null
                && !string.Equals(r.InspectionItem ?? string.Empty, _selectedInspectionItem, StringComparison.OrdinalIgnoreCase)) return false;
            if (_selectedInspectionProcess != null
                && !string.Equals(r.ProcessName ?? string.Empty, _selectedInspectionProcess, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }).ToList();

    /// <summary>点击检验项目：筛选该项目全部生产模式（并清掉模式筛选），再点取消</summary>
    private void ToggleInspectionItemFilter(string? inspectionItem)
    {
        var target = inspectionItem ?? string.Empty;
        var same = _selectedInspectionItem != null
            && string.Equals(_selectedInspectionItem, target, StringComparison.OrdinalIgnoreCase);
        _selectedInspectionItem = same ? null : target;
        _selectedInspectionProcess = null;
    }

    /// <summary>清除检验项目与生产模式筛选</summary>
    private void ClearInspectionItemFilter()
    {
        _selectedInspectionItem = null;
        _selectedInspectionProcess = null;
    }

    /// <summary>点击生产模式：同一模式再次点击=取消，否则筛选该模式（检验项目筛选保留）</summary>
    private void ToggleInspectionProcessFilter(string? processName)
    {
        var target = processName ?? string.Empty;
        _selectedInspectionProcess = _selectedInspectionProcess != null
            && string.Equals(_selectedInspectionProcess, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    /// <summary>清除生产模式筛选（保留检验项目筛选）</summary>
    private void ClearInspectionProcessFilter() => _selectedInspectionProcess = null;

    /// <summary>数据重载后筛选值已不存在则自动清除</summary>
    private void ResetInspectionFilterIfNoMatch()
    {
        if (_selectedInspectionItem != null
            && !_inspectionSummaryRows.Any(r => string.Equals(r.InspectionItem ?? string.Empty, _selectedInspectionItem, StringComparison.OrdinalIgnoreCase)))
            _selectedInspectionItem = null;
        if (_selectedInspectionProcess != null
            && !_inspectionSummaryRows.Any(r => string.Equals(r.ProcessName ?? string.Empty, _selectedInspectionProcess, StringComparison.OrdinalIgnoreCase)))
            _selectedInspectionProcess = null;
    }

    /// <summary>检验项目单元格样式（点击筛选）</summary>
    private string GetInspectionItemCellStyle(string? inspectionItem)
    {
        var isSelected = _selectedInspectionItem != null
            && string.Equals(_selectedInspectionItem, inspectionItem ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    /// <summary>生产模式单元格样式（被筛选的模式加下划线）</summary>
    private string GetInspectionProcessCellStyle(string? processName)
    {
        var isSelected = _selectedInspectionProcess != null
            && string.Equals(_selectedInspectionProcess, processName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:700;";
    }

    // ========== 实时委外在产折叠卡片（仿汇总卡片，懒加载） ==========

    private async Task ToggleOutsourcePendingCard()
    {
        _showOutsourcePendingCard = !_showOutsourcePendingCard;
        if (_showOutsourcePendingCard && _outsourcePendingData.Rows.Count == 0)
            await LoadOutsourcePendingAsync();
    }

    private async Task LoadOutsourcePendingAsync()
    {
        try
        {
            _isLoadingOutsourcePending = true;
            StateHasChanged();

            // 扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序，厂内车间由后端单独成行，末行「合计」
            _outsourcePendingData = (await SectionOutsourceSvc.GetPendingSummaryAsync()).Data
                ?? new SectionOutsourcePendingDto();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"实时委外在产加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingOutsourcePending = false;
            StateHasChanged();
        }
    }

    // ========== 段落/工段流转分析折叠查询（仿汇总卡片，懒加载） ==========

    private async Task ToggleParagraphCard()
    {
        _showParagraphCard = !_showParagraphCard;
        if (_showParagraphCard && _paragraphRows.Count == 0)
            await LoadParagraphAsync();
    }

    private async Task LoadParagraphAsync()
    {
        try
        {
            _isLoadingParagraph = true;
            StateHasChanged();
            var result = await SectionParagraphFlowAnalysisSvc.GetAnalysisAsync();
            _paragraphRows = result?.Success == true && result.Data != null
                ? result.Data
                : new List<SectionParagraphFlowAnalysisDto>();
            if (result?.Success != true)
                Snackbar.Add(result?.Message ?? "段落流转分析加载失败", Severity.Error);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"段落流转分析加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingParagraph = false;
            StateHasChanged();
        }
    }

    // ========== 产检负荷总览折叠卡片（按生产模式，懒加载） ==========

    private bool _showInspectionLoadCard;
    private bool _isLoadingInspectionLoad;
    private ProductionInspectionLoadDto _inspectionLoad = new();

    // 卡片下钻筛选（临时状态，不写入页面状态/列筛选偏好；再次点击同一格取消）
    private string? _inspectionDrillKey;
    private string? _inspectionDrillLabel;
    private HashSet<string>? _inspectionDrillBatchNos;

    private static string BuildInspectionDrillKey(InspectionLoadRowDto row, string colKey)
        => $"{row.ModeKey}|{colKey}";

    private bool IsInspectionDrillSelected(InspectionLoadRowDto row, string colKey)
        => _inspectionDrillKey == BuildInspectionDrillKey(row, colKey);

    /// <summary>卡片单元格样式：有数据可点（手型）；已选中的下钻格高亮加粗下划线</summary>
    private string GetInspectionLoadCellStyle(InspectionLoadRowDto row, string colKey, bool clickable)
    {
        const string baseStyle = "padding:4px 10px; border:1px solid #e0e0e0; text-align:center;";
        if (!clickable) return baseStyle;
        var style = baseStyle + "cursor:pointer;";
        if (IsInspectionDrillSelected(row, colKey))
            style += "background:#e3f2fd;font-weight:700;text-decoration:underline;";
        return style;
    }

    private static string GetUrgencyLevelLabel(string key)
        => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, key) ?? key;

    /// <summary>点击卡片数据值：按命中生产批号精确筛选下方列表；再次点击同一格取消</summary>
    private async Task OnInspectionLoadCellClick(
        InspectionLoadRowDto row, string colKey, string colLabel, IReadOnlyCollection<string>? batchNos)
    {
        if (batchNos == null || batchNos.Count == 0) return;
        var key = BuildInspectionDrillKey(row, colKey);
        if (_inspectionDrillKey == key)
        {
            ClearInspectionDrillFilter();
            return;
        }

        _inspectionDrillKey = key;
        _inspectionDrillBatchNos = new HashSet<string>(
            batchNos.Where(v => !string.IsNullOrWhiteSpace(v)), StringComparer.OrdinalIgnoreCase);
        _inspectionDrillLabel = $"{row.ModeName} · {colLabel}（{batchNos.Count}批）";

        if (table != null)
        {
            table.NavigateTo(0);
            ApplyFiltersAndSort();
        }
        StateHasChanged();
        try
        {
            await JS.InvokeVoidAsync("scrollToElement", "#batch-plan-list-table");
        }
        catch { }
    }

    private void ClearInspectionDrillFilter()
    {
        if (_inspectionDrillBatchNos == null && _inspectionDrillKey == null) return;
        ResetInspectionDrillState();
        if (table != null) ApplyFiltersAndSort();
        StateHasChanged();
    }

    private void ResetInspectionDrillState()
    {
        _inspectionDrillKey = null;
        _inspectionDrillLabel = null;
        _inspectionDrillBatchNos = null;
    }

    private async Task ToggleInspectionLoadCard()
    {
        _showInspectionLoadCard = !_showInspectionLoadCard;
        if (_showInspectionLoadCard && _inspectionLoad.Rows.Count == 0)
            await LoadInspectionLoadAsync();
    }

    private async Task LoadInspectionLoadAsync()
    {
        try
        {
            _isLoadingInspectionLoad = true;
            StateHasChanged();
            var result = await ProductionOverviewSvc.GetInspectionLoadAsync();
            _inspectionLoad = result?.Success == true && result.Data != null
                ? result.Data
                : new ProductionInspectionLoadDto();
            if (result?.Success != true)
                Snackbar.Add(result?.Message ?? "产检负荷总览加载失败", Severity.Error);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"产检负荷总览加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingInspectionLoad = false;
            StateHasChanged();
        }
    }

    /// <summary>取某紧急性档的单元格（无该档返回 null）</summary>
    private static InspectionLoadUrgencyCellDto? GetUrgencyCell(InspectionLoadRowDto row, string key)
        => row.UrgencyCells.TryGetValue(key, out var cell) ? cell : null;

    /// <summary>「N批/X.Xt」格式（0 批留空）</summary>
    private static string FormatLoadCountWeight(int count, decimal kg)
        => count > 0 ? $"{count}批/{(kg / 1000m).ToString("F1")}t" : string.Empty;

    /// <summary>打印「产检负荷总览」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintInspectionLoadTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#batch-plan-inspection-load-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "产检负荷总览");
            else
                Snackbar.Add("未找到可打印的产检负荷表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // 近日生产量数据重量(t) 格式化：kg /1000 显示 t（保留 1 位），0 值留空（防视觉污染，与生产记录页口径一致）
    private static string FormatT(decimal kg)
        => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;

    // 汇总行生产模式显示（Key → 配置表中文；空值显示「-」）
    private static string FormatSummaryProcess(string? processName)
        => string.IsNullOrWhiteSpace(processName) ? "-" : ProcessDisplayHelper.GetProcessNameText(processName);

    // 段落流转分析数值格式化：去尾零显示；空值显示 "-"
    private static string FormatParagraphNum(decimal? val)
        => val.HasValue ? val.Value.ToString("0.####") : "-";

    // 段落流转分析「待在产重量」=「N批/Y吨」；计数与吨均为零显示 "-"
    private static string FormatParagraphPending(int count, decimal? tons)
    {
        var t = tons ?? 0m;
        if (count <= 0 && t <= 0m) return "-";
        return $"{count}批/{t.ToString("0.#")}吨";
    }

    // 段落总况判定文字颜色（仿产检负荷总览风格：偏少红 / 过多橙 / 正常绿）
    private static string GetStatusTextColor(string? status) => status switch
    {
        SustainStatusKeys.Insufficient => "#d32f2f",
        SustainStatusKeys.Excessive => "#ef6c00",
        SustainStatusKeys.Normal => "#2e7d32",
        _ => "#424242"
    };

    // ========== 筛选上下文构建（内存数据驱动） ==========

    private void BuildFilterOptionsFromData()
    {
        _filterContextOptions.Clear();

        foreach (var col in _allColumns.Where(c => c.FilterType != null))
        {
            if (col.FilterType == "enum" && col.EnumOptions != null)
            {
                var enumOptions = col.EnumOptions.Select(e => new ExcelFilterOption
                {
                    Value = e.Value,
                    Display = e.Display,
                    Count = 0
                }).ToList();
                // 达标列追加"空值"筛选（生产计划流转=否 → null）
                if (col.Key == "IsCompliant")
                    enumOptions.Insert(0, new ExcelFilterOption { Value = FilterNull, Display = "空值", Count = 0 });
                _filterContextOptions[col.Key] = enumOptions;
            }
            else if (col.FilterType == "boolean")
            {
                var boolValues = _allItems.Select(x => GetFilterValue(x, col.Key)).Where(v => v != null).ToList();
                _filterContextOptions[col.Key] = new List<ExcelFilterOption>
                {
                    new() { Value = "True", Display = col.BoolTrueLabel ?? "是", Count = boolValues.Count(v => v == "True") },
                    new() { Value = "False", Display = col.BoolFalseLabel ?? "否", Count = boolValues.Count(v => v == "False") }
                };
            }
            else if (col.FilterType == "date")
            {
                var dateOptions = _allItems
                    .Select(x => GetFilterValue(x, col.Key))
                    .Where(v => v != null && v != FilterNull)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(v => v)
                    .Select(v => new ExcelFilterOption
                    {
                        Value = v!,
                        Display = v!,
                        Count = _allItems.Count(x => string.Equals(GetFilterValue(x, col.Key), v, StringComparison.OrdinalIgnoreCase))
                    })
                    .ToList();
                var dateNullCount = _allItems.Count(x => GetFilterValue(x, col.Key) == null || GetFilterValue(x, col.Key) == FilterNull);
                if (dateNullCount > 0)
                    dateOptions.Insert(0, new ExcelFilterOption { Value = FilterNull, Display = "空值", Count = dateNullCount });
                _filterContextOptions[col.Key] = dateOptions;
            }
            else if (col.FilterType == "number")
            {
                // 实际数值选项（DISTINCT 数值升序）+ 非空/空：供按具体数值筛选（工量差/执行序等），避免只有非空/空不实用
                var numericOptions = _allItems
                    .Select(x => GetFilterValue(x, col.Key))
                    .Where(v => v != null)
                    .GroupBy(v => v!)
                    .Select(g => new ExcelFilterOption { Value = g.Key, Display = g.Key, Count = g.Count() })
                    .OrderBy(o => decimal.TryParse(o.Value, out var d) ? d : decimal.MaxValue)
                    .ThenBy(o => o.Value, StringComparer.Ordinal)
                    .ToList();
                var options = new List<ExcelFilterOption>
                {
                    new() { Value = FilterNotNull, Display = "非空", Count = _allItems.Count(x => GetFilterValue(x, col.Key) != null) },
                    new() { Value = FilterNull,    Display = "空",   Count = _allItems.Count(x => GetFilterValue(x, col.Key) == null) },
                };
                options.AddRange(numericOptions);
                _filterContextOptions[col.Key] = options;
            }
            else if (col.FilterType == "string")
            {
                var distinct = _allItems
                    .Select(x => GetFilterValue(x, col.Key))
                    .Where(v => v != null && v != FilterNull)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(v => v)
                    .Select(v => new ExcelFilterOption
                    {
                        Value = v!,
                        Display = (col.Key switch
                        {
                            "SectionName" or "CurrentSectionName" or "NextSectionName" or "TargetSection" or "PlanFlowSection" => SectionDisplayHelper.GetSectionNameText(v!),
                            "ProcessName" or "ProcessGroupName" or "CurrentGroupName" or "NextProcess" or "AttentionProcess" or "PlanProductionAttentionProcess"
                                or "CurrentCR_ProcessType" or "NextCR_ProcessType" or "NextNextCR_ProcessType" or "TargetProcessType" or "PlanFlowCRType" => ProcessDisplayHelper.GetProcessNameText(v!),
                            "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey,v!),
                            "ProductionFlowProperty" or "PlanProductionFlowProperty" => DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey,v!),
                            _ => v!
                        }) ?? v!,
                        Count = 0
                    })
                    .ToList();

                // 工单紧急性：追加"空值"筛选选项（与排程计划 Plan 字段空值模式一致）
                if (col.Key == "UrgencyLevel")
                {
                    distinct.Insert(0, new ExcelFilterOption
                    {
                        Value = FilterNull,
                        Display = "空值",
                        Count = 0
                    });
                }
                // 状态跟踪组可空字符串列：追加"空值"筛选选项（如 当前委外/当前设备 为空时也能筛出）
                else if (_nullableStringFilterKeys.Contains(col.Key))
                {
                    distinct.Insert(0, new ExcelFilterOption
                    {
                        Value = FilterNull,
                        Display = "空值",
                        Count = _allItems.Count(x => GetFilterValue(x, col.Key) == null)
                    });
                }

                _filterContextOptions[col.Key] = distinct;
            }
        }
    }

    private static string? GetFilterValue(BatchPlanDto item, string key) => key switch
    {
        "ProductionBatchNo" => item.ProductionBatchNo,
        "TagNo" => item.TagNo,
        "PlantGrade" => item.PlantGrade,
        "CurrentValidWeight" => item.CurrentValidWeight?.ToString(),
        "ProductionType" => item.ProductionType,
        "ManufacturingItem" => item.ManufacturingItem?.ToString(),
        "ManufacturingStatus" => item.ManufacturingStatus,
        "WorkOrderNo" => item.WorkOrderNo,
        "SalesOrderNo" => item.SalesOrderNo,
        "Salesman" => item.Salesman,
        "CustomerShortName" => item.CustomerShortName,
        "DeliveryDate" => item.DeliveryDate == default ? null : item.DeliveryDate.ToString("yyyy-MM-dd"),
        "DeliveryState" => item.DeliveryState.HasValue ? item.DeliveryState.Value.ToString() : null,
        "Specification" => item.Specification,
        "LengthStatus" => item.LengthStatus.HasValue ? item.LengthStatus.Value.ToString() : null,
        "MinLength" => item.MinLength?.ToString("G29"),
        "MaxLength" => item.MaxLength?.ToString("G29"),
        "CurrentExecDate" => item.CurrentExecDate?.ToString("yyyy-MM-dd"),
        "CurrentGroupName" => string.IsNullOrWhiteSpace(item.CurrentGroupName) ? null : item.CurrentGroupName,
        "CurrentSpec" => string.IsNullOrWhiteSpace(item.CurrentSpec) ? null : item.CurrentSpec,
        "CurrentSectionName" => string.IsNullOrWhiteSpace(item.CurrentSectionName) ? null : item.CurrentSectionName,
        "CurrentSectionCompleted" => item.CurrentSectionCompleted is bool csc ? (csc ? "True" : "False") : null,
        "CurrentOutsource" => string.IsNullOrWhiteSpace(item.CurrentOutsource) ? null : item.CurrentOutsource,
        "CurrentEquipmentName" => string.IsNullOrWhiteSpace(item.CurrentEquipmentName) ? null : item.CurrentEquipmentName,
        "NextSectionName" => string.IsNullOrWhiteSpace(item.NextSectionName) ? null : item.NextSectionName,
        "ExecutionSequence" => item.ExecutionSequence?.ToString("0.##"),
        "UrgencyLevel" => item.UrgencyLevel ?? FilterNull,
        "ScheduleStage" => item.ScheduleStage.ToString(),
        "ProductionFlowProperty" => item.ProductionFlowProperty,
        "AttentionProcess" => item.AttentionProcess,
        "AttentionProcessSectionSequence" => item.AttentionProcessSectionSequence?.ToString(),
        "AdjustmentRemark" => item.AdjustmentRemark,
        "FlowLevel" => item.ScheduleTierDisplay,
        "TargetProcessType" => item.TargetProcessType,
        "TargetSection" => item.TargetSection,
        "OuterDiameterSpan" => item.OuterDiameterSpan,
        "TargetExecSpec" => item.TargetExecSpec,
        "TargetSequence" => item.TargetSequence?.ToString("0.##"),
        "CompletionGoal" => item.CompletionGoal is bool cg ? (cg ? "True" : "False") : null,
        "IsKeyBatch" => item.IsKeyBatch ? "True" : "False",
        "IsFlow" => item.IsFlow ? "True" : "False",
        "IsUrging" => item.IsUrging ? "True" : "False",
        "IsBatchDelivery" => item.IsBatchDelivery ? "True" : "False",
        "IsPaused" => item.IsPaused ? "True" : "False",
        "IsGrabOrder" => item.IsGrabOrder ? "True" : "False",
        "PlanRemark" => item.PlanRemark,
        "PlanIsPaused" => item.PlanIsPaused ? "True" : "False",
        "PlanIsFlow" => item.PlanIsFlow ? "True" : "False",
        "PlanFlowLevel" => item.PlanFlowLevelDisplay,
        "PlanFlowSection" => item.PlanFlowSection,
        "PlanFlowCRType" => item.PlanFlowCRType,
        "PlanCompletionGoal" => item.PlanCompletionGoal is bool pcg ? (pcg ? "True" : "False") : null,
        "CurrentCR_ProcessType" => item.CurrentCR_ProcessType,
        "CurrentCR_BilletSpec" => item.CurrentCR_BilletSpec,
        "CurrentCR_RollingSpec" => item.CurrentCR_RollingSpec,
        "CurrentCR_ProductStatus" => item.CurrentCR_ProductStatus ?? "",
        "CurrentCR_DeformedSeqCompleted" => item.CurrentCR_DeformedSeqCompleted != false ? "True" : "False",
        "NextCR_ProcessType" => item.NextCR_ProcessType,
        "NextCR_BilletSpec" => item.NextCR_BilletSpec,
        "NextCR_RollingSpec" => item.NextCR_RollingSpec,
        "NextCR_ProductStatus" => item.NextCR_ProductStatus ?? "",
        "NextNextCR_ProcessType" => item.NextNextCR_ProcessType,
        "NextNextCR_BilletSpec" => item.NextNextCR_BilletSpec,
        "NextNextCR_RollingSpec" => item.NextNextCR_RollingSpec,
        "NextNextCR_ProductStatus" => item.NextNextCR_ProductStatus ?? "",
        "RealTimeCR_ProcessType" => item.RealTimeCR_ProcessType,
        "RealTimeCR_BilletSpec" => item.RealTimeCR_BilletSpec,
        "RealTimeCR_RollingSpec" => item.RealTimeCR_RollingSpec,
        "RealTimeCR_ProductStatus" => item.RealTimeCR_ProductStatus ?? "",
        "CR_CompletionType" => item.CR_CompletionType,
        "CR_RollType" => item.CR_RollType,
        "CR_SchedMachineNo" => item.CR_SchedMachineNo,
        "IsCompliant" => item.IsCompliant,
        "SequenceDiff" => item.SequenceDiff?.ToString("0.##"),
        "LastRecordTime" => item.LastRecordTime.HasValue ? DelayTimeHelper.Format(item.LastRecordTime.Value) : null,
        _ => null
    };

    // ========== ExcelFilter 事件 ==========

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) { ApplyFiltersAndSort(); StateHasChanged(); }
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
        StateHasChanged();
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
        StateHasChanged();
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
        if (table != null) { ApplyFiltersAndSort(); StateHasChanged(); }
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        // 永久隐藏列：重置后仍强制不显示
        foreach (var col in _allColumns)
        {
            if (_permanentlyHiddenColumnKeys.Contains(col.Key))
                col.Visible = false;
        }
        await SaveColumnPrefs();
        await SavePageStateAsync();
        if (table != null) { ApplyFiltersAndSort(); StateHasChanged(); }
    }

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) { ApplyFiltersAndSort(); StateHasChanged(); }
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
            8 => "col-g16", // 2026-12-24：全站禁用粉色 col-g8，改靛蓝
            9 => "col-g9",
            10 => "col-g10",
            11 => "col-g11",
            12 => "col-g12",
            13 => "col-g13",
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
            8 => "col-g16-cell", // 2026-12-24：全站禁用粉色 col-g8，改靛蓝
            9 => "col-g9-cell",
            10 => "col-g10-cell",
            11 => "col-g11-cell",
            12 => "col-g12-cell",
            13 => "col-g13-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }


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
            totalWidth += col.GetEffectiveWidthPx(60);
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

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();

        // 从 ColumnPrefsService 恢复列顺序和显隐
        var savedPrefs = await ColumnPrefs.LoadAsync("batchplans", ColumnPrefsVersion);
        if (savedPrefs.Count > 0)
        {
            foreach (var s in savedPrefs)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                    {
                        match.Visible = s.Visible;

                        match.UserWidth = s.UserWidth;
                    }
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

        // 永久隐藏列：强制不显示（不参与列显隐选择器，任何偏好不覆盖）
        foreach (var col in _allColumns)
        {
            if (_permanentlyHiddenColumnKeys.Contains(col.Key))
                col.Visible = false;
        }

        // 将新字段移动到正确的组内位置（追加在末尾会导致组显示错乱）
        RepositionNewColumn("OuterDiameterSpan", "TargetSection");
        RepositionNewColumn("ProductionFlowProperty", "AttentionProcess");
        RepositionNewColumn("AttentionProcessSectionSequence", "AttentionProcess");

        // 从 PageState 恢复排序/筛选状态（列显隐/顺序由 ColumnPrefs 管理）
        var savedState = await PageState.LoadAsync("batchplans");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "ProductionBatchNo";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;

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

            // 工段多选恢复：优先新格式数组，兼容旧格式单值（selectedSection）
            if (savedState.Extras?.ContainsKey("selectedSections") == true)
            {
                try
                {
                    var list = JsonSerializer.Deserialize<List<string>>(savedState.Extras["selectedSections"]);
                    if (list != null)
                    {
                        foreach (var key in list.Where(k => !string.IsNullOrWhiteSpace(k)))
                            _selectedSections.Add(key);
                    }
                }
                catch { }
            }
            else if (savedState.Extras?.ContainsKey("selectedSection") == true)
            {
                var legacy = savedState.Extras["selectedSection"];
                if (!string.IsNullOrEmpty(legacy) && legacy != "全部")
                    _selectedSections.Add(legacy);
            }
        }

        // 配置驱动工段 Tab 加载（置于选择恢复之后，内部含悬空校验）
        await LoadSectionTabOptionsAsync();
        // 各 Tab 批次数（决定按钮显隐；已选中的 Tab 归零时回退「全部」）
        await LoadSectionTabCountsAsync();

        // 「生产批号」是否可点开「批次执行进度」弹窗：追踪端点策略为 BatchView，本页页级为 SchedulingView，
        // 两策略不对称 → 按角色降级：无批次查看权限的用户保持纯文本，不出现可点样式。
        // ⚠️ Policies.BatchView 是逗号分隔多角色串，ClaimsPrincipal.IsInRole 只认单个角色名 → 必须逐个展开判定。
        var authState = await AuthProvider.GetAuthenticationStateAsync();
        _canViewBatchProgress = Roles.Policies.BatchView
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(authState.User.IsInRole);
        // 计划字段内联编辑权限（SchedulingViewer 只读，无写入权限）
        _canEdit = Roles.Policies.SchedulingEdit
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(authState.User.IsInRole);

        await LoadDataAsync();
        await LoadSummaryAsync();
        await LoadInspectionSummaryAsync();
    }

    // ========== 批次执行进度弹窗 ==========

    /// <summary>当前用户是否有权查看批次执行进度（决定「生产批号」是否为可点链接）</summary>
    private bool _canViewBatchProgress;

    /// <summary>点「生产批号」弹「批次执行进度」卡片（不跳转批次详情页）</summary>
    private async Task OpenBatchProgressAsync(int batchId, string? batchNo)
    {
        if (batchId <= 0) return;
        var parameters = new DialogParameters
        {
            { nameof(BatchProgressDialog.BatchId), batchId },
            { nameof(BatchProgressDialog.ProductionBatchNo), batchNo }
        };
        var options = new DialogOptions
        {
            // ⚠️ MudBlazor 6.19 的 MaxWidth.ExtraLarge = max-width:1920px，再叠 FullWidth( width:calc(100% - 64px) )
            // 会几乎满屏、而卡片是 inline-flex 定宽卡 → 右侧大片留白。
            // 降到 Large(1280px) 且**不开 FullWidth**，让弹窗按内容自适应收缩。
            MaxWidth = MaxWidth.Large,
            CloseOnEscapeKey = true
        };
        await DialogService.ShowAsync<BatchProgressDialog>("批次执行进度", parameters, options);
    }

    /// <summary>
    /// 将新字段移动到指定锚点字段之后（兼容旧配置不包含此新字段时被追加到末尾）
    /// </summary>
    private void RepositionNewColumn(string newKey, string afterKey)
    {
        var newCol = _allColumns.FirstOrDefault(c => c.Key == newKey);
        if (newCol == null) return;
        var currentIdx = _allColumns.IndexOf(newCol);
        var anchorIdx = _allColumns.FindLastIndex(c => c.Key == afterKey);
        if (anchorIdx < 0) return;
        if (currentIdx == anchorIdx + 1) return; // 已在正确位置
        _allColumns.RemoveAt(currentIdx);
        var insertIdx = _allColumns.FindLastIndex(c => c.Key == afterKey);
        if (insertIdx >= 0)
            _allColumns.Insert(insertIdx + 1, newCol);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#batch-plan-list-table");
        }
        catch { }
        // 分页汇总改由 FooterContent 渲染期 EnsurePageSumsComputed 惰性重算（见该方法的注释说明）
    }

    // ========== Tab 汇总辅助方法 ==========

    private void ClearTabSummaries()
    {
        _tabBatchCount = 0;
        _tabTotalWeight = 0m;
        _tabFlowBatchCount = 0;
        _tabFlowBatchWeight = 0m;
        _tabKeyBatchCount = 0;
        _tabKeyBatchWeight = 0m;
    }

    // ========== 数据加载（从 _allItems 中筛选+排序+分页） ==========

    private void ApplyFiltersAndSort()
    {
        // 从 _allItems 中过滤
        var filtered = _allItems.ToList();

        // 1. 关键词搜索
        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            var kw = _searchKeyword;
            filtered = filtered.Where(x =>
                (x.ProductionBatchNo != null && x.ProductionBatchNo.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.TagNo != null && x.TagNo.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.PlantGrade != null && x.PlantGrade.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.WorkOrderNo != null && x.WorkOrderNo.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.Salesman != null && x.Salesman.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.Specification != null && x.Specification.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentGroupName != null && (ProcessDisplayHelper.GetProcessNameText(x.CurrentGroupName).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.CurrentGroupName.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.UrgencyLevel != null && x.UrgencyLevel.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.ProductionFlowProperty != null && x.ProductionFlowProperty.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.AttentionProcess != null && x.AttentionProcess.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.AdjustmentRemark != null && x.AdjustmentRemark.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.TargetProcessType != null && (ProcessDisplayHelper.GetProcessNameText(x.TargetProcessType).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.TargetProcessType.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.TargetSection != null && (SectionDisplayHelper.GetSectionNameText(x.TargetSection).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.TargetSection.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.PlanFlowSection != null && (SectionDisplayHelper.GetSectionNameText(x.PlanFlowSection).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.PlanFlowSection.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.PlanFlowCRType != null && x.PlanFlowCRType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.PlanRemark != null && x.PlanRemark.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CR_CompletionType != null && x.CR_CompletionType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CR_RollType != null && x.CR_RollType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CR_SchedMachineNo != null && x.CR_SchedMachineNo.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.DeliveryState != null && DisplayHelper.GetDeliveryStateText(x.DeliveryState.Value).Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.LengthStatus != null && DisplayHelper.GetLengthStatusText(x.LengthStatus.Value).Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentSectionName != null && (SectionDisplayHelper.GetSectionNameText(x.CurrentSectionName).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.CurrentSectionName.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.NextSectionName != null && (SectionDisplayHelper.GetSectionNameText(x.NextSectionName).Contains(kw, StringComparison.OrdinalIgnoreCase) || x.NextSectionName.Contains(kw, StringComparison.OrdinalIgnoreCase))) ||
                (x.CurrentSpec != null && x.CurrentSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentOutsource != null && x.CurrentOutsource.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentEquipmentName != null && x.CurrentEquipmentName.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.OuterDiameterSpan != null && x.OuterDiameterSpan.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.TargetExecSpec != null && x.TargetExecSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentCR_ProcessType != null && x.CurrentCR_ProcessType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentCR_BilletSpec != null && x.CurrentCR_BilletSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentCR_RollingSpec != null && x.CurrentCR_RollingSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextCR_ProcessType != null && x.NextCR_ProcessType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextCR_BilletSpec != null && x.NextCR_BilletSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextCR_RollingSpec != null && x.NextCR_RollingSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextNextCR_ProcessType != null && x.NextNextCR_ProcessType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextNextCR_BilletSpec != null && x.NextNextCR_BilletSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.NextNextCR_RollingSpec != null && x.NextNextCR_RollingSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.RealTimeCR_ProcessType != null && x.RealTimeCR_ProcessType.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.RealTimeCR_BilletSpec != null && x.RealTimeCR_BilletSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.RealTimeCR_RollingSpec != null && x.RealTimeCR_RollingSpec.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.CurrentCR_DeformedSeqCompleted != false ? "完成" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsCompliant != null && x.IsCompliant.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.SequenceDiff != null && x.SequenceDiff.Value.ToString("0.##").Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.LastRecordTime.HasValue && DelayTimeHelper.Format(x.LastRecordTime.Value).Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                // 中文显示文本列（enum/int/bool 档位）：计划状态/等级/布尔是·否
                (x.ScheduleStage switch { -1 => "无此工单", -2 => "非工单", _ => IntStatusDisplayHelper.GetPlanScheduleStageText(x.ScheduleStage) }).Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.ScheduleTierDisplay != null && x.ScheduleTierDisplay.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.PlanFlowLevelDisplay != null && x.PlanFlowLevelDisplay.Contains(kw, StringComparison.OrdinalIgnoreCase)) ||
                (x.IsKeyBatch ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsFlow ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.PlanIsFlow ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.PlanIsPaused ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.CompletionGoal switch { true => "完工", false => "生产中", _ => "" }).Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.PlanCompletionGoal switch { true => "完工", false => "生产中", _ => "" }).Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsGrabOrder ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsUrging ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsBatchDelivery ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (x.IsPaused ? "是" : "否").Contains(kw, StringComparison.OrdinalIgnoreCase)
            ).ToList();
        }

        // 2. ExcelFilter 列筛选
        if (_columnFilters.Count > 0)
        {
            filtered = filtered.Where(x => _columnFilters.All(f =>
            {
                var col = _allColumns.FirstOrDefault(c => c.Key == f.Key);
                if (col?.FilterType == "number")
                {
                    var hasNotNull = f.Value.Contains(FilterNotNull);
                    var hasNull = f.Value.Contains(FilterNull);
                    // 勾选的具体数值（除非空/空哨兵外的实际值）
                    var actualValues = f.Value.Where(v => v != FilterNotNull && v != FilterNull).ToHashSet();
                    var val = GetFilterValue(x, f.Key);
                    if (actualValues.Count > 0)
                    {
                        if (val != null && actualValues.Contains(val)) return true;
                        if (hasNull && val == null) return true;
                        if (hasNotNull && val != null) return true;
                        return false;
                    }
                    if (hasNotNull && hasNull) return true;
                    if (hasNotNull) return val != null;
                    if (hasNull) return val == null;
                    return false;
                }
                var enumVal = GetFilterValue(x, f.Key);
                if (enumVal == null) return f.Value.Contains(FilterNull);
                return f.Value.Contains(enumVal);
            })).ToList();
        }

        // 3. 产检负荷总览卡片下钻（按命中生产批号精确筛选；临时状态不持久化）
        if (_inspectionDrillBatchNos != null)
        {
            var drillNos = _inspectionDrillBatchNos;
            filtered = filtered
                .Where(x => !string.IsNullOrWhiteSpace(x.ProductionBatchNo) && drillNos.Contains(x.ProductionBatchNo))
                .ToList();
        }

        // 4. 排序
        filtered = ApplySorting(filtered, sortColumn, sortDescending);

        // 4. 赋全量数据给 _filteredItems（MudTable Items 模式自动分页）
        _filteredAllItems = filtered.ToList();
        _filteredItems = _filteredAllItems;
        _totalCount = _filteredItems.Count;
        ComputePageSums();
    }

    private void OnRowsPerPageChanged(int size)
    {
        _pageSize = size;
        ApplyFiltersAndSort();
        StateHasChanged();
        _ = SavePageStateAsync();
    }

    private static List<BatchPlanDto> ApplySorting(List<BatchPlanDto> items, string sortBy, bool desc)
    {
        var query = sortBy.ToLower() switch
        {
            "productionbatchno" => items.OrderBy(x => x.ProductionBatchNo ?? ""),
            "tagno" => items.OrderBy(x => x.TagNo ?? ""),
            "plantgrade" => items.OrderBy(x => x.PlantGrade ?? ""),
            "currentvalidweight" => items.OrderBy(x => x.CurrentValidWeight),
            "workorderno" => items.OrderBy(x => x.WorkOrderNo ?? ""),
            "salesman" => items.OrderBy(x => x.Salesman ?? ""),
            "deliverydate" => items.OrderBy(x => x.DeliveryDate),
            "deliverystate" => items.OrderBy(x => x.DeliveryState.HasValue ? DisplayHelper.GetDeliveryStateText(x.DeliveryState.Value) : ""),
            "specification" => items.OrderBy(x => x.Specification ?? ""),
            "lengthstatus" => items.OrderBy(x => x.LengthStatus.HasValue ? DisplayHelper.GetLengthStatusText(x.LengthStatus.Value) : ""),
            "minlength" => items.OrderBy(x => x.MinLength),
            "maxlength" => items.OrderBy(x => x.MaxLength),
            "currentexecdate" => items.OrderBy(x => x.CurrentExecDate),
            "currentgroupname" => items.OrderBy(x => x.CurrentGroupName ?? ""),
            "currentspec" => items.OrderBy(x => x.CurrentSpec ?? ""),
            "currentsectionname" => items.OrderBy(x => x.CurrentSectionName ?? ""),
            "currentsectioncompleted" => items.OrderBy(x => x.CurrentSectionCompleted),
            "currentoutsource" => items.OrderBy(x => x.CurrentOutsource ?? ""),
            "currentequipmentname" => items.OrderBy(x => x.CurrentEquipmentName ?? ""),
            "nextsectionname" => items.OrderBy(x => x.NextSectionName ?? ""),
            "currentcr_processtype" => items.OrderBy(x => x.CurrentCR_ProcessType ?? ""),
            "currentcr_billetspec" => items.OrderBy(x => x.CurrentCR_BilletSpec ?? ""),
            "currentcr_rollingspec" => items.OrderBy(x => x.CurrentCR_RollingSpec ?? ""),
            "currentcr_productstatus" => items.OrderBy(x => DisplayHelper.GetProductStatusText(x.CurrentCR_ProductStatus)),
            "currentcr_deformedseqcompleted" => items.OrderBy(x => x.CurrentCR_DeformedSeqCompleted),
            "nextcr_processtype" => items.OrderBy(x => x.NextCR_ProcessType ?? ""),
            "nextcr_billetspec" => items.OrderBy(x => x.NextCR_BilletSpec ?? ""),
            "nextcr_rollingspec" => items.OrderBy(x => x.NextCR_RollingSpec ?? ""),
            "nextcr_productstatus" => items.OrderBy(x => DisplayHelper.GetProductStatusText(x.NextCR_ProductStatus)),
            "nextnextcr_processtype" => items.OrderBy(x => x.NextNextCR_ProcessType ?? ""),
            "nextnextcr_billetspec" => items.OrderBy(x => x.NextNextCR_BilletSpec ?? ""),
            "nextnextcr_rollingspec" => items.OrderBy(x => x.NextNextCR_RollingSpec ?? ""),
            "nextnextcr_productstatus" => items.OrderBy(x => DisplayHelper.GetProductStatusText(x.NextNextCR_ProductStatus)),
            "realtimecr_processtype" => items.OrderBy(x => x.RealTimeCR_ProcessType ?? ""),
            "realtimecr_billetspec" => items.OrderBy(x => x.RealTimeCR_BilletSpec ?? ""),
            "realtimecr_rollingspec" => items.OrderBy(x => x.RealTimeCR_RollingSpec ?? ""),
            "realtimecr_productstatus" => items.OrderBy(x => DisplayHelper.GetProductStatusText(x.RealTimeCR_ProductStatus)),
            "cr_completiontype" => items.OrderBy(x => x.CR_CompletionType ?? ""),
            "cr_rolltype" => items.OrderBy(x => x.CR_RollType ?? ""),
            "cr_schedmachineno" => items.OrderBy(x => x.CR_SchedMachineNo ?? ""),
            "urgencylevel" => items.OrderBy(x => x.UrgencyLevel ?? ""),
            "schedulestage" => items.OrderBy(x => x.ScheduleStage),
            "productionflowproperty" => items.OrderBy(x => x.ProductionFlowProperty ?? ""),
            "attentionprocess" => items.OrderBy(x => x.AttentionProcess ?? ""),
            "attentionprocesssectionsequence" => items.OrderBy(x => x.AttentionProcessSectionSequence),
            "iskeybatch" => items.OrderBy(x => x.IsKeyBatch),
            "isurging" => items.OrderBy(x => x.IsUrging),
            "isbatchdelivery" => items.OrderBy(x => x.IsBatchDelivery),
            "ispaused" => items.OrderBy(x => x.IsPaused),
            "adjustmentremark" => items.OrderBy(x => x.AdjustmentRemark ?? ""),
            "isflow" => items.OrderBy(x => x.IsFlow),
            "flowlevel" => items.OrderBy(x => x.ScheduleTier),
            "targetprocesstype" => items.OrderBy(x => x.TargetProcessType ?? ""),
            "targetsection" => items.OrderBy(x => x.TargetSection ?? ""),
            "outerdiameterspan" => items.OrderBy(x => x.OuterDiameterSpan ?? ""),
            "targetexecspec" => items.OrderBy(x => x.TargetExecSpec ?? ""),
            "executionsequence" => items.OrderBy(x => x.ExecutionSequence),
            "targetsequence" => items.OrderBy(x => x.TargetSequence),
            "completiongoal" => items.OrderBy(x => x.CompletionGoal),
            "plancompletiongoal" => items.OrderBy(x => x.PlanCompletionGoal),
            "iscompliant" => items.OrderBy(x => x.IsCompliant),
            "sequencediff" => items.OrderBy(x => x.SequenceDiff),
            "lastrecordtime" => items.OrderBy(x => x.LastRecordTime),
            "isgraborder" => items.OrderBy(x => x.IsGrabOrder),
            "planremark" => items.OrderBy(x => x.PlanRemark ?? ""),
            "planisflow" => items.OrderBy(x => x.PlanIsFlow),
            "planispaused" => items.OrderBy(x => x.PlanIsPaused),
            "planflowlevel" => items.OrderBy(x => x.PlanFlowLevel),
            "planflowsection" => items.OrderBy(x => x.PlanFlowSection ?? ""),
            "planflowcrtype" => items.OrderBy(x => x.PlanFlowCRType ?? ""),
            _ => items.OrderBy(x => x.ProductionBatchNo ?? "")
        };
        return desc ? query.Reverse().ToList() : query.ToList();
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(BatchPlanDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            // G1
            case "ProductionBatchNo":
                if (_canViewBatchProgress && item.BatchId > 0)
                {
                    // 可点：弹「批次执行进度」卡片（不跳转批次详情页）
                    builder.OpenElement(0, "span");
                    builder.AddAttribute(1, "class", "cell-link");
                    builder.AddAttribute(2, "title", "查看批次执行进度");
                    builder.AddAttribute(3, "onclick", EventCallback.Factory.Create(this,
                        () => OpenBatchProgressAsync(item.BatchId, item.ProductionBatchNo)));
                    builder.AddContent(4, item.ProductionBatchNo);
                    builder.CloseElement();
                }
                else
                {
                    builder.AddContent(0, item.ProductionBatchNo);
                }
                break;
            case "TagNo":
                builder.AddContent(0, item.TagNo ?? "-");
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "CurrentValidWeight":
                builder.AddContent(0, item.CurrentValidWeight.HasValue ? ((int)item.CurrentValidWeight.Value).ToString() : "-");
                break;

            // G2
            case "ProductionType":
                builder.AddContent(0, string.IsNullOrEmpty(item.ProductionType) ? "-" : DisplayHelper.GetProductionTypeText(item.ProductionType));
                break;
            case "ManufacturingItem":
                builder.AddContent(0, item.ManufacturingItem == null ? "-" : DisplayHelper.GetOrderMatchText(item.ManufacturingItem.Value));
                break;
            case "ManufacturingStatus":
                builder.AddContent(0, string.IsNullOrEmpty(item.ManufacturingStatus) ? "-" : DisplayHelper.GetDeliveryStateText(item.ManufacturingStatus));
                break;
            case "WorkOrderNo":
                // 点工单号 → 弹订单进度树，只出该工单的二级卡及其下方内容
                if (!string.IsNullOrEmpty(item.WorkOrderNo) && item.WorkOrderNo != WorkOrderNoSentinel.NotWorkOrder)
                {
                    builder.OpenElement(0, "a");
                    builder.AddAttribute(1, "class", "cell-link");
                    builder.AddAttribute(2, "style", "cursor:pointer;color:var(--mud-palette-primary);text-decoration:underline");
                    builder.AddAttribute(3, "onclick",
                        EventCallback.Factory.Create(this, () => OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressService, Snackbar, item.SalesOrderNo, item.WorkOrderNo)));
                    builder.AddContent(4, item.WorkOrderNo);
                    builder.CloseElement();
                }
                else
                {
                    builder.AddContent(0, item.WorkOrderNo);
                }
                break;
            case "SalesOrderNo":
                // 点订单号 → 弹整棵订单进度树
                if (!string.IsNullOrEmpty(item.SalesOrderNo))
                {
                    builder.OpenElement(0, "a");
                    builder.AddAttribute(1, "class", "cell-link");
                    builder.AddAttribute(2, "style", "cursor:pointer;color:var(--mud-palette-primary);text-decoration:underline");
                    builder.AddAttribute(3, "onclick",
                        EventCallback.Factory.Create(this, () => OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressService, Snackbar, item.SalesOrderNo, null)));
                    builder.AddContent(4, item.SalesOrderNo);
                    builder.CloseElement();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "Salesman":
                builder.AddContent(0, item.Salesman ?? "-");
                break;
            case "CustomerShortName":
                builder.AddContent(0, item.CustomerShortName ?? "-");
                break;
            case "DeliveryDate":
                // 0001-01-01（default）按生产批次列表显示样式显示为空
                builder.AddContent(0, item.DeliveryDate == default ? "" : item.DeliveryDate.ToString("yyyy-MM-dd"));
                break;
            case "DeliveryState":
                builder.AddContent(0, col.DisplayConverter?.Invoke(item.DeliveryState) as string ?? DisplayHelper.GetDeliveryStateText(item.DeliveryState));
                break;
            case "Specification":
                builder.AddContent(0, item.Specification);
                break;
            case "LengthStatus":
                // 定尺族分"定尺/多种定尺"两种显示（由工单层枚举值 LengthStatus.MultiFixed 直接承载），沿用工单维度口径
                builder.AddContent(0, item.LengthStatus.HasValue
                    ? DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus.Value)
                    : "-");
                break;
            case "MinLength":
                builder.AddContent(0, item.MinLength.HasValue ? ((int)item.MinLength.Value).ToString() : "-");
                break;
            case "MaxLength":
                builder.AddContent(0, item.MaxLength.HasValue ? ((int)item.MaxLength.Value).ToString() : "-");
                break;

            // G3
            case "CurrentExecDate":
                builder.AddContent(0, item.CurrentExecDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "CurrentGroupName":
                builder.AddContent(0, string.IsNullOrEmpty(item.CurrentGroupName) ? "-" : ProcessDisplayHelper.GetProcessNameText(item.CurrentGroupName));
                break;
            case "CurrentSpec":
                builder.AddContent(0, item.CurrentSpec ?? "-");
                break;
            case "CurrentSectionName":
                builder.AddContent(0, string.IsNullOrEmpty(item.CurrentSectionName) ? "-" : SectionDisplayHelper.GetSectionNameText(item.CurrentSectionName));
                break;
            case "CurrentSectionCompleted":
                builder.AddContent(0, string.IsNullOrEmpty(DisplayHelper.GetSectionCompletedText(item.CurrentSectionCompleted)) ? "-" : DisplayHelper.GetSectionCompletedText(item.CurrentSectionCompleted));
                break;
            case "CurrentOutsource":
                builder.AddContent(0, item.CurrentOutsource ?? "-");
                break;
            case "CurrentEquipmentName":
                builder.AddContent(0, item.CurrentEquipmentName ?? "-");
                break;
            case "NextSectionName":
                builder.AddContent(0, string.IsNullOrEmpty(item.NextSectionName) ? "-" : SectionDisplayHelper.GetSectionNameText(item.NextSectionName));
                break;
            case "ExecutionSequence":
                builder.AddContent(0, (item.ExecutionSequence ?? 0m).ToString("0.##"));
                break;

            // G4
            case "UrgencyLevel":
                var urgencyColor = DisplayHelper.GetUrgencyColor(item.UrgencyLevel);
                if (item.UrgencyLevel != null)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", urgencyColor);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey,item.UrgencyLevel))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "ScheduleStage":
                var stageColor = item.ScheduleStage switch
                {
                    -1 => Color.Error,
                    -2 => Color.Secondary,
                    0 => Color.Default,
                    1 => Color.Warning,
                    2 => Color.Success,
                    3 => Color.Info,
                    4 => Color.Secondary,
                    _ => Color.Default
                };
                var stageText = item.ScheduleStage switch
                {
                    -1 => "无此工单",
                    -2 => "非工单",
                    _ => IntStatusDisplayHelper.GetPlanScheduleStageText(item.ScheduleStage)
                };
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", stageColor);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, stageText)));
                builder.CloseComponent();
                break;
            case "AttentionProcess":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.AttentionProcess ?? "-"));
                break;
            case "IsKeyBatch":
                if (item.IsKeyBatch)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Error);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "否");
                }
                break;

            // G10: 需求调整
            case "IsUrging":
                if (item.IsUrging)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Error);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "否");
                }
                break;
            case "IsBatchDelivery":
                builder.AddContent(0, item.IsBatchDelivery ? "是" : "否");
                break;
            case "IsPaused":
                if (item.IsPaused)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Warning);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "否");
                }
                break;
            case "AdjustmentRemark":
                CellClampHelper.AddClampedText(builder, item.AdjustmentRemark ?? "-");
                break;

            // G11: 关联冷轧排程
            case "IsFlow":
                if (item.IsFlow)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Primary);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "否");
                }
                break;
            case "FlowLevel":
                var levelColor = item.ScheduleTier switch
                {
                    1 => Color.Error,
                    2 => Color.Success,   // 顺位急：原与待料急同为桔黄，2026-12-03 改绿（蓝已被「略」占用）
                    3 => Color.Warning,
                    4 => Color.Default,
                    5 => Color.Info,
                    _ => Color.Default
                };
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", levelColor);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ScheduleTierDisplay)));
                builder.CloseComponent();
                break;
            case "TargetProcessType":
                builder.AddContent(0, item.TargetProcessType == null ? "-" : ProcessDisplayHelper.GetProcessNameText(item.TargetProcessType));
                break;
            case "TargetSection":
                builder.AddContent(0, item.TargetSection == null ? "-" : SectionDisplayHelper.GetSectionNameText(item.TargetSection));
                break;
            case "OuterDiameterSpan":
                builder.AddContent(0, item.OuterDiameterSpan ?? "-");
                break;
            case "TargetExecSpec":
                builder.AddContent(0, item.TargetExecSpec ?? "-");
                break;
            case "TargetSequence":
                builder.AddContent(0, item.TargetSequence?.ToString("0.##") ?? "-");
                break;

            // G5: 冷轧排程
            case "CurrentCR_ProcessType":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.CurrentCR_ProcessType ?? "-"));
                break;
            case "CurrentCR_BilletSpec":
                builder.AddContent(0, item.CurrentCR_BilletSpec ?? "-");
                break;
            case "CurrentCR_RollingSpec":
                builder.AddContent(0, item.CurrentCR_RollingSpec ?? "-");
                break;
            case "CurrentCR_ProductStatus":
                builder.AddContent(0, DisplayHelper.GetProductStatusText(item.CurrentCR_ProductStatus));
                break;
            case "CurrentCR_DeformedSeqCompleted":
                builder.AddContent(0, item.CurrentCR_DeformedSeqCompleted != false ? "完成" : "否");
                break;
            case "NextCR_ProcessType":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.NextCR_ProcessType ?? "-"));
                break;
            case "NextCR_BilletSpec":
                builder.AddContent(0, item.NextCR_BilletSpec ?? "-");
                break;
            case "NextCR_RollingSpec":
                builder.AddContent(0, item.NextCR_RollingSpec ?? "-");
                break;
            case "NextCR_ProductStatus":
                builder.AddContent(0, DisplayHelper.GetProductStatusText(item.NextCR_ProductStatus));
                break;
            case "NextNextCR_ProcessType":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.NextNextCR_ProcessType ?? "-"));
                break;
            case "NextNextCR_BilletSpec":
                builder.AddContent(0, item.NextNextCR_BilletSpec ?? "-");
                break;
            case "NextNextCR_RollingSpec":
                builder.AddContent(0, item.NextNextCR_RollingSpec ?? "-");
                break;
            case "NextNextCR_ProductStatus":
                builder.AddContent(0, DisplayHelper.GetProductStatusText(item.NextNextCR_ProductStatus));
                break;
            case "RealTimeCR_ProcessType":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.RealTimeCR_ProcessType ?? "-"));
                break;
            case "RealTimeCR_BilletSpec":
                builder.AddContent(0, item.RealTimeCR_BilletSpec ?? "-");
                break;
            case "RealTimeCR_RollingSpec":
                builder.AddContent(0, item.RealTimeCR_RollingSpec ?? "-");
                break;
            case "RealTimeCR_ProductStatus":
                builder.AddContent(0, DisplayHelper.GetProductStatusText(item.RealTimeCR_ProductStatus));
                break;
            case "CR_CompletionType":
                builder.AddContent(0, string.IsNullOrEmpty(item.CR_CompletionType) || item.CR_CompletionType == "None"
                    ? "-" : col.DisplayConverter?.Invoke(item.CR_CompletionType) ?? item.CR_CompletionType);
                break;
            case "CR_RollType":
                builder.AddContent(0, string.IsNullOrEmpty(item.CR_RollType) || item.CR_RollType == "None"
                    ? "-" : col.DisplayConverter?.Invoke(item.CR_RollType) ?? item.CR_RollType);
                break;
            case "CR_SchedMachineNo":
                builder.AddContent(0, item.CR_SchedMachineNo ?? "-");
                break;

            // G4: 生产流转性
            case "ProductionFlowProperty":
                builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey,item.ProductionFlowProperty) ?? "-");
                break;
            case "AttentionProcessSectionSequence":
                builder.AddContent(0, item.AttentionProcessSectionSequence?.ToString() ?? "-");
                break;

            // G11/G13: 完工目标（true=完工 / false=生产中 / null=-）
            case "CompletionGoal":
                builder.AddContent(0, item.CompletionGoal switch { true => "完工", false => "生产中", _ => "-" });
                break;
            case "PlanCompletionGoal":
                // 仅变形三工段 + 去油/酸洗存在「生产中」状态；其它工段只提供「完工」
                var allowPlanInProgress = SectionInProgressHelper.SupportsInProgress(item.PlanFlowSection);
                if (!_canEdit)
                {
                    builder.AddContent(0, item.PlanCompletionGoal switch
                    {
                        true => "完工",
                        false => allowPlanInProgress ? "生产中" : "-",
                        _ => "-"
                    });
                    break;
                }
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Value", item.PlanCompletionGoal switch
                {
                    true => "True",
                    false => allowPlanInProgress ? "False" : "",
                    _ => ""
                });
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, async v =>
                    await HandlePlanCompletionGoalChangedAsync(item, v)));
                builder.AddAttribute(3, "Dense", true);
                builder.AddAttribute(4, "Variant", Variant.Outlined);
                builder.AddAttribute(5, "Size", Size.Small);
                builder.AddAttribute(6, "Class", "compact-select");
                builder.AddAttribute(7, "Disabled", item.PlanIsPaused);
                builder.AddAttribute(8, "ChildContent", (RenderFragment)(b2 =>
                {
                    b2.OpenComponent<MudSelectItem<string>>(0);
                    b2.AddAttribute(1, "Value", "");
                    b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "-")));
                    b2.CloseComponent();
                    b2.OpenComponent<MudSelectItem<string>>(0);
                    b2.AddAttribute(1, "Value", "True");
                    b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "完工")));
                    b2.CloseComponent();
                    if (allowPlanInProgress)
                    {
                        b2.OpenComponent<MudSelectItem<string>>(0);
                        b2.AddAttribute(1, "Value", "False");
                        b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "生产中")));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;

            // G12: 执行反馈
            case "IsCompliant":
                if (item.IsCompliant == "达标")
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "达标")));
                    builder.CloseComponent();
                }
                else if (item.IsCompliant == "未达标")
                {
                    // 未达标样式：抢单=是 → 红色；抢单≠是 → 紫色（Color.Primary），与「序位差」一致
                    var failColor = item.IsGrabOrder ? Color.Error : Color.Primary;
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", failColor);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "未达标")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "SequenceDiff":
                if (item.SequenceDiff is decimal diffVal)
                {
                    // 差 ≤ 0 → 达标样式（绿）；差 > 0 → 未达标样式（抢单=是→红，否则→紫 Color.Primary）
                    var diffColor = diffVal <= 0m
                        ? Color.Success
                        : (item.IsGrabOrder ? Color.Error : Color.Primary);
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", diffColor);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, diffVal.ToString("0.##"))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "LastRecordTime":
                builder.AddContent(0, item.LastRecordTime.HasValue
                    ? DelayTimeHelper.Format(item.LastRecordTime.Value)
                    : "-");
                break;

            // G13: 生产计划（流转/等级为三规则自动展示；目标道次/目标工段/完工目标/暂停/抢单/计划备注可内联编辑）
            case "PlanIsFlow":
                if (item.PlanIsFlow)
                {
                    // 流转=是：高亮显示（蓝底白字）
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Primary);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "否");
                }
                break;
            case "PlanFlowLevel":
                var planLevelColor = item.PlanFlowLevel switch
                {
                    1 => Color.Error,
                    2 => Color.Success,   // 顺位急：同 G11 等级列，2026-12-03 改绿
                    3 => Color.Warning,
                    _ => Color.Default
                };
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", planLevelColor);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.PlanFlowLevelDisplay)));
                builder.CloseComponent();
                break;
            case "PlanFlowSection":
                if (!_canEdit)
                {
                    builder.AddContent(0, string.IsNullOrEmpty(item.PlanFlowSection) ? "-" : SectionDisplayHelper.GetSectionNameText(item.PlanFlowSection));
                    break;
                }
                var planTargetSections = !string.IsNullOrEmpty(item.PlanFlowCRType)
                    && item.PlanTargetSectionOptionsByProcess.TryGetValue(item.PlanFlowCRType, out var planSectionList)
                    ? planSectionList : new List<string>();
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Value", item.PlanFlowSection ?? "");
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, async v =>
                    await HandlePlanTargetSectionChangedAsync(item, v)));
                builder.AddAttribute(3, "Dense", true);
                builder.AddAttribute(4, "Variant", Variant.Outlined);
                builder.AddAttribute(5, "Size", Size.Small);
                builder.AddAttribute(6, "Class", "compact-select");
                builder.AddAttribute(7, "Disabled", item.PlanIsPaused || string.IsNullOrEmpty(item.PlanFlowCRType));
                builder.AddAttribute(8, "ChildContent", (RenderFragment)(b2 =>
                {
                    b2.OpenComponent<MudSelectItem<string>>(0);
                    b2.AddAttribute(1, "Value", "");
                    b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "-")));
                    b2.CloseComponent();
                    foreach (var opt in planTargetSections)
                    {
                        var display = SectionDisplayHelper.GetSectionNameText(opt);
                        b2.OpenComponent<MudSelectItem<string>>(0);
                        b2.AddAttribute(1, "Value", opt);
                        b2.AddAttribute(2, "Text", display);
                        b2.AddAttribute(3, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, display)));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "PlanFlowCRType":
                if (!_canEdit)
                {
                    builder.AddContent(0, string.IsNullOrEmpty(item.PlanFlowCRType) ? "-" : ProcessDisplayHelper.GetProcessNameText(item.PlanFlowCRType));
                    break;
                }
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Value", item.PlanFlowCRType ?? "");
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, async v =>
                    await HandlePlanTargetProcessChangedAsync(item, v)));
                builder.AddAttribute(3, "Dense", true);
                builder.AddAttribute(4, "Variant", Variant.Outlined);
                builder.AddAttribute(5, "Size", Size.Small);
                builder.AddAttribute(6, "Class", "compact-select");
                builder.AddAttribute(7, "Disabled", item.PlanIsPaused);
                builder.AddAttribute(8, "ChildContent", (RenderFragment)(b2 =>
                {
                    b2.OpenComponent<MudSelectItem<string>>(0);
                    b2.AddAttribute(1, "Value", "");
                    b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "-")));
                    b2.CloseComponent();
                    foreach (var opt in item.PlanTargetProcessOptions)
                    {
                        var display = ProcessDisplayHelper.GetProcessNameText(opt);
                        b2.OpenComponent<MudSelectItem<string>>(0);
                        b2.AddAttribute(1, "Value", opt);
                        b2.AddAttribute(2, "Text", display);
                        b2.AddAttribute(3, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, display)));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "PlanIsPaused":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.PlanIsPaused ? "是" : "否");
                    break;
                }
                builder.OpenComponent<MudSwitch<bool>>(0);
                builder.AddAttribute(1, "Value", item.PlanIsPaused);
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.PlanIsPaused = v;
                    await SavePlanFieldAsync(item);
                    // 读时覆盖：切回"否"需重新加载以恢复原流转字段显示（流转/等级/流转位等）
                    await LoadDataAsync();
                    // 暂停影响流转/重点统计 → 同步刷新跨工段汇总卡片
                    await LoadSummaryAsync();
                    await LoadInspectionSummaryAsync();
                }));
                builder.AddAttribute(3, "Color", Color.Warning);
                builder.AddAttribute(4, "Dense", true);
                builder.CloseComponent();
                break;
            case "IsGrabOrder":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.IsGrabOrder ? "是" : "否");
                    break;
                }
                builder.OpenComponent<MudSwitch<bool>>(0);
                builder.AddAttribute(1, "Value", item.IsGrabOrder);
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.IsGrabOrder = v;
                    await SavePlanFieldAsync(item);
                }));
                builder.AddAttribute(3, "Color", Color.Primary);
                builder.AddAttribute(4, "Dense", true);
                builder.CloseComponent();
                break;
            case "PlanRemark":
                if (!_canEdit)
                {
                    CellClampHelper.AddClampedText(builder, string.IsNullOrEmpty(item.PlanRemark) ? "-" : item.PlanRemark);
                    break;
                }
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Value", item.PlanRemark ?? "");
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, async v =>
                {
                    item.PlanRemark = string.IsNullOrEmpty(v) ? null : v;
                    await SavePlanFieldAsync(item);
                }));
                // ⚠️ 受控组件必须有 ValueExpression，否则输入回弹无法编辑（MudBlazor 6.19.1 已知问题）
                builder.AddAttribute(3, "ValueExpression", () => item.PlanRemark ?? "");
                builder.AddAttribute(4, "Dense", true);
                builder.AddAttribute(5, "Variant", Variant.Outlined);
                builder.AddAttribute(6, "Size", Size.Small);
                builder.AddAttribute(7, "Class", "compact-select");
                builder.CloseComponent();
                break;
        }
    };

    // ========== 计划安排 ==========

    private async Task HandlePlanAllAsync()
    {
        var confirmed = await DialogService.ShowMessageBox(
            "全量计划",
            "将按规则重置覆盖全部批次的生产计划（重点生产批次且关注生产模式为荒抛检/在制检/成检/弯管/打波/打翅 → 工单计划优先，等级=优先急；其余批次按关联冷轧排程口径；关联冷轧排程薄表同步更新）：流转/等级/目标道次/目标工段/完工目标/目标序/执行序/外径跨度/执行规格重置，手工调整标记清空，计划备注重置；抢单按自动规则重置（等级=优先急 → 是），暂停不变。是否继续？",
            yesText: "确认", cancelText: "取消");
        if (confirmed != true) return;
        await ExecutePlanAsync(keepAdjustment: false);
    }

    private async Task HandlePlanKeepAdjustmentAsync()
    {
        var confirmed = await DialogService.ShowMessageBox(
            "进度调整保留计划",
            "自动行照常按规则刷新（工单计划重点批次优先，其余按关联冷轧排程口径；含备注重置、抢单按自动规则重置〔等级=优先急 → 是〕，关联冷轧排程薄表同步更新）；手工调整行保留目标道次/目标工段/完工目标、计划备注、抢单及手工调整标记；流转/等级/执行序仍按规则刷新，暂停不变。是否继续？",
            yesText: "确认", cancelText: "取消");
        if (confirmed != true) return;
        await ExecutePlanAsync(keepAdjustment: true);
    }

    private async Task ExecutePlanAsync(bool keepAdjustment)
    {
        var actionName = keepAdjustment ? "进度调整保留计划" : "全量计划";
        try
        {
            _isPlanning = true;
            StateHasChanged();
            // 「计划安排」始终作用于全部批次，不受当前 Tab 选中影响
            var planned = keepAdjustment
                ? await BatchPlanScheduleSvc.PlanKeepAdjustmentAsync(null)
                : await BatchPlanScheduleSvc.PlanAllAsync(null);
            if (planned)
                Snackbar.Add($"{actionName}完成，正在刷新数据...", Severity.Success);
            else
                Snackbar.Add($"没有可安排的批次（{actionName}未更新任何数据）", Severity.Warning);
            await LoadSectionTabCountsAsync();
            await LoadDataAsync();
            await LoadSummaryAsync();
            await LoadInspectionSummaryAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"{actionName}失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isPlanning = false;
            StateHasChanged();
        }
    }

    private async Task HandlePlanTargetProcessChangedAsync(BatchPlanDto item, string v)
    {
        var newProcess = string.IsNullOrWhiteSpace(v) ? null : v;
        if (newProcess != null)
        {
            if (!item.PlanTargetSectionOptionsByProcess.TryGetValue(newProcess, out var sections) || sections.Count == 0)
            {
                Snackbar.Add($"目标道次「{ProcessDisplayHelper.GetProcessNameText(newProcess)}」没有可用工段", Severity.Warning);
                StateHasChanged();
                return;
            }
            item.PlanFlowCRType = newProcess;
            // 原工段不在新道次候选中 → 自动取新道次第一个工段
            if (string.IsNullOrEmpty(item.PlanFlowSection) ||
                !sections.Any(s => string.Equals(s, item.PlanFlowSection, StringComparison.OrdinalIgnoreCase)))
                item.PlanFlowSection = sections[0];
        }
        else
        {
            // 目标道次选「-」= 清空整组目标
            item.PlanFlowCRType = null;
            item.PlanFlowSection = null;
            item.PlanCompletionGoal = null;
        }

        ClearUnsupportedInProgressGoal(item);
        await SavePlanFieldAsync(item);
        await LoadDataAsync();
    }

    private async Task HandlePlanTargetSectionChangedAsync(BatchPlanDto item, string v)
    {
        if (string.IsNullOrWhiteSpace(v))
        {
            // 目标工段选「-」= 清空整组目标（与目标道次选「-」同口径）
            item.PlanFlowCRType = null;
            item.PlanFlowSection = null;
            item.PlanCompletionGoal = null;
        }
        else
        {
            item.PlanFlowSection = v;
        }

        ClearUnsupportedInProgressGoal(item);
        await SavePlanFieldAsync(item);
        await LoadDataAsync();
    }

    private async Task HandlePlanCompletionGoalChangedAsync(BatchPlanDto item, string v)
    {
        if (string.IsNullOrEmpty(v))
        {
            item.PlanCompletionGoal = null;
        }
        else
        {
            if (string.IsNullOrEmpty(item.PlanFlowCRType) || string.IsNullOrEmpty(item.PlanFlowSection))
            {
                Snackbar.Add("请先选择目标道次和目标工段", Severity.Warning);
                StateHasChanged();
                return;
            }
            var isCompletion = string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
            if (!isCompletion && !SectionInProgressHelper.SupportsInProgress(item.PlanFlowSection))
            {
                Snackbar.Add($"目标工段「{SectionDisplayHelper.GetSectionNameText(item.PlanFlowSection)}」不存在「生产中」状态", Severity.Warning);
                StateHasChanged();
                return;
            }
            item.PlanCompletionGoal = isCompletion;
        }

        await SavePlanFieldAsync(item);
        await LoadDataAsync();
    }

    /// <summary>目标工段不支持「生产中」时清空完工目标并提示（切换目标工段/道次后调用）。</summary>
    private void ClearUnsupportedInProgressGoal(BatchPlanDto item)
    {
        if (item.PlanCompletionGoal != false || SectionInProgressHelper.SupportsInProgress(item.PlanFlowSection))
            return;
        item.PlanCompletionGoal = null;
        Snackbar.Add($"目标工段「{SectionDisplayHelper.GetSectionNameText(item.PlanFlowSection)}」不存在「生产中」状态，完工目标已清空", Severity.Warning);
    }

    private async Task SavePlanFieldAsync(BatchPlanDto item)
    {
        try
        {
            var dto = new BatchPlanScheduleDto
            {
                BatchId = item.BatchId,
                IsPaused = item.PlanIsPaused,
                IsFlow = item.PlanIsFlow,
                FlowLevel = item.PlanFlowLevel,
                FlowSection = item.PlanFlowSection,
                FlowCRType = item.PlanFlowCRType,
                PlanOuterDiameterSpan = item.PlanOuterDiameterSpan,
                FlowExecSpec = item.PlanFlowExecSpec,
                ExecutionSequence = item.PlanExecutionSequence,
                TargetSequence = item.PlanTargetSequence,
                CompletionGoal = item.PlanCompletionGoal,
                IsGrabOrder = item.IsGrabOrder,
                PlanRemark = item.PlanRemark,
            };
            await BatchPlanScheduleSvc.SaveAsync(dto);
            // 保存成功后刷新顶部汇总（流转批次/重点批次计数及重量）
            UpdateTabSummary();
            // 强制 MudTable 重新渲染 RowTemplate，确保 G12 执行反馈重算
            ApplyFiltersAndSort();
            StateHasChanged();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"保存失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));

        // 工段多选持久化（空数组 = 「全部」）
        extras["selectedSections"] = JsonSerializer.Serialize(_selectedSections.ToList());

        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = 1,
            Extras = extras
        };
        await PageState.SaveAsync("batchplans", state);
    }

    // ========== ColumnPrefs 持久化 ==========

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("batchplans", ColumnPrefsVersion, _allColumns);
    }

    // ========== 打印 ==========

    /// <summary>打印「近日生产数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintSummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#batch-plan-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "近日生产数据");
            else
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印「近日检验数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintInspectionSummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#batch-plan-inspection-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "近日检验数据");
            else
                Snackbar.Add("未找到可打印的近日检验数据表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印「实时委外在产」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintOutsourcePendingTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#batch-plan-outsource-pending-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "实时委外在产");
            else
                Snackbar.Add("未找到可打印的委外在产表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>打印「段落流转分析」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintParagraphAnalysis()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#batch-plan-paragraph-flow-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "段落流转分析");
            else
                Snackbar.Add("未找到可打印的段落流转表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private async Task PrintSelected()
    {
        if (_selectedItems.Count == 0)
        {
            Snackbar.Add("请先选择要打印的行", Severity.Warning);
            return;
        }

        try
        {
            var printColumns = _visibleColumns
                .Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label })
                .ToList();

            // 将 DTO 转为字典，枚举字段预先解析为中文显示文本
            var printItems = _selectedItems.Select(item =>
            {
                var dict = new Dictionary<string, object>();
                foreach (var col in _visibleColumns)
                {
                    dict[col.Key] = ResolvePrintValue(item, col);
                }
                return dict;
            }).ToList();

            var request = new BatchPlanPrintRequest
            {
                Title = "产检执行计划",
                Items = printItems,
                Columns = printColumns
            };

            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.BatchPlan}/print-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private static object ResolvePrintValue(BatchPlanDto item, ColumnDef col)
    {
        // 枚举列：使用 DisplayConverter
        if (col.DisplayConverter != null)
            return col.DisplayConverter(GetRawPropertyValue(item, col.Key)) ?? "";

        // 布尔列：用 BoolTrueLabel/BoolFalseLabel
        if (col.FilterType == "boolean")
        {
            var raw = GetRawPropertyValue(item, col.Key);
            if (raw is bool b)
                return b ? col.BoolTrueLabel : col.BoolFalseLabel;
            return raw?.ToString() ?? "-";
        }

        return GetRawPropertyValue(item, col.Key);
    }

    private static object GetRawPropertyValue(BatchPlanDto item, string key)
    {
        return (key switch
        {
            "ProductionBatchNo" => item.ProductionBatchNo ?? "",
            "TagNo" => item.TagNo ?? "",
            "PlantGrade" => item.PlantGrade ?? "",
            "CurrentValidWeight" => item.CurrentValidWeight,
            "ProductionType" => string.IsNullOrEmpty(item.ProductionType) ? "" : DisplayHelper.GetProductionTypeText(item.ProductionType),
            "ManufacturingItem" => item.ManufacturingItem == null ? "" : DisplayHelper.GetOrderMatchText(item.ManufacturingItem.Value),
            "ManufacturingStatus" => string.IsNullOrEmpty(item.ManufacturingStatus) ? "" : DisplayHelper.GetDeliveryStateText(item.ManufacturingStatus),
            "DeliveryState" => (object?)item.DeliveryState,
            "LengthStatus" => (object?)item.LengthStatus,
            "WorkOrderNo" => item.WorkOrderNo ?? "",
            "SalesOrderNo" => item.SalesOrderNo ?? "",
            "Salesman" => item.Salesman ?? "",
            "CustomerShortName" => item.CustomerShortName ?? "",
            "DeliveryDate" => item.DeliveryDate == default ? "" : item.DeliveryDate.ToString("yyyy-MM-dd"),
            "Specification" => item.Specification ?? "",
            "MinLength" => item.MinLength,
            "MaxLength" => item.MaxLength,
            "CurrentExecDate" => item.CurrentExecDate?.ToString("yyyy-MM-dd") ?? "",
            "CurrentGroupName" => ProcessDisplayHelper.GetProcessNameText(item.CurrentGroupName),
            "CurrentSpec" => item.CurrentSpec ?? "",
            "CurrentSectionName" => SectionDisplayHelper.GetSectionNameText(item.CurrentSectionName),
            "CurrentSectionCompleted" => DisplayHelper.GetSectionCompletedText(item.CurrentSectionCompleted),
            "CurrentOutsource" => item.CurrentOutsource ?? "",
            "CurrentEquipmentName" => item.CurrentEquipmentName ?? "",
            "NextSectionName" => SectionDisplayHelper.GetSectionNameText(item.NextSectionName),
            "ExecutionSequence" => (item.ExecutionSequence ?? 0m).ToString("0.##"),
            "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey,item.UrgencyLevel) ?? "",
            "ScheduleStage" => item.ScheduleStage,
            "AttentionProcess" => ProcessDisplayHelper.GetProcessNameText(item.AttentionProcess),
            "AttentionProcessSectionSequence" => item.AttentionProcessSectionSequence,
            "IsKeyBatch" => item.IsKeyBatch,
            "IsUrging" => item.IsUrging,
            "IsBatchDelivery" => item.IsBatchDelivery,
            "IsPaused" => item.IsPaused,
            "AdjustmentRemark" => item.AdjustmentRemark ?? "",
            "IsFlow" => item.IsFlow,
            "FlowLevel" => item.ScheduleTierDisplay,
            "TargetProcessType" => ProcessDisplayHelper.GetProcessNameText(item.TargetProcessType),
            "TargetSection" => item.TargetSection == null ? "" : SectionDisplayHelper.GetSectionNameText(item.TargetSection),
            "OuterDiameterSpan" => item.OuterDiameterSpan ?? "",
            "TargetExecSpec" => item.TargetExecSpec ?? "",
            "TargetSequence" => item.TargetSequence?.ToString("0.##") ?? "",
            "CompletionGoal" => item.CompletionGoal switch { true => "完工", false => "生产中", _ => "" },
            "IsCompliant" => item.IsCompliant ?? "",
            "SequenceDiff" => item.SequenceDiff?.ToString("0.##") ?? "",
            "LastRecordTime" => item.LastRecordTime.HasValue ? DelayTimeHelper.Format(item.LastRecordTime.Value) : "",
            "CurrentCR_ProcessType" => ProcessDisplayHelper.GetProcessNameText(item.CurrentCR_ProcessType),
            "CurrentCR_BilletSpec" => item.CurrentCR_BilletSpec ?? "",
            "CurrentCR_RollingSpec" => item.CurrentCR_RollingSpec ?? "",
            "CurrentCR_ProductStatus" => DisplayHelper.GetProductStatusText(item.CurrentCR_ProductStatus),
            "CurrentCR_DeformedSeqCompleted" => item.CurrentCR_DeformedSeqCompleted != false ? "完成" : "否",
            "NextCR_ProcessType" => ProcessDisplayHelper.GetProcessNameText(item.NextCR_ProcessType),
            "NextCR_BilletSpec" => item.NextCR_BilletSpec ?? "",
            "NextCR_RollingSpec" => item.NextCR_RollingSpec ?? "",
            "NextCR_ProductStatus" => DisplayHelper.GetProductStatusText(item.NextCR_ProductStatus),
            "NextNextCR_ProcessType" => ProcessDisplayHelper.GetProcessNameText(item.NextNextCR_ProcessType),
            "NextNextCR_BilletSpec" => item.NextNextCR_BilletSpec ?? "",
            "NextNextCR_RollingSpec" => item.NextNextCR_RollingSpec ?? "",
            "NextNextCR_ProductStatus" => DisplayHelper.GetProductStatusText(item.NextNextCR_ProductStatus),
            "RealTimeCR_ProcessType" => ProcessDisplayHelper.GetProcessNameText(item.RealTimeCR_ProcessType),
            "RealTimeCR_BilletSpec" => item.RealTimeCR_BilletSpec ?? "",
            "RealTimeCR_RollingSpec" => item.RealTimeCR_RollingSpec ?? "",
            "RealTimeCR_ProductStatus" => DisplayHelper.GetProductStatusText(item.RealTimeCR_ProductStatus),
            "CR_CompletionType" => DisplayHelper.GetCompletionTypeText(item.CR_CompletionType),
            "CR_RollType" => DisplayHelper.GetRollTypeText(item.CR_RollType),
            "CR_SchedMachineNo" => item.CR_SchedMachineNo ?? "",
            "PlanIsFlow" => item.PlanIsFlow,
            "PlanFlowLevel" => item.PlanFlowLevelDisplay,
            "PlanFlowSection" => string.IsNullOrEmpty(item.PlanFlowSection) ? "" : SectionDisplayHelper.GetSectionNameText(item.PlanFlowSection),
            "PlanFlowCRType" => ProcessDisplayHelper.GetProcessNameText(item.PlanFlowCRType),
            "PlanCompletionGoal" => item.PlanCompletionGoal switch { true => "完工", false => "生产中", _ => "" },
            "PlanIsPaused" => item.PlanIsPaused,
            "IsGrabOrder" => item.IsGrabOrder,
            "PlanRemark" => item.PlanRemark ?? "",
            "ProductionFlowProperty" => DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey,item.ProductionFlowProperty) ?? "",
            _ => ""
        })!;
    }
}
