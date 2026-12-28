using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;

namespace MES.Blazor.Pages.Orders;

public partial class EntrustedProcessingCreate
{
    /// <summary>编辑模式的加工单号（路由参数）；为空即新建模式。</summary>
    [Parameter] public string? OrderNo { get; set; }

    private bool _isEditMode => !string.IsNullOrWhiteSpace(OrderNo);

    private bool _isSubmitting;

    /// <summary>编辑模式定位整单的加工单号（回填后以数据实际单号为准）。</summary>
    private string? _orderNo;

    // 表头（同一次登记共享）
    private CustomerProfileDto? _selectedCustomer;
    private string _customerText = string.Empty;
    private string _registerDate = DateTime.Today.ToString("yyyy-MM-dd");

    private List<EntrustedProcessingRow> _rows = new();
    private List<CustomerProfileDto> _allCustomers = new();

    /// <summary>交态/制态附录字典下拉选项（DictKey=DeliveryStateAppendixKey，配置表动态）</summary>
    private List<DictValueInfoDto> _appendixOptions = new();

    /// <summary>标准牌号 → 工厂牌号 对照（标准牌号下拉 + 选中后自动带出工厂牌号）</summary>
    private List<StandardGradeMappingDto> _gradeMappings = new();

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // 分组键：1 来料 / 2 交付要求 / 3 计价
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ① 来料
        new() { Key = "IncomingMaterialForm", Label = "物料形态", Width = "60", IsRequired = true, GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingStandardGrade", Label = "标准牌号", Width = "60", IsRequired = true, GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingPlantGrade", Label = "工厂牌号", Width = "60", GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingSpecification", Label = "规格", Width = "60", IsRequired = true, GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingManufacturingStatus", Label = "制造状态", Width = "60", GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingManufacturingStatusAppendix", Label = "制态附录", Width = "60", GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingQuantityStr", Label = "单据来料支数", Width = "60", HeaderLines = new[] { "单据来料", "支数" }, GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "IncomingWeightStr", Label = "单据来料重量(kg)", Width = "60", HeaderLines = new[] { "单据来料", "重量(kg)" }, IsRequired = true, GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "ProcessContent", Label = "加工内容", Width = "60", GroupKey = 1, GroupName = "① 来料" },
        new() { Key = "Remark", Label = "备注", Width = "60", GroupKey = 1, GroupName = "① 来料" },

        // ② 交付要求
        new() { Key = "DeliveryMaterialForm", Label = "物料形态", Width = "60", GroupKey = 2, GroupName = "② 交付要求" },
        new() { Key = "DeliverySpecification", Label = "交付规格", Width = "60", GroupKey = 2, GroupName = "② 交付要求" },
        new() { Key = "DeliveryManufacturingStatus", Label = "制造状态", Width = "60", GroupKey = 2, GroupName = "② 交付要求" },
        new() { Key = "DeliveryManufacturingStatusAppendix", Label = "制态附录", Width = "60", GroupKey = 2, GroupName = "② 交付要求" },
        new() { Key = "RequiredDeliveryRateStr", Label = "交付率(%)", Width = "60", GroupKey = 2, GroupName = "② 交付要求" },
        new() { Key = "RequireDeliveryDateStr", Label = "要求交付日期", Width = "60", HeaderLines = new[] { "要求", "交付日期" }, GroupKey = 2, GroupName = "② 交付要求" },

