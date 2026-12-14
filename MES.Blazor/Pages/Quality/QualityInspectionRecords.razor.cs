using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Blazor.Helpers;
using MES.Blazor.Shared;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Quality;

public partial class QualityInspectionRecords
{
    private MudTable<QualityInspectionRecordDto>? table;
    private List<QualityInspectionRecordDto> _pageItems = new();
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
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;

    [Inject] private EmployeeService EmployeeService { get; set; } = null!;
    [Inject] private EquipmentService EquipmentService { get; set; } = null!;

    // 设备台账候选（生产设备受控下拉数据源）
    private List<EquipmentOptionDto> _equipmentOptions = new();

    private async Task LoadEquipmentOptionsAsync()
    {
        var resp = await EquipmentService.GetOptionsAsync();
        _equipmentOptions = resp.Success && resp.Data != null ? resp.Data : new List<EquipmentOptionDto>();
    }

    /// <summary>生产设备候选：按本行「检验工段 + 生产模式」从设备台账过滤；无命中仍允许手填</summary>
    private Task<IEnumerable<string>> SearchEquipmentAsync(QualityInspectionRecordDto item, EditCache cache, string? keyword)
    {
        var processName = cache.ProcessModes
            .FirstOrDefault(p => p.ProcessGroupId == cache.ProcessGroupId)?.ProcessName
            ?? item.ProcessName;
        var names = EquipmentCandidateHelper.ResolveNames(_equipmentOptions, item.SectionName, processName);
        return Task.FromResult(EquipmentCandidateHelper.Search(names, keyword));
    }

    // 操作员员工下拉（全量启用员工，实名制）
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
    /// 检验员范围匹配：员工「生产工段」含当前记录工段。
    /// 成检项目已并入工段键空间，VisualInspection 归一到「表检」Inspection；
    /// 过程检验行（2026-11-01 起原「中途检」）本身就是「表检」工段，原样匹配。
    /// </summary>
    private static bool MatchesSectionScope(EmployeeDto e, string? sectionName)
        => string.IsNullOrWhiteSpace(sectionName)
            || OperatorMatchHelper.MatchesSection(e, InspectionItemDefs.ToSectionKey(sectionName));

    /// <summary>操作员下拉选项：按当前行工段过滤候选（行工段空则全量，防阻断）；MudSelect 多选选项源</summary>
    private List<EmployeeDto> GetRowOperatorOptions(string? sectionName)
        => string.IsNullOrWhiteSpace(sectionName)
            ? _allEmployees
            : _allEmployees.Where(e => MatchesSectionScope(e, sectionName)).ToList();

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

    /// <summary>
    /// SectionName 显示：2026-11-02 起统一存检验工段 Key（存量 VisualInspection 归一到 「表检」）。
    /// </summary>
    private static string GetSectionDisplayText(string? sectionName)
    {
        if (string.IsNullOrWhiteSpace(sectionName)) return "-";
        return SectionDisplayHelper.GetSectionNameText(InspectionItemDefs.ToSectionKey(sectionName));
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

    private string sortColumn = "inspectiondate";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // ========== 数值列（检验/合格/次品支数与重量、压力保压时间，数据格居中） ==========
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    { "Quantity", "Weight", "QualifiedQuantity",
      "ConcessionQuantity", "DefectTotalQuantity",
      "Pressure", "HoldTime" };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    private int _totalTableWidth =>
        _visibleColumns.Sum(c => int.TryParse(c.Width, out var w) ? w : 100) + 40 + 90;

    // 列偏好版本号：2026-11-02 检验结果/不合格状况列重组（删定尺匹配+合格重量+6 个次品分档，新增让步/严重次品支/备注）后 +1
    // （v6：2026-11-01 G2 收敛为 7 列、删除涡流/超声波探伤组）
    // 2026-11-03：删除「成品规格」列、G5 尺寸值 + G6 压力值合并为「检验参数」、「操作员」更名「检验员」 → v9 抬到 v10
    // 2026-11-03（同日二轮）：原「G8 辅助信息」两列并入「检验执行」组、组名统一去掉「G+数字」前缀 → v10 抬到 v11
    // 2026-11-03（同日三轮）：G1/G2 组内顺序按「生产记录」范式重排 + 挂牌号/来料单位/炉号默认隐藏 → v11 抬到 v12
    // 2026-11-03（同日四轮）：G1 新增「设备名称」列（检验项目之后）→ v12 抬到 v13
    // 2026-11-13：G3 新增「定尺」列（定尺长度之前）→ v13 抬到 v14
    //   ⚠️ 必须抬版本：OnInitializedAsync 会按已保存偏好的 Key 顺序重排 _allColumns，不抬版本老用户看不到任何变化
    private const string ColumnPrefsVersion = "v15";

    // ========== 实时健康校验通知条 ==========
    private QualityInspectionRecordHealthSummaryDto? _healthSummary;

    // ========== 检验统计（近日/月度检验数据，折叠卡片，按「检验项目+生产模式」统计） ==========
    private bool _showRecentSummaryCard;
    private bool _showMonthlySummaryCard;
    private List<QualityInspectionRecentSummaryRowDto> _recentSummaryRows = new();
    private List<QualityInspectionMonthlySummaryRowDto> _monthlySummaryRows = new();
    private List<string> _monthlyLabels = new();
    private bool _isLoadingRecentSummary;
    private bool _isLoadingMonthlySummary;
    /// <summary>两卡共用的检验项目筛选（null=不筛选）；点击行内检验项目值切换（含全部生产模式）</summary>
    private string? _selectedSummaryItemName;
    /// <summary>两卡共用的生产模式筛选（null=不筛选；空串=未登记模式的组合）；点击行内生产模式值切换</summary>
    private string? _selectedSummaryProcessName;

    // B33: 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "Quantity", "Weight", "QualifiedQuantity",
        "ConcessionQuantity", "DefectTotalQuantity"
    };

    /// <summary>
    /// 「检验项目」筛选选项：8 个检验工段（顺序同工艺卡）。
    /// ⚠️ 2026-11-02 起存量旧值 <c>VisualInspection</c> 由 <see cref="OnColumnFilterChanged"/> 双值兼容。
    /// </summary>
    private static List<EnumOption> GetInspectionItemFilterOptions()
        => InspectionItemDefs.Ordered
            .Select(o => new EnumOption(o.Key, o.Label))
            .ToList();

