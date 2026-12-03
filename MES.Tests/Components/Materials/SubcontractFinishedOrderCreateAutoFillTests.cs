using System.Reflection;
using Bunit;
using FluentAssertions;
using MES.Blazor.Pages.Materials;
using MES.Blazor.Services;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Models;

namespace MES.Tests.Components;

/// <summary>
/// 委外制成品单新建页「工单号 / 发出形态」自动填充规则测试：
/// 1) 发出物料 6 字段取该工单在对应库房的剩余库存，按「牌号+规格+制造状态+制态附录」归组、取剩余重量最大组；
/// 2) 成品管只取临界成品（OrderMatch == Critical）；
/// 3) 取不到库存时保持原值（留空手填）；
/// 4) 回收目标 3 字段取工单的成品规格/交货状态/交态附录。
/// </summary>
public class SubcontractFinishedOrderCreateAutoFillTests : TestBase
{
    private const int RawWarehouseId = 2;
    private const int SemiWarehouseId = 3;
    private const int FgWarehouseId = 6;
    private const string WorkOrderNo = "WO-AUTOFILL-1";

    public SubcontractFinishedOrderCreateAutoFillTests()
    {
        RegisterServices(
            typeof(SubcontractFinishedOrderService),
            typeof(SupplierService),
            typeof(WarehouseService),
            typeof(InventoryService),
            typeof(WorkOrderService),
            typeof(DictValueDefinitionService));

        ConfigureResponse("/api/supplier/active",
            new ApiResponse<List<SupplierProfileDto>> { Success = true, Code = 200, Data = new() });

        ConfigureResponse("/api/warehouse/all", new ApiResponse<List<WarehouseDto>>
        {
            Success = true,
            Code = 200,
            Data = new()
            {
                new() { Id = 1, Code = "ROUNDBAR", Name = "圆棒库" },
                new() { Id = RawWarehouseId, Code = "RAW", Name = "荒管库" },
                new() { Id = SemiWarehouseId, Code = "SEMI", Name = "半成品库" },
                new() { Id = 4, Code = "WIP", Name = "余料库" },
                new() { Id = FgWarehouseId, Code = "FG", Name = "订单成品区" }
            }
        });

        ConfigureEmptyResponse("/api/dict-value-definition/enabled-values");

        ConfigureResponse("/api/workorder/by-workorder-no", new ApiResponse<WorkOrderDetailDto>
        {
            Success = true,
            Code = 200,
            Data = new WorkOrderDetailDto
            {
                WorkOrderNo = WorkOrderNo,
                Specification = "φ25×2",
                DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                DeliveryStateAppendix = "U型管"
            }
        });
    }

    [Fact]
    public async Task ApplyAutoFillAsync_同组多批次按剩余重量最大组填充并合计支数重量()
    {
        ConfigureInventory(new List<InventoryBatchDto>
        {
            // A 组：三批次同「牌号+规格+制造状态+无附录」，合计 60 支 / 600 kg
            MakeItem(SemiWarehouseId, "304", "φ57×3.5", DeliveryState.Bright, null, 10, 100m),
            MakeItem(SemiWarehouseId, "304", "φ57×3.5", DeliveryState.Bright, null, 20, 200m),
            MakeItem(SemiWarehouseId, "304", "φ57×3.5", DeliveryState.Bright, null, 30, 300m),
            // B 组：另一附录，重量更小，不应被选中
            MakeItem(SemiWarehouseId, "304", "φ57×3.5", DeliveryState.Bright, "外抛光", 5, 50m)
        });

        var (cut, row) = await RenderAndGetFirstRowAsync();
        SetProp(row, "WorkOrderNo", WorkOrderNo);
        SetProp(row, "OutMaterialForm", MaterialForm.SemiFinished);

        await InvokeApplyAutoFillAsync(cut, row, includeRecoveryTarget: true);

        GetProp<string>(row, "OutPlantGrade").Should().Be("304");
        GetProp<string>(row, "OutSpecification").Should().Be("φ57×3.5");
        GetProp<DeliveryState?>(row, "OutManufacturingStatus").Should().Be(DeliveryState.Bright);
        GetProp<string?>(row, "OutManufacturingStatusAppendix").Should().BeNull();
        GetProp<string>(row, "OutQuantityStr").Should().Be("60");
        GetProp<string>(row, "OutWeightStr").Should().Be("600");

        // 回收目标取工单
        GetProp<string>(row, "TargetSpecification").Should().Be("φ25×2");
        GetProp<DeliveryState?>(row, "TargetManufacturingStatus").Should().Be(DeliveryState.SolutionAnnealedAndPickled);
        GetProp<string?>(row, "TargetManufacturingStatusAppendix").Should().Be("U型管");
    }

