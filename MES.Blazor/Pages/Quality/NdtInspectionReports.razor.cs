using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Blazor.Helpers;
using MES.Blazor.Shared;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Constants;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Quality;

public partial class NdtInspectionReports
{
    private MudTable<NdtInspectionReportDto>? table;
    private List<NdtInspectionReportDto> _pageItems = new();
    private int _totalCount;
    private int _currentPage = 1, _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty, _dateFrom = string.Empty, _dateTo = string.Empty;
    private string sortColumn = "inspectiondate";
    private bool sortDescending = true;

    // ========== 打印选中 ==========
    private HashSet<int> selectedIds = new();
    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedIds.Contains(i.Id));
        set
        {
            if (value) { foreach (var item in _pageItems) selectedIds.Add(item.Id); }
            else { selectedIds.Clear(); }
            StateHasChanged();
        }
    }

    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // 列偏好版本号：v3（2026-12-16 字段分组：基础信息/批次及检验结果/参数信息，新增标准牌号/产品标准，key=col_prefs_ndt-inspection-report_v3）
    // v4（2026-12-20）：标准牌号移至工厂牌号之前
    private const string ColumnPrefsVersion = "v4";

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== 组1：基础信息 =====
        new() { Key = "InspectionDate",        Label = "检验日期",         SortKey = "inspectiondate", FilterType = "date", Width = "120", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "InspectionType",        Label = "检验项目",         SortKey = "inspectiontype", FilterType = "enum", Width = "60", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Inspector",             Label = "检验员",           SortKey = "inspector", FilterType = "string", Width = "100", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "QualificationLevel",    Label = "资格等级",         SortKey = "qualificationlevel", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "ProductStandard",       Label = "产品标准",         SortKey = "productstandard", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "InspectionStandard",    Label = "检验标准",         SortKey = "inspectionstandard", FilterType = "string", Width = "80", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "InspectionGrade",       Label = "检验等级",         SortKey = "inspectiongrade", FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础信息" },
        // ===== 组2：批次及检验结果 =====
        new() { Key = "ProductionBatchNo",     Label = "生产批号",         SortKey = "productionbatchno", FilterType = "string", Width = "70", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "WorkOrderNo",           Label = "关联工单号",       SortKey = "workorderno", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "FurnaceNo",             Label = "炉号",             SortKey = "furnaceno", FilterType = "string", Width = "90", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "StandardGrade",         Label = "标准牌号",         SortKey = "standardgrade", FilterType = "string", Width = "80", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "PlantGrade",            Label = "工厂牌号",         SortKey = "plantgrade", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "ProductStatus",         Label = "产类",             SortKey = "productstatus", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "ManufacturingSpec",     Label = "制造规格",         SortKey = "manufacturingspec", FilterType = "string", Width = "80", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "IsFixedLength",         Label = "定尺",             SortKey = "isfixedlength", FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "FixedLength",           Label = "定尺长度",         SortKey = "fixedlength", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "Quantity",              Label = "检验支数",         SortKey = "quantity", FilterType = "number", Width = "60", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "QualifiedQuantity",     Label = "合格支数",         SortKey = "qualifiedquantity", FilterType = "number", Width = "60", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "DefectTotalQuantity",   Label = "次品支数",         SortKey = "defecttotalquantity", FilterType = "number", Width = "80", GroupKey = 2, GroupName = "批次及检验结果" },
        new() { Key = "DefectDescription",     Label = "次品情况描述",     SortKey = "defectdescription", FilterType = "string", Width = "100", GroupKey = 2, GroupName = "批次及检验结果" },
        // ===== 组3：参数信息 =====
        new() { Key = "InstrumentModel",       Label = "检验仪器型号",     SortKey = "instrumentmodel", FilterType = "string", Width = "80", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "NdtMethod",             Label = "检验方式",         SortKey = "ndtmethod", FilterType = "string", Width = "160", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "StandardSampleSize",    Label = "标样尺寸",         SortKey = "standardsamplesize", FilterType = "string", Width = "120", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "StandardSampleDefect",  Label = "标样人工缺陷",     SortKey = "standardsampledefect", FilterType = "string", Width = "160", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "ProbeType",             Label = "探头类型",         SortKey = "probetype", FilterType = "string", Width = "100", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "Couplant",              Label = "耦合剂",           SortKey = "couplant", FilterType = "string", Width = "60", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "CalibrationFrequency",  Label = "检测设备校准频率", SortKey = "calibrationfrequency", FilterType = "string", Width = "90", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "DetectionFrequency",    Label = "检测频率",         SortKey = "detectionfrequency", FilterType = "string", Width = "60", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "DetectionSensitivity",  Label = "检测灵敏度",       SortKey = "detectionsensitivity", FilterType = "string", Width = "80", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "DetectionPhase",        Label = "检测相位",         SortKey = "detectionphase", FilterType = "string", Width = "60", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "DetectionSpeed",        Label = "检测速度",         SortKey = "detectionspeed", FilterType = "string", Width = "60", Visible = false, GroupKey = 3, GroupName = "参数信息" },
        new() { Key = "UpdatedTime",           Label = "更新日期",         SortKey = "updatedtime", Width = "120", Visible = false },
    };

    // ========== 分组表头 ==========

    private const int CheckboxColumnWidth = 40;
    private const int ActionColumnWidth = 90;

    private class GroupHeaderInfo
    {
        public int GroupKey { get; init; }
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public string CssClass { get; init; } = "";
    }

    /// <summary>按列定义的 GroupKey 连续段聚合出分组表头（首项 40px 占位对齐勾选列）</summary>
    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>
        {
            new() { GroupKey = 0, GroupName = "", TotalWidth = CheckboxColumnWidth, CssClass = "" }
        };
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
                    CssClass = GetHeaderGroupCss(groupKey, true)
                });
                totalWidth = 0;
                count = 0;
            }
            groupKey = gk;
            groupName = col.GroupName ?? "";
            totalWidth += col.GetEffectiveWidthPx(90);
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
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }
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

    /// <summary>检验类型（存枚举名）→ 中文显示</summary>
    private static string GetInspectionTypeText(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "-" : DisplayHelper.GetInspectionItemText(value);
    }

    private async Task<TableData<NdtInspectionReportDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            if (_isFirstLoad) { state.Page = _restoredPageIndex; _isFirstLoad = false; }
            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "inspectiondate";
            DateTime? df = DateTime.TryParse(_dateFrom, out var d) ? d : null;
            DateTime? dt = DateTime.TryParse(_dateTo, out var dd) ? dd : null;
            var result = await NdtReportService.GetAllAsync(
                pageIndex: state.Page + 1, pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy, isDescending: sortDescending,
                inspectionDateFrom: df, inspectionDateTo: dt,
                filters: SerializeFilters());
            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<NdtInspectionReportDto> { Items = _pageItems, TotalItems = _totalCount };
            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items; _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
            }
            else { _pageItems = new(); _totalCount = 0; }
        }
        catch { _pageItems = new(); _totalCount = 0; }
        return new TableData<NdtInspectionReportDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = _columnFilters.Where(kv => kv.Value.Count > 0)
            .Select(kv => new FilterDescriptor { Field = kv.Key, Operator = "in", Values = kv.Value.ToList() }).ToList();
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await NdtReportService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                _filterContextOptions.Clear();
                foreach (var kvp in result.Data)
                    _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption { Value = v, Display = v, Count = 0 }).ToList();
            }
            // 枚举列（检验项目/产类/定尺）固定选项，不走上下文
            _filterContextOptions["InspectionType"] = AllowedInspectionTypes
                .Select(t => new ExcelFilterOption { Value = t, Display = GetInspectionTypeText(t), Count = 0 }).ToList();
            _filterContextOptions["ProductStatus"] = ProductStatuses.All
                .Select(k => new ExcelFilterOption { Value = k, Display = ProductStatuses.ToChinese(k) ?? k, Count = 0 }).ToList();
            _filterContextOptions["IsFixedLength"] = new List<ExcelFilterOption>
            {
                new() { Value = "True", Display = "是", Count = 0 },
                new() { Value = "False", Display = "否", Count = 0 },
            };
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0) _columnFilters[fieldKey] = selectedValues;
        else _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    { _searchKeyword = value ?? string.Empty; _resetToFirstPage = true; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateFromChanged(string value)
    { _dateFrom = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateToChanged(string value)
    { _dateTo = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task ToggleSort(string sortKey)
    {
        if (sortColumn == sortKey) sortDescending = !sortDescending;
        else { sortColumn = sortKey; sortDescending = false; }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync("ndt-inspection-report", ColumnPrefsVersion, _allColumns);
    private async Task ResetColumnDisplay()
    { var defaults = GetAllColumnDefs(); ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns); _allColumns = defaults; await SaveColumnPrefs(); }
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("ndt-inspection-report", ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null) { m.Visible = s.Visible; m.UserWidth = s.UserWidth; } }
            var re = new List<ColumnDef>();
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null && !re.Contains(m)) re.Add(m); }
            foreach (var c in _allColumns) { if (!re.Contains(c)) re.Add(c); }
            _allColumns = re;
        }
        var ss = await PageState.LoadAsync("ndt-inspection-report");
        if (ss != null)
        {
            sortColumn = ss.SortBy ?? "inspectiondate"; sortDescending = ss.IsDescending;
            _searchKeyword = ss.Keyword ?? string.Empty; _restoredPageIndex = Math.Max(0, ss.PageIndex - 1);
            if (ss.Extras?.ContainsKey("dateFrom") == true) _dateFrom = ss.Extras["dateFrom"];
            if (ss.Extras?.ContainsKey("dateTo") == true) _dateTo = ss.Extras["dateTo"];
            if (ss.Extras?.ContainsKey("columnFilters") == true)
                try { _columnFilters = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ss.Extras["columnFilters"])?.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)) ?? new(); } catch { }
        }
        if (ss != null && table != null) await table.ReloadServerData();
        await LoadFilterContextsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏：每次渲染后同步列宽与横向滚动
        await JS.InvokeVoidAsync("initGroupHeaders", "#ndt-inspection-report-list-table");
    }

    // ========== 内联编辑 ==========
    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    /// <summary>无损检验仅允许涡流/超声波（与后端 NormalizeInspectionType 一致）</summary>
    private static readonly string[] AllowedInspectionTypes =
        { nameof(SectionKeys.EddyCurrent), nameof(SectionKeys.Ultrasonic) };

    private class EditCache
    {
        public string InspectionDate { get; set; } = "";
        public string? Inspector { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? InspectionType { get; set; }
        public string? FurnaceNo { get; set; }
        public string? WorkOrderNo { get; set; }
        public string? PlantGrade { get; set; }
        public string? StandardGrade { get; set; }
        public string? ProductStandard { get; set; }
        public string? ManufacturingSpec { get; set; }
        public string? ProductStatus { get; set; }
        public bool IsFixedLength { get; set; }
        public string? FixedLength { get; set; }
        public int? Quantity { get; set; }
        public int? QualifiedQuantity { get; set; }
        public int? DefectTotalQuantity { get; set; }
        public string? DefectDescription { get; set; }
        public string? QualificationLevel { get; set; }
        public string? InspectionStandard { get; set; }
        public string? InspectionGrade { get; set; }
        public string? InstrumentModel { get; set; }
        public string? NdtMethod { get; set; }
        public string? StandardSampleSize { get; set; }
        public string? StandardSampleDefect { get; set; }
        public string? ProbeType { get; set; }
        public string? Couplant { get; set; }
        public string? CalibrationFrequency { get; set; }
        public string? DetectionFrequency { get; set; }
        public string? DetectionSensitivity { get; set; }
        public string? DetectionPhase { get; set; }
        public string? DetectionSpeed { get; set; }
    }

    private void StartEdit(NdtInspectionReportDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            InspectionDate = item.InspectionDate.ToString("yyyy-MM-dd"),
            Inspector = item.Inspector,
            ProductionBatchNo = item.ProductionBatchNo,
            InspectionType = item.InspectionType,
            FurnaceNo = item.FurnaceNo,
            WorkOrderNo = item.WorkOrderNo,
            PlantGrade = item.PlantGrade,
            StandardGrade = item.StandardGrade,
            ProductStandard = item.ProductStandard,
            ManufacturingSpec = item.ManufacturingSpec,
            ProductStatus = item.ProductStatus,
            IsFixedLength = item.IsFixedLength,
            FixedLength = item.FixedLength,
            Quantity = item.Quantity,
            QualifiedQuantity = item.QualifiedQuantity,
            DefectTotalQuantity = item.DefectTotalQuantity,
            DefectDescription = item.DefectDescription,
            QualificationLevel = item.QualificationLevel,
            InspectionStandard = item.InspectionStandard,
            InspectionGrade = item.InspectionGrade,
            InstrumentModel = item.InstrumentModel,
            NdtMethod = item.NdtMethod,
            StandardSampleSize = item.StandardSampleSize,
            StandardSampleDefect = item.StandardSampleDefect,
            ProbeType = item.ProbeType,
            Couplant = item.Couplant,
            CalibrationFrequency = item.CalibrationFrequency,
            DetectionFrequency = item.DetectionFrequency,
            DetectionSensitivity = item.DetectionSensitivity,
            DetectionPhase = item.DetectionPhase,
            DetectionSpeed = item.DetectionSpeed
        };
    }

    private void CancelEdit(NdtInspectionReportDto item)
    { _editingIds.Remove(item.Id); _editCache.Remove(item.Id); }

    private async Task SaveEdit(NdtInspectionReportDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;
        if (!DateTime.TryParse(cache.InspectionDate, out var date)) { Snackbar.Add("检验日期格式无效", Severity.Error); return; }
        if (string.IsNullOrWhiteSpace(cache.InspectionType)) { Snackbar.Add("检验项目不能为空", Severity.Error); return; }
        if (cache.IsFixedLength && string.IsNullOrWhiteSpace(cache.FixedLength)) { Snackbar.Add("定尺时定尺长度不能为空", Severity.Error); return; }

        _isSaving = true; StateHasChanged();
        try
        {
            var result = await NdtReportService.UpdateAsync(item.Id, new UpdateNdtInspectionReportRequest
            {
                InspectionDate = date,
                ProductionBatchNo = cache.ProductionBatchNo,
                Inspector = cache.Inspector,
                InspectionType = cache.InspectionType,
                FurnaceNo = cache.FurnaceNo,
                WorkOrderNo = cache.WorkOrderNo,
                PlantGrade = cache.PlantGrade,
                StandardGrade = cache.StandardGrade,
                ProductStandard = cache.ProductStandard,
                ManufacturingSpec = cache.ManufacturingSpec,
                ProductStatus = cache.ProductStatus,
                IsFixedLength = cache.IsFixedLength,
                FixedLength = cache.IsFixedLength ? cache.FixedLength : null,
                Quantity = cache.Quantity,
                QualifiedQuantity = cache.QualifiedQuantity,
                DefectTotalQuantity = cache.DefectTotalQuantity,
                DefectDescription = cache.DefectDescription,
                QualificationLevel = cache.QualificationLevel,
                InspectionStandard = cache.InspectionStandard,
                InspectionGrade = cache.InspectionGrade,
                InstrumentModel = cache.InstrumentModel,
                NdtMethod = cache.NdtMethod,
                StandardSampleSize = cache.StandardSampleSize,
                StandardSampleDefect = cache.StandardSampleDefect,
                ProbeType = cache.ProbeType,
                Couplant = cache.Couplant,
                CalibrationFrequency = cache.CalibrationFrequency,
                DetectionFrequency = cache.DetectionFrequency,
                DetectionSensitivity = cache.DetectionSensitivity,
                DetectionPhase = cache.DetectionPhase,
                DetectionSpeed = cache.DetectionSpeed
            });
            if (result.Success && result.Data != null)
            {
                _editingIds.Remove(item.Id); _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
                Snackbar.Add("更新成功", Severity.Success);
            }
            else Snackbar.Add(result.Message ?? "更新失败", Severity.Error);
        }
        catch (Exception ex) { Snackbar.Add($"更新失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        finally { _isSaving = false; StateHasChanged(); }
    }

    // ========== 单元格渲染 ==========
    private RenderFragment RenderCell(NdtInspectionReportDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;
        switch (col.Key)
        {
            case "InspectionDate":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Value", cache.InspectionDate);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.InspectionDate = v));
                    builder.AddAttribute(3, "Class", "compact-input"); builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.InspectionDate.ToString("yyyy-MM-dd"));
                break;
            case "Inspector":
                if (isEditing && cache != null)
                    RenderStr(builder, true, cache?.Inspector, v => { if (cache != null) cache.Inspector = v; }, item.Inspector);
                else builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.Inspector));
                break;
            case "InspectionType":
                if (isEditing && cache != null) RenderEnumSelect(builder, AllowedInspectionTypes, cache.InspectionType, v => { if (cache != null) cache.InspectionType = v; }, GetInspectionTypeText);
                else builder.AddContent(0, GetInspectionTypeText(item.InspectionType));
                break;
            case "ProductionBatchNo": RenderStr(builder, isEditing, cache?.ProductionBatchNo, v => { if (cache != null) cache.ProductionBatchNo = v; }, item.ProductionBatchNo); break;
            case "FurnaceNo": RenderStr(builder, isEditing, cache?.FurnaceNo, v => { if (cache != null) cache.FurnaceNo = v; }, item.FurnaceNo); break;
            case "WorkOrderNo": RenderStr(builder, isEditing, cache?.WorkOrderNo, v => { if (cache != null) cache.WorkOrderNo = v; }, item.WorkOrderNo); break;
            case "PlantGrade": RenderStr(builder, isEditing, cache?.PlantGrade, v => { if (cache != null) cache.PlantGrade = v; }, item.PlantGrade); break;
            case "StandardGrade": RenderStr(builder, isEditing, cache?.StandardGrade, v => { if (cache != null) cache.StandardGrade = v; }, item.StandardGrade); break;
            case "ProductStandard": RenderStr(builder, isEditing, cache?.ProductStandard, v => { if (cache != null) cache.ProductStandard = v; }, item.ProductStandard); break;
            case "ManufacturingSpec": RenderStr(builder, isEditing, cache?.ManufacturingSpec, v => { if (cache != null) cache.ManufacturingSpec = v; }, item.ManufacturingSpec); break;
            case "ProductStatus":
                if (isEditing && cache != null)
                {
                    RenderEnumSelect(builder, ProductStatusOptions, cache.ProductStatus ?? "",
                        v => { if (cache != null) cache.ProductStatus = string.IsNullOrEmpty(v) ? null : v; },
                        v => string.IsNullOrEmpty(v) ? "（无）" : (ProductStatuses.ToChinese(v) ?? v));
                }
                else builder.AddContent(0, ProductStatuses.ToChinese(item.ProductStatus) ?? "");
                break;
            case "IsFixedLength":
                if (isEditing && cache != null)
                {
                    builder.OpenComponent<MudSelect<bool>>(0);
                    builder.AddAttribute(1, "Value", cache.IsFixedLength);
                    builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<bool>(this, v =>
                    {
                        if (cache != null) { cache.IsFixedLength = v; if (!v) cache.FixedLength = null; }
                    }));
                    builder.AddAttribute(3, "Dense", true);
                    builder.AddAttribute(4, "Class", "compact-input");
                    builder.AddAttribute(5, "ChildContent", (RenderFragment)(cb =>
                    {
                        foreach (var opt in new[] { true, false })
                        {
                            cb.OpenComponent<MudSelectItem<bool>>(0);
                            cb.AddAttribute(1, "Value", opt);
                            cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt ? "是" : "否")));
                            cb.CloseComponent();
                        }
                    }));
                    builder.CloseComponent();
                }
                else builder.AddContent(0, item.IsFixedLength ? "是" : "否");
                break;
            case "FixedLength": RenderStr(builder, isEditing, cache?.FixedLength, v => { if (cache != null) cache.FixedLength = v; }, item.FixedLength, disabled: isEditing && cache != null && !cache.IsFixedLength); break;
            case "Quantity": RenderIntField(builder, isEditing, cache?.Quantity, v => { if (cache != null) cache.Quantity = v; }, item.Quantity); break;
            case "QualifiedQuantity": RenderIntField(builder, isEditing, cache?.QualifiedQuantity, v => { if (cache != null) cache.QualifiedQuantity = v; }, item.QualifiedQuantity); break;
            case "DefectTotalQuantity": RenderIntField(builder, isEditing, cache?.DefectTotalQuantity, v => { if (cache != null) cache.DefectTotalQuantity = v; }, item.DefectTotalQuantity); break;
            case "DefectDescription":
                if (isEditing && cache != null)
                    RenderStr(builder, true, cache.DefectDescription, v => { if (cache != null) cache.DefectDescription = v; }, item.DefectDescription);
                else
                    CellClampHelper.AddClampedText(builder, item.DefectDescription);
                break;
            case "QualificationLevel": RenderStr(builder, isEditing, cache?.QualificationLevel, v => { if (cache != null) cache.QualificationLevel = v; }, item.QualificationLevel); break;
            case "InspectionStandard": RenderStr(builder, isEditing, cache?.InspectionStandard, v => { if (cache != null) cache.InspectionStandard = v; }, item.InspectionStandard); break;
            case "InspectionGrade": RenderStr(builder, isEditing, cache?.InspectionGrade, v => { if (cache != null) cache.InspectionGrade = v; }, item.InspectionGrade); break;
            case "InstrumentModel": RenderStr(builder, isEditing, cache?.InstrumentModel, v => { if (cache != null) cache.InstrumentModel = v; }, item.InstrumentModel); break;
            case "NdtMethod": RenderStr(builder, isEditing, cache?.NdtMethod, v => { if (cache != null) cache.NdtMethod = v; }, item.NdtMethod); break;
            case "StandardSampleSize": RenderStr(builder, isEditing, cache?.StandardSampleSize, v => { if (cache != null) cache.StandardSampleSize = v; }, item.StandardSampleSize); break;
            case "StandardSampleDefect": RenderStr(builder, isEditing, cache?.StandardSampleDefect, v => { if (cache != null) cache.StandardSampleDefect = v; }, item.StandardSampleDefect); break;
            case "ProbeType": RenderStr(builder, isEditing, cache?.ProbeType, v => { if (cache != null) cache.ProbeType = v; }, item.ProbeType); break;
            case "Couplant": RenderStr(builder, isEditing, cache?.Couplant, v => { if (cache != null) cache.Couplant = v; }, item.Couplant); break;
            case "CalibrationFrequency": RenderStr(builder, isEditing, cache?.CalibrationFrequency, v => { if (cache != null) cache.CalibrationFrequency = v; }, item.CalibrationFrequency); break;
            case "DetectionFrequency": RenderStr(builder, isEditing, cache?.DetectionFrequency, v => { if (cache != null) cache.DetectionFrequency = v; }, item.DetectionFrequency); break;
            case "DetectionSensitivity": RenderStr(builder, isEditing, cache?.DetectionSensitivity, v => { if (cache != null) cache.DetectionSensitivity = v; }, item.DetectionSensitivity); break;
            case "DetectionPhase": RenderStr(builder, isEditing, cache?.DetectionPhase, v => { if (cache != null) cache.DetectionPhase = v; }, item.DetectionPhase); break;
            case "DetectionSpeed": RenderStr(builder, isEditing, cache?.DetectionSpeed, v => { if (cache != null) cache.DetectionSpeed = v; }, item.DetectionSpeed); break;
            case "UpdatedTime": builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")); break;
            default: builder.AddContent(0, ""); break;
        }
    };

    private void RenderStr(RenderTreeBuilder builder, bool isEditing, string? cacheVal, Action<string?> setter, string? display, bool disabled = false)
    {
        if (isEditing)
        {
            builder.OpenComponent<MudTextField<string>>(0);
            builder.AddAttribute(1, "Value", cacheVal);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, setter));
            builder.AddAttribute(3, "Class", "compact-input");
            if (disabled) builder.AddAttribute(4, "Disabled", true);
            builder.CloseComponent();
        }
        else builder.AddContent(0, display);
    }

    private void RenderIntField(RenderTreeBuilder builder, bool isEditing, int? cacheVal, Action<int?> setter, int? display)
    {
        if (isEditing)
        {
            builder.OpenComponent<MudNumericField<int?>>(0);
            builder.AddAttribute(1, "Value", cacheVal);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<int?>(this, setter));
            builder.AddAttribute(3, "HideSpinButtons", true);
            builder.AddAttribute(4, "Dense", true);
            builder.AddAttribute(5, "Class", "compact-input");
            builder.CloseComponent();
        }
        else builder.AddContent(0, display?.ToString() ?? "");
    }

    /// <summary>产类下拉可选项（"" 表示清空）</summary>
    private static readonly string[] ProductStatusOptions = new[] { "" }.Concat(ProductStatuses.All).ToArray();

    /// <summary>字符串型枚举列下拉（存枚举名，显示中文）</summary>
    private void RenderEnumSelect(RenderTreeBuilder builder, string[] options, string? cacheVal, Action<string?> setter, Func<string?, string> display)
    {
        builder.OpenComponent<MudSelect<string>>(0);
        builder.AddAttribute(1, "Value", cacheVal);
        builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, setter));
        builder.AddAttribute(3, "Dense", true);
        builder.AddAttribute(4, "Class", "compact-input");
        builder.AddAttribute(5, "ChildContent", (RenderFragment)(cb =>
        {
            foreach (var opt in options)
            {
                cb.OpenComponent<MudSelectItem<string>>(0);
                cb.AddAttribute(1, "Value", opt);
                cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, display(opt))));
                cb.CloseComponent();
            }
        }));
        builder.CloseComponent();
    }

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        await PageState.SaveAsync("ndt-inspection-report", new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        });
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/quality/ndt-reports/create");

    private async Task DeleteItem(NdtInspectionReportDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 的无损检验报告吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dr = await dialog.Result;
        if (!dr.Canceled)
        {
            try
            {
                var result = await NdtReportService.DeleteAsync(item.Id);
                if (result.Success) { Snackbar.Add("删除成功", Severity.Success); if (table != null) await table.ReloadServerData(); await LoadFilterContextsAsync(); }
                else Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
            }
            catch (Exception ex) { Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        }
    }

    // ========== 打印 ==========

    private List<PrintColumnDef> GetPrintColumnDefs() =>
        _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();

    private async Task PrintSelected()
    {
        if (!selectedIds.Any()) return;
        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.NdtInspectionReport}/print-batch-file";
        var request = new NdtInspectionReportPrintBatchRequest { Ids = selectedIds.ToArray(), Columns = GetPrintColumnDefs() };
        var json = JsonSerializer.Serialize(request);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
    }

    /// <summary>打印选中报告（单据式 PDF，仿不合格报告「打印选中报告」）</summary>
    private async Task PrintSelectedReport()
    {
        if (!selectedIds.Any()) { Snackbar.Add("请先选择要打印的记录", Severity.Warning); return; }
        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.NdtInspectionReport}/print-selected-file";
        var request = new NdtInspectionReportPrintSelectedRequest { Ids = selectedIds.ToArray() };
        var json = JsonSerializer.Serialize(request);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json, true);
    }
}