    /// <summary>产类筛选选项（固定三值状态机，英文 Key + 中文显示名）</summary>
    private static List<EnumOption> GetProductStatusFilterOptions()
        => ProductStatuses.All
            .Select(k => new EnumOption(k, ProductStatuses.KeyToChinese[k]))
            .ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // G1: 检验执行（2026-11-03 三轮：按「生产记录」列表 G1 骨架重排 —— 时间打头 → 批号定位 → 生产模式 → 检验项目）
        new() { Key = "InspectionDate",        Label = "检验日期",   SortKey = "inspectiondate", FilterType = "date", Width = "120",
            GroupKey = 1, GroupName = "检验执行" },
        new() { Key = "ProductionBatchNo",                Label = "生产批号",   SortKey = "productionbatchno", FilterType = "string", Width = "120",
            GroupKey = 1, GroupName = "检验执行" },
        new() { Key = "ProcessName",            Label = "生产模式",   SortKey = "processname", FilterType = "string", Width = "120",
            GroupKey = 1, GroupName = "检验执行" },
        // 检验项目与生产记录的「工段名称」同源（同为 SectionName）→ 紧随生产模式之后
        new() { Key = "SectionName",        Label = "检验项目",   SortKey = "sectionname", FilterType = "enum", Width = "120",
               GroupKey = 1, GroupName = "检验执行",
               EnumOptions = GetInspectionItemFilterOptions() },
        // 2026-11-03：新增「设备名称」（实体新增列，手工录入；可筛选/排序/关键字搜索）
        new() { Key = "EquipmentName",          Label = "设备名称",   SortKey = "equipmentname", FilterType = "string", Width = "120",
            GroupKey = 1, GroupName = "检验执行" },
        new() { Key = "Shift",                  Label = "班次",       SortKey = "shift", FilterType = "enum", Width = "120", Visible = false,
            GroupKey = 1, GroupName = "检验执行",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<ShiftType>() },
        new() { Key = "Inspector",               Label = "检验员",     SortKey = "inspector", FilterType = "string", Width = "160",
            GroupKey = 1, GroupName = "检验执行" },
        new() { Key = "AttachmentCount",        Label = "照片",       SortKey = "attachmentcount", Width = "90",
            GroupKey = 1, GroupName = "检验执行" },
        // 2026-11-03：原「G8 辅助信息」组并入 G1（组内尾部），组号 8 不再使用
        new() { Key = "DataSource",             Label = "数据来源",   SortKey = "datasource", FilterType = "enum", Width = "80", Visible = false,
            GroupKey = 1, GroupName = "检验执行",
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
        new() { Key = "UpdatedTime",            Label = "更新时间",   SortKey = "updatedtime", Width = "120",
            GroupKey = 1, GroupName = "检验执行", Visible = false },

        // G2: 生产批次（2026-11-02 新增「制造规格」「产类」，共 8 列，全部取检验记录快照）
        // 2026-11-03 三轮：挂牌号/来料单位/炉号 默认隐藏；可见段按「工单号 → 订单号 → 工厂牌号 → 制造规格 → 产类」承接生产记录身份链
        new() { Key = "TagNo",                  Label = "挂牌号",     SortKey = "tagno", FilterType = "string", Width = "120", Visible = false,
            GroupKey = 2, GroupName = "生产批次" },
        new() { Key = "SourceUnit",             Label = "来料单位",   SortKey = "sourceunit", FilterType = "string", Width = "120", Visible = false,
            GroupKey = 2, GroupName = "生产批次" },
        new() { Key = "FurnaceNo",              Label = "炉号",       SortKey = "furnaceno", FilterType = "string", Width = "120", Visible = false,
            GroupKey = 2, GroupName = "生产批次" },
        new() { Key = "WorkOrderNo",            Label = "工单号",     SortKey = "workorderno", FilterType = "string", Width = "120",
            GroupKey = 2, GroupName = "生产批次" },
        // 订单号默认隐藏（可在列选择器中手动打开）
        new() { Key = "SalesOrderNo",           Label = "订单号",     SortKey = "salesorderno", FilterType = "string", Width = "120",
            GroupKey = 2, GroupName = "生产批次", Visible = false },
        new() { Key = "PlantGrade",             Label = "工厂牌号",   SortKey = "plantgrade", FilterType = "string", Width = "120",
            GroupKey = 2, GroupName = "生产批次" },
        // 2026-11-03：删除「成品规格」列 —— 该列非实体快照，而是 DTO 实时 JOIN 批次 Specification，
        // 在成品检验行与「制造规格」100% 重复，在过程检验行含义易误解（检验当时的规格 ≠ 批次现行规格）
        // 制造规格＝该生产模式加工后的中间规格（实体快照）
        new() { Key = "ManufacturingSpec",      Label = "制造规格",   SortKey = "manufacturingspec", FilterType = "string", Width = "120",
            GroupKey = 2, GroupName = "生产批次" },
        // 产类仅过程检验记录有值（成品检验记录存 null）→ 空值显示空白
        new() { Key = "ProductStatus",          Label = "产类",       SortKey = "productstatus", FilterType = "enum", Width = "80",
            GroupKey = 2, GroupName = "生产批次",
            EnumOptions = GetProductStatusFilterOptions() },
        // 制造物品（2026-12-06）：取生产批次实时值，仅「成检」生产模式行显示，其余显示「-」；默认隐藏
        new() { Key = "ManufacturingItem",      Label = "制造物品",   SortKey = "manufacturingitem", FilterType = "enum", Width = "100", Visible = false,
            GroupKey = 2, GroupName = "生产批次",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<OrderMatch>() },

        // G3: 检验结果（2026-11-02 删「符合工单长度」「理论合格重量」，合格支数更名「流转支数」）
        // 2026-11-13：新增「定尺」列（bool，定尺=是时定尺长度必填）
        new() { Key = "IsFixedLength",          Label = "定尺",       SortKey = "isfixedlength", FilterType = "boolean", Width = "70",
            GroupKey = 3, GroupName = "检验结果" },
        new() { Key = "FixedLength",            Label = "定尺长度",   SortKey = "fixedlength", FilterType = "string", Width = "120",
            GroupKey = 3, GroupName = "检验结果" },
        new() { Key = "Quantity",               Label = "检验支数",   SortKey = "quantity", Width = "80",
            GroupKey = 3, GroupName = "检验结果" },
        new() { Key = "Weight",                 Label = "理论检验重量",   SortKey = "weight", Width = "80",
            GroupKey = 3, GroupName = "检验结果" },
        new() { Key = "QualifiedQuantity",      Label = "流转支数",     SortKey = "qualifiedquantity", Width = "80",
            GroupKey = 3, GroupName = "检验结果" },
        new() { Key = "Remark",                 Label = "备注",       SortKey = "remark", FilterType = "string", Width = "160",
            GroupKey = 3, GroupName = "检验结果" },

        // G4: 不合格状况（2026-11-02 收敛为 让步 / 严重次品 两档 + 两条说明）
        new() { Key = "ConcessionQuantity",     Label = "让步支数",   SortKey = "concessionquantity", Width = "80",
            GroupKey = 4, GroupName = "不合格状况" },
        new() { Key = "ConcessionDescription",  Label = "让步说明",   SortKey = "concessiondescription", FilterType = "string", Width = "140",
            GroupKey = 4, GroupName = "不合格状况" },
        new() { Key = "DefectTotalQuantity",    Label = "严重次品支", SortKey = "defecttotalquantity", Width = "90",
            GroupKey = 4, GroupName = "不合格状况" },
        new() { Key = "DefectDescription",      Label = "次品情况描述", SortKey = "defectdescription", FilterType = "string", Width = "140",
            GroupKey = 4, GroupName = "不合格状况" },

        // G5: 检验参数（2026-11-03：原「G5 尺寸值」与「G6 压力值」合并为一个组）
        new() { Key = "OuterDiameterRange",     Label = "外径范围",   SortKey = "outerdiameterrange", FilterType = "string", Width = "120",
            GroupKey = 5, GroupName = "检验参数", Visible = false },
        new() { Key = "WallThicknessRange",     Label = "壁厚范围",   SortKey = "wallthicknessrange", FilterType = "string", Width = "120",
            GroupKey = 5, GroupName = "检验参数", Visible = false },
        new() { Key = "Pressure",               Label = "压力Mpa",    SortKey = "pressure", Width = "80",
            GroupKey = 5, GroupName = "检验参数", Visible = false },
        new() { Key = "HoldTime",               Label = "保压时间s",  SortKey = "holdtime", Width = "80",
            GroupKey = 5, GroupName = "检验参数", Visible = false },
    };

