using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Enums;
using MudBlazor;

namespace MES.Blazor.Pages.Equipment;

public enum RepairExecStep { Scan, Choose, Report, Accept, Complete, Success }

public partial class RepairExecute : IDisposable
{
    [Inject] private ScanService ScanService { get; set; } = null!;
    [Inject] private RepairOrderService RepairOrderService { get; set; } = null!;
    [Inject] private EmployeeService EmployeeService { get; set; } = null!;
    [Inject] private EquipmentService EquipmentService { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private ISnackbar Snackbar { get; set; } = null!;
    [Inject] private IDialogService DialogService { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    // 步骤
    private RepairExecStep _step = RepairExecStep.Scan;

    // 扫码
    private bool _isCameraStarted;
    private string _manualInput = string.Empty;
    private string? _resolveError;

    // 设备信息
    private ScanEquipmentResolveResultDto? _equipment;

    // 该设备未完成的维修单（Pending + InProgress）
    private List<RepairOrderListDto> _pendingOrders = new();
    private string? _loadError;
    private bool _isProcessing;

    private List<RepairOrderListDto> PendingOrders =>
        _pendingOrders.Where(o => o.RepairStatus == RepairOrderStatus.Pending).ToList();

    private List<RepairOrderListDto> InProgressOrders =>
        _pendingOrders.Where(o => o.RepairStatus == RepairOrderStatus.InProgress).ToList();

    // 当前登录人
    private string _loginPerson = string.Empty;

    // 全员候选「姓名(工号)」
    private List<string> _employeeOptions = new();

    // ===== 设备二维码损坏：按「区域 + 设备名称」选择 =====
    private bool _showEquipmentPicker;
    private bool _equipmentOptionsLoaded;
    private List<EquipmentOptionDto> _equipmentOptions = new();
    private string? _areaFilter;
    private EquipmentOptionDto? _pickedEquipment;

    // ===== 报修表单 =====
    private string _reportPerson = string.Empty;
    private RepairPriority _reportPriority = RepairPriority.Normal;
    private string _faultDescription = string.Empty;
    private readonly List<ScanPhotoItem> _reportPhotos = new();

    // ===== 维修接单 =====
    private string _acceptPerson = string.Empty;

    // ===== 维修完成 =====
    private RepairOrderListDto? _completeOrder;
    private string _repairContent = string.Empty;
    private List<string> _repairPersons = new();

    // ===== 成功提示 =====
    private string _successMessage = string.Empty;
    private string? _successOrderNo;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var name = await JS.InvokeAsync<string>("eval", "(function(){ try { return localStorage.getItem('userFullName') || localStorage.getItem('userName') || ''; } catch(e){ return ''; } })()");
            _loginPerson = name ?? string.Empty;
        }
        catch
        {
            _loginPerson = string.Empty;
        }

        _reportPerson = _loginPerson;
        _acceptPerson = _loginPerson;

        await LoadEmployeesAsync();

        // 支持从查询参数 ?code=xxx 自动解析设备
        var uri = new Uri(Navigation.Uri);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var code = query["code"];
        if (!string.IsNullOrWhiteSpace(code))
        {
            await ResolveCode(code);
        }
    }

    private async Task LoadEmployeesAsync()
    {
        var response = await EmployeeService.GetAllActiveAsync();
        _employeeOptions = (response?.Data ?? new())
            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
            .Select(e => $"{e.Name}({e.Code})")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();
    }

    /// <summary>候选格式「姓名(工号)」取姓名部分</summary>
    private static string GetNamePart(string option)
    {
        var idx = option.IndexOf('(');
        return idx > 0 ? option[..idx].Trim() : option.Trim();
    }

