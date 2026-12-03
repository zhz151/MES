using Microsoft.AspNetCore.Components;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;

namespace MES.Blazor.Pages.Warehouse;

/// <summary>
/// 对外加工来料进库 / 成品入库（列表输入模式，共用组件，Stage 区分原料区/成品区）。
/// 关键项仅需填「加工单号 + 支数 + 重量 + 备注（成品区另加生产批号）」；
/// 其余物料字段输入加工单号后自动带出（来自受托加工单），且均保持可手工修改。
/// </summary>
public partial class EntrustedInbound
{
    [Parameter] public EntrustedInventoryStage Stage { get; set; }

    [Inject] private EntrustedInventoryService InventoryService { get; set; } = default!;
    [Inject] private InventoryService WarehouseInventoryService { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private bool IsFinished => Stage == EntrustedInventoryStage.Finished;
    private string StageSeg => IsFinished ? "finished" : "raw";
    private string StagePath => $"/warehouse/entrusted-inventory/{StageSeg}";
    private string Title => IsFinished ? "对外加工成品入库" : "对外加工来料进库";

    private readonly List<EntrustedInboundRow> _rows = new();
    private List<PackagingInboundOptionDto> _packagingOptions = new();
    private bool _saving;

    protected override async Task OnInitializedAsync()
    {
        _rows.Add(NewRow());
        if (IsFinished)
        {
            // 成品区：加载「对外库」去向的成品包装记录（选填，用于快速带出批次/字段/数量）
            var result = await WarehouseInventoryService.GetPackagingOptionsAsync(
                destination: PackagingDestination.EntrustedFinished);
            _packagingOptions = result?.Data ?? new List<PackagingInboundOptionDto>();
        }
    }

    private EntrustedInboundRow NewRow() => new()
    {
        InboundDate = DateTime.Today.ToString("yyyy-MM-dd"),
    };

    private void AddRow() => _rows.Add(NewRow());

    private void RemoveRow(EntrustedInboundRow row)
    {
        _rows.Remove(row);
        if (_rows.Count == 0) _rows.Add(NewRow());
    }

    private void GoBack() => Navigation.NavigateTo(StagePath);

    private static bool TrySplitFullOrderNo(string? full, out string orderNo, out int sequence)
    {
        orderNo = string.Empty;
        sequence = 0;
        if (string.IsNullOrWhiteSpace(full)) return false;
        var idx = full.LastIndexOf('-');
        if (idx <= 0 || idx == full.Length - 1) return false;
        var seqStr = full[(idx + 1)..].Trim();
        if (!int.TryParse(seqStr, out var seq) || seq <= 0) return false;
        orderNo = full[..idx].Trim();
        sequence = seq;
        return orderNo.Length > 0;
    }

    /// <summary>加工单号变化：按「单号-项次」查询受托加工单行并自动带出物料字段（可再手改）。</summary>
    private async Task OnOrderLineNoChangedAsync(EntrustedInboundRow row, string? value)
    {
        row.OrderLineNo = value ?? string.Empty;
        if (!TrySplitFullOrderNo(row.OrderLineNo, out _, out _))
        {
            row.CustomerName = string.Empty;
            return;
        }

        var result = await InventoryService.LookupOrderLineAsync(row.OrderLineNo.Trim());
        var line = result?.Data;
        if (line == null)
        {
            row.CustomerName = string.Empty;
            Snackbar.Add($"未找到加工单 {row.OrderLineNo}", Severity.Warning);
            return;
        }

        row.CustomerName = line.CustomerName ?? string.Empty;
        if (IsFinished)
        {
            row.MaterialForm = line.DeliveryMaterialForm ?? line.IncomingMaterialForm;
            row.StandardGrade = line.IncomingStandardGrade;
            row.PlantGrade = line.IncomingPlantGrade;
            row.Specification = line.DeliverySpecification ?? line.IncomingSpecification;
            row.ManufacturingStatus = line.DeliveryManufacturingStatus ?? line.IncomingManufacturingStatus;
            row.ManufacturingStatusAppendix = line.DeliveryManufacturingStatusAppendix ?? line.IncomingManufacturingStatusAppendix;
        }
        else
        {
            row.MaterialForm = line.IncomingMaterialForm;
            row.StandardGrade = line.IncomingStandardGrade;
            row.PlantGrade = line.IncomingPlantGrade;
            row.Specification = line.IncomingSpecification;
            row.ManufacturingStatus = line.IncomingManufacturingStatus;
            row.ManufacturingStatusAppendix = line.IncomingManufacturingStatusAppendix;
        }
    }

    /// <summary>「本厂产检」入库类型（成品区专用）：加工单号由生产批号带出且只读。</summary>
    private bool IsProductionInbound(EntrustedInboundRow row)
        => IsFinished && row.InboundType == EntrustedInboundType.Production;

    /// <summary>入库类型切换：切到「本厂产检」时若已填生产批号则重新按批号带出；切到「其它」保留加工单号可编辑。</summary>
    private async Task OnInboundTypeChangedAsync(EntrustedInboundRow row, EntrustedInboundType value)
    {
        row.InboundType = value;
        if (!IsFinished) return;

        if (value == EntrustedInboundType.Production)
        {
            // 切回本厂产检：以现有生产批号重建加工单号（清空旧值，交由批号带出）
            if (!string.IsNullOrWhiteSpace(row.ProcessingBatchNo))
            {
                row.OrderLineNo = string.Empty;
                await OnProcessingBatchNoChangedAsync(row, row.ProcessingBatchNo);
            }
        }
    }

    /// <summary>
    /// 生产批号变化（本厂产检）：按生产批号带出加工单号 + 交付物料字段，并回填入库日期。
    /// 批次无加工单号或未找到批次时直接拦截（清空加工单号并提示）。
    /// </summary>
    private async Task OnProcessingBatchNoChangedAsync(EntrustedInboundRow row, string? value)
    {
        row.ProcessingBatchNo = value ?? string.Empty;
        if (!IsFinished || !IsProductionInbound(row)) return;
        if (string.IsNullOrWhiteSpace(row.ProcessingBatchNo))
        {
            row.OrderLineNo = string.Empty;
            row.CustomerName = string.Empty;
            return;
        }

        var result = await InventoryService.LookupProductionBatchAsync(row.ProcessingBatchNo.Trim());
        var batch = result?.Data;
        if (batch == null)
        {
            row.OrderLineNo = string.Empty;
            row.CustomerName = string.Empty;
            Snackbar.Add($"未找到生产批号 {row.ProcessingBatchNo}", Severity.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(batch.ProcessingOrderNo))
        {
            row.OrderLineNo = string.Empty;
            row.CustomerName = string.Empty;
            Snackbar.Add($"生产批号 {row.ProcessingBatchNo} 无加工单号，无法按批号带出，请确认该批次是否为对外加工批次", Severity.Error);
            return;
        }

        // 由加工单号带出交付物料字段（复用既有逻辑）
        await OnOrderLineNoChangedAsync(row, batch.ProcessingOrderNo);

        // 回填入库日期（批次普通入库日期已有则用其日期）
        if (batch.InboundDate.HasValue)
            row.InboundDate = batch.InboundDate.Value.ToString("yyyy-MM-dd");
    }

    /// <summary>
    /// 包装编号变化（成品区，选填）：按「对外库」包装记录带出生产批号 → 加工单号/物料字段/入库日期，
    /// 并按整包回填数量与重量（对外库按整包入库，无定尺明细/附加批次）。
    /// </summary>
    private async Task OnPackagingNoChangedAsync(EntrustedInboundRow row, string? value)
    {
        row.PackagingNo = value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(row.PackagingNo)) return;

        var opt = _packagingOptions.FirstOrDefault(o =>
            string.Equals(o.PackagingNo, row.PackagingNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (opt == null) return;

        // 包装记录是成品产出 → 视为「本厂产检」，再由生产批号带出加工单号/字段/入库日期
        row.InboundType = EntrustedInboundType.Production;
        await OnProcessingBatchNoChangedAsync(row, opt.ProductionBatchNo);

        // 数量/重量默认取该包装「未入库剩余」整包
        row.InitialQuantity = opt.RemainingQuantity > 0 ? opt.RemainingQuantity : (opt.Quantity ?? 0);
        row.InitialWeight = opt.RemainingWeight > 0 ? opt.RemainingWeight : opt.Weight;

        // 实物属性按包装快照覆写（对外产品身份 = 包装快照）
        if (!string.IsNullOrWhiteSpace(opt.PlantGrade)) row.PlantGrade = opt.PlantGrade;
        if (!string.IsNullOrWhiteSpace(opt.Specification)) row.Specification = opt.Specification;
        row.ManufacturingStatus = Enum.TryParse<DeliveryState>(opt.ManufacturingStatus, out var st) ? st : null;
        if (!string.IsNullOrWhiteSpace(opt.ManufacturingStatusAppendix))
            row.ManufacturingStatusAppendix = opt.ManufacturingStatusAppendix;
    }

    private static bool TryParseDate(string? value, out DateTime date)
    {
        date = DateTime.Today;
        if (string.IsNullOrWhiteSpace(value)) return false;
        return DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd",
                   System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.None, out date)
               || DateTime.TryParse(value.Trim(), out date);
    }

    private async Task SubmitAsync()
    {
        if (_saving) return;

        var errors = new List<string>();
        var parsedRows = new List<(EntrustedInboundRow Row, string OrderNo, int Sequence, DateTime Date)>();

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var rowNo = i + 1;

            if (string.IsNullOrWhiteSpace(row.OrderLineNo))
            {
                errors.Add($"第{rowNo}行：加工单号不能为空");
                continue;
            }
            if (!TrySplitFullOrderNo(row.OrderLineNo, out var orderNo, out var sequence))
            {
                errors.Add($"第{rowNo}行：加工单号格式错误（应为 单号-项次，如 JG26112701-01）");
                continue;
            }
            if (IsFinished && string.IsNullOrWhiteSpace(row.ProcessingBatchNo))
            {
                errors.Add($"第{rowNo}行：生产批号不能为空");
                continue;
            }
            if (row.InitialQuantity <= 0)
            {
                errors.Add($"第{rowNo}行：支数必须大于 0");
                continue;
            }
            if (row.InitialWeight <= 0)
            {
                errors.Add($"第{rowNo}行：重量必须大于 0");
                continue;
            }
            if (!TryParseDate(row.InboundDate, out var date))
            {
                errors.Add($"第{rowNo}行：入库日期格式错误（应为 yyyy-MM-dd）");
                continue;
            }

            parsedRows.Add((row, orderNo, sequence, date));
        }

        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Error);
            return;
        }