    // ========== 服务端数据加载 ==========

    private async Task<TableData<QualityInspectionRecordDto>> LoadDataFromServer(TableState state)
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

            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "inspectiondate";
            var filtersJson = SerializeFilters();

            DateTime? dateFrom = null;
            DateTime? dateTo = null;
            if (DateTime.TryParse(_dateFrom, out var df)) dateFrom = df;
            if (DateTime.TryParse(_dateTo, out var dt)) dateTo = dt;

            var result = await QualityInspectionRecordService.GetAllAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                inspectionDateFrom: dateFrom,
                inspectionDateTo: dateTo,
                filters: filtersJson);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<QualityInspectionRecordDto> { Items = _pageItems, TotalItems = _totalCount };
            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
                ComputePageSums();
                await LoadHealthSummaryAsync(dateFrom, dateTo, filtersJson);
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
                _pageSums.Clear();
                _healthSummary = null;
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
            _pageSums.Clear();
        }

        return new TableData<QualityInspectionRecordDto>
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
            var result = await QualityInspectionRecordService.GetFilterContextsAsync();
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

        // 「检验项目」列显示中文（过程检验行为「表检」工段，其余为 InspectionItem 枚举名）
        if (_filterContextOptions.TryGetValue("SectionName", out var itemOptions))
        {
            // 「表检」有两个存值（成品表检 VisualInspection / 过程检验 Inspection）→ 合并为单个选项，
            // 保证「表检」始终可选且不会出现两行同名选项（2026-11-01 原「中途检」并入「表检」）。
            var visualValues = new[] { nameof(SectionKeys.Inspection), SectionKeys.Inspection };
            var merged = itemOptions
                .Where(o => !visualValues.Contains(o.Value, StringComparer.OrdinalIgnoreCase))
                .ToList();
            merged.Add(new ExcelFilterOption
            {
                Value = SectionKeys.Inspection,
                Display = SectionDisplayHelper.GetSectionNameText(SectionKeys.Inspection),
                Count = itemOptions
                    .Where(o => visualValues.Contains(o.Value, StringComparer.OrdinalIgnoreCase))
                    .Sum(o => o.Count)
            });
            itemOptions.Clear();
            itemOptions.AddRange(merged);
            foreach (var opt in itemOptions)
                opt.Display = GetSectionDisplayText(opt.Value);
        }

        // 生产模式列显示中文（库内/接口存英文 Key）
        if (_filterContextOptions.TryGetValue("ProcessName", out var processOptions))
        {
            foreach (var opt in processOptions)
                opt.Display = ProcessDisplayHelper.GetProcessNameText(opt.Value);
        }

        // 枚举列：用 EnumOptions 的中文显示名替换 API 返回的原始值
        foreach (var col in _allColumns.Where(c => c.FilterType == "enum" && c.EnumOptions != null))
        {
            if (_filterContextOptions.TryGetValue(col.Key, out var options))
            {
                var enumMap = col.EnumOptions!.ToDictionary(e => e.Value, e => e.Display);
                foreach (var opt in options.Where(o => enumMap.ContainsKey(o.Value)))
                    opt.Display = enumMap[opt.Value];
            }
        }

        // 布尔列：API 下发的值是 True/False（筛选参数口径不变），显示名改为 BoolTrueLabel/BoolFalseLabel
        // （2026-11-13：此前「定尺」筛选下拉显示英文 True/False）
        foreach (var col in _allColumns.Where(c => c.FilterType == "boolean"))
        {
            if (_filterContextOptions.TryGetValue(col.Key, out var boolOptions))
            {
                foreach (var opt in boolOptions)
                {
                    if (string.Equals(opt.Value, "True", StringComparison.OrdinalIgnoreCase))
                        opt.Display = col.BoolTrueLabel;
                    else if (string.Equals(opt.Value, "False", StringComparison.OrdinalIgnoreCase))
                        opt.Display = col.BoolFalseLabel;
                }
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
        {
            // 「检验项目」的「表检」合并项 = 成品表检（VisualInspection）+ 过程检验（Inspection）两类记录
            if (string.Equals(fieldKey, "SectionName", StringComparison.OrdinalIgnoreCase)
                && selectedValues.Contains(SectionKeys.Inspection))
            {
                var merged = new HashSet<string>(selectedValues, StringComparer.OrdinalIgnoreCase)
                {
                    nameof(SectionKeys.Inspection)
                };
                _columnFilters[fieldKey] = merged;
            }
            else
            {
                _columnFilters[fieldKey] = selectedValues;
            }
        }
        else
        {
            _columnFilters.Remove(fieldKey);
        }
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

    // ========== 照片 ==========

    /// <summary>打开检验照片弹窗（查看 / 补拍 / 删除）</summary>
    private async Task OpenPhotoDialogAsync(QualityInspectionRecordDto item)
    {
        var parameters = new DialogParameters
        {
            [nameof(InspectionPhotoDialog.RecordId)] = item.Id,
            [nameof(InspectionPhotoDialog.ProductionBatchNo)] = item.ProductionBatchNo,
            [nameof(InspectionPhotoDialog.MaxCount)] = QualityPhotoLimits.PerRecord,
            // 仅行处于编辑态时可补拍/删除，非编辑态点「照片」只读查看
            [nameof(InspectionPhotoDialog.ReadOnly)] = !_editingIds.Contains(item.Id)
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseButton = true };
        var dialog = await DialogService.ShowAsync<InspectionPhotoDialog>("检验照片", parameters, options);
        await dialog.Result;
        // 数量可能变化 → 刷新列表（附件计数列）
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

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("final-inspection", ColumnPrefsVersion, _allColumns);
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

    // ========== 检验统计（近日/月度检验数据，折叠卡片，按「检验项目+生产模式」统计） ==========

    /// <summary>切换「近日检验数据」折叠卡片（首次展开时懒加载）</summary>
    private async Task ToggleRecentSummaryCard()
    {
        _showRecentSummaryCard = !_showRecentSummaryCard;
        if (_showRecentSummaryCard && _recentSummaryRows.Count == 0)
            await LoadRecentSummaryAsync();
    }

    /// <summary>切换「月度检验数据」折叠卡片（首次展开时懒加载）</summary>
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
            var result = await QualityInspectionRecordService.GetRecentSummaryAsync();
            _recentSummaryRows = result.Data ?? new();
            ResetSummaryFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"近日检验数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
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
            var result = await QualityInspectionRecordService.GetMonthlySummaryAsync();
            _monthlySummaryRows = result.Data ?? new();
            _monthlyLabels = Enumerable.Range(1, 12)
                .Select(m => new DateTime(DateTime.Today.Year, m, 1).ToString("yyyy-MM"))
                .ToList();
            ResetSummaryFilterIfNoMatch();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"月度检验数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoadingMonthlySummary = false;
            StateHasChanged();
        }
    }

    /// <summary>当前筛选下的「近日检验数据」可见行（两卡共用筛选）</summary>
    private List<QualityInspectionRecentSummaryRowDto> GetVisibleRecentRows()
        => _recentSummaryRows.Where(r => MatchSummaryFilter(r.InspectionItem, r.ProcessName)).ToList();

    /// <summary>当前筛选下的「月度检验数据」可见行（两卡共用筛选）</summary>
    private List<QualityInspectionMonthlySummaryRowDto> GetVisibleMonthlyRows()
        => _monthlySummaryRows.Where(r => MatchSummaryFilter(r.InspectionItem, r.ProcessName)).ToList();

    /// <summary>行是否命中「检验项目 + 生产模式」筛选</summary>
    private bool MatchSummaryFilter(string? inspectionItem, string? processName)
    {
        if (_selectedSummaryItemName != null
            && !string.Equals(inspectionItem ?? string.Empty, _selectedSummaryItemName, StringComparison.OrdinalIgnoreCase)) return false;
        if (_selectedSummaryProcessName != null
            && !string.Equals(processName ?? string.Empty, _selectedSummaryProcessName, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>点击检验项目：筛选该项目的全部生产模式（并清掉生产模式筛选），再点取消</summary>
    private void ToggleSummaryItemFilter(string? inspectionItem)
    {
        var target = inspectionItem ?? string.Empty;
        var same = _selectedSummaryItemName != null
            && string.Equals(_selectedSummaryItemName, target, StringComparison.OrdinalIgnoreCase);
        _selectedSummaryItemName = same ? null : target;
        _selectedSummaryProcessName = null;
    }

    /// <summary>清除检验项目与生产模式筛选（返回全部组合行）</summary>
    private void ClearSummaryItemFilter()
    {
        _selectedSummaryItemName = null;
        _selectedSummaryProcessName = null;
    }

    /// <summary>点击生产模式值：同一模式再次点击=取消筛选，否则筛选该模式（检验项目筛选保留，可继续下钻）</summary>
    private void ToggleSummaryProcessFilter(string? processName)
    {
        var target = processName ?? string.Empty;
        _selectedSummaryProcessName = _selectedSummaryProcessName != null
            && string.Equals(_selectedSummaryProcessName, target, StringComparison.OrdinalIgnoreCase)
            ? null
            : target;
    }

    /// <summary>清除生产模式筛选（保留检验项目筛选）</summary>
    private void ClearSummaryProcessFilter() => _selectedSummaryProcessName = null;

    /// <summary>数据重载后筛选值已不存在则自动清除，避免卡片恒空</summary>
    private void ResetSummaryFilterIfNoMatch()
    {
        if (_selectedSummaryItemName != null)
        {
            var anyItem = _recentSummaryRows.Any(r =>
                    string.Equals(r.InspectionItem ?? string.Empty, _selectedSummaryItemName, StringComparison.OrdinalIgnoreCase))
                || _monthlySummaryRows.Any(r =>
                    string.Equals(r.InspectionItem ?? string.Empty, _selectedSummaryItemName, StringComparison.OrdinalIgnoreCase));
            if (!anyItem) _selectedSummaryItemName = null;
        }

        if (_selectedSummaryProcessName != null)
        {
            var anyProcess = _recentSummaryRows.Any(r =>
                    string.Equals(r.ProcessName ?? string.Empty, _selectedSummaryProcessName, StringComparison.OrdinalIgnoreCase))
                || _monthlySummaryRows.Any(r =>
                    string.Equals(r.ProcessName ?? string.Empty, _selectedSummaryProcessName, StringComparison.OrdinalIgnoreCase));
            if (!anyProcess) _selectedSummaryProcessName = null;
        }
    }

    /// <summary>生产模式显示名（未登记显示「-」，走配置表映射）</summary>
    private static string FormatSummaryProcessDisplay(string? processName)
        => string.IsNullOrWhiteSpace(processName) ? "-" : ProcessDisplayHelper.GetProcessNameText(processName);

    /// <summary>检验项目单元格样式（点击筛选，含全部生产模式）</summary>
    private string GetSummaryItemCellStyle(string? inspectionItem)
    {
        var isSelected = _selectedSummaryItemName != null
            && string.Equals(_selectedSummaryItemName, inspectionItem ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:600;";
    }

    /// <summary>生产模式单元格样式（常态加粗；被筛选的模式加下划线）</summary>
    private string GetSummaryModeCellStyle(string? processName)
    {
        var isSelected = _selectedSummaryProcessName != null
            && string.Equals(_selectedSummaryProcessName, processName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return isSelected
            ? "cursor:pointer;color:#212121;font-weight:700;text-decoration:underline;"
            : "cursor:pointer;color:#212121;font-weight:700;";
    }

    /// <summary>重量(t) 格式化：kg /1000 显示 t（保留 1 位），0 值留空（防视觉污染）</summary>
    private static string FormatT(decimal kg)
        => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;

    /// <summary>打印「近日检验数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintRecentSummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#final-inspection-recent-summary-table");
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

    /// <summary>打印「月度检验数据」卡片（前端 printRawHtml 直接打印 DOM 表格）</summary>
    private async Task PrintMonthlySummaryTable()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", "#final-inspection-monthly-summary-table");
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, "月度检验数据");
            else
                Snackbar.Add("未找到可打印的月度检验数据表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        await LoadOperatorsAsync();
        await LoadEquipmentOptionsAsync();
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("final-inspection", ColumnPrefsVersion);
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
        var savedState = await PageState.LoadAsync("final-inspection");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "inspectiondate";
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
                    {
                        _columnFilters = dict.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value));
                        // 旧浏览器残留「中途检」筛选值（2026-11-01 已并入「表检」工段 Inspection）→ 归一
                        if (_columnFilters.TryGetValue("SectionName", out var sectionFilter)
                            && sectionFilter.Remove("InterProcessInspection"))
                        {
                            sectionFilter.Add(SectionKeys.Inspection);
                        }
                    }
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
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#final-inspection-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#final-inspection-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    /// <summary>
    /// 生产模式是否包含指定检验项（2026-12-15）：与扫码端「生产模式不含该检验项不能报工」同口径。
    /// </summary>
    private static bool ProcessModeContainsInspectionItem(BatchProcessModeOptionDto mode, string? sectionName)
    {
        var key = InspectionItemDefs.ToSectionKey(sectionName);
        if (string.IsNullOrEmpty(key)) return false;
        return mode.InspectionItemKeys != null
            && mode.InspectionItemKeys.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>当前检验项目可选的生产模式（2026-12-15）：只保留包含该检验项的生产模式</summary>
    private static List<BatchProcessModeOptionDto> GetAvailableProcessModes(
        List<BatchProcessModeOptionDto> modes, string? sectionName)
        => modes.Where(m => ProcessModeContainsInspectionItem(m, sectionName)).ToList();

    /// <summary>检验项中文显示（校验/空态文案用）</summary>
    private static string GetInspectionItemDisplayText(string? sectionName)
        => SectionDisplayHelper.GetSectionNameText(InspectionItemDefs.ToSectionKey(sectionName) ?? sectionName ?? string.Empty);

    private class EditCache
    {
        public string InspectionDate { get; set; } = "";
        public int? ProcessGroupId { get; set; }
        public List<BatchProcessModeOptionDto> ProcessModes { get; set; } = new();
        public ShiftType? Shift { get; set; }
        /// <summary>设备名称（2026-11-03 新增，手工录入）</summary>
        public string? EquipmentName { get; set; }
        public string? Inspector { get; set; }
        /// <summary>是否定尺（2026-11-13）：true 时定尺长度必填；false 时定尺长度禁用并清空</summary>
        public bool IsFixedLength { get; set; }
        public string? FixedLength { get; set; }
        /// <summary>所属工单号（定尺长度校验用，2026-11-06）</summary>
        public string? WorkOrderNo { get; set; }
        /// <summary>该工单的定尺长度集合（空 = 工单非定尺，2026-11-06；唯一判定依据）</summary>
        public List<decimal> WorkOrderFixedLengths { get; set; } = new();
        public int? Quantity { get; set; }
        /// <summary>检验重量（kg，允许小数；与后端请求 DTO 一致）</summary>
        public decimal? Weight { get; set; }
        public int? QualifiedQuantity { get; set; }
        public int? ConcessionQuantity { get; set; }
        public string? ConcessionDescription { get; set; }
        public int? DefectTotalQuantity { get; set; }
        public string? DefectDescription { get; set; }
        public string? Remark { get; set; }
        public string? OuterDiameterRange { get; set; }
        public string? WallThicknessRange { get; set; }
        public decimal? Pressure { get; set; }
        public int? HoldTime { get; set; }
    }

    private async Task StartEditAsync(QualityInspectionRecordDto item)
    {
        _editingIds.Add(item.Id);
        var cache = new EditCache
        {
            InspectionDate = item.InspectionDate.ToString("yyyy-MM-dd"),
            ProcessGroupId = item.ProcessGroupId,
            Shift = item.Shift,
            EquipmentName = item.EquipmentName,
            Inspector = item.Inspector,
            IsFixedLength = item.IsFixedLength,
            FixedLength = item.FixedLength,
            Quantity = item.Quantity,
            Weight = item.Weight,
            QualifiedQuantity = item.QualifiedQuantity,
            ConcessionQuantity = item.ConcessionQuantity,
            ConcessionDescription = item.ConcessionDescription,
            DefectTotalQuantity = item.DefectTotalQuantity,
            DefectDescription = item.DefectDescription,
            Remark = item.Remark,
            OuterDiameterRange = item.OuterDiameterRange,
            WallThicknessRange = item.WallThicknessRange,
            Pressure = item.Pressure,
            HoldTime = item.HoldTime
        };
        _editCache[item.Id] = cache;

        // 生产模式下拉：取该批次可选的生产模式行（2026-10-17）
        var lookup = await QualityInspectionRecordService.LookupBatchAsync(item.ProductionBatchNo);
        if (lookup.Success && lookup.Data != null)
        {
            cache.ProcessModes = lookup.Data.ProcessModes;
            // 定尺长度校验数据源（2026-11-06）：判据 = 该批次所属**工单**的定尺长度集合
            cache.WorkOrderNo = lookup.Data.WorkOrderNo;
            cache.WorkOrderFixedLengths = lookup.Data.FixedLengths ?? new();
            // 存量记录未落生产模式：成检记录回填到「成检」行
            // ⚠️ 2026-11-01：「预检」已删除，不再有「无法推断具体行」的分支
            // ⚠️ 2026-11-03：记录类型只看生产模式，表检挂在「成检」行同样属成品检验 → 不再按 SectionName 排除
            if (cache.ProcessGroupId == null
                && InspectionModeHelper.IsFinalInspectionMode(item.ProcessName))
                cache.ProcessGroupId = cache.ProcessModes
                    .FirstOrDefault(m => m.IsFinalInspectionMode
                        && ProcessModeContainsInspectionItem(m, item.SectionName))?.ProcessGroupId;
        }
        StateHasChanged();
    }

    private void CancelEdit(QualityInspectionRecordDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    private async Task SaveEdit(QualityInspectionRecordDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        if (!DateTime.TryParse(cache.InspectionDate, out var inspectionDate))
        {
            Snackbar.Add("检验日期格式无效", Severity.Error);
            return;
        }

        // 定尺长度校验（2026-12-07 改为只认工单，与新建页 / 服务端同口径）
        var fixedLengthError = CollectFixedLengthIssue(cache);
        if (fixedLengthError != null)
        {
            Snackbar.Add(fixedLengthError, Severity.Error);
            return;
        }

        // 生产模式必须包含当前检验项（2026-12-15）：与扫码端「生产模式不含该检验项不能报工」同口径
        if (cache.ProcessModes.Count > 0)
        {
            var itemText = GetInspectionItemDisplayText(item.SectionName);
            var availableModes = GetAvailableProcessModes(cache.ProcessModes, item.SectionName);
            if (availableModes.Count == 0)
            {
                Snackbar.Add($"该批次没有包含检验项「{itemText}」的生产模式，不能保存", Severity.Error);
                return;
            }
            if (cache.ProcessGroupId.HasValue
                && !availableModes.Any(m => m.ProcessGroupId == cache.ProcessGroupId.Value))
            {
                Snackbar.Add($"所选生产模式不包含检验项「{itemText}」，不能保存", Severity.Error);
                return;
            }
        }

        _isSaving = true;
        StateHasChanged();

        try
        {
            var request = new UpdateQualityInspectionRecordRequest
            {
                InspectionDate = inspectionDate,
                ProcessGroupId = cache.ProcessGroupId,
                Shift = cache.Shift,
                EquipmentName = cache.EquipmentName,
                Inspector = cache.Inspector,
                IsFixedLength = cache.IsFixedLength,
                FixedLength = cache.IsFixedLength ? cache.FixedLength : null,
                Quantity = cache.Quantity,
                Weight = cache.Weight,
                QualifiedQuantity = cache.QualifiedQuantity,
                ConcessionQuantity = cache.ConcessionQuantity,
                ConcessionDescription = cache.ConcessionDescription,
                DefectTotalQuantity = cache.DefectTotalQuantity,
                DefectDescription = cache.DefectDescription,
                Remark = cache.Remark,
                OuterDiameterRange = cache.OuterDiameterRange,
                WallThicknessRange = cache.WallThicknessRange,
                Pressure = cache.Pressure,
                HoldTime = cache.HoldTime
            };

            var result = await QualityInspectionRecordService.UpdateAsync(item.Id, request);
            if (result.Success && result.Data != null)
            {
                item.InspectionDate = result.Data.InspectionDate;
                // 成检类型为派生属性（由 ProcessName 推导），无需同步
                item.ProcessGroupId = result.Data.ProcessGroupId;
                item.ProcessName = result.Data.ProcessName;
                item.Shift = result.Data.Shift;
                item.EquipmentName = result.Data.EquipmentName;
                item.Inspector = result.Data.Inspector;
                item.IsFixedLength = result.Data.IsFixedLength;
                item.FixedLength = result.Data.FixedLength;
                item.Quantity = result.Data.Quantity;
                item.Weight = result.Data.Weight;
                item.QualifiedQuantity = result.Data.QualifiedQuantity;
                item.ConcessionQuantity = result.Data.ConcessionQuantity;
                item.ConcessionDescription = result.Data.ConcessionDescription;
                item.DefectTotalQuantity = result.Data.DefectTotalQuantity;
                item.DefectDescription = result.Data.DefectDescription;
                item.Remark = result.Data.Remark;
                item.OuterDiameterRange = result.Data.OuterDiameterRange;
                item.WallThicknessRange = result.Data.WallThicknessRange;
                item.Pressure = result.Data.Pressure;
                item.HoldTime = result.Data.HoldTime;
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

    /// <summary>
    /// 定尺长度校验（2026-12-07 改为只认工单，与新建页 / 服务端同口径）：
    /// ① 定尺 = 否 → 不参与任何校验；② 定尺 = 是 → 定尺长度必填 + 格式合法（硬错误，过程检同样生效）；
    /// ③ 过程检验到此为止（不做归属校验）；④ 成检：工单无定尺明细 → 硬错误；
    /// ⑤ 必须属于该批次工单的定尺长度。「非工单」批次无可比对源 → 不校验。
    /// 返回硬错误文案（null = 通过）。
    /// </summary>
    private static string? CollectFixedLengthIssue(EditCache cache)
    {
        if (!cache.IsFixedLength) return null;

        if (string.IsNullOrWhiteSpace(cache.FixedLength))
            return "定尺为「是」，定尺长度不能为空";

        // 格式非法一律硬错误
        var parsed = ParseFixedLengthValue(cache.FixedLength);
        if (parsed == null)
            return $"定尺长度格式不正确({cache.FixedLength})";

        var mode = cache.ProcessModes.FirstOrDefault(m => m.ProcessGroupId == cache.ProcessGroupId);
        if (mode?.IsFinalInspectionMode != true) return null;

        // 无真实工单（空 / 「非工单」）→ 无可比对源，不校验
        if (string.IsNullOrWhiteSpace(cache.WorkOrderNo)
            || string.Equals(cache.WorkOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            return null;

        if (cache.WorkOrderFixedLengths.Count == 0)
            return $"工单({cache.WorkOrderNo})无定尺长度明细，不允许提交定尺长度";

        // 必须属于该批次工单的定尺长度
        if (cache.WorkOrderFixedLengths.Contains(parsed.Value)) return null;

        return $"定尺长度({cache.FixedLength})不符合工单({cache.WorkOrderNo})的定尺长度";
    }

    /// <summary>
    /// 解析定尺长度文本，无法解析返回 null。
    /// 2026-11-06 口径：<b>不再接受 "mm" 后缀</b>（"6000mm" 视为格式非法），与服务端保持一致。
    /// </summary>
    private static decimal? ParseFixedLengthValue(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return null;
        return decimal.TryParse(fixedLength.Trim(), out var value) ? value : null;
    }

    // ========== 单元格原始值/显示值 ==========

    // ========== 实时健康校验通知条 ==========

    private async Task LoadHealthSummaryAsync(DateTime? dateFrom, DateTime? dateTo, string? filtersJson)
    {
        try
        {
            var result = await QualityInspectionRecordService.GetHealthSummaryAsync(
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                inspectionDateFrom: dateFrom,
                inspectionDateTo: dateTo,
                filters: filtersJson);
            if (result.Success && result.Data != null)
                _healthSummary = result.Data;
            else
                _healthSummary = null;
        }
        catch
        {
            _healthSummary = null;
        }
    }

    // ========== 分页汇总（B33） ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(QualityInspectionRecordDto)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .ToDictionary(p => p.Name, p => p);

        foreach (var key in _summableColumnKeys)
        {
            if (!props.TryGetValue(key, out var prop)) continue;
            var type = prop.PropertyType;
            try
            {
                if (type == typeof(decimal) || type == typeof(decimal?))
                {
                    // 页脚 = 当前页每行显示值（FormatWeight1ZeroAsEmpty：1 位小数，AwayFromZero）相加
                    _pageSums[key] = PageSumHelper.SumRounded1(_pageItems, prop);
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[key] = sum.ToString();
                }
            }
            catch { }
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        return _pageSums.GetValueOrDefault(col.Key, "");
    }

    // ========== 分组标题栏 ==========

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();
        // 选择列起始占位符（必须最前，对应 JS 遍历的第一个 <th> checkbox，gk=0）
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
        // 操作列尾随占位符（必须最后，对应 JS 遍历的最后一个 <th> 操作列，gk=0）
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
            3 => "col-g3",
            4 => "col-g4",
            5 => "col-g5",
            6 => "col-g6",
            7 => "col-g7",
            8 => "col-g8",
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
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    /// <summary>
    /// 定尺长度显示去掉 "mm" 后缀（历史/导入数据可能带单位，列表仅显示数值）
    /// </summary>
    private static string? FormatFixedLength(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return fixedLength;
        var trimmed = fixedLength.Trim();
        return trimmed.EndsWith("mm", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^2].Trim()
            : trimmed;
    }

    private class GroupHeaderInfo
    {
        public int GroupKey { get; set; }
        public string GroupName { get; set; } = "";
        public int TotalWidth { get; set; }
        public int ColumnCount { get; set; }
        public string CssClass { get; set; } = "";
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom))
            extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo))
            extras["dateTo"] = _dateTo;
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("final-inspection", state);
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/quality/inspection-records/create");

    private async Task DeleteItem(QualityInspectionRecordDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 的成品检验记录吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await QualityInspectionRecordService.DeleteAsync(item.Id);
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

    // ========== 打印 ==========

    private List<PrintColumnDef> GetPrintColumnDefs() =>
        _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的记录", Severity.Warning);
            return;
        }

        // 列过多时各列被压缩到单字符放不下的宽度 → QuestPDF 布局冲突；A4 可显示列数上限 35 列（与后端 TablePrintHelper.MaxPrintColumns 同步），超限提前拦截并页面内警示
        const int MaxPrintColumns = 35;
        if (_visibleColumns.Count > MaxPrintColumns)
        {
            Snackbar.Add($"当前可见列过多（{_visibleColumns.Count} 列，打印上限 {MaxPrintColumns} 列），请通过列显隐精简后再打印", Severity.Warning);
            return;
        }

        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.QualityInspectionRecord}/print-batch-file";
        var request = new QualityInspectionRecordPrintBatchRequest
        {
            Ids = selectedIds.ToArray(),
            Columns = GetPrintColumnDefs()
        };
        var json = JsonSerializer.Serialize(request);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
    }

    /// <summary>单据式打印单次条数上限（每条一页，含照片，避免一次生成过厚 PDF）</summary>
    private const int MaxDocPrintCount = 20;

    /// <summary>打印选中单据（A4 竖版每条一页，含检验照片）</summary>
    private async Task PrintSelectedDoc()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的记录", Severity.Warning);
            return;
        }
        if (selectedIds.Count > MaxDocPrintCount)
        {
            Snackbar.Add($"单据式打印单次最多 {MaxDocPrintCount} 条，请减少选择后重试", Severity.Warning);
            return;
        }

        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.QualityInspectionRecord}/print-selected-doc-file";
        var request = new QualityInspectionRecordPrintBatchRequest { Ids = selectedIds.ToArray() };
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, JsonSerializer.Serialize(request));
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(QualityInspectionRecordDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;

        switch (col.Key)
        {
            case "AttachmentCount":
                builder.OpenComponent<MudButton>(0);
                builder.AddAttribute(1, "Variant", Variant.Text);
                builder.AddAttribute(2, "Size", Size.Small);
                builder.AddAttribute(3, "Color", item.AttachmentCount > 0 ? Color.Primary : Color.Default);
                builder.AddAttribute(4, "StartIcon", Icons.Material.Filled.PhotoCamera);
                builder.AddAttribute(5, "OnClick", EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs?>(this, () => OpenPhotoDialogAsync(item)));
                builder.AddAttribute(6, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, $"照片({item.AttachmentCount})")));
                builder.CloseComponent();
                break;
            case "SectionName":
                builder.AddContent(0, GetSectionDisplayText(item.SectionName));
                break;
            case "InspectionDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.InspectionDate);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.InspectionDate = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.InspectionDate.ToString("yyyy-MM-dd"));
                }
                break;
            case "ProductionBatchNo":
                // 生产批号 → 弹「批次执行进度」（数据缺失时自动降级为纯文本）
                ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo);
                break;
            case "TagNo":
                builder.AddContent(0, item.TagNo);
                break;
            case "WorkOrderNo":
                // 工单号 → 弹「工单进度树」（缺订单号时自动降级为纯文本）
                ProgressLinkHelper.RenderWorkOrder(builder, item.WorkOrderNo, item.SalesOrderNo);
                break;
            case "SalesOrderNo":
                // 订单号 → 弹「订单进度树」
                ProgressLinkHelper.RenderSalesOrder(builder, item.SalesOrderNo);
                break;
            case "SourceUnit":
                builder.AddContent(0, item.SourceUnit);
                break;
            case "FurnaceNo":
                builder.AddContent(0, item.FurnaceNo);
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "ManufacturingSpec":
                // 制造规格：生产模式级中间规格（实体快照）；过程/成品检验均有值
                builder.AddContent(0, item.ManufacturingSpec ?? "");
                break;
            case "ProductStatus":
                // 产类：英文 Key → 中文（荒管/在制/成品）；过程/成品检验均有值
                builder.AddContent(0, ProductStatuses.ToChinese(item.ProductStatus) ?? "");
                break;
            case "ManufacturingItem":
                // 制造物品（2026-12-06）：仅「成检」生产模式行显示（批次实时值），非成检行显示「-」
                builder.AddContent(0, InspectionModeHelper.IsFinalInspectionMode(item.ProcessName)
                    ? DisplayHelper.GetOrderMatchText(item.ManufacturingItem)
                    : "-");
                break;
            case "IsFixedLength":
                // 定尺（2026-11-13）：是/否；改为「否」时清空定尺长度
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudSelect<bool>>(0);
                    builder.AddAttribute(1, "Value", cache.IsFixedLength);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<bool>(this, v =>
                    {
                        cache.IsFixedLength = v;
                        if (!v) cache.FixedLength = null;
                    }));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "ChildContent", (RenderFragment)(b =>
                    {
                        b.OpenComponent<MudSelectItem<bool>>(0);
                        b.AddAttribute(1, "Value", true);
                        b.AddAttribute(2, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "是")));
                        b.CloseComponent();
                        b.OpenComponent<MudSelectItem<bool>>(1);
                        b.AddAttribute(1, "Value", false);
                        b.AddAttribute(2, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, "否")));
                        b.CloseComponent();
                    }));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.IsFixedLength ? "是" : "否");
                }
                break;
            case "FixedLength":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.FixedLength);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.FixedLength = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    // 定尺 = 否 → 定尺长度禁用（2026-11-13）
                    builder.AddAttribute(4, "Disabled", !cache.IsFixedLength);
                    builder.CloseComponent();
                }
                else
                {
                    // 定尺长度显示去掉 "mm" 后缀（历史/导入数据可能带单位）
                    builder.AddContent(0, FormatFixedLength(item.FixedLength));
                }
                break;
            case "Shift":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudSelect<ShiftType?>>(0);
                    builder.AddAttribute(1, "Value", cache.Shift);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<ShiftType?>(this, v => cache.Shift = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "ChildContent", (RenderFragment)(b =>
                    {
                        foreach (var opt in DisplayHelper.GetEnumOptions<ShiftType>())
                        {
                            b.OpenComponent<MudSelectItem<ShiftType?>>(0);
                            b.AddAttribute(1, "Value", (ShiftType?)Enum.Parse<ShiftType>(opt.Value));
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
            case "EquipmentName":
                // 生产设备受控下拉：候选按本行「检验工段 + 生产模式」从设备台账过滤，无命中仍可手填
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudAutocomplete<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "CoerceValue", true);
                    builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                    builder.AddAttribute(6, "MaxItems", int.MaxValue);
                    builder.AddAttribute(7, "Class", "compact-input");
                    builder.AddAttribute(8, "SearchFunc", (Func<string?, Task<IEnumerable<string>>>)(kw => SearchEquipmentAsync(item, cache, kw)));
                    builder.AddAttribute(9, "Value", cache.EquipmentName);
                    builder.AddAttribute(10, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.EquipmentName = v));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.EquipmentName);
                }
                break;
            case "Inspector":
                if (isEditing && cache != null)
                {
                    // 操作员多选：MudSelect<EmployeeDto> MultiSelection（checkbox 一次勾选多人）。
                    // ⚠️ MudBlazor 6.19.1 MudAutocomplete 不支持 MultiSelection（误传会 unboxing 崩溃），
                    // 故用 MudSelect 原生多选 + PopoverClass 宽下拉；显示只显姓名，存储仍「姓名(工号)」。
                    builder.OpenComponent<MudSelect<EmployeeDto>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "MultiSelection", true);
                    builder.AddAttribute(5, "SelectedValues", ParseOperators(cache.Inspector));
                    builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<EmployeeDto>>(this, list => cache.Inspector = FormatOperators(list)));
                    builder.AddAttribute(7, "ToStringFunc", (Func<EmployeeDto, string>)(e => e?.Name ?? ""));
                    builder.AddAttribute(8, "PopoverClass", "operator-select-popover");
                    builder.AddAttribute(9, "Class", "compact-input operator-input");
                    builder.AddAttribute(10, "Placeholder", "选择检验员");
                    builder.AddAttribute(11, "MultiSelectionDelimiter", "、");
                    builder.AddAttribute(12, "ChildContent", (RenderFragment)(b =>
                    {
                        foreach (var opt in GetRowOperatorOptions(item.SectionName.ToString()))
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
                    builder.AddContent(0, OperatorNameHelper.ToNamesOnly(item.Inspector));
                }
                break;
            case "ProcessName":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudSelect<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.ProcessGroupId);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.ProcessGroupId = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "ToStringFunc", (Func<int?, string>)(v =>
                    {
                        var mode = cache.ProcessModes.FirstOrDefault(m => m.ProcessGroupId == v);
                        return mode == null ? "" : ProcessDisplayHelper.GetProcessNameText(mode.ProcessName);
                    }));
                    builder.AddAttribute(5, "ChildContent", (RenderFragment)(b =>
                    {
                        // 2026-12-15：只列包含当前检验项的生产模式；无匹配给明确空态提示
                        var availableModes = GetAvailableProcessModes(cache.ProcessModes, item.SectionName);
                        if (availableModes.Count == 0)
                        {
                            var noMatchText = $"（无包含「{GetInspectionItemDisplayText(item.SectionName)}」的生产模式）";
                            b.OpenComponent<MudSelectItem<int?>>(0);
                            b.AddAttribute(1, "Value", (int?)null);
                            b.AddAttribute(2, "Text", noMatchText);
                            b.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, noMatchText)));
                            b.CloseComponent();
                            return;
                        }
                        foreach (var mode in availableModes)
                        {
                            b.OpenComponent<MudSelectItem<int?>>(0);
                            b.AddAttribute(1, "Value", (int?)mode.ProcessGroupId);
                            b.AddAttribute(2, "Text", ProcessDisplayHelper.GetProcessNameText(mode.ProcessName));
                            b.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, ProcessDisplayHelper.GetProcessNameText(mode.ProcessName))));
                            b.CloseComponent();
                        }
                    }));
                    builder.CloseComponent();
                }
                else
                {
                    // 存量记录未落生产模式：回退显示成检类型（⚠️ 2026-11-01「预检」已删除）
                    builder.AddContent(0, string.IsNullOrWhiteSpace(item.ProcessName)
                        ? (string.Equals(item.SectionName, SectionKeys.Inspection, StringComparison.OrdinalIgnoreCase)
                            ? "-"
                            : DisplayHelper.GetInspectionTypeText(item.ProcessName))
                        : ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                }
                break;
            case "Quantity":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.Quantity);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.Quantity = v));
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
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v => cache.Weight = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatWeight1ZeroAsEmpty(item.Weight));
                }
                break;
            case "QualifiedQuantity":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.QualifiedQuantity);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.QualifiedQuantity = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableIntZeroAsEmpty(item.QualifiedQuantity));
                }
                break;
            case "ConcessionQuantity":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.ConcessionQuantity);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.ConcessionQuantity = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableIntZeroAsEmpty(item.ConcessionQuantity));
                }
                break;
            case "ConcessionDescription":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.ConcessionDescription);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.ConcessionDescription = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.ConcessionDescription);
                }
                break;
            case "DefectTotalQuantity":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.DefectTotalQuantity);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.DefectTotalQuantity = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableIntZeroAsEmpty(item.DefectTotalQuantity));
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
            case "DefectDescription":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.DefectDescription);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.DefectDescription = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.DefectDescription);
                }
                break;
            case "OuterDiameterRange":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.OuterDiameterRange);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.OuterDiameterRange = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.OuterDiameterRange);
                }
                break;
            case "WallThicknessRange":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.WallThicknessRange);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.WallThicknessRange = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, item.WallThicknessRange);
                }
                break;
            case "Pressure":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<decimal?>>(0);
                    builder.AddAttribute(1, "Value", cache.Pressure);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v => cache.Pressure = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableDecimal(item.Pressure));
                }
                break;
            case "HoldTime":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudNumericField<int?>>(0);
                    builder.AddAttribute(1, "Value", cache.HoldTime);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.HoldTime = v));
                    builder.AddAttribute(3, "Class", "compact-input");
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, DisplayHelper.FormatNullableInt(item.HoldTime));
                }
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

}