    [Fact]
    public async Task ApplyAutoFillAsync_成品管只取临界成品_非临界被排除()
    {
        ConfigureInventory(new List<InventoryBatchDto>
        {
            // Order 档（与工单交态一致）剩余重量更大，但必须被排除
            MakeItem(FgWarehouseId, "304L", "φ32×2", DeliveryState.Bright, null, 200, 2000m, OrderMatch.Order),
            // Critical 档才是目标
            MakeItem(FgWarehouseId, "316L", "φ32×2", DeliveryState.Hard, "U型管", 30, 300m, OrderMatch.Critical)
        });

        var (cut, row) = await RenderAndGetFirstRowAsync();
        SetProp(row, "WorkOrderNo", WorkOrderNo);
        SetProp(row, "OutMaterialForm", MaterialForm.Finished);

        await InvokeApplyAutoFillAsync(cut, row, includeRecoveryTarget: false);

        GetProp<string>(row, "OutPlantGrade").Should().Be("316L");
        GetProp<DeliveryState?>(row, "OutManufacturingStatus").Should().Be(DeliveryState.Hard);
        GetProp<string?>(row, "OutManufacturingStatusAppendix").Should().Be("U型管");
        GetProp<string>(row, "OutQuantityStr").Should().Be("30");
        GetProp<string>(row, "OutWeightStr").Should().Be("300");
    }

    [Fact]
    public async Task ApplyAutoFillAsync_取不到库存时保持原值不覆盖()
    {
        ConfigureInventory(new List<InventoryBatchDto>());

        var (cut, row) = await RenderAndGetFirstRowAsync();
        SetProp(row, "WorkOrderNo", WorkOrderNo);
        SetProp(row, "OutMaterialForm", MaterialForm.SemiFinished);
        SetProp(row, "OutPlantGrade", "原牌号");
        SetProp(row, "OutSpecification", "原规格");
        SetProp(row, "OutWeightStr", "123");

        await InvokeApplyAutoFillAsync(cut, row, includeRecoveryTarget: false);

        GetProp<string>(row, "OutPlantGrade").Should().Be("原牌号");
        GetProp<string>(row, "OutSpecification").Should().Be("原规格");
        GetProp<string>(row, "OutWeightStr").Should().Be("123");
    }

    // ================= 辅助 =================

    private void ConfigureInventory(List<InventoryBatchDto> items)
    {
        ConfigureResponse("/api/inventory/list", new ApiResponse<PagedResult<InventoryBatchDto>>
        {
            Success = true,
            Code = 200,
            Data = new PagedResult<InventoryBatchDto>
            {
                Items = items,
                TotalCount = items.Count,
                PageIndex = 1,
                PageSize = 1000
            }
        });
    }

    private static InventoryBatchDto MakeItem(
        int warehouseId, string plantGrade, string spec, DeliveryState? state, string? appendix,
        int quantity, decimal weight, OrderMatch? orderMatch = null) => new()
        {
            Id = Guid.NewGuid().GetHashCode(),
            WarehouseId = warehouseId,
            PlantGrade = plantGrade,
            Specification = spec,
            ManufacturingStatus = state,
            ManufacturingStatusAppendix = appendix,
            RemainingQuantity = quantity,
            RemainingWeight = weight,
            OrderMatch = orderMatch
        };

    private async Task<(IRenderedComponent<SubcontractFinishedOrderCreate> Cut, object Row)> RenderAndGetFirstRowAsync()
    {
        var cut = RenderPage<SubcontractFinishedOrderCreate>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        var field = typeof(SubcontractFinishedOrderCreate)
            .GetField("_rows", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var rows = (System.Collections.IList)field.GetValue(cut.Instance)!;
        rows.Count.Should().BeGreaterThan(0);
        return (cut, rows[0]!);
    }

    private static Task InvokeApplyAutoFillAsync(
        IRenderedComponent<SubcontractFinishedOrderCreate> cut, object row, bool includeRecoveryTarget)
    {
        var method = typeof(SubcontractFinishedOrderCreate)
            .GetMethod("ApplyAutoFillAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return cut.InvokeAsync(() => (Task)method.Invoke(cut.Instance, new[] { row, (object)includeRecoveryTarget })!);
    }

    private static void SetProp(object row, string name, object? value)
        => row.GetType().GetProperty(name)!.SetValue(row, value);

    private static T GetProp<T>(object row, string name)
        => (T)row.GetType().GetProperty(name)!.GetValue(row)!;
}
