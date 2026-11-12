using Microsoft.AspNetCore.Components;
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
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.WorkOrder;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.WorkOrders;

public partial class WorkOrderExecution
{
    private MudTable<WorkOrderExecutionSummaryDto>? table;
    private List<WorkOrderExecutionSummaryDto> _pageItems = new();
    private int _totalCount;
    private bool _isArrowNavSetup;
    private int _restoredPageIndex;
    private int _currentPageIndex = 1;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private int _pageSize = 10;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _deliveryDateFrom = string.Empty;
    private string _deliveryDateTo = string.Empty;

    // 排序状态
    private string sortColumn = "LastRefreshTime";
    private bool sortDescending = true;

    // 最后刷新时间
    private DateTime? lastRefreshTime;

    // 刷新状态
    private bool _isRefreshing;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    // 列显隐默认布局版本：调整默认显隐后须递增，使已持久化 PageState 失效、新默认立即生效（2026-09-08）
    private const string ColumnLayoutVersion = "v15";
    private string PageStateStorageKey => $"workorderexecution-{ColumnLayoutVersion}";

    private static List<ColumnDef> GetAllColumnDefs()
    {
        // G1: 工单基础数据
        var g1 = new List<ColumnDef>
        {
            new() { Key = "WorkOrderNo",             Label = "工单号",          SortKey = "WorkOrderNo",             FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Salesman",                Label = "业务员",          SortKey = "Salesman",                FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "CustomerShortName",       Label = "客户简称",        SortKey = "CustomerShortName",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SignDate",                Label = "订单日期",        SortKey = "SignDate",                FilterType = "date", Width = "120", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryDate",            Label = "交货日期",        SortKey = "DeliveryDate",            FilterType = "date", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DelayPenalty",            Label = "延期罚款",        SortKey = "DelayPenalty",            FilterType = "boolean", Width = "120", BoolTrueLabel = "是", BoolFalseLabel = "否", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SettlementMethod",        Label = "结算方式",        SortKey = "SettlementMethod",        FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetEnumFilterOptions<SettlementMethod>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SalesOrderNo",            Label = "订单号",          SortKey = "SalesOrderNo",            FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MaterialName",            Label = "物料名称",        SortKey = "MaterialName",            FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetEnumFilterOptions<PipeManufacturingType>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryState",           Label = "交货状态",        SortKey = "DeliveryState",           FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>(), GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryStateAppendix",   Label = "交态附录",        SortKey = "DeliveryStateAppendix",   FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "StandardGrade",           Label = "标准牌号",        SortKey = "StandardGrade",           FilterType = "string", Width = "120", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "PlantGrade",              Label = "工厂牌号",        SortKey = "PlantGrade",              FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Specification",           Label = "规格",            SortKey = "Specification",           FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "LengthStatus",            Label = "长度状态",        SortKey = "LengthStatus",            FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>(), GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "WallThicknessType",       Label = "壁厚类型",        SortKey = "WallThicknessType",       FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetEnumFilterOptions<WallThicknessType>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MinLength",               Label = "最小长度",        SortKey = "MinLength",               FilterType = "number", Width = "80", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MaxLength",               Label = "最大长度",        SortKey = "MaxLength",               FilterType = "number", Width = "80", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalItemCount",          Label = "含项次数",        SortKey = "TotalItemCount",          FilterType = "number", Width = "80", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalQuantity",           Label = "总支数",          SortKey = "TotalQuantity",           FilterType = "number", Width = "80", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalMeters",             Label = "总米数",          SortKey = "TotalMeters",             FilterType = "number", Width = "80", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalWeight",             Label = "总重量",          SortKey = "TotalWeight",             FilterType = "number", Width = "80", GroupKey = 1, GroupName = "基础数据" },
        };

        // G4: 用料计划及执行实况
        var g2 = new List<ColumnDef>
        {
            // 用料计划及执行实况（原「主号-」级列已取消，改按工单独立）
            new() { Key = "MaterialPlanStatus",      Label = "用料计划状态",    SortKey = "MaterialPlanStatus",      FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetMaterialPlanStatusOptions(), GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "MaterialPlanRate",        Label = "用料计划满足率",  SortKey = "MaterialPlanRate",        FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "MaterialPlanExecutionStatus", Label = "计划执行状态", SortKey = "MaterialPlanExecutionStatus", FilterType = "enum", EnumOptions = DisplayHelper.GetMaterialPlanExecutionStatusOptions(), Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "MaterialPlanProportion",   Label = "用料占比",       SortKey = "MaterialPlanProportion",   Width = "120",                             GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "TheoreticalCutoffDate",    Label = "理论截止投料日",  SortKey = "TheoreticalCutoffDate",   Width = "120", FilterType = "date",        GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "PlanTotalWeight",          Label = "计划-投料总重",      SortKey = "PlanTotalWeight",          FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "PlanOrderedWeight",        Label = "计划-已购量",        SortKey = "PlanOrderedWeight",        FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "UnpurchasedWeight",        Label = "计划-未购量",        SortKey = "UnpurchasedWeight",        FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "CutoffArrivalDate",        Label = "截止到料日",         SortKey = "CutoffArrivalDate",        Width = "120", FilterType = "date",        GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "ArrivedTotalWeight",       Label = "已购-到料",          SortKey = "ArrivedTotalWeight",       FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OrderedPendingWeight",     Label = "已购-未到",          SortKey = "OrderedPendingWeight",     FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "ArrivedPendingOutWeight",  Label = "到料-未出库",        SortKey = "ArrivedPendingOutWeight",  FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OutSelfUnopenedTotalWeight",   Label = "到料出库-未开卡",     SortKey = "OutSelfUnopenedTotalWeight",   FilterType = "number", Width = "130", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OutOtherUnopenedTotalWeight",  Label = "到料出库-未开卡被挪用", SortKey = "OutOtherUnopenedTotalWeight",  FilterType = "number", Width = "150", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OutSelfUsedTotalWeight",       Label = "到料出库-已开卡",     SortKey = "OutSelfUsedTotalWeight",       FilterType = "number", Width = "130", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OutOtherUsedTotalWeight",      Label = "到料出库-开卡被挪用", SortKey = "OutOtherUsedTotalWeight",      FilterType = "number", Width = "150", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OtherInventoryUnopenedWeight", Label = "计划外投料-库料未开卡", SortKey = "OtherInventoryUnopenedWeight", FilterType = "number", Width = "160", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OtherInventoryUsedWeight",     Label = "计划外投料-库料开卡",   SortKey = "OtherInventoryUsedWeight",     FilterType = "number", Width = "150", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "OtherSplitInputWeight",        Label = "计划外投料-批次拆分",   SortKey = "OtherSplitInputWeight",        FilterType = "number", Width = "150", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "PendingInputTotalWeight",      Label = "总量-待投料",         SortKey = "PendingInputTotalWeight",      FilterType = "number", Width = "120", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "TotalBatchInputWeight",        Label = "总量-批次已投料",     SortKey = "TotalBatchInputWeight",        FilterType = "number", Width = "130", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "UnplannedInputRate",           Label = "计划外投料率",        SortKey = "UnplannedInputRate",           FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "DivertedInputRate",            Label = "被挪用投料率",        SortKey = "DivertedInputRate",            FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "EstimatedInputRatio",          Label = "估算投料总比",        SortKey = "EstimatedInputRatio",          FilterType = "number", Width = "110", GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "EstimatedInputStatus",         Label = "估算用料状态",        SortKey = "EstimatedInputStatus",         FilterType = "enum",   Width = "120", EnumOptions = DisplayHelper.GetMaterialPlanStatusOptions(), GroupKey = 4, GroupName = "用料计划及执行实况" },
            new() { Key = "PlanInputConsistency",     Label = "到料实投一致性",  SortKey = "PlanInputConsistency",     FilterType = "enum", EnumOptions = DisplayHelper.GetPlanInputConsistencyOptions(), Width = "140", GroupKey = 4, GroupName = "用料计划及执行实况", HighlightCssClass = " col-header-consistency" },
        };

        // G16: 次品总量
        var g22 = new List<ColumnDef>
        {
            new() { Key = "ProcessInspectionDefectQty",    Label = "过程检次品总支",  SortKey = "ProcessInspectionDefectQty",    FilterType = "number", Width = "110", GroupKey = 16, GroupName = "次品总量" },
            new() { Key = "FinalInspectionDefectQty",      Label = "成检次品总支",    SortKey = "FinalInspectionDefectQty",      FilterType = "number", Width = "110", GroupKey = 16, GroupName = "次品总量" },
            new() { Key = "ConvertedFinishedDefectQty",    Label = "理算成品总次支",  SortKey = "ConvertedFinishedDefectQty",    FilterType = "number", Width = "110", GroupKey = 16, GroupName = "次品总量" },
            new() { Key = "ConvertedFinishedDefectWeight", Label = "理算成品总次重",  SortKey = "ConvertedFinishedDefectWeight", FilterType = "number", Width = "110", GroupKey = 16, GroupName = "次品总量" },
        };

        // G15「返整执行」整组已于 2026-11-02 删除（次品重量全链路不再计算后该组数据失去来源，用户拍板整组移除；
        // WorkOrderExecutionSummary 对应字段与读模型计算保留，仅列表页不再展示）

        // G12: 原始投料（原「主号-」级列已取消，保留工单级列）
        var g3 = new List<ColumnDef>
        {
            new() { Key = "InputStatus",             Label = "工单投料状态",   SortKey = "InputStatus",             FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetFlowStatusOptions(), GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "InputOutputRatio",        Label = "工单投料比",     SortKey = "InputOutputRatio",        FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "InputStartDate",          Label = "投料起始日",     SortKey = "InputStartDate",          FilterType = "date", Width = "120", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "InputEndDate",            Label = "投料截止日",     SortKey = "InputEndDate",            FilterType = "date", Width = "120", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "TotalBatchCount",         Label = "批次数",         SortKey = "TotalBatchCount",         FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "InputQuantity",           Label = "总支数",         SortKey = "InputQuantity",           FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "InputWeight",             Label = "总重量",         SortKey = "InputWeight",             FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "TheoreticalOutputQty",    Label = "理论成品支",     SortKey = "TheoreticalOutputQty",    FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
            new() { Key = "TheoreticalOutputWeight", Label = "理论成品重",     SortKey = "TheoreticalOutputWeight", FilterType = "number", Width = "80", GroupKey = 12, GroupName = "原始投料" },
        };

        // G13: 实际生产总流转（原「主号-」级列已取消，保留工单级列）
        // 2026-11-11：原「原始投料有效流转」组整组删除（有效批次数 ≡ 批次数、有效流转总支数/重量本就隐藏
        //   且锁死后 ≡ 总支数/总重量，均属重复值）；其中「流转成品支数/重量」两列迁入本组，置于「未完成批数」之后
        var g7 = new List<ColumnDef>
        {
            new() { Key = "FlowStatus",             Label = "工单流转状态",   SortKey = "FlowStatus",             FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetFlowStatusOptions(), GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "FlowOutputRatio",        Label = "工单流转比",     SortKey = "FlowOutputRatio",        FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "FlowTotalBatchCount",    Label = "总批次数",       SortKey = "FlowTotalBatchCount",    FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "FlowIncompleteBatchCount",Label = "未完成批数",    SortKey = "FlowIncompleteBatchCount",FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "ValidOutputQty",         Label = "流转成品支数",   SortKey = "ValidOutputQty",         FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "ValidOutputWeight",      Label = "流转成品重量",   SortKey = "ValidOutputWeight",      FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
            new() { Key = "FlowMaxRemainingWorkDays", Label = "最大剩余工量(天)",SortKey = "FlowMaxRemainingWorkDays", FilterType = "number", Width = "80", GroupKey = 13, GroupName = "实际生产总流转" },
        };

        // G17: 成品入库
        var g11 = new List<ColumnDef>
        {
            new() { Key = "OrderWarehousingStatus",  Label = "订单-入库状态",  SortKey = "OrderWarehousingStatus", FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetWarehousingStatusOptions(), Visible = false, GroupKey = 17, GroupName = "成品入库", Level = ColumnLevel.Order },
            new() { Key = "WoWarehousingStatus",     Label = "工单入库状态",    SortKey = "WoWarehousingStatus",     FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetWarehousingStatusOptions(), GroupKey = 17, GroupName = "成品入库" },
            new() { Key = "WarehousingStartDate",    Label = "入库起始日",    SortKey = "WarehousingStartDate",    FilterType = "date", Width = "120", GroupKey = 17, GroupName = "成品入库" },
            new() { Key = "WarehousingEndDate",      Label = "入库截止日",    SortKey = "WarehousingEndDate",      FilterType = "date", Width = "120", GroupKey = 17, GroupName = "成品入库" },
            new() { Key = "WarehousingTotalQty",     Label = "入库总支数",    SortKey = "WarehousingTotalQty",     FilterType = "number", Width = "80", GroupKey = 17, GroupName = "成品入库" },
            new() { Key = "WarehousingTotalWeight",  Label = "入库总重量",    SortKey = "WarehousingTotalWeight",  FilterType = "number", Width = "80", GroupKey = 17, GroupName = "成品入库" },
        };

        // G3: 实时关注（整体汇整，置于明细之前；原「主号-」前缀已取消，改按工单独立）
        var g12 = new List<ColumnDef>
        {
            new() { Key = "ScheduleStage",           Label = "关注",           SortKey = "ScheduleStage",           FilterType = "enum", Width = "120", EnumOptions = DisplayHelper.GetScheduleStageOptions(), GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "UrgencyLevel",            Label = "计划性",         SortKey = "UrgencyLevel",            FilterType = "string", Width = "120",                              GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "EstimatedProcessCompletionDate",Label = "预计完成日",SortKey = "EstimatedProcessCompletionDate", FilterType = "date", Width = "120", GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "DaysDiffFromDelivery",    Label = "交期相差天数",    SortKey = "DaysDiffFromDelivery",  FilterType = "number", Width = "80", Visible = false, GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "TotalRemainingWorkDays",  Label = "剩余总工量(天)",  SortKey = "TotalRemainingWorkDays",  FilterType = "number", Width = "80", Visible = false, GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "CapacityWorkDays",         Label = "产能工量(天)",   SortKey = "CapacityWorkDays",     FilterType = "number", Width = "80", Visible = false, GroupKey = 3, GroupName = "实时关注" },
            new() { Key = "RawMaterialLockRemark",   Label = "原锁备注",        SortKey = "RawMaterialLockRemark",   FilterType = "string", Width = "120",                              GroupKey = 3, GroupName = "实时关注" },
        };

        // G2: 工单需求调整
        var g13 = new List<ColumnDef>
        {
            new() { Key = "IsUrging",              Label = "催单",             SortKey = "IsUrging", FilterType = "boolean", Width = "80", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 2, GroupName = "工单需求调整" },
            new() { Key = "IsBatchDelivery",       Label = "分批交货",         SortKey = "IsBatchDelivery", FilterType = "boolean", Width = "80", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 2, GroupName = "工单需求调整" },
            new() { Key = "IsPaused",               Label = "暂停",             SortKey = "IsPaused", FilterType = "boolean", Width = "80", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 2, GroupName = "工单需求调整" },
            new() { Key = "IsForceCompleted",       Label = "强制完成",         SortKey = "IsForceCompleted", FilterType = "boolean", Width = "80", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 2, GroupName = "工单需求调整" },
            new() { Key = "AdjustmentRemark",       Label = "调整备注",         SortKey = "AdjustmentRemark", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "工单需求调整" },
        };

        // G18: 在产节点待量
        var g14 = new List<ColumnDef>
        {
            new() { Key = "PendingSectionRoughTube",       Label = "荒管处理待量(kg)",   SortKey = "PendingSectionRoughTube",       FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSectionWarehouseFix",    Label = "在制检待量(kg)",     SortKey = "PendingSectionWarehouseFix",    FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSection60Roll",          Label = "60冷轧待量(kg)",     SortKey = "PendingSection60Roll",          FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSection50Roll",          Label = "50冷轧待量(kg)",     SortKey = "PendingSection50Roll",          FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSection30Roll",          Label = "30冷轧待量(kg)",     SortKey = "PendingSection30Roll",          FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSection20Roll",          Label = "20冷轧待量(kg)",     SortKey = "PendingSection20Roll",          FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSectionThreeRoll",       Label = "三辊冷轧待量(kg)",   SortKey = "PendingSectionThreeRoll",       FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "PendingSectionDrawBench",       Label = "冷拔待量(kg)",       SortKey = "PendingSectionDrawBench",       FilterType = "number", Width = "90",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "DeformedProcessCompleted",      Label = "变形生产模式完成",       SortKey = "DeformedProcessCompleted",      FilterType = "boolean", Width = "100", Visible = false, BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "ProductionAttentionProcess",    Label = "生产关注生产模式",       SortKey = "ProductionAttentionProcess",    FilterType = "string", Width = "120", GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "ProductionFlowProperty",        Label = "生产流转性",         SortKey = "ProductionFlowProperty", FilterType = "string", Width = "100", Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
            new() { Key = "MaxBatchRemainingWorkDays",   Label = "最大剩余工量(天)", SortKey = "MaxBatchRemainingWorkDays", FilterType = "number", Width = "80",  Visible = false, GroupKey = 18, GroupName = "在产节点待量" },
        };

        // G5~G11: 7 种用料计划执行状况
        // G5: 圆棒穿孔
        var g15 = new List<ColumnDef>
        {
            new() { Key = "PiercingPlanWeight",        Label = "穿孔计划量(kg)",    SortKey = "PiercingPlanWeight",        FilterType = "number", Width = "80",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingSubOutWeight",      Label = "穿孔委外量(kg)",    SortKey = "PiercingSubOutWeight",      FilterType = "number", Width = "80",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingPendingOutsourceWeight", Label = "待委外(kg)",    SortKey = "PiercingPendingOutsourceWeight", FilterType = "number", Width = "90",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingSubStatus",         Label = "穿孔委外状态",      SortKey = "PiercingSubStatus",         FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingSubInWeight",       Label = "穿孔回收量(kg)",    SortKey = "PiercingSubInWeight",       FilterType = "number", Width = "80",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingSubPendingWeight",  Label = "穿孔待回收(kg)",    SortKey = "PiercingSubPendingWeight",  FilterType = "number", Width = "80",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingReturnStatus",      Label = "穿孔回收状态",      SortKey = "PiercingReturnStatus",      FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutWeight",         Label = "穿孔出库量(kg)",    SortKey = "PiercingOutWeight",         FilterType = "number", Width = "80",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingPendingOutWeight",  Label = "穿孔计划未出库(kg)", SortKey = "PiercingPendingOutWeight",  FilterType = "number", Width = "90",  GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutStatus",         Label = "穿孔出库状态",      SortKey = "PiercingOutStatus",         FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutSelfUnopenedWeight",  Label = "穿孔本工单未开卡(kg)", SortKey = "PiercingOutSelfUnopenedWeight",  FilterType = "number", Width = "130", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutOtherUnopenedWeight", Label = "穿孔挪用其它未开卡(kg)", SortKey = "PiercingOutOtherUnopenedWeight", FilterType = "number", Width = "135", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutSelfUsedWeight", Label = "穿孔出库本工单使用(kg)", SortKey = "PiercingOutSelfUsedWeight", FilterType = "number", Width = "125", GroupKey = 5, GroupName = "圆棒穿孔" },
            new() { Key = "PiercingOutOtherUsedWeight", Label = "穿孔出库挪用其它(kg)", SortKey = "PiercingOutOtherUsedWeight", FilterType = "number", Width = "120", GroupKey = 5, GroupName = "圆棒穿孔" },
        };
        // G6: 荒管采购
        var g16 = new List<ColumnDef>
        {
            new() { Key = "SemiPlanWeight",            Label = "荒管计划量(kg)",    SortKey = "SemiPlanWeight",            FilterType = "number", Width = "80",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOrderWeight",           Label = "荒管采购量(kg)",    SortKey = "SemiOrderWeight",           FilterType = "number", Width = "80",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiPendingPurchaseWeight", Label = "待购量(kg)",        SortKey = "SemiPendingPurchaseWeight", FilterType = "number", Width = "90",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOrderStatus",           Label = "荒管采购状态",      SortKey = "SemiOrderStatus",           FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiInWeight",              Label = "荒管到货量(kg)",    SortKey = "SemiInWeight",              FilterType = "number", Width = "80",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiPendingWeight",         Label = "荒管待货(kg)",      SortKey = "SemiPendingWeight",         FilterType = "number", Width = "80",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiInStatus",              Label = "荒管到货状态",      SortKey = "SemiInStatus",              FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutWeight",             Label = "荒管出库量(kg)",    SortKey = "SemiOutWeight",             FilterType = "number", Width = "80",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiPendingOutWeight",      Label = "荒管计划未出库(kg)", SortKey = "SemiPendingOutWeight",      FilterType = "number", Width = "90",  GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutStatus",             Label = "荒管出库状态",      SortKey = "SemiOutStatus",             FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutSelfUnopenedWeight",  Label = "荒管本工单未开卡(kg)", SortKey = "SemiOutSelfUnopenedWeight",  FilterType = "number", Width = "130", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutOtherUnopenedWeight", Label = "荒管挪用其它未开卡(kg)", SortKey = "SemiOutOtherUnopenedWeight", FilterType = "number", Width = "135", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutSelfUsedWeight",     Label = "荒管出库本工单使用(kg)", SortKey = "SemiOutSelfUsedWeight",  FilterType = "number", Width = "125", GroupKey = 6, GroupName = "荒管采购" },
            new() { Key = "SemiOutOtherUsedWeight",    Label = "荒管出库挪用其它(kg)", SortKey = "SemiOutOtherUsedWeight",   FilterType = "number", Width = "120", GroupKey = 6, GroupName = "荒管采购" },
        };
        // G7: 成品采购
        var g17 = new List<ColumnDef>
        {
            new() { Key = "FinishPlanWeight",          Label = "成品计划量(kg)",    SortKey = "FinishPlanWeight",          FilterType = "number", Width = "80",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOrderWeight",         Label = "成品采购量(kg)",    SortKey = "FinishOrderWeight",         FilterType = "number", Width = "80",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishPendingPurchaseWeight", Label = "待购量(kg)",      SortKey = "FinishPendingPurchaseWeight", FilterType = "number", Width = "90",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOrderStatus",         Label = "成品采购状态",      SortKey = "FinishOrderStatus",         FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishInWeight",            Label = "成品到货量(kg)",    SortKey = "FinishInWeight",            FilterType = "number", Width = "80",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishPendingWeight",       Label = "成品待货(kg)",      SortKey = "FinishPendingWeight",       FilterType = "number", Width = "80",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishInStatus",            Label = "成品到货状态",      SortKey = "FinishInStatus",            FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutWeight",           Label = "成品出库量(kg)",    SortKey = "FinishOutWeight",           FilterType = "number", Width = "80",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishPendingOutWeight",    Label = "成品计划未出库(kg)", SortKey = "FinishPendingOutWeight",    FilterType = "number", Width = "90",  GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutStatus",           Label = "成品出库状态",      SortKey = "FinishOutStatus",           FilterType = "enum", EnumOptions = DisplayHelper.GetPlanExecutionStatusOptions(), Width = "100", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutSelfUnopenedWeight",  Label = "成品本工单未开卡(kg)", SortKey = "FinishOutSelfUnopenedWeight",  FilterType = "number", Width = "130", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutOtherUnopenedWeight", Label = "成品挪用其它未开卡(kg)", SortKey = "FinishOutOtherUnopenedWeight", FilterType = "number", Width = "135", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutSelfUsedWeight",   Label = "成品出库本工单使用(kg)", SortKey = "FinishOutSelfUsedWeight", FilterType = "number", Width = "125", GroupKey = 7, GroupName = "成品采购" },
            new() { Key = "FinishOutOtherUsedWeight",  Label = "成品出库挪用其它(kg)", SortKey = "FinishOutOtherUsedWeight",  FilterType = "number", Width = "120", GroupKey = 7, GroupName = "成品采购" },
        };
        // G8: 库料使用（入方视角：本工单从仓库领用的料，仅统计来源入库批不属于本工单的部分）
        var g18 = new List<ColumnDef>
        {
            new() { Key = "InventoryOutUnopenedWeight", Label = "库料使用未开卡(kg)",   SortKey = "InventoryOutUnopenedWeight", FilterType = "number", Width = "130", GroupKey = 8, GroupName = "库料使用" },
            new() { Key = "InventoryOutSelfUsedWeight", Label = "库料使用本工单使用(kg)", SortKey = "InventoryOutSelfUsedWeight", FilterType = "number", Width = "145", GroupKey = 8, GroupName = "库料使用" },
        };
        // G9: 批号拆分投料
        var g19 = new List<ColumnDef>
        {
            new() { Key = "SplitInputWeight", Label = "批号拆分投料(kg)", SortKey = "SplitInputWeight", FilterType = "number", Width = "120", GroupKey = 9, GroupName = "批号拆分投料" },
        };

        var all = new List<ColumnDef>();
        // 按前端显示顺序排列
        all.AddRange(g1);   // 1  基础数据
        all.AddRange(g13);  // 2  工单需求调整
        all.AddRange(g12);  // 3  实时关注（整体汇整，置于明细之前）
        all.AddRange(g2);   // 4  用料计划及执行实况
        all.AddRange(g15);  // 5  圆棒穿孔
        all.AddRange(g16);  // 6  荒管采购
        all.AddRange(g17);  // 7  成品采购
        all.AddRange(g18);  // 8  库料使用
        all.AddRange(g19);  // 9  批号拆分投料
        all.AddRange(g3);   // 10 原始投料
        all.AddRange(g7);   // 11 实际生产总流转
        all.AddRange(g22);  // 12 次品总量
        all.AddRange(g11);  // 13 成品入库
        all.AddRange(g14);  // 14 在产节点待量

        // 默认列显隐：仅「基础数据(G1)」「实时关注(G3)」按现状显示，其余组全部默认隐藏（可经列显隐面板手动开启）
        foreach (var col in all)
        {
            if (col.GroupKey != 1 && col.GroupKey != 3)
                col.Visible = false;
        }

        return all;
    }

    // ========== 分页汇总 ==========

    /// <summary>当前页汇总值（列Key → 格式化后的汇总文本）</summary>
    private Dictionary<string, string> _pageSums = new();

    /// <summary>可汇总的数值列（支数/米数/重量）</summary>
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        // 支数 (int)
        "TotalItemCount", "TotalQuantity",
        "TotalBatchCount", "InputQuantity",
        "ValidBatchCount", "ValidInputQuantity",
        "ProcessInspectionDefectQty", "FinalInspectionDefectQty",
        "FlowTotalBatchCount", "FlowIncompleteBatchCount",
        "WarehousingTotalQty",
        // 支数 (decimal in DTO)
        "ValidOutputQty", "ConvertedFinishedDefectQty", "ConvertedFinishedDefectWeight",
        // 米数
        "TotalMeters",
        // 重量
        "TotalWeight",
        // G4: 用料计划及执行实况（计划/已购/到料/出库/其它投料/总量）
        "PlanTotalWeight", "PlanOrderedWeight", "UnpurchasedWeight",
        "ArrivedTotalWeight", "OrderedPendingWeight", "ArrivedPendingOutWeight",
        "OutSelfUnopenedTotalWeight", "OutOtherUnopenedTotalWeight", "OutSelfUsedTotalWeight", "OutOtherUsedTotalWeight",
        "OtherInventoryUnopenedWeight", "OtherInventoryUsedWeight", "OtherSplitInputWeight",
        "PendingInputTotalWeight", "TotalBatchInputWeight",
        "InputWeight", "TheoreticalOutputQty", "TheoreticalOutputWeight",
        "ValidInputWeight", "ValidOutputWeight",
        "WarehousingTotalWeight",
        // G18: 在产节点待量
        "PendingSectionRoughTube", "PendingSectionWarehouseFix",
        "PendingSection60Roll", "PendingSection50Roll",
        "PendingSection30Roll", "PendingSection20Roll",
        "PendingSectionThreeRoll", "PendingSectionDrawBench",
        // G4~G8: 用料计划执行重量
        "PiercingPlanWeight", "PiercingSubOutWeight", "PiercingSubInWeight", "PiercingSubPendingWeight",
        "SemiPlanWeight", "SemiOrderWeight", "SemiInWeight", "SemiPendingWeight",
        "FinishPlanWeight", "FinishOrderWeight", "FinishInWeight", "FinishPendingWeight",
        // 待委外 / 待购量（计划 − 已下单，不门控）
        "PiercingPendingOutsourceWeight", "SemiPendingPurchaseWeight", "FinishPendingPurchaseWeight",
        // G4~G8 新增: 出库量 / 计划未出库 / 出库四档（本工单未开卡 / 挪用其它未开卡 / 本工单使用 / 挪用其它）
        "PiercingOutWeight", "PiercingPendingOutWeight",
        "PiercingOutSelfUnopenedWeight", "PiercingOutOtherUnopenedWeight", "PiercingOutSelfUsedWeight", "PiercingOutOtherUsedWeight",
        "SemiOutWeight", "SemiPendingOutWeight",
        "SemiOutSelfUnopenedWeight", "SemiOutOtherUnopenedWeight", "SemiOutSelfUsedWeight", "SemiOutOtherUsedWeight",
        "FinishOutWeight", "FinishPendingOutWeight",
        "FinishOutSelfUnopenedWeight", "FinishOutOtherUnopenedWeight", "FinishOutSelfUsedWeight", "FinishOutOtherUsedWeight",
        // G8 库料使用 / G9 批号拆分投料
        "InventoryOutUnopenedWeight", "InventoryOutSelfUsedWeight",
        "SplitInputWeight",
    };

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(WorkOrderExecutionSummaryDto)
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
                    var sum = _pageItems.Sum(item => (decimal)(prop.GetValue(item) ?? 0m));
                    _pageSums[col.Key] = ((int)sum).ToString(); // §10.7: 列表页显示为整数
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal?))
                {
                    var sum = _pageItems.Sum(item => (decimal?)(prop.GetValue(item)) ?? 0m);
                    _pageSums[col.Key] = ((int)sum).ToString(); // §10.7: 列表页显示为整数
                }
            }
            catch
            {
                // ignore individual column sum errors
            }
        }
    }

    // ========== 行选中 ==========
    private HashSet<int> _selectedIds = new();

    private void SelectAllItems(bool selected)
    {
        if (selected)
        {
            foreach (var item in _pageItems)
                _selectedIds.Add(item.WorkOrderId);
        }
        else
        {
            foreach (var item in _pageItems)
                _selectedIds.Remove(item.WorkOrderId);
        }
    }

    private void ToggleSelection(WorkOrderExecutionSummaryDto item, bool selected)
    {
        if (selected)
            _selectedIds.Add(item.WorkOrderId);
        else
            _selectedIds.Remove(item.WorkOrderId);
    }

    // ========== 服务端数据加载 ==========

    private async Task<TableData<WorkOrderExecutionSummaryDto>> LoadDataFromServer(TableState state)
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
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "LastRefreshTime";
            var filtersJson = SerializeFilters();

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

            var result = await WorkOrderExecutionService.GetPagedAsync(query,
                signDateFrom: DateTime.TryParse(_dateFrom, out var dFrom) ? dFrom : null,
                signDateTo: DateTime.TryParse(_dateTo, out var dTo) ? dTo : null,
                deliveryDateStart: DateTime.TryParse(_deliveryDateFrom, out var ddf) ? ddf : null,
                deliveryDateEnd: DateTime.TryParse(_deliveryDateTo, out var ddt) ? ddt : null);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<WorkOrderExecutionSummaryDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;

                _totalCount = result.Data.TotalCount;
                _currentPageIndex = state.Page + 1;
                lastRefreshTime = _pageItems.Select(i => i.LastRefreshTime).DefaultIfEmpty().Max();
                ComputePageSums();
                await SavePageStateAsync();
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

        return new TableData<WorkOrderExecutionSummaryDto>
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
            // 显示 Key 与实体字段名不一致的列（如 ActualInputWeight→InputWeight）通过 FilterField 映射
            var field = _allColumns.FirstOrDefault(c => c.Key == kvp.Key)?.FilterField ?? kvp.Key;
            descriptors.Add(new FilterDescriptor
            {
                Field = field,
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
            var result = await WorkOrderExecutionService.GetFilterContextsAsync();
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
                    "ProcessName" or "ProcessGroupName" or "CurrentGroupName" or "NextProcess" or "PendingProcess" or "ProductionAttentionProcess" or "PlanProductionAttentionProcess" => ProcessDisplayHelper.GetProcessNameText(v),
                    "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, v) ?? v,
                    "ProductionFlowProperty" => DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey, v) ?? v,
                    "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, v) ?? v,
                    _ => v
                },
                Count = 0
            }).ToList();
        }

        // 将 FilterField 列的筛选选项映射回显示 Key（ActualInputWeight→InputWeight 等）
        foreach (var col in _allColumns)
        {
            if (string.IsNullOrEmpty(col.FilterField) || col.FilterField == col.Key) continue;
            if (!_filterContextOptions.ContainsKey(col.Key) && _filterContextOptions.TryGetValue(col.FilterField, out var mappedOptions))
            {
                _filterContextOptions[col.Key] = mappedOptions;
            }
        }

        // DelayPenalty 列显示中文
        if (_filterContextOptions.TryGetValue("DelayPenalty", out var delayOptions))
        {
            foreach (var opt in delayOptions)
            {
                opt.Display = opt.Value == "True" ? "是" : "否";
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

    // ========== 列显隐事件 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
        StateHasChanged();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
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

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();

        // 恢复排序/筛选/列显隐状态
        var savedState = await PageState.LoadAsync(PageStateStorageKey);
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "LastRefreshTime";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _dateFrom = savedState.Extras?.ContainsKey("dateFrom") == true ? savedState.Extras["dateFrom"] ?? string.Empty : string.Empty;
            _dateTo = savedState.Extras?.ContainsKey("dateTo") == true ? savedState.Extras["dateTo"] ?? string.Empty : string.Empty;
            _deliveryDateFrom = savedState.Extras?.ContainsKey("deliveryDateFrom") == true ? savedState.Extras["deliveryDateFrom"] ?? string.Empty : string.Empty;
            _deliveryDateTo = savedState.Extras?.ContainsKey("deliveryDateTo") == true ? savedState.Extras["deliveryDateTo"] ?? string.Empty : string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);

            // 恢复列显隐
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

            // 恢复列筛选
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
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#workorder-execution-list-table"))
                _isArrowNavSetup = false;
        }

        // 分组标题栏：测量实际列宽 + 同步滚动
        await JS.InvokeVoidAsync("initGroupHeaders", "#workorder-execution-list-table");
    }

    // ========== 单元格渲染 ==========

    /// <summary>渲染页脚汇总值</summary>
    private string RenderFooterCell(ColumnDef col)
    {
        if (_pageSums.TryGetValue(col.Key, out var sum))
            return sum;
        return "-";
    }

    /// <summary>单元格对齐：数值类字段居中，其它字段靠左</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        // G1 基础数据
        "MinLength" or "MaxLength" or "TotalItemCount" or "TotalQuantity" or "TotalMeters" or "TotalWeight" or
        // G4 用料计划及执行实况
        "MaterialPlanRate" or "PlanTotalWeight" or "PlanOrderedWeight" or "UnpurchasedWeight" or "ArrivedTotalWeight" or "OrderedPendingWeight" or
        "ArrivedPendingOutWeight" or "OutSelfUnopenedTotalWeight" or "OutOtherUnopenedTotalWeight" or "OutSelfUsedTotalWeight" or "OutOtherUsedTotalWeight" or
        "OtherInventoryUnopenedWeight" or "OtherInventoryUsedWeight" or "OtherSplitInputWeight" or "PendingInputTotalWeight" or "TotalBatchInputWeight" or
        "UnplannedInputRate" or "DivertedInputRate" or "EstimatedInputRatio" or
        // G16 次品总量
        "ProcessInspectionDefectQty" or "FinalInspectionDefectQty" or
        "ConvertedFinishedDefectQty" or "ConvertedFinishedDefectWeight" or
        // G12 原始投料
        "InputOutputRatio" or "TotalBatchCount" or "InputQuantity" or "InputWeight" or "TheoreticalOutputQty" or "TheoreticalOutputWeight" or
        // G14 原始投料有效流转（整组已于 2026-11-11 从页面删除，键保留以备读模型字段仍在）
        "ValidBatchCount" or "ValidInputQuantity" or "ValidInputWeight" or
        // G13 实际生产总流转（流转成品支数/重量 2026-11-11 由 G14 迁入）
        "ValidOutputQty" or "ValidOutputWeight" or
        "FlowOutputRatio" or "FlowTotalBatchCount" or "FlowIncompleteBatchCount" or "FlowMaxRemainingWorkDays" or
        // G17 成品入库
        "WarehousingTotalQty" or "WarehousingTotalWeight" or
        // G3 实时关注
        "DaysDiffFromDelivery" or "TotalRemainingWorkDays" or "CapacityWorkDays" or
        // G18 在产节点待量
        "PendingSectionRoughTube" or "PendingSectionWarehouseFix" or "PendingSection60Roll" or "PendingSection50Roll" or "PendingSection30Roll" or "PendingSection20Roll" or "PendingSectionThreeRoll" or "PendingSectionDrawBench" or "MaxBatchRemainingWorkDays" or
        // G5-G8 各用料计划类别重量
        "PiercingPlanWeight" or "PiercingSubOutWeight" or "PiercingSubInWeight" or "PiercingSubPendingWeight" or
        "SemiPlanWeight" or "SemiOrderWeight" or "SemiInWeight" or "SemiPendingWeight" or
        "FinishPlanWeight" or "FinishOrderWeight" or "FinishInWeight" or "FinishPendingWeight" or
        "PiercingPendingOutsourceWeight" or "SemiPendingPurchaseWeight" or "FinishPendingPurchaseWeight" or
        // G4~G8 新增: 出库量 / 计划未出库 / 出库四档
        "PiercingOutWeight" or "PiercingPendingOutWeight" or
        "PiercingOutSelfUnopenedWeight" or "PiercingOutOtherUnopenedWeight" or "PiercingOutSelfUsedWeight" or "PiercingOutOtherUsedWeight" or
        "SemiOutWeight" or "SemiPendingOutWeight" or
        "SemiOutSelfUnopenedWeight" or "SemiOutOtherUnopenedWeight" or "SemiOutSelfUsedWeight" or "SemiOutOtherUsedWeight" or
        "FinishOutWeight" or "FinishPendingOutWeight" or
        "FinishOutSelfUnopenedWeight" or "FinishOutOtherUnopenedWeight" or "FinishOutSelfUsedWeight" or "FinishOutOtherUsedWeight" or
        // G8 库料使用 / G9 批号拆分投料
        "InventoryOutUnopenedWeight" or "InventoryOutSelfUsedWeight" or
        "SplitInputWeight" => "text-center",
        _ => ""
    };

    private RenderFragment RenderCell(WorkOrderExecutionSummaryDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "WorkOrderNo":
                builder.AddContent(0, item.WorkOrderNo);
                break;
            case "Salesman":
                builder.AddContent(0, item.Salesman);
                break;
            case "CustomerShortName":
                builder.AddContent(0, item.CustomerShortName ?? "-");
                break;
            case "SignDate":
                builder.AddContent(0, item.SignDate.ToString("yyyy-MM-dd"));
                break;
            case "DeliveryDate":
                builder.AddContent(0, item.DeliveryDate.ToString("yyyy-MM-dd"));
                break;
            case "DelayPenalty":
                builder.AddContent(0, item.DelayPenaltyText);
                break;
            case "SettlementMethod":
                builder.AddContent(0, DisplayHelper.GetSettlementMethodText(item.SettlementMethod));
                break;
            case "SalesOrderNo":
                builder.AddContent(0, item.SalesOrderNo);
                break;
            case "MaterialName":
                builder.AddContent(0, DisplayHelper.GetPipeManufacturingTypeText(item.MaterialName));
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
            case "LengthStatus":
                builder.AddContent(0, DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus, item.MinLength, item.MaxLength));
                break;
            case "WallThicknessType":
                builder.AddContent(0, DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType));
                break;
            case "MinLength":
                builder.AddContent(0, item.MinLength?.ToString("G29") ?? "-");
                break;
            case "MaxLength":
                builder.AddContent(0, item.MaxLength?.ToString("G29") ?? "-");
                break;
            case "TotalItemCount":
                builder.AddContent(0, item.TotalItemCount);
                break;
            case "TotalQuantity":
                builder.AddContent(0, item.TotalQuantity);
                break;
            case "TotalMeters":
                builder.AddContent(0, ((int)item.TotalMeters).ToString()); // §10.7: 列表页整数
                break;
            case "TotalWeight":
                builder.AddContent(0, ((int)item.TotalWeight).ToString()); // §10.7: 列表页整数
                break;
            case "MaterialPlanStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanStatusColor(item.MaterialPlanStatus));
                builder.AddAttribute(3, "Class", GetStatusChipClass(item.MaterialPlanStatus));
                builder.AddAttribute(4, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.MaterialPlanStatusText)));
                builder.CloseComponent();
                break;
            case "MaterialPlanRate":
                builder.AddContent(0, item.MaterialPlanRate > 0 ? $"{item.MaterialPlanRate:F1}%" : "-");
                break;
            case "MaterialPlanProportion":
                builder.AddContent(0, item.MaterialPlanProportion ?? "-");
                break;
            case "TheoreticalCutoffDate":
                builder.AddContent(0, item.TheoreticalCutoffDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "CutoffArrivalDate":
                builder.AddContent(0, item.CutoffArrivalDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "PlanTotalWeight":
            case "PlanOrderedWeight":
            case "UnpurchasedWeight":
            case "ArrivedTotalWeight":
            case "OrderedPendingWeight":
            case "ArrivedPendingOutWeight":
            case "OutSelfUnopenedTotalWeight":
            case "OutOtherUnopenedTotalWeight":
            case "OutSelfUsedTotalWeight":
            case "OutOtherUsedTotalWeight":
            case "OtherInventoryUnopenedWeight":
            case "OtherInventoryUsedWeight":
            case "OtherSplitInputWeight":
            case "PendingInputTotalWeight":
            case "TotalBatchInputWeight":
                var weightVal = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, weightVal > 0 ? ((int)weightVal).ToString() : "-");
                break;
            case "UnplannedInputRate":
                builder.AddContent(0, item.UnplannedInputRate > 0 ? $"{item.UnplannedInputRate:F1}%" : "-");
                break;
            case "DivertedInputRate":
                builder.AddContent(0, item.DivertedInputRate > 0 ? $"{item.DivertedInputRate:F1}%" : "-");
                break;
            case "EstimatedInputRatio":
                builder.AddContent(0, item.EstimatedInputRatio > 0 ? $"{item.EstimatedInputRatio:F1}%" : "-");
                break;
            case "EstimatedInputStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanStatusColor(item.EstimatedInputStatus));
                builder.AddAttribute(3, "Class", GetStatusChipClass(item.EstimatedInputStatus));
                builder.AddAttribute(4, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.EstimatedInputStatusText)));
                builder.CloseComponent();
                break;
            case "MaterialPlanExecutionStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetMaterialPlanExecutionStatusColor(item.MaterialPlanExecutionStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.MaterialPlanExecutionStatusText ?? "-")));
                builder.CloseComponent();
                break;
            case "PlanInputConsistency":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanInputConsistencyColor(item.PlanInputConsistency));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.PlanInputConsistencyText ?? "-")));
                builder.CloseComponent();
                break;

            // ========== G4: 圆棒穿孔 ==========
            case "PiercingPlanWeight":
            case "PiercingSubOutWeight":
            case "PiercingPendingOutsourceWeight":
            case "PiercingSubInWeight":
            case "PiercingSubPendingWeight":
                var piercingWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, piercingWt > 0 ? ((int)piercingWt).ToString() : "-");
                break;
            case "PiercingSubStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.PiercingSubStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.PiercingSubStatusText)));
                builder.CloseComponent();
                break;
            case "PiercingReturnStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.PiercingReturnStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.PiercingReturnStatusText)));
                builder.CloseComponent();
                break;
            case "PiercingOutWeight":
            case "PiercingPendingOutWeight":
            case "PiercingOutSelfUnopenedWeight":
            case "PiercingOutOtherUnopenedWeight":
            case "PiercingOutSelfUsedWeight":
            case "PiercingOutOtherUsedWeight":
                var piercingOutWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, piercingOutWt != 0 ? ((int)piercingOutWt).ToString() : "-");
                break;
            case "PiercingOutStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.PiercingOutStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.PiercingOutStatusText)));
                builder.CloseComponent();
                break;

            // ========== G5: 荒管采购 ==========
            case "SemiPlanWeight":
            case "SemiOrderWeight":
            case "SemiPendingPurchaseWeight":
            case "SemiInWeight":
            case "SemiPendingWeight":
                var semiWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, semiWt > 0 ? ((int)semiWt).ToString() : "-");
                break;
            case "SemiOrderStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.SemiOrderStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.SemiOrderStatusText)));
                builder.CloseComponent();
                break;
            case "SemiInStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.SemiInStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.SemiInStatusText)));
                builder.CloseComponent();
                break;
            case "SemiOutWeight":
            case "SemiPendingOutWeight":
            case "SemiOutSelfUnopenedWeight":
            case "SemiOutOtherUnopenedWeight":
            case "SemiOutSelfUsedWeight":
            case "SemiOutOtherUsedWeight":
                var semiOutWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, semiOutWt != 0 ? ((int)semiOutWt).ToString() : "-");
                break;
            case "SemiOutStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.SemiOutStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.SemiOutStatusText)));
                builder.CloseComponent();
                break;

            // ========== G6: 成品采购 ==========
            case "FinishPlanWeight":
            case "FinishOrderWeight":
            case "FinishPendingPurchaseWeight":
            case "FinishInWeight":
            case "FinishPendingWeight":
                var finishWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, finishWt > 0 ? ((int)finishWt).ToString() : "-");
                break;
            case "FinishOrderStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.FinishOrderStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.FinishOrderStatusText)));
                builder.CloseComponent();
                break;
            case "FinishInStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.FinishInStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.FinishInStatusText)));
                builder.CloseComponent();
                break;
            case "FinishOutWeight":
            case "FinishPendingOutWeight":
            case "FinishOutSelfUnopenedWeight":
            case "FinishOutOtherUnopenedWeight":
            case "FinishOutSelfUsedWeight":
            case "FinishOutOtherUsedWeight":
                var finishOutWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, finishOutWt != 0 ? ((int)finishOutWt).ToString() : "-");
                break;
            case "FinishOutStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetPlanExecutionStatusColor(item.FinishOutStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.FinishOutStatusText)));
                builder.CloseComponent();
                break;

            // ========== G8: 库料使用（入方视角） ==========
            case "InventoryOutUnopenedWeight":
            case "InventoryOutSelfUsedWeight":
                var invOutWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, invOutWt != 0 ? ((int)invOutWt).ToString() : "-");
                break;

            // ========== G9: 批号拆分投料 ==========
            case "SplitInputWeight":
                var splitWt = (decimal?)typeof(WorkOrderExecutionSummaryDto).GetProperty(col.Key)?.GetValue(item) ?? 0m;
                builder.AddContent(0, splitWt != 0 ? ((int)splitWt).ToString() : "-");
                break;

            case "ProcessInspectionDefectQty":
                builder.AddContent(0, item.ProcessInspectionDefectQty?.ToString() ?? "-");
                break;
            case "FinalInspectionDefectQty":
                builder.AddContent(0, item.FinalInspectionDefectQty?.ToString() ?? "-");
                break;
            case "ConvertedFinishedDefectQty":
                builder.AddContent(0, item.ConvertedFinishedDefectQty?.ToString("G29") ?? "-");
                break;
            case "ConvertedFinishedDefectWeight":
                builder.AddContent(0, item.ConvertedFinishedDefectWeight.HasValue
                    ? DisplayHelper.FormatWeight1(item.ConvertedFinishedDefectWeight)
                    : "-");
                break;
            case "FlowOutputRatio":
                builder.AddContent(0, item.FlowOutputRatio > 0 ? $"{item.FlowOutputRatio:F1}%" : "-");
                break;
            case "FlowStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetInputStatusColor(item.FlowStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.FlowStatusText)));
                builder.CloseComponent();
                break;
            case "InputStartDate":
                builder.AddContent(0, item.InputStartDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "InputEndDate":
                builder.AddContent(0, item.InputEndDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "TotalBatchCount":
                builder.AddContent(0, item.TotalBatchCount);
                break;
            case "InputQuantity":
                builder.AddContent(0, item.InputQuantity);
                break;
            case "InputWeight":
                builder.AddContent(0, ((int)item.InputWeight).ToString()); // §10.7
                break;
            case "TheoreticalOutputQty":
                builder.AddContent(0, ((int)item.TheoreticalOutputQty).ToString()); // §10.7
                break;
            case "TheoreticalOutputWeight":
                builder.AddContent(0, ((int)item.TheoreticalOutputWeight).ToString()); // §10.7
                break;
            case "InputOutputRatio":
                builder.AddContent(0, item.InputOutputRatio > 0 ? $"{item.InputOutputRatio:F1}%" : "-");
                break;
            case "InputStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetInputStatusColor(item.InputStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.InputStatusText)));
                builder.CloseComponent();
                break;
            case "ValidBatchCount":
                builder.AddContent(0, item.ValidBatchCount);
                break;
            case "ValidInputQuantity":
                builder.AddContent(0, item.ValidInputQuantity);
                break;
            case "ValidInputWeight":
                builder.AddContent(0, ((int)item.ValidInputWeight).ToString()); // §10.7
                break;
            case "ValidOutputQty":
                builder.AddContent(0, ((int)item.ValidOutputQty).ToString()); // §10.7
                break;
            case "ValidOutputWeight":
                builder.AddContent(0, ((int)item.ValidOutputWeight).ToString()); // §10.7
                break;

            // ========== G16: 成品入库 ==========
            case "WarehousingStartDate":
                builder.AddContent(0, item.WarehousingStartDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "WarehousingEndDate":
                builder.AddContent(0, item.WarehousingEndDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "WarehousingTotalQty":
                builder.AddContent(0, item.WarehousingTotalQty > 0 ? item.WarehousingTotalQty.ToString() : "-");
                break;
            case "WarehousingTotalWeight":
                builder.AddContent(0, item.WarehousingTotalWeight > 0 ? ((int)item.WarehousingTotalWeight).ToString() : "-"); // §10.7
                break;
            case "WoWarehousingStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetWarehousingStatusColor(item.WoWarehousingStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.WoWarehousingStatusText)));
                builder.CloseComponent();
                break;
            case "OrderWarehousingStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", GetWarehousingStatusColor(item.OrderWarehousingStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.OrderWarehousingStatusText)));
                builder.CloseComponent();
                break;
            case "FlowTotalBatchCount":
                builder.AddContent(0, item.FlowTotalBatchCount);
                break;
            case "FlowIncompleteBatchCount":
                builder.AddContent(0, item.FlowIncompleteBatchCount);
                break;
            case "FlowMaxRemainingWorkDays":
                builder.AddContent(0, item.FlowMaxRemainingWorkDays > 0 ? $"{item.FlowMaxRemainingWorkDays}天" : "-");
                break;
            case "ScheduleStage":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetScheduleStageColor(item.ScheduleStage));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ScheduleStageText)));
                builder.CloseComponent();
                break;
            case "TotalRemainingWorkDays":
                builder.AddContent(0, item.TotalRemainingWorkDays.HasValue ? $"{item.TotalRemainingWorkDays}天" : "-");
                break;
            case "CapacityWorkDays":
                builder.AddContent(0, item.CapacityWorkDays.HasValue ? $"{item.CapacityWorkDays}天" : "-");
                break;
            case "UrgencyLevel":
                if (!string.IsNullOrEmpty(item.UrgencyLevel))
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetUrgencyColor(item.UrgencyLevel));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "EstimatedProcessCompletionDate":
                builder.AddContent(0, item.EstimatedProcessCompletionDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "DaysDiffFromDelivery":
                builder.AddContent(0, item.DaysDiffFromDelivery.HasValue ? $"{item.DaysDiffFromDelivery}天" : "-");
                break;
            case "RawMaterialLockRemark":
                builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, item.RawMaterialLockRemark) ?? "-");
                break;

            // ========== G18: 在产节点待量 ==========
            case "PendingSectionRoughTube":
                builder.AddContent(0, item.PendingSectionRoughTube.HasValue ? ((int)item.PendingSectionRoughTube.Value).ToString() : "-");
                break;
            case "PendingSectionWarehouseFix":
                builder.AddContent(0, item.PendingSectionWarehouseFix.HasValue ? ((int)item.PendingSectionWarehouseFix.Value).ToString() : "-");
                break;
            case "PendingSection60Roll":
                builder.AddContent(0, item.PendingSection60Roll.HasValue ? ((int)item.PendingSection60Roll.Value).ToString() : "-");
                break;
            case "PendingSection50Roll":
                builder.AddContent(0, item.PendingSection50Roll.HasValue ? ((int)item.PendingSection50Roll.Value).ToString() : "-");
                break;
            case "PendingSection30Roll":
                builder.AddContent(0, item.PendingSection30Roll.HasValue ? ((int)item.PendingSection30Roll.Value).ToString() : "-");
                break;
            case "PendingSection20Roll":
                builder.AddContent(0, item.PendingSection20Roll.HasValue ? ((int)item.PendingSection20Roll.Value).ToString() : "-");
                break;
            case "PendingSectionThreeRoll":
                builder.AddContent(0, item.PendingSectionThreeRoll.HasValue ? ((int)item.PendingSectionThreeRoll.Value).ToString() : "-");
                break;
            case "PendingSectionDrawBench":
                builder.AddContent(0, item.PendingSectionDrawBench.HasValue ? ((int)item.PendingSectionDrawBench.Value).ToString() : "-");
                break;
            case "DeformedProcessCompleted":
                builder.AddContent(0, item.DeformedProcessCompleted switch { true => "是", false => "否", null => "略" });
                break;
            case "ProductionAttentionProcess":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProductionAttentionProcess ?? "-"));
                break;
            case "MaxBatchRemainingWorkDays":
                builder.AddContent(0, item.MaxBatchRemainingWorkDays.HasValue ? $"{item.MaxBatchRemainingWorkDays}天" : "-");
                break;

            // ========== G2: 工单需求调整 ==========
            case "IsUrging":
                builder.AddContent(0, item.IsUrging ? "是" : "否");
                break;
            case "IsBatchDelivery":
                builder.AddContent(0, item.IsBatchDelivery ? "是" : "否");
                break;
            case "IsPaused":
                builder.AddContent(0, item.IsPaused ? "是" : "否");
                break;
            case "IsForceCompleted":
                builder.AddContent(0, item.IsForceCompleted ? "是" : "否");
                break;
            case "AdjustmentRemark":
                builder.AddContent(0, item.AdjustmentRemark ?? "-");
                break;

            // ========== 生产流转性 ==========
            case "ProductionFlowProperty":
                var flowProp = item.ProductionFlowProperty;
                if (!string.IsNullOrEmpty(flowProp))
                {
                    var color = flowProp switch
                    {
                        ProductionFlowKeys.Paused => Color.Error,
                        ProductionFlowKeys.Normal => Color.Success,
                        ProductionFlowKeys.Waiting => Color.Warning,
                        ProductionFlowKeys.Doubt => Color.Info,
                        ProductionFlowKeys.Skip => Color.Default,
                        _ => Color.Default
                    };
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", color);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey,flowProp))));
                    builder.CloseComponent();
                }
                break;
        }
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

    // ========== 颜色 ==========

    // ========== 分组 CSS class ==========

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
            8 => "col-g8",
            9 => "col-g9",
            10 => "col-g10",
            11 => "col-g11",
            12 => "col-g12",
            13 => "col-g13",
            14 => "col-g14",
            15 => "col-g15",
            16 => "col-g16",
            17 => "col-g17",
            18 => "col-g18",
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
            8 => "col-g8-cell",
            9 => "col-g9-cell",
            10 => "col-g10-cell",
            11 => "col-g11-cell",
            12 => "col-g12-cell",
            13 => "col-g13-cell",
            14 => "col-g14-cell",
            15 => "col-g15-cell",
            16 => "col-g16-cell",
            17 => "col-g17-cell",
            18 => "col-g18-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    private static Color GetPlanStatusColor(MaterialPlanStatus status) => status switch
    {
        MaterialPlanStatus.NotPlanned => Color.Default,
        MaterialPlanStatus.Partial => Color.Warning,
        MaterialPlanStatus.Satisfied => Color.Success,
        MaterialPlanStatus.Excess => Color.Default,
        _ => Color.Default
    };

    /// <summary>用料计划状态"超量"：深色底白字 Chip（与用料计划总览一致）</summary>
    private static string GetStatusChipClass(MaterialPlanStatus status)
        => status == MaterialPlanStatus.Excess ? "chip-dark" : "";

    private static Color GetWarehousingStatusColor(int status) => status switch
    {
        0 => Color.Default,
        1 => Color.Warning,
        2 => Color.Success,
        3 => Color.Error,
        _ => Color.Default
    };

    // G4~G10 计划执行状态颜色（5档：0无计划 1未执行 2部分 3已完成 4异常）
    private static Color GetPlanExecutionStatusColor(int status) => status switch
    {
        0 => Color.Default,
        1 => Color.Default,
        2 => Color.Warning,
        3 => Color.Success,
        4 => Color.Error,
        _ => Color.Default
    };

    /// <summary>主号计划执行状态颜色（4 档：0=无计划 1=未执行 2=执行中 3=计划落实）</summary>
    private static Color GetMaterialPlanExecutionStatusColor(int status) => status switch
    {
        0 => Color.Default,
        1 => Color.Default,
        2 => Color.Warning,
        3 => Color.Success,
        _ => Color.Default
    };

    /// <summary>到料实投一致性七档：0=一致(绿) 1=待投(蓝) 2/3=疑问系(橙) 4/5=错误系(红) 6=略(灰)，一眼可区分</summary>
    private static Color GetPlanInputConsistencyColor(int consistency) => consistency switch
    {
        0 => Color.Success,
        1 => Color.Info,
        2 => Color.Warning,
        3 => Color.Warning,
        4 => Color.Error,
        5 => Color.Error,
        _ => Color.Default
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

        // 列显隐持久化
        extras["columnVisibility"] = JsonSerializer.Serialize(_allColumns.Where(c => c.Visible).Select(c => c.Key).ToList());

        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync(PageStateStorageKey, state);
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (_selectedIds.Count == 0)
        {
            Snackbar.Add("请先选择要打印的行", Severity.Warning);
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
            var printColumns = _visibleColumns
                .Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label })
                .ToList();

            var selectedItems = _pageItems.Where(i => _selectedIds.Contains(i.WorkOrderId)).ToList();

            var printItems = selectedItems.Select(item =>
            {
                var dict = new Dictionary<string, object>();
                foreach (var col in _visibleColumns)
                {
                    dict[col.Key] = ResolvePrintValue(item, col.Key);
                }
                return dict;
            }).ToList();

            var request = new WorkOrderExecutionPrintRequest
            {
                Title = "工单执行状况",
                Items = printItems,
                Columns = printColumns
            };

            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.WorkOrderExecution}/print-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private static string ResolvePrintValue(WorkOrderExecutionSummaryDto item, string key) => GetCellDisplayText(item, key);

    /// <summary>按列取显示文本（与页面 RenderCell 同口径：日期去时间、数值取整、空值"-"），打印与表格所见一致</summary>
    private static string GetCellDisplayText(WorkOrderExecutionSummaryDto item, string key) => key switch
    {
        // ========== 枚举→中文 ==========
        "SettlementMethod" => DisplayHelper.GetSettlementMethodText(item.SettlementMethod) ?? "",
        "MaterialName" => DisplayHelper.GetPipeManufacturingTypeText(item.MaterialName) ?? "",
        "DeliveryState" => DisplayHelper.GetDeliveryStateText(item.DeliveryState) ?? "",
        "DeliveryStateAppendix" => item.DeliveryStateAppendix ?? "",
        "StandardGrade" => item.StandardGrade ?? "",
        "WallThicknessType" => DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType) ?? "",
        "LengthStatus" => DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus, item.MinLength, item.MaxLength) ?? "",
        // ========== Bool→中文 ==========
        "DelayPenalty" => item.DelayPenaltyText,
        "IsUrging" => item.IsUrging ? "是" : "否",
        "IsBatchDelivery" => item.IsBatchDelivery ? "是" : "否",
        "IsPaused" => item.IsPaused ? "是" : "否",
        "IsForceCompleted" => item.IsForceCompleted ? "是" : "否",
        "DeformedProcessCompleted" => item.DeformedProcessCompleted switch { true => "是", false => "否", null => "略" },
        // ========== 状态 int→中文 ==========
        "MaterialPlanStatus" => item.MaterialPlanStatusText,
        "InputStatus" => item.InputStatusText,
        "FlowStatus" => item.FlowStatusText,
        "WoWarehousingStatus" => item.WoWarehousingStatusText,
        "OrderWarehousingStatus" => item.OrderWarehousingStatusText,
        "ScheduleStage" => item.ScheduleStageText,
        "MaterialPlanExecutionStatus" => item.MaterialPlanExecutionStatusText ?? "-",
        "PlanInputConsistency" => item.PlanInputConsistencyText ?? "-",
        "PiercingSubStatus" => item.PiercingSubStatusText,
        "PiercingReturnStatus" => item.PiercingReturnStatusText,
        "SemiOrderStatus" => item.SemiOrderStatusText,
        "SemiInStatus" => item.SemiInStatusText,
        "FinishOrderStatus" => item.FinishOrderStatusText,
        "FinishInStatus" => item.FinishInStatusText,
        "PiercingOutStatus" => item.PiercingOutStatusText,
        "SemiOutStatus" => item.SemiOutStatusText,
        "FinishOutStatus" => item.FinishOutStatusText,
        // ========== 日期 ==========
        "SignDate" => item.SignDate.ToString("yyyy-MM-dd"),
        "DeliveryDate" => item.DeliveryDate.ToString("yyyy-MM-dd"),
        "TheoreticalCutoffDate" => item.TheoreticalCutoffDate?.ToString("yyyy-MM-dd") ?? "-",
        "CutoffArrivalDate" => item.CutoffArrivalDate?.ToString("yyyy-MM-dd") ?? "-",
        "InputStartDate" => item.InputStartDate?.ToString("yyyy-MM-dd") ?? "-",
        "InputEndDate" => item.InputEndDate?.ToString("yyyy-MM-dd") ?? "-",
        "WarehousingStartDate" => item.WarehousingStartDate?.ToString("yyyy-MM-dd") ?? "-",
        "WarehousingEndDate" => item.WarehousingEndDate?.ToString("yyyy-MM-dd") ?? "-",
        "EstimatedProcessCompletionDate" => item.EstimatedProcessCompletionDate?.ToString("yyyy-MM-dd") ?? "-",
        // ========== 长度 / 比率 ==========
        "MinLength" => item.MinLength?.ToString("G29") ?? "-",
        "MaxLength" => item.MaxLength?.ToString("G29") ?? "-",
        "MaterialPlanRate" => item.MaterialPlanRate > 0 ? $"{item.MaterialPlanRate:F1}%" : "-",
        "UnplannedInputRate" => item.UnplannedInputRate > 0 ? $"{item.UnplannedInputRate:F1}%" : "-",
        "DivertedInputRate" => item.DivertedInputRate > 0 ? $"{item.DivertedInputRate:F1}%" : "-",
        "EstimatedInputRatio" => item.EstimatedInputRatio > 0 ? $"{item.EstimatedInputRatio:F1}%" : "-",
        "FlowOutputRatio" => item.FlowOutputRatio > 0 ? $"{item.FlowOutputRatio:F1}%" : "-",
        "InputOutputRatio" => item.InputOutputRatio > 0 ? $"{item.InputOutputRatio:F1}%" : "-",
        // ========== 整数取整（§10.7 列表页整数） ==========
        "TotalMeters" => ((int)item.TotalMeters).ToString(),
        "TotalWeight" => ((int)item.TotalWeight).ToString(),
        "InputWeight" => ((int)item.InputWeight).ToString(),
        "TheoreticalOutputQty" => ((int)item.TheoreticalOutputQty).ToString(),
        "TheoreticalOutputWeight" => ((int)item.TheoreticalOutputWeight).ToString(),
        "ValidInputWeight" => ((int)item.ValidInputWeight).ToString(),
        "ValidOutputQty" => ((int)item.ValidOutputQty).ToString(),
        "ValidOutputWeight" => ((int)item.ValidOutputWeight).ToString(),
        // ========== 重量（>0 取整，否则 "-"） ==========
        "PlanTotalWeight" => item.PlanTotalWeight > 0 ? ((int)item.PlanTotalWeight).ToString() : "-",
        "PlanOrderedWeight" => item.PlanOrderedWeight > 0 ? ((int)item.PlanOrderedWeight).ToString() : "-",
        "UnpurchasedWeight" => item.UnpurchasedWeight > 0 ? ((int)item.UnpurchasedWeight).ToString() : "-",
        "ArrivedTotalWeight" => item.ArrivedTotalWeight > 0 ? ((int)item.ArrivedTotalWeight).ToString() : "-",
        "OrderedPendingWeight" => item.OrderedPendingWeight > 0 ? ((int)item.OrderedPendingWeight).ToString() : "-",
        "ArrivedPendingOutWeight" => item.ArrivedPendingOutWeight > 0 ? ((int)item.ArrivedPendingOutWeight).ToString() : "-",
        "OutSelfUnopenedTotalWeight" => item.OutSelfUnopenedTotalWeight > 0 ? ((int)item.OutSelfUnopenedTotalWeight).ToString() : "-",
        "OutOtherUnopenedTotalWeight" => item.OutOtherUnopenedTotalWeight > 0 ? ((int)item.OutOtherUnopenedTotalWeight).ToString() : "-",
        "OutSelfUsedTotalWeight" => item.OutSelfUsedTotalWeight > 0 ? ((int)item.OutSelfUsedTotalWeight).ToString() : "-",
        "OutOtherUsedTotalWeight" => item.OutOtherUsedTotalWeight > 0 ? ((int)item.OutOtherUsedTotalWeight).ToString() : "-",
        "OtherInventoryUnopenedWeight" => item.OtherInventoryUnopenedWeight > 0 ? ((int)item.OtherInventoryUnopenedWeight).ToString() : "-",
        "OtherInventoryUsedWeight" => item.OtherInventoryUsedWeight > 0 ? ((int)item.OtherInventoryUsedWeight).ToString() : "-",
        "OtherSplitInputWeight" => item.OtherSplitInputWeight > 0 ? ((int)item.OtherSplitInputWeight).ToString() : "-",
        "PendingInputTotalWeight" => item.PendingInputTotalWeight > 0 ? ((int)item.PendingInputTotalWeight).ToString() : "-",
        "TotalBatchInputWeight" => item.TotalBatchInputWeight > 0 ? ((int)item.TotalBatchInputWeight).ToString() : "-",
        "EstimatedInputStatus" => item.EstimatedInputStatusText,
        "PiercingPlanWeight" => item.PiercingPlanWeight > 0 ? ((int)item.PiercingPlanWeight).ToString() : "-",
        "PiercingSubOutWeight" => item.PiercingSubOutWeight > 0 ? ((int)item.PiercingSubOutWeight).ToString() : "-",
        "PiercingPendingOutsourceWeight" => item.PiercingPendingOutsourceWeight > 0 ? ((int)item.PiercingPendingOutsourceWeight).ToString() : "-",
        "SemiPendingPurchaseWeight" => item.SemiPendingPurchaseWeight > 0 ? ((int)item.SemiPendingPurchaseWeight).ToString() : "-",
        "FinishPendingPurchaseWeight" => item.FinishPendingPurchaseWeight > 0 ? ((int)item.FinishPendingPurchaseWeight).ToString() : "-",
        "PiercingSubInWeight" => item.PiercingSubInWeight > 0 ? ((int)item.PiercingSubInWeight).ToString() : "-",
        "PiercingSubPendingWeight" => item.PiercingSubPendingWeight > 0 ? ((int)item.PiercingSubPendingWeight).ToString() : "-",
        "SemiPlanWeight" => item.SemiPlanWeight > 0 ? ((int)item.SemiPlanWeight).ToString() : "-",
        "SemiOrderWeight" => item.SemiOrderWeight > 0 ? ((int)item.SemiOrderWeight).ToString() : "-",
        "SemiInWeight" => item.SemiInWeight > 0 ? ((int)item.SemiInWeight).ToString() : "-",
        "SemiPendingWeight" => item.SemiPendingWeight > 0 ? ((int)item.SemiPendingWeight).ToString() : "-",
        "FinishPlanWeight" => item.FinishPlanWeight > 0 ? ((int)item.FinishPlanWeight).ToString() : "-",
        "FinishOrderWeight" => item.FinishOrderWeight > 0 ? ((int)item.FinishOrderWeight).ToString() : "-",
        "FinishInWeight" => item.FinishInWeight > 0 ? ((int)item.FinishInWeight).ToString() : "-",
        "FinishPendingWeight" => item.FinishPendingWeight > 0 ? ((int)item.FinishPendingWeight).ToString() : "-",
        // G4~G8 新增: 出库量 / 计划未出库 / 出库四档（允许负值，故非零即显示）
        "PiercingOutWeight" => item.PiercingOutWeight != 0 ? ((int)item.PiercingOutWeight).ToString() : "-",
        "PiercingPendingOutWeight" => item.PiercingPendingOutWeight != 0 ? ((int)item.PiercingPendingOutWeight).ToString() : "-",
        "PiercingOutSelfUnopenedWeight" => item.PiercingOutSelfUnopenedWeight != 0 ? ((int)item.PiercingOutSelfUnopenedWeight).ToString() : "-",
        "PiercingOutOtherUnopenedWeight" => item.PiercingOutOtherUnopenedWeight != 0 ? ((int)item.PiercingOutOtherUnopenedWeight).ToString() : "-",
        "PiercingOutSelfUsedWeight" => item.PiercingOutSelfUsedWeight != 0 ? ((int)item.PiercingOutSelfUsedWeight).ToString() : "-",
        "PiercingOutOtherUsedWeight" => item.PiercingOutOtherUsedWeight != 0 ? ((int)item.PiercingOutOtherUsedWeight).ToString() : "-",
        "SemiOutWeight" => item.SemiOutWeight != 0 ? ((int)item.SemiOutWeight).ToString() : "-",
        "SemiPendingOutWeight" => item.SemiPendingOutWeight != 0 ? ((int)item.SemiPendingOutWeight).ToString() : "-",
        "SemiOutSelfUnopenedWeight" => item.SemiOutSelfUnopenedWeight != 0 ? ((int)item.SemiOutSelfUnopenedWeight).ToString() : "-",
        "SemiOutOtherUnopenedWeight" => item.SemiOutOtherUnopenedWeight != 0 ? ((int)item.SemiOutOtherUnopenedWeight).ToString() : "-",
        "SemiOutSelfUsedWeight" => item.SemiOutSelfUsedWeight != 0 ? ((int)item.SemiOutSelfUsedWeight).ToString() : "-",
        "SemiOutOtherUsedWeight" => item.SemiOutOtherUsedWeight != 0 ? ((int)item.SemiOutOtherUsedWeight).ToString() : "-",
        "FinishOutWeight" => item.FinishOutWeight != 0 ? ((int)item.FinishOutWeight).ToString() : "-",
        "FinishPendingOutWeight" => item.FinishPendingOutWeight != 0 ? ((int)item.FinishPendingOutWeight).ToString() : "-",
        "FinishOutSelfUnopenedWeight" => item.FinishOutSelfUnopenedWeight != 0 ? ((int)item.FinishOutSelfUnopenedWeight).ToString() : "-",
        "FinishOutOtherUnopenedWeight" => item.FinishOutOtherUnopenedWeight != 0 ? ((int)item.FinishOutOtherUnopenedWeight).ToString() : "-",
        "FinishOutSelfUsedWeight" => item.FinishOutSelfUsedWeight != 0 ? ((int)item.FinishOutSelfUsedWeight).ToString() : "-",
        "FinishOutOtherUsedWeight" => item.FinishOutOtherUsedWeight != 0 ? ((int)item.FinishOutOtherUsedWeight).ToString() : "-",
        // G8 库料使用 / G9 批号拆分投料
        "InventoryOutUnopenedWeight" => item.InventoryOutUnopenedWeight != 0 ? ((int)item.InventoryOutUnopenedWeight).ToString() : "-",
        "InventoryOutSelfUsedWeight" => item.InventoryOutSelfUsedWeight != 0 ? ((int)item.InventoryOutSelfUsedWeight).ToString() : "-",
        "SplitInputWeight" => item.SplitInputWeight != 0 ? ((int)item.SplitInputWeight).ToString() : "-",
        "WarehousingTotalWeight" => item.WarehousingTotalWeight > 0 ? ((int)item.WarehousingTotalWeight).ToString() : "-",
        // ========== 可空数值 → "-" ==========
        "ProcessInspectionDefectQty" => item.ProcessInspectionDefectQty?.ToString() ?? "-",
        "FinalInspectionDefectQty" => item.FinalInspectionDefectQty?.ToString() ?? "-",
        "ConvertedFinishedDefectQty" => item.ConvertedFinishedDefectQty?.ToString("G29") ?? "-",
        "ConvertedFinishedDefectWeight" => item.ConvertedFinishedDefectWeight.HasValue
            ? DisplayHelper.FormatWeight1(item.ConvertedFinishedDefectWeight)
            : "-",
        // ========== int 整数 ==========
        "TotalItemCount" => item.TotalItemCount.ToString(),
        "TotalQuantity" => item.TotalQuantity.ToString(),
        "TotalBatchCount" => item.TotalBatchCount.ToString(),
        "InputQuantity" => item.InputQuantity.ToString(),
        "ValidBatchCount" => item.ValidBatchCount.ToString(),
        "ValidInputQuantity" => item.ValidInputQuantity.ToString(),
        "FlowTotalBatchCount" => item.FlowTotalBatchCount.ToString(),
        "FlowIncompleteBatchCount" => item.FlowIncompleteBatchCount.ToString(),
        "WarehousingTotalQty" => item.WarehousingTotalQty > 0 ? item.WarehousingTotalQty.ToString() : "-",
        // ========== 天数 ==========
        "FlowMaxRemainingWorkDays" => item.FlowMaxRemainingWorkDays > 0 ? $"{item.FlowMaxRemainingWorkDays}天" : "-",
        "TotalRemainingWorkDays" => item.TotalRemainingWorkDays.HasValue ? $"{item.TotalRemainingWorkDays}天" : "-",
        "CapacityWorkDays" => item.CapacityWorkDays.HasValue ? $"{item.CapacityWorkDays}天" : "-",
        "DaysDiffFromDelivery" => item.DaysDiffFromDelivery.HasValue ? $"{item.DaysDiffFromDelivery}天" : "-",
        "MaxBatchRemainingWorkDays" => item.MaxBatchRemainingWorkDays.HasValue ? $"{item.MaxBatchRemainingWorkDays}天" : "-",
        // ========== 在产节点待量 ==========
        "PendingSectionRoughTube" => item.PendingSectionRoughTube.HasValue ? ((int)item.PendingSectionRoughTube.Value).ToString() : "-",
        "PendingSectionWarehouseFix" => item.PendingSectionWarehouseFix.HasValue ? ((int)item.PendingSectionWarehouseFix.Value).ToString() : "-",
        "PendingSection60Roll" => item.PendingSection60Roll.HasValue ? ((int)item.PendingSection60Roll.Value).ToString() : "-",
        "PendingSection50Roll" => item.PendingSection50Roll.HasValue ? ((int)item.PendingSection50Roll.Value).ToString() : "-",
        "PendingSection30Roll" => item.PendingSection30Roll.HasValue ? ((int)item.PendingSection30Roll.Value).ToString() : "-",
        "PendingSection20Roll" => item.PendingSection20Roll.HasValue ? ((int)item.PendingSection20Roll.Value).ToString() : "-",
        "PendingSectionThreeRoll" => item.PendingSectionThreeRoll.HasValue ? ((int)item.PendingSectionThreeRoll.Value).ToString() : "-",
        "PendingSectionDrawBench" => item.PendingSectionDrawBench.HasValue ? ((int)item.PendingSectionDrawBench.Value).ToString() : "-",
        // ========== 字典 / 生产模式 ==========
        "UrgencyLevel" => string.IsNullOrEmpty(item.UrgencyLevel) ? "-" : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel) ?? "-"),
        "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, item.RawMaterialLockRemark) ?? "-",
        "ProductionAttentionProcess" => ProcessDisplayHelper.GetProcessNameText(item.ProductionAttentionProcess ?? "-") ?? "",
        "ProductionFlowProperty" => string.IsNullOrEmpty(item.ProductionFlowProperty) ? "" : (DictValueDisplayHelper.GetText(DictValueDefaults.ProductionFlowKey, item.ProductionFlowProperty) ?? ""),
        // ========== 文本 ==========
        "WorkOrderNo" => item.WorkOrderNo ?? "",
        "Salesman" => item.Salesman ?? "",
        "CustomerShortName" => item.CustomerShortName ?? "-",
        "SalesOrderNo" => item.SalesOrderNo ?? "",
        "PlantGrade" => item.PlantGrade ?? "",
        "Specification" => item.Specification ?? "",
        "MaterialPlanProportion" => item.MaterialPlanProportion ?? "-",
        "AdjustmentRemark" => item.AdjustmentRemark ?? "-",
        // 兜底：反射通用格式化（处理遗漏列）
        _ => FormatPrintValue(typeof(WorkOrderExecutionSummaryDto).GetProperty(key)?.GetValue(item))
    };

    /// <summary>反射值通用格式化（兜底）：null→"-"，日期去时间，bool→是/否，小数去尾零</summary>
    private static string FormatPrintValue(object? value) => value switch
    {
        null => "-",
        DateTime dt => dt.ToString("yyyy-MM-dd"),
        bool b => b ? "是" : "否",
        decimal m => m.ToString("G29"),
        double d => d.ToString("G29"),
        _ => value.ToString() ?? "-"
    };

private async Task HandleRefreshAll()
{
    _isRefreshing = true;
    try
    {
        var result = await WorkOrderExecutionService.RefreshAllAsync();
        if (result?.Success == true)
        {
            lastRefreshTime = DateTime.Now;
            if (table != null) await table.ReloadServerData();
        }
        else
        {
            Snackbar.Add(result?.Message ?? "刷新失败", Severity.Error);
        }
    }
    catch (Exception ex)
    {
        Snackbar.Add($"刷新失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
    }
    finally
    {
        _isRefreshing = false;
    }
}
}