        // ③ 计价
        new() { Key = "PricingUnit", Label = "计价单位", Width = "60", GroupKey = 3, GroupName = "③ 计价" },
        new() { Key = "UnitPriceStr", Label = "单价", Width = "60", GroupKey = 3, GroupName = "③ 计价" },
        new() { Key = "TotalAmount", Label = "估算总价", Width = "60", HeaderLines = new[] { "估算", "总价" }, GroupKey = 3, GroupName = "③ 计价" },
    };

    private const string ColumnPrefsKey = "entrusted_processing_create_v1";

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync(ColumnPrefsKey, null, _allColumns);

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
    }

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    // ========== 分组表头 ==========

    private const int RowNoWidth = 50;
    private const int ActionWidth = 60;

    private static readonly (int Key, string CssClass, string Title)[] Groups =
    {
        (1, "col-g3", "① 来料"),
        (2, "col-g4", "② 交付要求"),
        (3, "col-g5", "③ 计价"),
    };

    private List<(string CssClass, int Width, string Title)> GetGroupHeaderItems()
    {
        var items = new List<(string, int, string)> { ("", RowNoWidth, "") };
        foreach (var g in Groups)
        {
            var w = _visibleColumns.Where(c => c.GroupKey == g.Key).Sum(c => c.GetEffectiveWidthPx(60));
            if (w > 0) items.Add((g.CssClass, w, g.Title));
        }
        items.Add(("", ActionWidth, ""));
        return items;
    }

    private int TotalTableWidth => GetGroupHeaderItems().Sum(i => i.Width);

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var css = groupKey switch { 1 => "col-g3", 2 => "col-g4", 3 => "col-g5", _ => "" };
        if (isGroupStart && groupKey.HasValue && groupKey.Value > 1) css += " col-group-start";
        return css;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var css = groupKey switch { 1 => "col-g3-cell", 2 => "col-g4-cell", 3 => "col-g5-cell", _ => "" };
        if (isGroupStart && groupKey.HasValue && groupKey.Value > 1) css += " col-group-start-cell";
        return css;
    }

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

        _allCustomers = await CustomerService.GetAllAsync() ?? new();
        _gradeMappings = await GradeMappingService.GetAllAsync() ?? new();

        var appendixResult = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.DeliveryStateAppendixKey);
        _appendixOptions = appendixResult.Success && appendixResult.Data is { Count: > 0 }
            ? appendixResult.Data
            : DeliveryStateAppendixKeys.All
                .Select(k => new DictValueInfoDto { Value = k, DisplayName = k, DisplayOrder = 0, IsEnabled = true })
                .ToList();

        if (_isEditMode)
        {
            var result = await EntrustedService.GetBatchByOrderNoAsync(OrderNo!);
            if (result.Success && result.Data is { Count: > 0 })
            {
                var head = result.Data[0];
                _orderNo = head.OrderNo;
                _selectedCustomer = _allCustomers.FirstOrDefault(c => c.Id == head.CustomerId);
                _customerText = FormatCustomer(_selectedCustomer);
                _registerDate = head.RegisterDate.ToString("yyyy-MM-dd");
                _rows = result.Data.Select(ToRow).ToList();
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载对外加工单失败", Severity.Error);
                Navigation.NavigateTo("/orders/entrusted-processing");
                return;
            }
        }

        if (_rows.Count == 0) AddRow();
    }

    /// <summary>整单项次 DTO → 编辑行模型。</summary>
    private static EntrustedProcessingRow ToRow(EntrustedProcessingDto d) => new()
    {
        Id = d.Id,
        Sequence = d.Sequence,
        IncomingMaterialForm = d.IncomingMaterialForm,
        IncomingStandardGrade = d.IncomingStandardGrade ?? string.Empty,
        IncomingPlantGrade = d.IncomingPlantGrade ?? string.Empty,
        IncomingSpecification = d.IncomingSpecification,
        IncomingQuantityStr = d.IncomingQuantity.ToString(),
        IncomingWeightStr = d.IncomingWeight.ToString("G29"),
        IncomingManufacturingStatus = d.IncomingManufacturingStatus,
        IncomingManufacturingStatusAppendix = d.IncomingManufacturingStatusAppendix,
        ProcessContent = d.ProcessContent ?? string.Empty,
        Remark = d.Remark,
        RequireDeliveryDateStr = d.RequireDeliveryDate?.ToString("yyyy-MM-dd") ?? string.Empty,
        DeliveryMaterialForm = d.DeliveryMaterialForm,
        DeliverySpecification = d.DeliverySpecification ?? string.Empty,
        DeliveryManufacturingStatus = d.DeliveryManufacturingStatus,
        DeliveryManufacturingStatusAppendix = d.DeliveryManufacturingStatusAppendix,
        RequiredDeliveryRateStr = d.RequiredDeliveryRate.ToString("G29"),
        PricingUnit = d.PricingUnit,
        UnitPriceStr = d.UnitPrice?.ToString("G29") ?? string.Empty,
    };

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#entrusted-processing-create-table"); }
        catch { /* 分组标题栏同步失败不影响页面 */ }
    }

    private void AddRow()
    {
        _rows.Add(new EntrustedProcessingRow { Sequence = _rows.Count + 1 });
    }

    private void RemoveRow(EntrustedProcessingRow row)
    {
        if (_rows.Count <= 1) { Snackbar.Add("至少保留一条记录", Severity.Warning); return; }
        _rows.Remove(row);
        for (var i = 0; i < _rows.Count; i++) _rows[i].Sequence = i + 1;
    }

    // ========== 标准牌号选择（自动带出工厂牌号） ==========

    /// <summary>标准牌号候选：按关键字模糊匹配（忽略大小写、去重），空关键字返回全部；仅档案内可选</summary>
    private Task<IEnumerable<string>> SearchStandardGradeAsync(string? value)
    {
        var term = value?.Trim();
        var candidates = _gradeMappings
            .Select(g => g.StandardGrade)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(term))
        {
            candidates = candidates.Where(s => s.Contains(term, StringComparison.OrdinalIgnoreCase));
        }
        return Task.FromResult<IEnumerable<string>>(candidates.ToList());
    }

    private void OnStandardGradeChanged(EntrustedProcessingRow row, string? standardGrade)
    {
        row.IncomingStandardGrade = standardGrade ?? string.Empty;
        row.IncomingPlantGrade = _gradeMappings
            .FirstOrDefault(g => string.Equals(g.StandardGrade, standardGrade, StringComparison.OrdinalIgnoreCase))?.PlantGrade
            ?? string.Empty;
    }

    // ========== 委托客户选择 ==========

    private void OnCustomerChanged(CustomerProfileDto? value)
    {
        _selectedCustomer = value;
        if (value != null) _customerText = FormatCustomer(value);
    }

    /// <summary>委托客户文本变更：与当前选中项显示文本一致=下拉回填（忽略），否则视为改选/手输并脱离选中态</summary>
    private void OnCustomerTextChanged(string? text)
    {
        if (_selectedCustomer != null && string.Equals(FormatCustomer(_selectedCustomer), text, StringComparison.Ordinal))
            return;
        _selectedCustomer = null;
        _customerText = text ?? string.Empty;
    }

    private static string FormatCustomer(CustomerProfileDto? c)
        => c == null ? string.Empty : (string.IsNullOrWhiteSpace(c.CustomerShortName) ? c.CustomerUnit : c.CustomerShortName);

    private Task<IEnumerable<CustomerProfileDto>> FilterCustomers(string search)
    {
        // 委托客户只适用「加工」业务类型
        var query = _allCustomers.Where(c => c.BusinessType == CustomerBusinessType.Processing);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(c => (c.CustomerShortName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (c.CustomerUnit?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        return Task.FromResult(query.Take(30));
    }

    /// <summary>总价现算：单价 × 来料量（按计价单位取量；元/米无米数恒为空）。</summary>
    private static string TotalText(EntrustedProcessingRow row)
    {
        if (row.PricingUnit == null || !decimal.TryParse(row.UnitPriceStr, out var price)) return "-";
        decimal? basis = row.PricingUnit switch
        {
            PricingUnit.PerKg => decimal.TryParse(row.IncomingWeightStr, out var w) ? w : (decimal?)null,
            PricingUnit.PerPiece => int.TryParse(row.IncomingQuantityStr, out var q) ? q : (decimal?)null,
            _ => null
        };
        if (basis is not decimal b) return "-";
        return decimal.Round(price * b, 2, MidpointRounding.AwayFromZero).ToString("G29");
    }

    // ========== 保存 ==========

    private async Task SaveAll()
    {
        var errors = new List<string>();

        if (_selectedCustomer == null || _selectedCustomer.Id <= 0)
            errors.Add("请选择委托客户");

        if (!DateTime.TryParse(_registerDate, out var registerDate))
            errors.Add("登记日期格式无效（应为 yyyy-MM-dd）");

        var items = new List<CreateEntrustedProcessingItemRequest>();
        for (var i = 0; i < _rows.Count; i++)
        {
            var seq = i + 1;
            var item = ValidateRow(_rows[i], seq, errors);
            if (item != null) items.Add(item);
        }

        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _isSubmitting = true;
        StateHasChanged();
        try
        {
            var result = _isEditMode
                ? await EntrustedService.UpdateBatchAsync(new UpdateEntrustedProcessingBatchRequest
                {
                    OrderNo = _orderNo ?? OrderNo!,
                    CustomerId = _selectedCustomer!.Id,
                    RegisterDate = registerDate,
                    Items = items
                })
                : await EntrustedService.CreateBatchAsync(new CreateEntrustedProcessingBatchRequest
                {
                    CustomerId = _selectedCustomer!.Id,
                    RegisterDate = registerDate,
                    Items = items
                });

            if (result.Success)
            {
                Snackbar.Add(_isEditMode ? "保存成功" : $"成功登记 {result.Data?.Count ?? items.Count} 条记录", Severity.Success);
                Navigation.NavigateTo("/orders/entrusted-processing");
                return;
            }
            Snackbar.Add(result.Message ?? (_isEditMode ? "保存失败" : "登记失败"), Severity.Error);
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
        finally
        {
            _isSubmitting = false;
        }
        StateHasChanged();
    }

    private CreateEntrustedProcessingItemRequest? ValidateRow(EntrustedProcessingRow row, int seq, List<string> errors)
    {
        var prefix = $"行{seq}: ";
        var errorCountBefore = errors.Count;

        if (row.IncomingMaterialForm == null)
            errors.Add($"{prefix}请选择物料形态");

        if (string.IsNullOrWhiteSpace(row.IncomingStandardGrade))
            errors.Add($"{prefix}标准牌号必填");
        else if (!_gradeMappings.Any(g => string.Equals(g.StandardGrade, row.IncomingStandardGrade, StringComparison.OrdinalIgnoreCase)))
            errors.Add($"{prefix}标准牌号 '{row.IncomingStandardGrade}' 不在可选列表中，请从下拉列表选择");

        if (string.IsNullOrWhiteSpace(row.IncomingSpecification))
            errors.Add($"{prefix}来料规格必填");

        if (!string.IsNullOrWhiteSpace(row.IncomingQuantityStr) && !int.TryParse(row.IncomingQuantityStr, out _))
            errors.Add($"{prefix}单据来料支数必须为整数");
        var incomingQuantity = int.TryParse(row.IncomingQuantityStr, out var iq) ? iq : 0;
        if (incomingQuantity < 0) errors.Add($"{prefix}单据来料支数不能为负数");

        if (!decimal.TryParse(row.IncomingWeightStr, out var incomingWeight) || incomingWeight <= 0)
            errors.Add($"{prefix}单据来料重量必须大于 0");

        if (!decimal.TryParse(row.RequiredDeliveryRateStr, out var rate) || rate <= 0m || rate > 100m)
            errors.Add($"{prefix}要求交付率必须大于 0 且不超过 100");

        decimal? unitPrice = null;
        if (!string.IsNullOrWhiteSpace(row.UnitPriceStr))
        {
            if (decimal.TryParse(row.UnitPriceStr, out var p)) { if (p < 0) errors.Add($"{prefix}单价必须为非负数字"); unitPrice = p; }
            else errors.Add($"{prefix}单价必须为非负数字");
        }

        DateTime? requireDeliveryDate = null;
        if (!string.IsNullOrWhiteSpace(row.RequireDeliveryDateStr))
        {
            if (DateTime.TryParse(row.RequireDeliveryDateStr, out var rd)) requireDeliveryDate = rd;
            else errors.Add($"{prefix}要求交付日期格式无效（应为 yyyy-MM-dd）");
        }

        if (errors.Count > errorCountBefore) return null;

        return new CreateEntrustedProcessingItemRequest
        {
            Id = row.Id,
            IncomingMaterialForm = row.IncomingMaterialForm!.Value,
            IncomingStandardGrade = Nz(row.IncomingStandardGrade),
            IncomingPlantGrade = Nz(row.IncomingPlantGrade),
            IncomingSpecification = row.IncomingSpecification,
            IncomingQuantity = incomingQuantity,
            IncomingWeight = incomingWeight,
            IncomingManufacturingStatus = row.IncomingManufacturingStatus,
            IncomingManufacturingStatusAppendix = row.IncomingManufacturingStatusAppendix,
            ProcessContent = Nz(row.ProcessContent),
            Remark = Nz(row.Remark),
            RequireDeliveryDate = requireDeliveryDate,
            DeliveryMaterialForm = row.DeliveryMaterialForm,
            DeliverySpecification = Nz(row.DeliverySpecification),
            DeliveryManufacturingStatus = row.DeliveryManufacturingStatus,
            DeliveryManufacturingStatusAppendix = row.DeliveryManufacturingStatusAppendix,
            RequiredDeliveryRate = rate,
            PricingUnit = row.PricingUnit,
            UnitPrice = unitPrice
        };
    }

    private static string? Nz(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private void GoBack() => Navigation.NavigateTo("/orders/entrusted-processing");

    /// <summary>列表模式行模型：一行 = 一个加工项次（同一单号下共享表头）。</summary>
    private sealed class EntrustedProcessingRow
    {
        /// <summary>项次 Id（0=新增行；&gt;0=既有项次）。</summary>
        public int Id { get; set; }
        public int Sequence { get; set; }
        public MaterialForm? IncomingMaterialForm { get; set; }
        public string IncomingStandardGrade { get; set; } = string.Empty;
        public string IncomingPlantGrade { get; set; } = string.Empty;
        public string IncomingSpecification { get; set; } = string.Empty;
        public string IncomingQuantityStr { get; set; } = string.Empty;
        public string IncomingWeightStr { get; set; } = string.Empty;
        public DeliveryState? IncomingManufacturingStatus { get; set; }
        public string? IncomingManufacturingStatusAppendix { get; set; }
        public string ProcessContent { get; set; } = string.Empty;
        public string? Remark { get; set; }
        public string RequireDeliveryDateStr { get; set; } = string.Empty;
        public MaterialForm? DeliveryMaterialForm { get; set; }
        public string DeliverySpecification { get; set; } = string.Empty;
        public DeliveryState? DeliveryManufacturingStatus { get; set; }
        public string? DeliveryManufacturingStatusAppendix { get; set; }
        public string RequiredDeliveryRateStr { get; set; } = string.Empty;
        public PricingUnit? PricingUnit { get; set; }
        public string UnitPriceStr { get; set; } = string.Empty;
    }
}