        _saving = true;
        try
        {
            if (IsFinished)
            {
                var requests = parsedRows.Select(p => new CreateEntrustedFinishedInboundRequest
                {
                    OrderNo = p.OrderNo,
                    Sequence = p.Sequence,
                    ProcessingBatchNo = p.Row.ProcessingBatchNo!.Trim(),
                    PackagingNo = string.IsNullOrWhiteSpace(p.Row.PackagingNo) ? null : p.Row.PackagingNo!.Trim(),
                    InboundType = p.Row.InboundType,
                    MaterialForm = p.Row.MaterialForm,
                    StandardGrade = string.IsNullOrWhiteSpace(p.Row.StandardGrade) ? null : p.Row.StandardGrade!.Trim(),
                    PlantGrade = string.IsNullOrWhiteSpace(p.Row.PlantGrade) ? null : p.Row.PlantGrade!.Trim(),
                    Specification = string.IsNullOrWhiteSpace(p.Row.Specification) ? null : p.Row.Specification!.Trim(),
                    ManufacturingStatus = p.Row.ManufacturingStatus,
                    ManufacturingStatusAppendix = string.IsNullOrWhiteSpace(p.Row.ManufacturingStatusAppendix) ? null : p.Row.ManufacturingStatusAppendix!.Trim(),
                    InitialQuantity = p.Row.InitialQuantity,
                    InitialWeight = p.Row.InitialWeight,
                    InboundDate = p.Date,
                    Remark = string.IsNullOrWhiteSpace(p.Row.Remark) ? null : p.Row.Remark!.Trim(),
                }).ToList();

                var result = await InventoryService.CreateFinishedInboundBatchAsync(requests);
                if (result?.Success == true)
                {
                    Snackbar.Add(result.Message, Severity.Success);
                    Navigation.NavigateTo(StagePath);
                }
                else
                {
                    Snackbar.Add(result?.Message ?? "成品入库失败", Severity.Error);
                }
            }
            else
            {
                var requests = parsedRows.Select(p => new CreateEntrustedRawInboundRequest
                {
                    OrderNo = p.OrderNo,
                    Sequence = p.Sequence,
                    MaterialForm = p.Row.MaterialForm,
                    StandardGrade = string.IsNullOrWhiteSpace(p.Row.StandardGrade) ? null : p.Row.StandardGrade!.Trim(),
                    PlantGrade = string.IsNullOrWhiteSpace(p.Row.PlantGrade) ? null : p.Row.PlantGrade!.Trim(),
                    Specification = string.IsNullOrWhiteSpace(p.Row.Specification) ? null : p.Row.Specification!.Trim(),
                    ManufacturingStatus = p.Row.ManufacturingStatus,
                    ManufacturingStatusAppendix = string.IsNullOrWhiteSpace(p.Row.ManufacturingStatusAppendix) ? null : p.Row.ManufacturingStatusAppendix!.Trim(),
                    InitialQuantity = p.Row.InitialQuantity,
                    InitialWeight = p.Row.InitialWeight,
                    InboundDate = p.Date,
                    Remark = string.IsNullOrWhiteSpace(p.Row.Remark) ? null : p.Row.Remark!.Trim(),
                }).ToList();

                var result = await InventoryService.CreateRawInboundBatchAsync(requests);
                if (result?.Success == true)
                {
                    Snackbar.Add(result.Message, Severity.Success);
                    Navigation.NavigateTo(StagePath);
                }
                else
                {
                    Snackbar.Add(result?.Message ?? "来料进库失败", Severity.Error);
                }
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    /// <summary>列表输入行模型（原料/成品共用，成品区额外用 ProcessingBatchNo）。</summary>
    public class EntrustedInboundRow
    {
        public string OrderLineNo { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public MaterialForm? MaterialForm { get; set; }
        public string? StandardGrade { get; set; }
        public string? PlantGrade { get; set; }
        public string Specification { get; set; } = string.Empty;
        public DeliveryState? ManufacturingStatus { get; set; }
        public string? ManufacturingStatusAppendix { get; set; }
        public string? ProcessingBatchNo { get; set; }
        public string PackagingNo { get; set; } = string.Empty;
        public EntrustedInboundType InboundType { get; set; } = EntrustedInboundType.Production;
        public int InitialQuantity { get; set; }
        public decimal InitialWeight { get; set; }
        public string InboundDate { get; set; } = string.Empty;
        public string? Remark { get; set; }
    }
}
