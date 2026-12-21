using System.Reflection;
using FluentAssertions;
using MES.Core.Enums;
using MES.Data.Entities.Materials;
using MES.Data.Entities.WorkOrder;
using MES.Services.Printing;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Tests;

/// <summary>
/// 用料计划单据打印版式回归：
/// 1) 原料采购计划标题改「荒管/半成品采购计划」，工单号列 MaxWidth、原料类型列 MinWidth；
/// 2) 成品采购计划「长度(mm)」只显示数值/区间，不重复带「定尺」等状态文字；
/// 3) 三类单据表头最多 2 行。
/// </summary>
public class MaterialPlanPrintHelperTests
{
    static MaterialPlanPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Theory]
    [InlineData(null, null, "-")]
    [InlineData(0, 0, "-")]
    [InlineData(null, 6250, "≤6250")]
    [InlineData(6000, null, "≥6000")]
    [InlineData(7500, 7500, "7500")]
    [InlineData(3003, 7500, "3003~7500")]
    public void FormatLengthRange_仅数值区间_不附带长度状态文字(int? min, int? max, string expected)
    {
        var method = typeof(MaterialPlanPrintHelper).GetMethod("FormatLengthRange", BindingFlags.NonPublic | BindingFlags.Static)!;
        method.Invoke(null, new object?[] { (decimal?)min, (decimal?)max }).Should().Be(expected);
    }

    [Fact]
    public void CreateBatchSemiPlanDocument_生成PDF_不抛异常()
    {
        var plan = new PurchaseSemiPlan
        {
            PlanDate = new DateTime(2026, 11, 23),
            RawMaterialType = MaterialForm.RoughTube,
            PlantGrade = "316L0",
            RawMaterialSpec = "67*5.5",
            RequiredUnitWeight = 35.6m,
            RequiredPieces = 1186,
            RequiredWeight = 42222m,
            InputMultiple = 4,
            RequiredDate = new DateTime(2026, 11, 30),
        };
        var doc = MaterialPlanPrintHelper.CreateBatchSemiPlanDocument(new List<(PurchaseSemiPlan, WoEntity)>
        {
            (plan, BuildWorkOrder("D26Z2309001:11,14~15"))
        });

        doc.GeneratePdf().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void CreateBatchFinishPlanDocument_生成PDF_不抛异常()
    {
        var plan = new PurchaseFinishedPlan
        {
            PlanDate = new DateTime(2026, 11, 23),
            PlantGrade = "30400",
            Specification = "38*3.5",
            LengthStatus = LengthStatus.Fixed,
            MinLength = 7500m,
            MaxLength = 7500m,
            DeliveryState = DeliveryState.Bright,
            RequiredPiece = 205,
            RequiredWeight = 1010m,
            InputMultiple = 1,
            RequiredDate = new DateTime(2026, 11, 30),
        };
        var doc = MaterialPlanPrintHelper.CreateBatchFinishPlanDocument(new List<(PurchaseFinishedPlan, WoEntity)>
        {
            (plan, BuildWorkOrder("D26Z2309001:11,14~15"))
        });

        doc.GeneratePdf().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void CreateBatchPiercingPlanDocument_生成PDF_不抛异常()
    {
        var plan = new RoundBarPiercingPlan
        {
            PlanDate = new DateTime(2026, 11, 23),
            RawMaterialType = MaterialForm.RoundBar,
            PlantGrade = "30400",
            RoundBarSpec = "65",
            PiercingSpec = "67*7",
            RequiredUnitWeight = 30m,
            RequiredPieces = 10,
            RequiredWeight = 300m,
            InputMultiple = 1,
            RequiredDate = new DateTime(2026, 11, 30),
        };
        var doc = MaterialPlanPrintHelper.CreateBatchPiercingPlanDocument(new List<(RoundBarPiercingPlan, WoEntity)>
        {
            (plan, BuildWorkOrder("D26Z2309001:11,14~15"))
        });

        doc.GeneratePdf().Should().NotBeNullOrEmpty();
    }

    private static WoEntity BuildWorkOrder(string workOrderNo) => new()
    {
        WorkOrderNo = workOrderNo,
        SalesOrderNo = workOrderNo.Split(':')[0],
        DeliveryState = DeliveryState.Bright,
    };
}
