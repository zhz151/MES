using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.StandardRegister;
using MES.Core.Models;

namespace MES.Blazor.Pages.StandardRegister;

public partial class StandardInspectionRequirementCreate
{
    private bool _isSaving;
    private readonly CreateStandardInspectionRequirementRequest _model = new();

    // ========== 近似标准 ==========

    private int _nearStandardId;
    private List<StandardInspectionRequirementDto> _standardOptions = new();

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var result = await StandardInspectionRequirementService.GetPagedAsync(new QueryParams
            {
                PageIndex = 1,
                PageSize = 5000,
                SortBy = "StandardNo",
                IsDescending = false
            });
            if (result.Success && result.Data != null)
            {
                _standardOptions = result.Data.Items
                    .OrderBy(x => x.StandardNo, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
        catch { }
    }

    /// <summary>
    /// 选中近似标准后复制除标准号外全部检验项字段（标准号不自动填充，填充后可再改）
    /// </summary>
    private void OnNearStandardSelected(int id)
    {
        if (id <= 0) return;
        var src = _standardOptions.FirstOrDefault(x => x.Id == id);
        if (src == null) return;

        _model.ChemicalComposition = src.ChemicalComposition;
        _model.HydrostaticTest = src.HydrostaticTest;
        _model.EddyCurrent = src.EddyCurrent;
        _model.UltrasonicTest = src.UltrasonicTest;
        _model.RadiographicTest = src.RadiographicTest;
        _model.HardnessRockwell = src.HardnessRockwell;
        _model.HardnessBrinell = src.HardnessBrinell;
        _model.HardnessVickers = src.HardnessVickers;
        _model.TensileRoomTemp = src.TensileRoomTemp;
        _model.TensileHighTemp = src.TensileHighTemp;
        _model.WeldJointTensile = src.WeldJointTensile;
        _model.ImpactTest = src.ImpactTest;
        _model.WeldJointImpact = src.WeldJointImpact;
        _model.FlatteningTest = src.FlatteningTest;
        _model.FlaringTest = src.FlaringTest;
        _model.ExpandingTest = src.ExpandingTest;
        _model.BendTest = src.BendTest;
        _model.WeldJointBend = src.WeldJointBend;
        _model.GrainSize = src.GrainSize;
        _model.IntergranularCorrosion = src.IntergranularCorrosion;
        _model.PittingCorrosion = src.PittingCorrosion;
        _model.FerriteContent = src.FerriteContent;
        _model.Macrostructure = src.Macrostructure;
    }

    private string? ValidateStandardNo(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "标准号不能为空";
        return null;
    }

    private async Task SaveAsync()
    {
        if (_isSaving) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(_model.StandardNo))
            errors.Add("标准号不能为空");
        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _isSaving = true;
        StateHasChanged();

        try
        {
            var result = await StandardInspectionRequirementService.CreateAsync(_model);
            if (result.Success)
            {
                Snackbar.Add("创建成功", Severity.Success);
                Navigation.NavigateTo("/standard-inspection-requirements");
            }
            else
            {
                Snackbar.Add(result.Message ?? "创建失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"创建失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    private void Cancel()
    {
        Navigation.NavigateTo("/standard-inspection-requirements");
    }
}