    /// <summary>按姓名匹配「姓名(工号)」候选；匹配不到返回 null</summary>
    private string? MatchEmployeeOption(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _employeeOptions.FirstOrDefault(o =>
            string.Equals(GetNamePart(o), name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private Task<IEnumerable<string>> SearchEmployeeAsync(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Task.FromResult<IEnumerable<string>>(_employeeOptions.Take(50));

        var v = value.Trim();
        var list = _employeeOptions
            .Where(o => o.Contains(v, StringComparison.OrdinalIgnoreCase))
            .Take(50)
            .ToList();
        return Task.FromResult<IEnumerable<string>>(list);
    }

    // ==================== 扫码 / 设备解析 ====================

    private async Task StartCamera()
    {
        _isCameraStarted = true;
        _resolveError = null;
        StateHasChanged();

        try
        {
            var result = await JS.InvokeAsync<ScanResult>("window.startScanner",
                "repair-exec-scan-video", "repair-exec-scan-canvas",
                DotNetObjectReference.Create(this), "OnScanResult");
            if (result?.success == false)
            {
                _resolveError = result.error ?? "启动摄像头失败";
                _isCameraStarted = false;
                StateHasChanged();
            }
        }
        catch (Exception ex)
        {
            _resolveError = $"启动摄像头失败: {ErrorMessageHelper.ToChinese(ex)}";
            _isCameraStarted = false;
            StateHasChanged();
        }
    }

    [JSInvokable]
    public async Task OnScanResult(string code)
    {
        await StopCamera();
        await ResolveCode(code);
    }

    private async Task StopCamera()
    {
        try
        {
            await JS.InvokeVoidAsync("window.stopScanner");
        }
        catch { }
        _isCameraStarted = false;
    }

    private async Task ResolveManualInput()
    {
        if (string.IsNullOrWhiteSpace(_manualInput)) return;
        await ResolveCode(_manualInput.Trim());
    }

    private async Task ResolveCode(string code)
    {
        _resolveError = null;
        _equipment = null;

        var response = await ScanService.ResolveEquipmentAsync(code);
        if (!response.Success || response.Data == null)
        {
            _resolveError = response.Message ?? "未找到该设备，请确认设备编码正确";
            StateHasChanged();
            return;
        }

        _equipment = response.Data;
        _showEquipmentPicker = false;
        _pickedEquipment = null;
        await LoadPendingOrders();
    }

    // ==================== 设备二维码损坏：按区域 + 设备名称选择 ====================

    private async Task ToggleEquipmentPickerAsync()
    {
        _showEquipmentPicker = !_showEquipmentPicker;
        if (_showEquipmentPicker && !_equipmentOptionsLoaded)
        {
            var response = await EquipmentService.GetOptionsAsync();
            if (response.Success && response.Data != null)
            {
                _equipmentOptions = response.Data;
                _equipmentOptionsLoaded = true;
            }
            else
            {
                Snackbar.Add(response.Message ?? "获取设备列表失败", Severity.Error);
            }
        }
        StateHasChanged();
    }

    private List<string> GetAreaOptions()
    {
        return _equipmentOptions
            .Select(e => e.Location)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(l => l)
            .ToList();
    }

    private Task<IEnumerable<EquipmentOptionDto>> SearchEquipmentAsync(string value)
    {
        IEnumerable<EquipmentOptionDto> query = _equipmentOptions;

        if (!string.IsNullOrWhiteSpace(_areaFilter))
            query = query.Where(e => string.Equals(e.Location, _areaFilter, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(value))
        {
            var v = value.Trim();
            query = query.Where(e =>
                (e.EquipmentName?.Contains(v, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.EquipmentShortName?.Contains(v, StringComparison.OrdinalIgnoreCase) ?? false)
                || (e.EquipmentCode?.Contains(v, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        return Task.FromResult(query.Take(50));
    }

    private async Task OnPickedEquipmentChanged(EquipmentOptionDto? value)
    {
        _pickedEquipment = value;
        if (value != null)
        {
            await ResolveCode(value.EquipmentCode);
        }
    }

    // ==================== 待维修记录 ====================

    private async Task LoadPendingOrders()
    {
        if (_equipment == null) return;

        _loadError = null;
        _pendingOrders.Clear();
        _completeOrder = null;

        var response = await RepairOrderService.GetPendingByEquipmentAsync(_equipment.EquipmentId);
        if (!response.Success)
        {
            _loadError = response.Message ?? "查询待维修记录失败";
            StateHasChanged();
            return;
        }

        _pendingOrders = response.Data ?? new();
        _step = RepairExecStep.Choose;
        StateHasChanged();
    }

    private void GoToReport()
    {
        _reportPerson = string.IsNullOrWhiteSpace(_reportPerson) ? _loginPerson : _reportPerson;
        _reportPriority = RepairPriority.Normal;
        _faultDescription = string.Empty;
        _reportPhotos.Clear();
        _step = RepairExecStep.Report;
    }

    private void GoToAccept()
    {
        if (PendingOrders.Count == 0) return;
        _acceptPerson = string.IsNullOrWhiteSpace(_acceptPerson) ? _loginPerson : _acceptPerson;
        _step = RepairExecStep.Accept;
    }

    private void GoToComplete()
    {
        if (InProgressOrders.Count == 0) return;
        _completeOrder = null;
        _step = RepairExecStep.Complete;
    }

    private void BackToChoose()
    {
        _completeOrder = null;
        _step = RepairExecStep.Choose;
    }

    // ==================== 报修 ====================

    private Task OnReportPhotosChanged() => InvokeAsync(StateHasChanged);

    private async Task SubmitReportAsync()
    {
        if (_equipment == null) return;

        if (string.IsNullOrWhiteSpace(_reportPerson))
        {
            Snackbar.Add("请选择报修人", Severity.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_faultDescription))
        {
            Snackbar.Add("请填写故障描述", Severity.Warning);
            return;
        }

        _isProcessing = true;
        StateHasChanged();
        try
        {
            var request = new CreateRepairOrderRequest
            {
                EquipmentId = _equipment.EquipmentId,
                FaultDescription = _faultDescription.Trim(),
                Priority = _reportPriority,
                ReportPerson = _reportPerson.Trim(),
                ReportTime = DateTime.Now
            };

            var response = await RepairOrderService.CreateAsync(request);
            if (!response.Success || response.Data == null)
            {
                Snackbar.Add(response.Message ?? "报修提交失败", Severity.Error);
                return;
            }

            var order = response.Data;
            var failed = await UploadPhotosAsync(order.Id, _reportPhotos);
            if (failed > 0)
                Snackbar.Add($"有 {failed} 张照片上传失败", Severity.Warning);

            _successMessage = "维修已报修";
            _successOrderNo = order.RepairOrderNo;
            _step = RepairExecStep.Success;
        }
        catch (Exception ex)
        {
            Snackbar.Add($"报修提交失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    /// <summary>逐张上传照片（单张失败不阻断其余），返回失败张数</summary>
    private async Task<int> UploadPhotosAsync(int repairOrderId, List<ScanPhotoItem> photos)
    {
        var failed = 0;
        foreach (var photo in photos.Where(p => p.AttachmentId == null))
        {
            try
            {
                var bytes = Convert.FromBase64String(photo.Base64);
                var r = await RepairOrderService.UploadAttachmentAsync(
                    repairOrderId, bytes, photo.FileName, photo.ContentType);
                if (r.Success && r.Data != null) photo.AttachmentId = r.Data.Id;
                else failed++;
            }
            catch
            {
                failed++;
            }
        }
        return failed;
    }

    // ==================== 维修接单 ====================

    private async Task AcceptOrderAsync(RepairOrderListDto order)
    {
        if (string.IsNullOrWhiteSpace(_acceptPerson))
        {
            Snackbar.Add("请选择接单人", Severity.Warning);
            return;
        }

        _isProcessing = true;
        StateHasChanged();
        try
        {
            var request = new StartRepairRequest { AcceptPerson = _acceptPerson.Trim() };
            var response = await RepairOrderService.StartRepairAsync(order.Id, request);
            if (response.Success && response.Data != null)
            {
                _successMessage = "维修已接单";
                _successOrderNo = order.RepairOrderNo;
                _step = RepairExecStep.Success;
            }
            else
            {
                Snackbar.Add(response.Message ?? "接单失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"接单失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    // ==================== 维修完成 ====================

    private void SelectCompleteOrder(RepairOrderListDto order)
    {
        _completeOrder = order;
        _repairContent = string.Empty;

        // 维修人默认 = 扫码登录人（解析不到时回退接单人）
        var defaultPerson = MatchEmployeeOption(_loginPerson) ?? MatchEmployeeOption(order.AcceptPerson);
        _repairPersons = defaultPerson != null ? new List<string> { defaultPerson } : new List<string>();
    }

    private void OnRepairPersonsChanged(IEnumerable<string>? values)
    {
        _repairPersons = values?.ToList() ?? new List<string>();
    }

    private List<string> GetRepairPersonOptions()
    {
        var options = new List<string>(_employeeOptions);
        foreach (var p in _repairPersons)
        {
            if (!options.Contains(p, StringComparer.OrdinalIgnoreCase))
                options.Add(p);
        }
        return options;
    }

    private async Task SubmitCompleteAsync()
    {
        if (_completeOrder == null) return;
        if (string.IsNullOrWhiteSpace(_repairContent))
        {
            Snackbar.Add("请填写维修内容", Severity.Warning);
            return;
        }

        _isProcessing = true;
        StateHasChanged();
        try
        {
            var request = new CompleteRepairRequest
            {
                RepairContent = _repairContent.Trim(),
                RepairPersons = _repairPersons.Count > 0 ? _repairPersons : null
            };

            var response = await RepairOrderService.CompleteRepairAsync(_completeOrder.Id, request);
            if (response.Success && response.Data != null)
            {
                _successMessage = "维修已完成";
                _successOrderNo = _completeOrder.RepairOrderNo;
                _step = RepairExecStep.Success;
            }
            else
            {
                Snackbar.Add(response.Message ?? "完成维修失败，请重试", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"完成维修失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isProcessing = false;
            StateHasChanged();
        }
    }

    // ==================== 照片查看 ====================

    private async Task OpenPhotosAsync(RepairOrderListDto order)
    {
        var parameters = new DialogParameters
        {
            { nameof(RepairOrderPhotoDialog.RepairOrderId), order.Id },
            { nameof(RepairOrderPhotoDialog.TitleSuffix), order.EquipmentName }
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseButton = true };
        await DialogService.ShowAsync<RepairOrderPhotoDialog>("维修照片", parameters, options);
    }

    // ==================== 流程控制 ====================

    private void Rescan()
    {
        _step = RepairExecStep.Scan;
        _equipment = null;
        _resolveError = null;
        _manualInput = string.Empty;
        _pendingOrders.Clear();
        _completeOrder = null;
        _loadError = null;
        _showEquipmentPicker = false;
        _pickedEquipment = null;
    }

    private void ResetAndScanAgain()
    {
        _successMessage = string.Empty;
        _successOrderNo = null;
        Rescan();
    }

    private void GoBack()
    {
        Navigation.NavigateTo("/");
    }

    private string GetOrderBorderStyle(RepairOrderStatus? status)
    {
        var color = status == RepairOrderStatus.InProgress ? "#ff9800" : "#9e9e9e";
        return $"border-left: 3px solid {color};";
    }

    public void Dispose()
    {
        try
        {
            _ = JS.InvokeVoidAsync("window.stopScanner");
            _ = JS.InvokeVoidAsync("MES.revokeAllObjectUrls");
        }
        catch { }
    }

    // 供 razor 使用的显示入口
    private static string GetPriorityText(RepairPriority priority) => DisplayHelper.GetPriorityText(priority);
    private static Color GetPriorityColor(RepairPriority priority) => DisplayHelper.GetPriorityColor(priority);
    private static string GetStatusText(RepairOrderStatus status) => DisplayHelper.GetRepairOrderStatusText(status);
    private static Color GetStatusColor(RepairOrderStatus status) => DisplayHelper.GetRepairOrderStatusColor(status);
}

/// <summary>
/// 扫码结果（匹配 scanner.js 返回值）
/// </summary>
public class ScanResult
{
    public bool success { get; set; }
    public string? data { get; set; }
    public string? error { get; set; }
}
