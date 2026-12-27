using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Models;

namespace MES.Blazor.Pages.Materials;

public partial class SubcontractFinishedOrderCreate
{
    [Parameter] public int? Id { get; set; }

    [Inject] private WarehouseService WarehouseService { get; set; } = null!;
    [Inject] private InventoryService InventoryService { get; set; } = null!;
    [Inject] private WorkOrderService WorkOrderService { get; set; } = null!;
    [Inject] private IDialogService DialogService { get; set; } = null!;

    /// <summary>关联工单号归一：全角→半角（输入法常把 <c>:</c> 打成 <c>：</c>）；空白归一为 null。</summary>
    private static string? NormalizeWorkOrderNo(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : TextWidthHelper.ToHalfWidth(value)!.Trim();

    private bool IsEditMode => Id.HasValue && Id.Value > 0;
    private bool _isSubmitting;
    private SubcontractFinishedOrderDto? _loaded;

    private List<FinishedOrderRow> _rows = new();
    private List<SupplierProfileDto> _allSuppliers = new();

    /// <summary>仓库 Code → Id（自动填充按形态定位库房用）</summary>
    private Dictionary<string, int> _warehouseIdByCode = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>交态/制态附录字典下拉选项（DictKey=DeliveryStateAppendixKey，配置表动态）</summary>
    private List<DictValueInfoDto> _appendixOptions = new();

    /// <summary>自然完成的单据不允许修改；强制完成的允许改回（取消强制完成）。</summary>
    private bool CanEdit => _loaded == null
                            || _loaded.Status != SubcontractOrderStatus.Completed
                            || _loaded.IsForceCompleted;

    // 分组表头宽度（与下方 MudTh 的 width 逐列同值，改列宽须同步；渲染后由 initGroupHeaders 实测覆盖）
    private const int RowNoWidth = 50;
    private const int Group1Width = 840;   // ① 基本信息 110+140+150+120+80+110+130
    private const int Group2Width = 950;   // ② 发出物料 90+100+120+90+100+80+100+80+90+100
    private const int Group3Width = 550;   // ③ 回收目标 120+90+100+110+130
    private const int ForceCompleteWidth = 80; // 强制完成（仅编辑模式）
    private const int ActionWidth = 60;

    private const string ColumnPrefsKey = "subcontract_finished_order_create";
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private List<ColumnDef> GetAllColumnDefs() => new()
    {
        new ColumnDef { Key = "Sequence", Label = "行号", Width = "60" },
        new ColumnDef { Key = "OrderDateText", Label = "下单日期", IsRequired = true, GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "SupplierName", Label = "委外单位", IsRequired = true, GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "WorkOrderNo", Label = "工单号", GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "ProcessContent", Label = "加工内容", GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "RequiredRecoveryRateStr", Label = "回收率(%)", IsRequired = true, GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "RequireRecoveryDateText", Label = "要求回收日", IsRequired = true, GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "Remark", Label = "加工备注", GroupKey = 1, GroupName = "① 基本信息", Width = "60" },
        new ColumnDef { Key = "OutMaterialForm", Label = "委外物料", IsRequired = true, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutPlantGrade", Label = "工厂牌号", IsRequired = true, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutSpecification", Label = "规格", IsRequired = true, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutManufacturingStatus", Label = "制造状态", GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutManufacturingStatusAppendix", Label = "制态附录", GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutQuantityStr", Label = "计划支数", HeaderLines = new[] { "计划", "支数" }, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "OutWeightStr", Label = "计划重量(kg)", IsRequired = true, HeaderLines = new[] { "计划", "重量(kg)" }, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "PricingUnit", Label = "计价单位", GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "UnitPriceStr", Label = "单价", GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "TotalAmount", Label = "估算总价", HeaderLines = new[] { "估算", "总价" }, GroupKey = 2, GroupName = "② 发出物料", Width = "60" },
        new ColumnDef { Key = "TargetSpecification", Label = "目标规格", IsRequired = true, GroupKey = 3, GroupName = "③ 回收目标", Width = "60" },
        new ColumnDef { Key = "TargetManufacturingStatus", Label = "制造状态", GroupKey = 3, GroupName = "③ 回收目标", Width = "60" },
        new ColumnDef { Key = "TargetManufacturingStatusAppendix", Label = "制态附录", GroupKey = 3, GroupName = "③ 回收目标", Width = "60" },
        new ColumnDef { Key = "TargetQuantityStr", Label = "目标成品支数", IsRequired = true, HeaderLines = new[] { "目标成品", "支数" }, GroupKey = 3, GroupName = "③ 回收目标", Width = "60" },
        new ColumnDef { Key = "TargetWeightStr", Label = "目标成品重量(kg)", IsRequired = true, HeaderLines = new[] { "目标成品", "重量(kg)" }, GroupKey = 3, GroupName = "③ 回收目标", Width = "60" },
        new ColumnDef { Key = "IsForceCompleted", Label = "强制完成", IsApplicable = IsEditMode, Width = "60" },
    };

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        if (!groupKey.HasValue) return "";
        return groupKey.Value switch
        {
            1 => "col-g3",
            2 => "col-g4" + (isGroupStart ? " col-group-start" : ""),
            3 => "col-g5" + (isGroupStart ? " col-group-start" : ""),
            _ => ""
        };
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        if (!groupKey.HasValue) return "";
        return groupKey.Value switch
        {
            1 => "col-g3-cell",
            2 => "col-g4-cell" + (isGroupStart ? " col-group-start-cell" : ""),
            3 => "col-g5-cell" + (isGroupStart ? " col-group-start-cell" : ""),
            _ => ""
        };
    }

    private async Task InitColumnsAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync(ColumnPrefsKey, null);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            {
                var m = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (m != null) { m.Visible = s.Visible; m.UserWidth = s.UserWidth; }
            }
            var reordered = new List<ColumnDef>();
            foreach (var s in saved)
            {
                var m = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (m != null && !reordered.Contains(m)) reordered.Add(m);
            }
            foreach (var c in _allColumns) if (!reordered.Contains(c)) reordered.Add(c);
            _allColumns = reordered;
        }
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() { await ColumnPrefs.SaveAsync(ColumnPrefsKey, null, _allColumns); }
    private async Task ResetColumnDisplay() { var defaults = GetAllColumnDefs(); ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns); _allColumns = defaults; await SaveColumnPrefs(); }
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    private int TotalTableWidth => RowNoWidth + Group1Width + Group2Width + Group3Width
                                   + (IsEditMode ? ForceCompleteWidth : 0) + ActionWidth;

    /// <summary>编辑态顶部汇总：实发（仓库出库汇总，只读）</summary>
    private string ActualOutSummaryText => _loaded?.ActualOutQuantity is int aq
        ? $"{aq}支/{(_loaded.ActualOutWeight ?? 0m).ToString("G29")}kg"
        : "-";

    /// <summary>编辑态顶部汇总：已回收目标品（入库批仓库 = 外来成品待检区，只读）</summary>
    private string TargetRecoveredSummaryText => $"{_loaded?.TargetInQuantity ?? 0}支/{(_loaded?.TargetInWeight ?? 0m).ToString("G29")}kg";

    /// <summary>编辑态顶部汇总：已回收非目标品（入库批仓库 ≠ 外来成品待检区，只读）</summary>
    private string NonTargetRecoveredSummaryText => $"{_loaded?.NonTargetInQuantity ?? 0}支/{(_loaded?.NonTargetInWeight ?? 0m).ToString("G29")}kg";

    protected override async Task OnInitializedAsync()
    {
        await InitColumnsAsync();
        _allSuppliers = await SupplierService.GetActiveAsync() ?? new();

        var warehouses = await WarehouseService.GetAllAsync();
        if (warehouses.Success && warehouses.Data != null)
        {
            _warehouseIdByCode = warehouses.Data
                .Where(w => !string.IsNullOrWhiteSpace(w.Code))
                .GroupBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        }

        var appendixResult = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.DeliveryStateAppendixKey);
        _appendixOptions = appendixResult.Success && appendixResult.Data is { Count: > 0 }
            ? appendixResult.Data
            : DeliveryStateAppendixKeys.All
                .Select(k => new DictValueInfoDto { Value = k, DisplayName = k, DisplayOrder = 0, IsEnabled = true })
                .ToList();

        if (IsEditMode)
        {
            var result = await FinishedService.GetByIdAsync(Id!.Value);
            if (result.Success && result.Data != null)
            {
                _loaded = result.Data;
                var row = MapFromDto(result.Data);
                row.SelectedSupplier = _allSuppliers.FirstOrDefault(s => s.Id == result.Data.SupplierId);
                _rows.Add(row);
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载失败", Severity.Error);
                Navigation.NavigateTo("/materials/finished-orders");
            }
        }
        else
        {
            AddRow();
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#subcontract-finished-order-create-table"); }
        catch { /* 分组标题栏同步失败不影响页面 */ }
    }

    private void AddRow()
    {
        _rows.Add(new FinishedOrderRow { Sequence = _rows.Count + 1 });
    }

    private void RemoveRow(FinishedOrderRow row)
    {
        if (IsEditMode || _rows.Count <= 1) { Snackbar.Add("至少保留一条记录", Severity.Warning); return; }
        _rows.Remove(row);
        for (var i = 0; i < _rows.Count; i++) _rows[i].Sequence = i + 1;
    }

    private static FinishedOrderRow MapFromDto(SubcontractFinishedOrderDto dto) => new()
    {
        Sequence = 1,
        OrderDateText = dto.OrderDate.ToString("yyyy-MM-dd"),
        SupplierName = dto.SupplierName,
        WorkOrderNo = dto.WorkOrderNo ?? string.Empty,
        ProcessContent = dto.ProcessContent ?? string.Empty,
        RequiredRecoveryRateStr = dto.RequiredRecoveryRate.ToString("G29"),
        RequireRecoveryDateText = dto.RequireRecoveryDate?.ToString("yyyy-MM-dd") ?? string.Empty,
        Remark = dto.Remark ?? string.Empty,
        OutMaterialForm = dto.OutMaterialForm,
        OutPlantGrade = dto.OutPlantGrade ?? string.Empty,
        OutSpecification = dto.OutSpecification,
        OutManufacturingStatus = dto.OutManufacturingStatus,
        OutManufacturingStatusAppendix = dto.OutManufacturingStatusAppendix,
        OutQuantityStr = dto.OutQuantity.ToString(),
        OutWeightStr = dto.OutWeight.ToString("G29"),
        PricingUnit = dto.PricingUnit,
        UnitPriceStr = dto.UnitPrice?.ToString("G29") ?? string.Empty,
        TargetSpecification = dto.TargetSpecification ?? string.Empty,
        TargetManufacturingStatus = dto.TargetManufacturingStatus,
        TargetManufacturingStatusAppendix = dto.TargetManufacturingStatusAppendix,
        TargetQuantityStr = dto.TargetQuantity.ToString(),
        TargetWeightStr = dto.TargetWeight.ToString("G29"),
        IsForceCompleted = dto.IsForceCompleted,
        ActualOutQuantity = dto.ActualOutQuantity,
        ActualOutWeight = dto.ActualOutWeight
    };

    private void OnSupplierChanged(FinishedOrderRow row, SupplierProfileDto? value)
    {
        row.SelectedSupplier = value;
        if (value != null) row.SupplierName = value.MatchName;
    }

    /// <summary>供应商文本变更：与当前选中项显示文本一致=下拉回填（忽略），否则视为改选/手输并脱离选中态</summary>
    private void OnSupplierTextChanged(FinishedOrderRow row, string? value)
    {
        if (row.SelectedSupplier != null && string.Equals(FormatSupplier(row.SelectedSupplier), value, StringComparison.Ordinal))
            return;
        row.SelectedSupplier = null;
        row.SupplierName = value ?? string.Empty;
    }

    private static string FormatSupplier(SupplierProfileDto? s)
        => s == null ? string.Empty : s.MatchName;

    private Task<IEnumerable<SupplierProfileDto>> FilterSuppliers(string search)
    {
        // 委外制成品单只适用「委外制成品」单位
        var query = _allSuppliers.Where(s => s.IsOutsourceFinished);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(s => (s.SupplierFullName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.SupplierName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        return Task.FromResult(query.Take(30));
    }

    /// <summary>
    /// 切换「工单信息」小图（仿采购订单新建页）：展开时按工单号拉取工单详情。
    /// </summary>
    private async Task ToggleWorkOrderInfo(FinishedOrderRow row)
    {
        if (row.ShowWorkOrderInfo)
        {
            row.ShowWorkOrderInfo = false;
            return;
        }

        var workOrderNo = NormalizeWorkOrderNo(row.WorkOrderNo);
        if (string.IsNullOrWhiteSpace(workOrderNo))
        {
            Snackbar.Add("请先输入工单号", Severity.Warning);
            return;
        }
        row.WorkOrderNo = workOrderNo;

        row.ShowWorkOrderInfo = true;
        row.WorkOrderLoading = true;
        row.WorkOrderInfo = null;
        StateHasChanged();

        try
        {
            var result = await WorkOrderService.GetByWorkOrderNoAsync(workOrderNo);
            if (result.Success && result.Data != null)
                row.WorkOrderInfo = result.Data;
        }
        catch { }
        finally
        {
            row.WorkOrderLoading = false;
            StateHasChanged();
        }
    }

    /// <summary>
    /// 工单号或发出形态变更后自动填充：
    /// 回收目标（3 列）取工单的成品规格/交货状态/交态附录；
    /// 发出物料（6 列）取该工单在对应库房中的剩余库存。
    /// </summary>
    private async Task ApplyAutoFillAsync(FinishedOrderRow row, bool includeRecoveryTarget)
    {
        var workOrderNo = NormalizeWorkOrderNo(row.WorkOrderNo);
        if (string.IsNullOrWhiteSpace(workOrderNo)) return;
        row.WorkOrderNo = workOrderNo;

        if (includeRecoveryTarget)
        {
            var result = await WorkOrderService.GetByWorkOrderNoAsync(workOrderNo);
            if (result.Success && result.Data != null)
            {
                var wo = result.Data;
                row.TargetSpecification = wo.Specification ?? string.Empty;
                row.TargetManufacturingStatus = wo.DeliveryState;
                row.TargetManufacturingStatusAppendix = string.IsNullOrWhiteSpace(wo.DeliveryStateAppendix)
                    ? null : wo.DeliveryStateAppendix;
            }
            else
            {
                Snackbar.Add($"未找到工单「{workOrderNo}」，发出物料与回收目标请手工填写", Severity.Warning);
                return;
            }
        }

        await FillOutboundMaterialAsync(row, workOrderNo);
        StateHasChanged();
    }

    /// <summary>
    /// 按「工单 + 库房 + 委外物料」取剩余库存，按「牌号+规格+制造状态+制态附录」归组，
    /// 取剩余重量最大的一组填充 6 个发出物料字段；取不到则保持原值（留空手填）。
    /// 成品管仅取「临界成品」（OrderMatch == Critical）。
    /// </summary>
    private async Task FillOutboundMaterialAsync(FinishedOrderRow row, string workOrderNo)
    {
        var warehouseCode = ResolveWarehouseCode(row.OutMaterialForm);
        if (warehouseCode == null || !_warehouseIdByCode.TryGetValue(warehouseCode, out var warehouseId))
            return;

        var query = new InventoryQueryParams
        {
            WarehouseId = warehouseId,
            MaterialForm = row.OutMaterialForm?.ToString(),
            WorkOrderNo = workOrderNo,
            OnlyWithStock = true,
            PageIndex = 1,
            PageSize = 1000
        };

        var result = await InventoryService.GetPagedAsync(query);
        if (result?.Data?.Items == null || result.Data.Items.Count == 0) return;

        var candidates = result.Data.Items.AsEnumerable();
        if (row.OutMaterialForm == MaterialForm.Finished)
            candidates = candidates.Where(i => i.OrderMatch == OrderMatch.Critical);

        var list = candidates.ToList();
        if (list.Count == 0) return;

        var best = list
            .GroupBy(i => new
            {
                i.PlantGrade,
                i.Specification,
                State = i.ManufacturingStatus,
                Appendix = i.ManufacturingStatusAppendix ?? string.Empty
            })
            .Select(g => new
            {
                Key = g.Key,
                Count = g.Count(),
                Quantity = g.Sum(x => x.RemainingQuantity),
                Weight = g.Sum(x => x.RemainingWeight)
            })
            .OrderByDescending(g => g.Weight)
            .First();

        row.OutPlantGrade = best.Key.PlantGrade ?? string.Empty;
        row.OutSpecification = best.Key.Specification ?? string.Empty;
        row.OutManufacturingStatus = best.Key.State;
        row.OutManufacturingStatusAppendix = string.IsNullOrEmpty(best.Key.Appendix) ? null : best.Key.Appendix;
        row.OutQuantityStr = best.Quantity.ToString();
        row.OutWeightStr = best.Weight.ToString("G29");

        var notCounted = list.Count - best.Count;
        Snackbar.Add($"已按库存填充（命中 {best.Count} 条，尚余 {notCounted} 条未计入）", Severity.Info);
    }

    /// <summary>委外物料 → 库房 Code（自动填充定位库存用）。</summary>
    private static string? ResolveWarehouseCode(MaterialForm? form) => form switch
    {
        MaterialForm.RoughTube => WarehouseCodes.Raw,
        MaterialForm.SemiFinished => WarehouseCodes.SemiFinished,
        MaterialForm.Finished => WarehouseCodes.FinishedGoods,
        MaterialForm.RoundBar => WarehouseCodes.RoundBar,
        MaterialForm.Surplus => WarehouseCodes.WorkInProgress,
        _ => null
    };

    /// <summary>总价现算：单价 × 实发量（按计价单位取量；元/米无米数恒为空）。</summary>
    private static string TotalText(FinishedOrderRow row)
    {
        if (row.PricingUnit == null || !decimal.TryParse(row.UnitPriceStr, out var price)) return "-";
        decimal? basis = row.PricingUnit switch
        {
            PricingUnit.PerKg => row.ActualOutWeight,
            PricingUnit.PerPiece => row.ActualOutQuantity,
            _ => null
        };
        if (basis is not decimal b) return "-";
        return decimal.Round(price * b, 2, MidpointRounding.AwayFromZero).ToString("G29");
    }

    /// <summary>
    /// 提交前工单号存在性预警：填了工单号但系统查不到时弹确认框，确认后可强制提交（不阻断保存）。
    /// 工单号可空，留空不校验（2026-11-24）。
    /// </summary>
    private async Task<bool> ConfirmMissingWorkOrdersAsync()
    {
        var checkNos = _rows
            .Select(r => NormalizeWorkOrderNo(r.WorkOrderNo))
            .Where(no => !string.IsNullOrWhiteSpace(no))
            .Select(no => no!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (checkNos.Count == 0) return true;

        var missing = new List<string>();
        foreach (var no in checkNos)
        {
            try
            {
                var result = await WorkOrderService.GetByWorkOrderNoAsync(no);
                if (result == null || !result.Success || result.Data == null)
                    missing.Add(no);
            }
            catch
            {
                missing.Add(no);
            }
        }

        if (missing.Count == 0) return true;

        var dialog = await DialogService.ShowAsync<ConfirmDialog>("工单号校验提醒", new DialogParameters
        {
            ["ContentText"] = $"以下工单号在系统中未找到：{string.Join("、", missing)}。仍要强制提交吗？",
            ["ConfirmText"] = "强制提交",
            ["Color"] = Color.Warning
        });
        var dialogResult = await dialog.Result;
        return !dialogResult.Canceled;
    }

    private async Task SaveAll()
    {
        if (!CanEdit)
        {
            Snackbar.Add("该单已完成，不能修改", Severity.Warning);
            return;
        }

        // 关联工单号录入容错：全角→半角（输入法全角冒号会导致回收入库时与工单号精确匹配失败）
        foreach (var row in _rows)
            row.WorkOrderNo = NormalizeWorkOrderNo(row.WorkOrderNo) ?? string.Empty;

        var errors = new List<string>();
        var parsed = new List<(FinishedOrderRow Row, int Seq, ParsedRow Values)>();
        for (var i = 0; i < _rows.Count; i++)
        {
            var seq = i + 1;
            var values = ValidateRow(_rows[i], IsEditMode ? 0 : seq, errors);
            if (values != null) parsed.Add((_rows[i], seq, values));
        }

        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        // 工单号存在性预警（不阻断）：填了工单号但系统查不到时提醒，允许强制提交
        if (!await ConfirmMissingWorkOrdersAsync()) return;

        _isSubmitting = true;
        StateHasChanged();

        var okCount = 0;
        var failMessages = new List<string>();
        try
        {
            foreach (var (row, seq, values) in parsed)
            {
                if (IsEditMode)
                {
                    var r = await FinishedService.UpdateAsync(Id!.Value, BuildUpdateRequest(row, values));
                    if (r.Success) okCount++;
                    else failMessages.Add(r.Message ?? "保存失败");
                }
                else
                {
                    var r = await FinishedService.CreateAsync(BuildCreateRequest(row, values));
                    if (r.Success) okCount++;
                    else failMessages.Add($"行{seq}: {r.Message ?? "创建失败"}");
                }
            }
        }
        catch (Exception ex)
        {
            failMessages.Add(ErrorMessageHelper.ToChinese(ex));
        }
        finally
        {
            _isSubmitting = false;
        }

        if (failMessages.Count == 0)
        {
            Snackbar.Add(IsEditMode ? "保存成功" : $"成功创建 {okCount} 条记录", Severity.Success);
            Navigation.NavigateTo("/materials/finished-orders");
            return;
        }

        StateHasChanged();
        Snackbar.Add(string.Join("；", failMessages), Severity.Error);
    }

    private static ParsedRow? ValidateRow(FinishedOrderRow row, int seq, List<string> errors)
    {
        var prefix = seq > 0 ? $"行{seq}: " : string.Empty;
        var errorCountBefore = errors.Count;

        if (!DateTime.TryParse(row.OrderDateText, out var orderDate))
            errors.Add($"{prefix}下单日期格式无效（应为 yyyy-MM-dd）");

        if (row.SelectedSupplier == null || row.SelectedSupplier.Id <= 0)
            errors.Add($"{prefix}请选择委外单位");

        if (row.OutMaterialForm == null)
            errors.Add($"{prefix}请选择委外物料");

        if (string.IsNullOrWhiteSpace(row.OutPlantGrade))
            errors.Add($"{prefix}工厂牌号必填");

        if (string.IsNullOrWhiteSpace(row.OutSpecification))
            errors.Add($"{prefix}规格必填");

        if (string.IsNullOrWhiteSpace(row.TargetSpecification))
            errors.Add($"{prefix}目标规格必填");

        if (!string.IsNullOrEmpty(row.OutQuantityStr) && !int.TryParse(row.OutQuantityStr, out _))
            errors.Add($"{prefix}计划发出支数必须为整数");
        var outQuantity = int.TryParse(row.OutQuantityStr, out var oq) ? oq : 0;
        if (outQuantity < 0) errors.Add($"{prefix}计划发出支数不能为负数");

        if (!decimal.TryParse(row.OutWeightStr, out var outWeight) || outWeight <= 0)
            errors.Add($"{prefix}计划发出重量必须大于 0");

        if (!decimal.TryParse(row.RequiredRecoveryRateStr, out var rate) || rate <= 0m || rate > 100m)
            errors.Add($"{prefix}要求回收率必须在 0~100 之间");

        if (!string.IsNullOrWhiteSpace(row.UnitPriceStr)
            && (!decimal.TryParse(row.UnitPriceStr, out var price) || price < 0m))
            errors.Add($"{prefix}单价必须为非负数字");

        if (!int.TryParse(row.TargetQuantityStr, out var targetQty) || targetQty <= 0)
            errors.Add($"{prefix}目标成品支数必须为大于 0 的整数");

        if (!decimal.TryParse(row.TargetWeightStr, out var targetWeight) || targetWeight <= 0m)
            errors.Add($"{prefix}目标成品重量必须大于 0");

        DateTime? requireRecoveryDate = null;
        if (string.IsNullOrWhiteSpace(row.RequireRecoveryDateText))
            errors.Add($"{prefix}要求回收日必填");
        else if (DateTime.TryParse(row.RequireRecoveryDateText, out var rd))
            requireRecoveryDate = rd;
        else
            errors.Add($"{prefix}要求回收日格式无效（应为 yyyy-MM-dd）");

        if (errors.Count > errorCountBefore) return null;

        return new ParsedRow(orderDate, outQuantity, outWeight, rate, requireRecoveryDate);
    }

    private static CreateSubcontractFinishedOrderRequest BuildCreateRequest(FinishedOrderRow row, ParsedRow values) => new()
    {
        SupplierId = row.SelectedSupplier!.Id,
        OrderDate = values.OrderDate,
        WorkOrderNo = Nz(row.WorkOrderNo),
        OutMaterialForm = row.OutMaterialForm!.Value,
        OutPlantGrade = Nz(row.OutPlantGrade),
        OutSpecification = row.OutSpecification,
        OutQuantity = values.OutQuantity,
        OutWeight = values.OutWeight,
        OutManufacturingStatus = row.OutManufacturingStatus,
        OutManufacturingStatusAppendix = row.OutManufacturingStatusAppendix,
        PricingUnit = row.PricingUnit,
        UnitPrice = ParseUnitPrice(row.UnitPriceStr),
        ProcessContent = Nz(row.ProcessContent),
        TargetSpecification = Nz(row.TargetSpecification),
        TargetManufacturingStatus = row.TargetManufacturingStatus,
        TargetManufacturingStatusAppendix = row.TargetManufacturingStatusAppendix,
        TargetQuantity = ParseNullableInt(row.TargetQuantityStr) ?? 0,
        TargetWeight = ParseNullableDecimal(row.TargetWeightStr) ?? 0m,
        RequiredRecoveryRate = values.Rate,
        RequireRecoveryDate = values.RequireRecoveryDate,
        Remark = Nz(row.Remark)
    };

    private static UpdateSubcontractFinishedOrderRequest BuildUpdateRequest(FinishedOrderRow row, ParsedRow values) => new()
    {
        SupplierId = row.SelectedSupplier!.Id,
        WorkOrderNo = Nz(row.WorkOrderNo),
        OutMaterialForm = row.OutMaterialForm!.Value,
        OutPlantGrade = Nz(row.OutPlantGrade),
        OutSpecification = row.OutSpecification,
        OutQuantity = values.OutQuantity,
        OutWeight = values.OutWeight,
        OutManufacturingStatus = row.OutManufacturingStatus,
        OutManufacturingStatusAppendix = row.OutManufacturingStatusAppendix,
        PricingUnit = row.PricingUnit,
        UnitPrice = ParseUnitPrice(row.UnitPriceStr),
        ProcessContent = Nz(row.ProcessContent),
        TargetSpecification = Nz(row.TargetSpecification),
        TargetManufacturingStatus = row.TargetManufacturingStatus,
        TargetManufacturingStatusAppendix = row.TargetManufacturingStatusAppendix,
        TargetQuantity = ParseNullableInt(row.TargetQuantityStr) ?? 0,
        TargetWeight = ParseNullableDecimal(row.TargetWeightStr) ?? 0m,
        IsForceCompleted = row.IsForceCompleted,
        RequiredRecoveryRate = values.Rate,
        RequireRecoveryDate = values.RequireRecoveryDate,
        Remark = Nz(row.Remark)
    };

    private static string? Nz(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static decimal? ParseUnitPrice(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : (decimal.TryParse(s, out var p) ? p : null);

    private static int? ParseNullableInt(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : (int.TryParse(s, out var v) ? v : null);

    private static decimal? ParseNullableDecimal(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : (decimal.TryParse(s, out var v) ? v : null);

    private void GoBack() => Navigation.NavigateTo("/materials/finished-orders");

    private sealed record ParsedRow(DateTime OrderDate, int OutQuantity, decimal OutWeight, decimal Rate, DateTime? RequireRecoveryDate);

    /// <summary>列表模式行模型：一行 = 一张委外制成品单（新建可多行批量创建）。</summary>
    private sealed class FinishedOrderRow
    {
        public int Sequence { get; set; }
        public SupplierProfileDto? SelectedSupplier { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public string OrderDateText { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string WorkOrderNo { get; set; } = string.Empty;
        public string ProcessContent { get; set; } = string.Empty;
        public string RequiredRecoveryRateStr { get; set; } = string.Empty;
        public string RequireRecoveryDateText { get; set; } = string.Empty;
        public string Remark { get; set; } = string.Empty;
        public MaterialForm? OutMaterialForm { get; set; }
        public string OutPlantGrade { get; set; } = string.Empty;
        public string OutSpecification { get; set; } = string.Empty;
        public DeliveryState? OutManufacturingStatus { get; set; }
        public string? OutManufacturingStatusAppendix { get; set; }
        public string OutQuantityStr { get; set; } = string.Empty;
        public string OutWeightStr { get; set; } = string.Empty;
        public PricingUnit? PricingUnit { get; set; }
        public string UnitPriceStr { get; set; } = string.Empty;
        public string TargetSpecification { get; set; } = string.Empty;
        public DeliveryState? TargetManufacturingStatus { get; set; }
        public string? TargetManufacturingStatusAppendix { get; set; }
        public string TargetQuantityStr { get; set; } = string.Empty;
        public string TargetWeightStr { get; set; } = string.Empty;
        public bool IsForceCompleted { get; set; }
        public int? ActualOutQuantity { get; set; }
        public decimal? ActualOutWeight { get; set; }

        /// <summary>工单信息小图是否展开</summary>
        public bool ShowWorkOrderInfo { get; set; }
        public bool WorkOrderLoading { get; set; }
        public WorkOrderDetailDto? WorkOrderInfo { get; set; }
    }
}
