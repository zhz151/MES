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
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.DTOs.WorkOrder;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Batches;

public partial class Batches
{
    private MudTable<ProductionBatchListDto>? table;
    private List<ProductionBatchListDto> _pageItems = new();
    private int _totalCount;
    private HashSet<int> selectedIds = new();
    private List<ProductionBatchWorkOrderMismatchDto> _workOrderMismatches = new();
    private List<NotificationDto>? _workOrderChangedNotices;
    private List<SplitAlertDto> _splitAlerts = new();
    private List<DefectRateBatchDto> _defectRateAlerts = new();
    private List<PartialRecoveryAlertDto> _partialRecoveryAlerts = new();
    private List<AbnormalRecoveryAlertDto> _abnormalRecoveryAlerts = new();
    private CancellationTokenSource? _pollingCts;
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
    private int _currentPageIndex;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    // 排序
    private string sortColumn = "productionbatchno";
    private bool sortDescending = true;

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "CurrentValidQty", "CurrentValidWeight",
        "TheoreticalOutputQty", "PreLossOutputQty", "TheoreticalOutputWeight",
        "RealtimeTheoreticalOutputQty", "RealtimePreLossOutputQty", "RealtimeTheoreticalOutputWeight",
        "RealtimeTheoreticalDefectQty", "RealtimeTheoreticalDefectWeight",
        "ProcessInspectionDefectQty",
        "CutQuantity",
        "TotalWorkDays", "RemainingWorkDays",
        "InputQuantity", "InputWeight",
        "TotalQuantity", "TotalMeters", "TotalWeight", "TotalItemCount",
    };

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 空值筛选哨兵（与 ExcelFilter 组件/后端 Service 的 "__EXCEL_FILTER_NULL__" 一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    // ========== 列定义 ==========

    // v6（2026-11-01）：删除「成检附加」列（批次字段 InspectionStage 已删，改由生产模式实时派生）
    // v7（2026-11-05）：工单信息新增「交态附录」列（置于「交货状态」之后）
    // v10（2026-11-12）：G6 新增「实时理论成品支/重」两列；理论三列改「投料…」前缀；G7 更名「定尺跟踪」
    // v11（2026-11-12）：G6 新增「实时理论次成支/重」「数量均衡」三列
    // v12（2026-11-12）：G7 定尺支数之前新增「过程检次成支」列
    // v13（2026-11-12）：默认显隐与组名调整（投料类型/工单号默认显示；G4「工单执行态」、G5「批次执行序」默认全显；
    //                    G6 更名「批次流转量」+ 去掉字段名「理论」二字 + 3 列默认显示；G7 更名「成品定尺」+「是否存疑」移到定尺支数之后并默认显示）
    //                    同时引入表头两行显示（HeaderLines）+ 压缩数值列表头宽度
    // v14（2026-11-12）：备注2/备注3 由「工单信息」移入「批次基本信息」（备注之后，仍默认隐藏）
    // v15（2026-11-12）：G7「是否存疑」之前新增「余料未切量」列（默认隐藏）
    // v16（2026-11-13）：G6「投料成品支」之后新增「投料预损成支」列（默认显示，非定尺族显示「-」）
    // v17（2026-11-13）：「投料预损成支」改为默认隐藏（用户拍板）
    // v18（2026-11-13）：G6「实时成品支」与「实时成品重」之间新增「实时预损成支」列（默认隐藏）
    // v19（2026-11-29）：G2「工单信息」中「工单号」之后新增「加工单号」列（默认显示，对外加工批次投料自动带出）
    // v20（2026-12-24）：G1「挂牌号」、G2「加工单号」改为默认隐藏
    // v21（2026-12-27）：G1「挂牌号」之后新增「开卡日期」列（默认显示，支持排序与日期筛选）；列表日期区间查询「登记日期」改为「开卡日期」
    private const string ColumnPrefsVersion = "v21";
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== G1: 批次基本信息（含原始投料字段，自挂牌号起插入）=====
        new() { Key = "ProductionBatchNo",            Label = "生产批号", SortKey = "productionbatchno", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息" },
        new() { Key = "TagNo",              Label = "挂牌号",   SortKey = "tagno", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "OpeningDate",        Label = "开卡日期", SortKey = "openingdate", FilterType = "date", Width = "60", GroupKey = 1, GroupName = "批次基本信息" },
        new() { Key = "InputType",         Label = "投料类型", SortKey = "inputtype", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "批次基本信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<BatchInputType>() },
        new() { Key = "SourceInventoryBatchNo", Label = "来源入库号", SortKey = "sourceinventorybatchno", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "SourceProductionNo", Label = "源生产批号", SortKey = "sourceproductionno", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "SourceMaterialType",  Label = "原料类型", SortKey = "sourcematerialtype", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "批次基本信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
        new() { Key = "SourcePlantGrade",  Label = "来源工厂牌号", SortKey = "sourceplantgrade", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息" },
        new() { Key = "SourceName",        Label = "来料单位", SortKey = "sourcename", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "SourceHeatNo",      Label = "炉号",     SortKey = "sourceheatno", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "SourceSpecification", Label = "来源规格", SortKey = "sourcespecification", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息" },
        new() { Key = "SourceLengthStatus", Label = "来源长度状态", SortKey = "sourcelengthstatus", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "SourceUnitWeight",  Label = "单支重",   SortKey = "sourceunitweight", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "InputQuantity",     Label = "领料支数", SortKey = "inputquantity", Width = "60", GroupKey = 1, GroupName = "批次基本信息", HeaderLines = new[] { "领料", "支数" } },
        new() { Key = "InputWeight",       Label = "领料重量", SortKey = "inputweight", Width = "60", GroupKey = 1, GroupName = "批次基本信息", HeaderLines = new[] { "领料", "重量" } },
        new() { Key = "ProductionType",     Label = "生产类型", SortKey = "productiontype", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<ProductionType>() },
        new() { Key = "ManufacturingItem",  Label = "制造物品", SortKey = "manufacturingitem", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "批次基本信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<OrderMatch>() },
        new() { Key = "ManufacturingStatus", Label = "制造状态", SortKey = "manufacturingstatus", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "ManufacturingStatusAppendix", Label = "制态附录", SortKey = "manufacturingstatusappendix", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "ProductionRatio",    Label = "制成倍数", SortKey = "productionratio", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "Remark",            Label = "备注",     SortKey = "remark", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "Remark2",           Label = "备注2",   SortKey = "remark2", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "Remark3",           Label = "备注3",   SortKey = "remark3", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "CreatedBy",          Label = "创建人",   SortKey = "createdby", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "CreatedTime",        Label = "创建时间", SortKey = "createdtime", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "UpdatedTime",        Label = "最后更新时间", SortKey = "updatedtime", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },
        new() { Key = "UpdatedBy",          Label = "更新人",   SortKey = "updatedby", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "批次基本信息", Visible = false },

        // ===== G2: 工单信息（含原产品要求与质量要求列）=====
        new() { Key = "MaterialName",       Label = "物料名称", SortKey = "materialname", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<PipeManufacturingType>() },
        new() { Key = "WorkOrderNo",        Label = "工单号",   SortKey = "workorderno", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "ProcessingOrderNo", Label = "加工单号", SortKey = "processingorderno", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "SalesOrderNo",       Label = "订单号",   SortKey = "salesorderno", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "SignDate",           Label = "签订日期", SortKey = "signdate", FilterType = "date", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "DeliveryDate",       Label = "交货日期", SortKey = "deliverydate", FilterType = "date", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "Salesman",           Label = "业务员",   SortKey = "salesman", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "CustomerShortName",  Label = "客户简称", SortKey = "customershortname", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = true },
        new() { Key = "DelayPenalty",       Label = "延期罚款", SortKey = "delaypenalty", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false,
            EnumOptions = DisplayHelper.GetBoolOptions() },
        new() { Key = "SettlementMethod",   Label = "结算方式", SortKey = "settlementmethod", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<SettlementMethod>() },
        new() { Key = "StandardCode",       Label = "产品标准", SortKey = "standardcode", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "DeliveryState",      Label = "交货状态", SortKey = "deliverystate", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "DeliveryStateAppendix", Label = "交态附录", SortKey = "deliverystateappendix", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "PlantGrade",         Label = "工厂牌号", SortKey = "plantgrade", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "Specification",      Label = "规格",     SortKey = "specification", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "工单信息" },
        new() { Key = "LengthStatus",       Label = "长度状态", SortKey = "lengthstatus", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>() },
        new() { Key = "MinLength",      Label = "最小长度", SortKey = "minlength", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "MaxLength",      Label = "最大长度", SortKey = "maxlength", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "OuterDiameterNegative", Label = "外径负公差", SortKey = "outerdiameternegative", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "OuterDiameterPositive", Label = "外径正公差", SortKey = "outerdiameterpositive", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "WallThicknessNegative", Label = "壁厚负公差", SortKey = "wallthicknessnegative", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "WallThicknessPositive", Label = "壁厚正公差", SortKey = "wallthicknesspositive", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "TotalQuantity",      Label = "总支数",   SortKey = "totalquantity", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "TotalMeters",        Label = "总米数",   SortKey = "totalmeters", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "TotalWeight",        Label = "总重量",   SortKey = "totalweight", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "ProductUnitWeight",  Label = "产品单支量", SortKey = "productunitweight", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "TotalItemCount",     Label = "总项次数", SortKey = "totalitemcount", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false },
        new() { Key = "TechnicalRequirements", Label = "技术要求", SortKey = "technicalrequirements", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "工单信息", Visible = false,
            EnumOptions = DisplayHelper.GetEnumFilterOptions<RequirementType>() },
        // ===== G3: 现执行状态（含生产执行字段）=====
        new() { Key = "Status",             Label = "状态",     SortKey = "status", FilterType = "enum", Width = "60", GroupKey = 3, GroupName = "现执行状态",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<BatchStatus>() },
        new() { Key = "IsForceCompleted",   Label = "强制完成", SortKey = "isforcecompleted", FilterType = "enum", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false,
            EnumOptions = DisplayHelper.GetBoolOptions() },
        new() { Key = "CurrentExecDate",    Label = "截止执行日", SortKey = "currentexecdate", FilterType = "date", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "CurrentGroupName",   Label = "当前生产模式", SortKey = "currentgroupname", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "CurrentSpec",        Label = "当前规格", SortKey = "currentspec", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "CurrentSectionName", Label = "当前工段", SortKey = "currentsectionname", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "CurrentSectionCompleted", Label = "工段完工", SortKey = null, FilterType = "enum", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false,
            EnumOptions = new() { new("True", "完工"), new("False", "生产中") } },
        new() { Key = "CurrentOutsource",   Label = "当前委外", SortKey = "currentoutsource", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "CurrentEquipmentName", Label = "当前设备", SortKey = "currentequipmentname", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false },
        new() { Key = "NextSectionName",    Label = "下一工段", SortKey = "nextsectionname", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态" },
        new() { Key = "NextProcess",        Label = "下一生产模式", SortKey = "nextprocess", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false },
        new() { Key = "CorrespondingSpec",  Label = "对应规格", SortKey = "correspondingspec", FilterType = "string", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false },
        new() { Key = "TotalWorkDays",      Label = "全工量",   SortKey = "totalworkdays", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false },
        new() { Key = "RemainingWorkDays",  Label = "剩余工量", SortKey = "remainingworkdays", Width = "60", GroupKey = 3, GroupName = "现执行状态", Visible = false },

        // ===== G4: 工单执行态（默认显示）=====
        new() { Key = "ScheduleStage",  Label = "工单执行阶段", SortKey = "ScheduleStage", FilterType = "enum", Width = "60", GroupKey = 4, GroupName = "工单执行态",
            EnumOptions = new()
            {
                new("0", "工单暂停"), new("1", "工单完成"), new("2", "原料锁定"), new("3", "生产执行"), new("4", "成品检验"),
                new("略", "略"), new("-1", "无此工单")
            } },
        new() { Key = "ExecutionMatch", Label = "执行匹配", SortKey = "ExecutionMatch", FilterType = "enum", Width = "60", GroupKey = 4, GroupName = "工单执行态", HeaderLines = new[] { "执行", "匹配" },
            EnumOptions = new() { new("Error", "错误"), new(ProductionFlowKeys.Normal, "正常") } },

        // ===== G5: 批次执行序（默认显示）=====
        new() { Key = "FlowJudgment", Label = "流转判定", SortKey = "FlowJudgment", FilterType = "enum", Width = "60", GroupKey = 5, GroupName = "批次执行序", HeaderLines = new[] { "流转", "判定" },
            EnumOptions = new() { new(ProductionFlowKeys.Normal, "正常"), new(ProductionFlowKeys.Doubt, "疑问") } },

        // ===== G6: 批次流转量 =====
        new() { Key = "CurrentValidQty",    Label = "原料支数", SortKey = "currentvalidqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "原料", "支数" } },
        new() { Key = "CurrentValidWeight",  Label = "原料重量", SortKey = "currentvalidweight", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "原料", "重量" } },
        new() { Key = "TheoreticalUnitWeight",   Label = "投料单支重", SortKey = "theoreticalunitweight", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "投料", "单支重" } },
        new() { Key = "TheoreticalOutputQty",    Label = "投料成品支", SortKey = "theoreticaloutputqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", HeaderLines = new[] { "投料", "成品支" } },
        new() { Key = "PreLossOutputQty",        Label = "投料预损成支", SortKey = "prelossoutputqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "投料", "预损成支" } },
        new() { Key = "TheoreticalOutputWeight", Label = "投料成品重", SortKey = "theoreticaloutputweight", Width = "60", GroupKey = 6, GroupName = "批次流转量", HeaderLines = new[] { "投料", "成品重" } },
        new() { Key = "RealtimeTheoreticalOutputQty",    Label = "实时成品支", SortKey = "realtimetheoreticaloutputqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "实时", "成品支" } },
        new() { Key = "RealtimePreLossOutputQty",        Label = "实时预损成支", SortKey = "realtimeprelossoutputqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "实时", "预损成支" } },
        new() { Key = "RealtimeTheoreticalOutputWeight", Label = "实时成品重", SortKey = "realtimetheoreticaloutputweight", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "实时", "成品重" } },
        new() { Key = "RealtimeTheoreticalDefectQty",    Label = "实时次成支", SortKey = "realtimetheoreticaldefectqty", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "实时", "次成支" } },
        new() { Key = "RealtimeTheoreticalDefectWeight", Label = "实时次成重", SortKey = "realtimetheoreticaldefectweight", Width = "60", GroupKey = 6, GroupName = "批次流转量", Visible = false, HeaderLines = new[] { "实时", "次成重" } },
        new() { Key = "QuantityBalance", Label = "支数均衡", SortKey = null, FilterType = "enum", Width = "60", GroupKey = 6, GroupName = "批次流转量", HeaderLines = new[] { "支数", "均衡" },
            EnumOptions = DisplayHelper.GetEnumFilterOptions<BatchQuantityBalanceStatus>() },

        // ===== G7: 成品定尺 =====
        new() { Key = "CutRequirement", Label = "定尺需求", SortKey = null, FilterType = "enum", Width = "60", GroupKey = 7, GroupName = "成品定尺", Visible = false, HeaderLines = new[] { "定尺", "需求" },
            EnumOptions = DisplayHelper.GetBoolOptions() },
        new() { Key = "CutExecution",   Label = "定尺执行", SortKey = null, FilterType = "enum", Width = "60", GroupKey = 7, GroupName = "成品定尺", Visible = false, HeaderLines = new[] { "定尺", "执行" },
            EnumOptions = DisplayHelper.GetBoolOptions() },
        new() { Key = "ProcessInspectionDefectQty", Label = "过程检次成支", SortKey = null, Width = "60", GroupKey = 7, GroupName = "成品定尺", Visible = false, HeaderLines = new[] { "过程检", "次成支" } },
        new() { Key = "CutQuantity",    Label = "定尺支数", SortKey = null, Width = "60", GroupKey = 7, GroupName = "成品定尺", Visible = false, HeaderLines = new[] { "定尺", "支数" } },
        // 2026-11-12：余料未切量（纯展示文本，不参与任何判定），置于「是否存疑」之前、默认隐藏
        new() { Key = "UncutRemainderRemark", Label = "余料未切量", SortKey = null, FilterType = "string", Width = "60", GroupKey = 7, GroupName = "成品定尺", Visible = false, HeaderLines = new[] { "余料", "未切量" } },
        new() { Key = "CutDoubt",       Label = "是否存疑", SortKey = null, FilterType = "enum", Width = "60", GroupKey = 7, GroupName = "成品定尺", HeaderLines = new[] { "是否", "存疑" },
            EnumOptions = DisplayHelper.GetEnumFilterOptions<CutDoubtType>() },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(ProductionBatchListDto)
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
                    // 单元格显示口径：(int) 截断；页脚须逐行截断后累加
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal?))
                {
                    // 领料重量按 FormatWeight1（1 位小数）显示，其余按 (int) 显示
                    _pageSums[col.Key] = col.Key == "InputWeight"
                        ? PageSumHelper.SumRounded1(_pageItems, prop)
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

    private async Task<TableData<ProductionBatchListDto>> LoadDataFromServer(TableState state)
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
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "productionbatchno";
            var filtersJson = SerializeFilters();

            var query = new BatchQueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = sortBy,
                IsDescending = sortDescending,
                StartDateFrom = DateTime.TryParse(_dateFrom, out var df) ? df : null,
                StartDateTo = DateTime.TryParse(_dateTo, out var dt) ? dt : null,
            };

            if (!string.IsNullOrEmpty(filtersJson))
            {
                try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson); }
                catch { }
            }

            var result = await BatchService.GetPagedAsync(query);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<ProductionBatchListDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = result.Data.PageIndex;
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

        return new TableData<ProductionBatchListDto>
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
            var values = kvp.Value;
            var hasNull = values.Contains(FilterNull);
            var actualValues = values.Where(v => v != FilterNull).ToList();
            if (hasNull)
            {
                if (actualValues.Count > 0)
                    descriptors.Add(new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = actualValues, IncludeNull = true });
                else
                    descriptors.Add(new FilterDescriptor { Field = kvp.Key, Operator = "isnull", IncludeNull = true });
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
            var result = await BatchService.GetFilterContextsAsync();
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
                    "SourceLengthStatus" => DisplayHelper.GetLengthStatusText(v),
                    _ => v
                },
                Count = 0
            }).ToList();
        }

        // 枚举列显示中文标签
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "enum" && col.EnumOptions != null && _filterContextOptions.TryGetValue(col.Key, out var options))
            {
                var displayMap = col.EnumOptions.ToDictionary(e => e.Value, e => e.Display);
                foreach (var opt in options)
                {
                    if (displayMap.TryGetValue(opt.Value, out var display))
                        opt.Display = display;
                }
            }
        }

        // 布尔列显示中文标签
        if (_filterContextOptions.TryGetValue("DelayPenalty", out var dpOptions))
        {
            foreach (var opt in dpOptions)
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

        // 空值选项统一显示「空值」（哨兵 "__EXCEL_FILTER_NULL__"，须在各项中文映射之后执行）
        foreach (var options in _filterContextOptions.Values)
        {
            foreach (var opt in options.Where(o => o.Value == FilterNull))
                opt.Display = "空值";
        }
    }

    // ========== ExcelFilter 事件 ==========

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues?.Any() == true)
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

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("batches", ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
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
        // 清除上次的工单号校验结果，避免跨导航残留旧警告
        _workOrderMismatches.Clear();

        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("batches", ColumnPrefsVersion);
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

        // 从 PageState 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("batches");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "productionbatchno";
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
            if (savedState.Extras?.TryGetValue("dateFrom", out var dateFrom) == true)
                _dateFrom = dateFrom ?? string.Empty;
            if (savedState.Extras?.TryGetValue("dateTo", out var dateTo) == true)
                _dateTo = dateTo ?? string.Empty;
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();
        await LoadFilterContextsAsync();

        // 自动加载工单号不匹配通知
        await CheckWorkOrdersAsync();

        // 自动加载工单内容变更通知
        await CheckWorkOrderChangedNotificationsAsync();

        // 自动加载缺陷率预警通知
        await LoadDefectRateAlertsAsync();

        // 自动加载部分回收 / 异常回收禁止流转通知
        await LoadPartialRecoveryAlertsAsync();
        await LoadAbnormalRecoveryAlertsAsync();

        // 自动加载批次拆分通知
        await LoadSplitAlertsAsync();

        // 启动定时轮询刷新通知
        _ = StartNotificationPollingAsync();
    }

    // ========== 工单号验证 ==========

    private async Task CheckWorkOrdersAsync()
    {
        try
        {
            var verifyResult = await BatchService.VerifyWorkOrderNosAsync();
            if (verifyResult.Success && verifyResult.Data != null)
                _workOrderMismatches = verifyResult.Data;
            else
                _workOrderMismatches.Clear();
        }
        catch
        {
            _workOrderMismatches.Clear();
        }
    }

    // ========== 工单内容变更通知 ==========

    private async Task CheckWorkOrderChangedNotificationsAsync()
    {
        try
        {
            var result = await NotificationService.GetByTypeAsync("WorkOrderChanged");
            if (result.Success && result.Data is { Count: > 0 })
                _workOrderChangedNotices = result.Data;
            else
                _workOrderChangedNotices = null;
        }
        catch
        {
            _workOrderChangedNotices = null;
        }
    }

    // ========== 缺陷率预警通知 ==========

    private async Task LoadDefectRateAlertsAsync()
    {
        try
        {
            var result = await BatchService.GetDefectRateAlertsAsync();
            if (result.Success && result.Data != null)
                _defectRateAlerts = result.Data;
            else
                _defectRateAlerts.Clear();
        }
        catch
        {
            _defectRateAlerts.Clear();
        }
    }

    // ========== 部分回收 / 异常回收禁止流转通知 ==========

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

    // ========== 批次拆分通知 ==========

    private async Task LoadSplitAlertsAsync()
    {
        try
        {
            var result = await BatchService.GetSplitAlertsAsync();
            if (result.Success && result.Data != null)
                _splitAlerts = result.Data;
            else
                _splitAlerts.Clear();
        }
        catch
        {
            _splitAlerts.Clear();
        }
    }

    private async Task DismissWorkOrderChangedNotices()
    {
        var result = await NotificationService.MarkAllByTypeAsReadAsync("WorkOrderChanged");
        if (result.Success)
        {
            _workOrderChangedNotices = null;
        }
    }

    // ========== 导航 ==========

    private void NavigateToCreate() => Navigation.NavigateTo("/batches/create");
    private void ViewDetail(int id) => Navigation.NavigateTo($"/batches/{id}");
    private void GoToEdit(int id) => Navigation.NavigateTo($"/batches/{id}/edit");


    // ========== 删除 ==========

    private async Task DeleteItem(ProductionBatchListDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批次 \"{item.ProductionBatchNo}\" 吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await BatchService.DeleteAsync(item.Id);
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

    /// <summary>
    /// 下一生产模式显示：空（本批次无更序号的生产模式）统一显示「-」。
    /// </summary>
    private static string FormatNextProcessText(string? next, string? current)
    {
        if (string.IsNullOrEmpty(next)) return "-";
        var nextText = ProcessDisplayHelper.GetProcessNameText(next);
        var currentText = ProcessDisplayHelper.GetProcessNameText(current);
        return string.Equals(nextText, currentText, StringComparison.OrdinalIgnoreCase) ? "-" : nextText;
    }

    private static string GetColumnValue(ProductionBatchListDto item, string key) => key switch
    {
        "TagNo" => item.TagNo ?? "",
        "OpeningDate" => item.OpeningDate?.ToString("yyyy-MM-dd") ?? "",
        "WorkOrderNo" => item.WorkOrderNo,
        "ProcessingOrderNo" => item.ProcessingOrderNo ?? "",
        "SalesOrderNo" => item.SalesOrderNo,
        "ProductionType" => DisplayHelper.GetProductionTypeText(item.ProductionType?.ToString()),
        "CurrentGroupName" => ProcessDisplayHelper.GetProcessNameText(item.CurrentGroupName),
        "CurrentSectionName" => SectionDisplayHelper.GetSectionNameText(item.CurrentSectionName ?? ""),
        "CurrentEquipmentName" => item.CurrentEquipmentName ?? "",
        "CurrentOutsource" => item.CurrentOutsource ?? "",
        "CurrentSpec" => item.CurrentSpec ?? "",
        "NextSectionName" => SectionDisplayHelper.GetSectionNameText(item.NextSectionName ?? ""),
        "CorrespondingSpec" => item.CorrespondingSpec ?? "",
        "NextProcess" => FormatNextProcessText(item.NextProcess, item.CurrentGroupName),
        "ManufacturingItem" => DisplayHelper.GetOrderMatchText(item.ManufacturingItem),
        "ManufacturingStatus" => item.ManufacturingStatusDisplay ?? "",
        "ManufacturingStatusAppendix" => item.ManufacturingStatusAppendix ?? "",
        "IsForceCompleted" => DisplayHelper.GetYesNoText(item.IsForceCompleted),
        "CurrentValidQty" => DisplayHelper.FormatNullableInt(item.CurrentValidQty),
        "CurrentValidWeight" => $"{(int)(item.CurrentValidWeight ?? 0)}",
        "ProductionRatio" => item.ProductionRatio.ToString(),
        "SignDate" => item.SignDate == default ? "" : item.SignDate.ToString("yyyy-MM-dd"),
        "Salesman" => item.Salesman,
        "CustomerShortName" => item.CustomerShortName ?? "",
        "DeliveryDate" => item.DeliveryDate == default ? "" : item.DeliveryDate.ToString("yyyy-MM-dd"),
        "DelayPenalty" => DisplayHelper.GetYesNoText(item.DelayPenalty),
        "MaterialName" => DisplayHelper.GetPipeManufacturingTypeText(item.MaterialName),
        "SettlementMethod" => DisplayHelper.GetSettlementMethodText(item.SettlementMethod),
        "StandardCode" => item.StandardCode,
        "DeliveryState" => DisplayHelper.GetDeliveryStateText(item.DeliveryState),
        "DeliveryStateAppendix" => item.DeliveryStateAppendix ?? "",
        "PlantGrade" => item.PlantGrade,
        "Specification" => item.Specification,
        "LengthStatus" => DisplayHelper.GetLengthStatusText(item.LengthStatus),
        "TotalQuantity" => item.TotalQuantity > 0 ? item.TotalQuantity.ToString("G29") : "",
        "TotalMeters" => item.TotalMeters > 0 ? ((int)item.TotalMeters).ToString() : "",
        "TotalWeight" => ((int)item.TotalWeight).ToString(),
        "ProductUnitWeight" => DisplayHelper.FormatWeight1(item.ProductUnitWeight),
        "TechnicalRequirements" => DisplayHelper.GetTechnicalRequirementsText(item.TechnicalRequirements),
        "CurrentSectionCompleted" => DisplayHelper.GetSectionCompletedText(item.CurrentSectionCompleted),
        "RemainingWorkDays" => item.RemainingWorkDays == 0 ? "0" : $"{item.RemainingWorkDays}天",
        "TotalWorkDays" => item.TotalWorkDays == 0 ? "0" : $"{item.TotalWorkDays}天",
        "CutRequirement" => item.CutRequirement ? "是" : "否",
        "CutExecution" => item.CutExecution switch { true => "是", false => "否", _ => "略" },
        "ProcessInspectionDefectQty" => DisplayHelper.FormatNullableInt(item.ProcessInspectionDefectQty),
        "CutQuantity" => item.CutQuantity?.ToString("G29") ?? "",
        "UncutRemainderRemark" => item.UncutRemainderRemark ?? "",
        // 2026-11-12：原「略」（null）一律按「正常」显示
        "CutDoubt" => item.CutDoubt.HasValue ? EnumHelper.GetDisplayName(item.CutDoubt.Value) : "正常",
        "TheoreticalOutputQty" => DisplayHelper.FormatNullableInt(item.TheoreticalOutputQty),
        // 非定尺族不计算预损（拉断管仍可按非定尺交付）→ 显示「-」
        "PreLossOutputQty" => item.PreLossOutputQty.HasValue ? DisplayHelper.FormatNullableInt(item.PreLossOutputQty) : "-",
        "TheoreticalOutputWeight" => DisplayHelper.FormatNullableInt(item.TheoreticalOutputWeight),
        "TheoreticalUnitWeight" => DisplayHelper.FormatWeight1(item.TheoreticalUnitWeight),
        "RealtimeTheoreticalOutputQty" => DisplayHelper.FormatNullableInt(item.RealtimeTheoreticalOutputQty),
        // 非定尺族不计算预损（拉断管仍可按非定尺交付）→ 显示「-」
        "RealtimePreLossOutputQty" => item.RealtimePreLossOutputQty.HasValue ? DisplayHelper.FormatNullableInt(item.RealtimePreLossOutputQty) : "-",
        "RealtimeTheoreticalOutputWeight" => DisplayHelper.FormatNullableInt(item.RealtimeTheoreticalOutputWeight),
        "RealtimeTheoreticalDefectQty" => DisplayHelper.FormatNullableInt(item.RealtimeTheoreticalDefectQty),
        "RealtimeTheoreticalDefectWeight" => DisplayHelper.FormatNullableInt(item.RealtimeTheoreticalDefectWeight),
        "QuantityBalance" => item.QuantityBalance.HasValue ? EnumHelper.GetDisplayName(item.QuantityBalance.Value) : "略",
        "SourceInventoryBatchNo" => item.SourceInventoryBatchNo ?? "",
        "SourcePlantGrade" => item.SourcePlantGrade ?? "",
        "SourceUnitWeight" => DisplayHelper.FormatWeight1(item.SourceUnitWeight),
        "InputType" => DisplayHelper.GetInputTypeText(item.InputType),
        "MinLength" => item.MinLength is > 0 ? item.MinLength.Value.ToString("G29") : "",
        "MaxLength" => item.MaxLength is > 0 ? item.MaxLength.Value.ToString("G29") : "",
        "OuterDiameterNegative" => item.OuterDiameterNegative.ToString("G29"),
        "OuterDiameterPositive" => item.OuterDiameterPositive.ToString("G29"),
        "WallThicknessNegative" => item.WallThicknessNegative.ToString("G29"),
        "WallThicknessPositive" => item.WallThicknessPositive.ToString("G29"),
        "SourceSpecification" => item.SourceSpecification ?? "",
        "SourceMaterialType" => item.SourceMaterialTypeDisplay ?? "",
        "SourceName" => item.SourceName ?? "",
        "SourceHeatNo" => item.SourceHeatNo ?? "",
        "InputQuantity" => DisplayHelper.FormatNullableInt(item.InputQuantity),
        "InputWeight" => DisplayHelper.FormatWeight1(item.InputWeight),
        "Remark" => item.Remark ?? "",
        "Remark3" => item.Remark3 ?? "",
        "Remark2" => item.Remark2 ?? "",
        "TotalItemCount" => item.TotalItemCount.ToString("G29"),
        "SourceLengthStatus" => DisplayHelper.GetLengthStatusText(item.SourceLengthStatus?.ToString()),
        "SourceProductionNo" => item.SourceProductionNo ?? "",
        "ScheduleStage" => item.ScheduleStage switch
        {
            null => "略",
            -1 => "无此工单",
            int s => DisplayHelper.GetScheduleStageText(s)
        },
        "ExecutionMatch" => item.ExecutionMatch == "Error" ? "错误" : "正常",
        "FlowJudgment" => item.FlowJudgment == ProductionFlowKeys.Doubt ? "疑问" : "正常",
        "UpdatedBy" => item.UpdatedBy ?? "",
        "CreatedBy" => item.CreatedBy,
        _ => ""
    };

    private RenderFragment RenderCell(ProductionBatchListDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "ProductionBatchNo":
                builder.OpenComponent<MudLink>(0);
                builder.AddAttribute(1, "Typo", Typo.body2);
                builder.AddAttribute(2, "OnClick", EventCallback.Factory.Create<MouseEventArgs?>(this, () => ViewDetail(item.Id)));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ProductionBatchNo)));
                builder.CloseComponent();
                break;
            case "Status":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetBatchStatusColor(item.Status));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetBatchStatusText(item.Status))));
                builder.CloseComponent();
                break;
            case "CreatedTime":
                builder.AddContent(0, item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "WorkOrderNo":
                // 点工单号 → 弹订单进度树，只出该工单的二级卡及其下方内容（取代原跳转工单详情页）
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
                    builder.AddContent(0, item.WorkOrderNo ?? "");
                }
                break;
            case "SalesOrderNo":
                // 点订单号 → 弹整棵订单进度树（取代原跳转订单详情页）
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
                    builder.AddContent(0, "");
                }
                break;
            case "CutRequirement":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.CutRequirement ? Color.Success : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.CutRequirement ? "是" : "否")));
                builder.CloseComponent();
                break;
            case "CutExecution":
                if (item.CutExecution.HasValue)
                {
                    var ce = item.CutExecution.Value;
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", ce ? Color.Success : Color.Warning);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, ce ? "是" : "否")));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "略");
                }
                break;
            case "CutQuantity":
                builder.AddContent(0, item.CutQuantity?.ToString("G29") ?? "");
                break;
            case "UncutRemainderRemark":
                // 纯展示文本（不参与任何判定），空值显示「—」
                CellClampHelper.AddClampedText(builder, string.IsNullOrWhiteSpace(item.UncutRemainderRemark) ? "—" : item.UncutRemainderRemark);
                break;
            case "Remark":
                CellClampHelper.AddClampedText(builder, item.Remark);
                break;
            case "Remark2":
                CellClampHelper.AddClampedText(builder, item.Remark2);
                break;
            case "Remark3":
                CellClampHelper.AddClampedText(builder, item.Remark3);
                break;
            case "CutDoubt":
                if (item.CutDoubt.HasValue)
                {
                    var cd = item.CutDoubt.Value;
                    var cdColor = cd switch
                    {
                        CutDoubtType.QuantityMismatch => Color.Error,
                        CutDoubtType.MissingRecords => Color.Warning,
                        CutDoubtType.Normal => Color.Success,
                        _ => Color.Default
                    };
                    var cdText = cd switch
                    {
                        CutDoubtType.QuantityMismatch => "疑问-支数",
                        CutDoubtType.MissingRecords => "疑问-缺少",
                        CutDoubtType.Normal => "正常",
                        _ => "略"
                    };
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", cdColor);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, cdText)));
                    builder.CloseComponent();
                }
                else
                {
                    // 2026-11-12：原「略」（null）一律按「正常」显示
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "正常")));
                    builder.CloseComponent();
                }
                break;
            case "ScheduleStage":
                if (item.ScheduleStage is >= 0)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetScheduleStageColor(item.ScheduleStage.Value));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetScheduleStageText(item.ScheduleStage.Value))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.ScheduleStage == -1 ? "无此工单" : "略");
                }
                break;
            case "ExecutionMatch":
                if (item.ExecutionMatch == "Error")
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Error);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "错误")));
                    builder.CloseComponent();
                }
                else
                {
                    // 2026-11-12：「正常」样式与成品定尺「是否存疑」的「正常」一致
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "正常")));
                    builder.CloseComponent();
                }
                break;
            case "FlowJudgment":
                if (item.FlowJudgment == ProductionFlowKeys.Doubt)
                {
                    // 悬停提示判定原因（FlowJudgmentReason：规则1 日期错位 / 规则2 跳生产模式 / 规则3 变形类无主工段）
                    builder.OpenComponent<MudTooltip>(0);
                    builder.AddAttribute(1, "Text", item.FlowJudgmentReason ?? "");
                    builder.AddAttribute(2, "ChildContent", (RenderFragment)(tb =>
                    {
                        tb.OpenComponent<MudChip>(0);
                        tb.AddAttribute(1, "Size", Size.Small);
                        tb.AddAttribute(2, "Color", Color.Error);
                        tb.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "疑问")));
                        tb.CloseComponent();
                    }));
                    builder.CloseComponent();
                }
                else
                {
                    // 2026-11-12：「正常」样式与成品定尺「是否存疑」的「正常」一致
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "正常")));
                    builder.CloseComponent();
                }
                break;
            case "QuantityBalance":
                if (item.QuantityBalance == BatchQuantityBalanceStatus.Normal)
                {
                    // 2026-11-12：「正常」样式与成品定尺「是否存疑」的「正常」一致
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Success);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "正常")));
                    builder.CloseComponent();
                }
                else if (item.QuantityBalance.HasValue)
                {
                    // 疑问与「流转判定」同款样式（红底白字）
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", Color.Error);
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, EnumHelper.GetDisplayName(item.QuantityBalance.Value))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "略");
                }
                break;
            case "CurrentExecDate":
                builder.AddContent(0, item.CurrentExecDate?.ToString("yyyy-MM-dd") ?? "");
                break;
            default:
                var val = GetColumnValue(item, col.Key);
                builder.AddContent(0, val);
                break;
        }
    };

    // ========== 打印方法 ==========

    private List<PrintColumnDef> GetPrintColumnDefs()
    {
        return _visibleColumns.Select(c => new PrintColumnDef
        {
            Key = c.Key,
            Label = c.Label
        }).ToList();
    }

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的批次", Severity.Warning);
            return;
        }

        // 列过多时各列被压缩到单字符放不下的宽度 → QuestPDF 布局冲突；A4 可显示列数上限 32 列（与后端 TablePrintHelper.MaxPrintColumns 同步），超限提前拦截并页面内警示
        const int MaxPrintColumns = 32;
        if (_visibleColumns.Count > MaxPrintColumns)
        {
            Snackbar.Add($"当前可见列过多（{_visibleColumns.Count} 列，打印上限 {MaxPrintColumns} 列），请通过列显隐精简后再打印", Severity.Warning);
            return;
        }

        try
        {
            var ids = selectedIds.ToArray();
            var request = new BatchPrintSelectedRequest
            {
                Ids = ids,
                Columns = GetPrintColumnDefs()
            };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.Batch}/print-selected-file";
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

        // 操作列占位，对齐表格最右侧的操作按钮列（无 col-g 类，JS 按 gk=0 单独测量）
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
        var gk = groupKey ?? 0;
        var cls = gk > 0 && gk % 3 == 1 ? "col-g3"
            : gk > 0 && gk % 3 == 2 ? "col-g4"
            : gk > 0 ? "col-g5"
            : "";
        if (isGroupStart && gk > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var gk = groupKey ?? 0;
        var cls = gk > 0 && gk % 3 == 1 ? "col-g3-cell"
            : gk > 0 && gk % 3 == 2 ? "col-g4-cell"
            : gk > 0 ? "col-g5-cell"
            : "";
        if (isGroupStart && gk > 1) cls += " col-group-start-cell";
        return cls;
    }


    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#batches-list-table");
        }
        catch { }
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
        await PageState.SaveAsync("batches", state);
    }

    // ========== 定时轮询 ==========

    private async Task StartNotificationPollingAsync()
    {
        _pollingCts = new CancellationTokenSource();
        try
        {
            while (!_pollingCts.Token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMinutes(2), _pollingCts.Token);
                await CheckWorkOrdersAsync();
                await CheckWorkOrderChangedNotificationsAsync();
                await LoadDefectRateAlertsAsync();
                await LoadPartialRecoveryAlertsAsync();
                await LoadAbnormalRecoveryAlertsAsync();
                await LoadSplitAlertsAsync();
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常取消，不做处理
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_pollingCts != null)
        {
            await _pollingCts.CancelAsync();
            _pollingCts.Dispose();
        }
    }
}
