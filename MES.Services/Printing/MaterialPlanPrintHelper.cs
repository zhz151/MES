using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Materials;
using MES.Data.Entities.WorkOrder;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Exceptions;
using MES.Core.DTOs.Shared;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Services.Printing;

/// <summary>
/// 用料计划 PDF 打印模板（QuestPDF）
/// </summary>
public static class MaterialPlanPrintHelper
{
    // ==============================
    // 1. 原料采购申请单
    // ==============================
    public static byte[] GenerateSemiPlanPdf(PurchaseSemiPlan plan, WoEntity workOrder)
    {
        return CreateSemiPlanDocument(plan, workOrder).GeneratePdf();
    }

    public static Document CreateSemiPlanDocument(PurchaseSemiPlan plan, WoEntity workOrder)
    {
        return CreateBatchSemiPlanDocument(new List<(PurchaseSemiPlan, WoEntity)> { (plan, workOrder) });
    }

    // ==============================
    // 2. 成品采购申请单
    // ==============================
    public static byte[] GenerateFinishPlanPdf(PurchaseFinishedPlan plan, WoEntity workOrder)
    {
        return CreateFinishPlanDocument(plan, workOrder).GeneratePdf();
    }

    public static Document CreateFinishPlanDocument(PurchaseFinishedPlan plan, WoEntity workOrder)
    {
        return CreateBatchFinishPlanDocument(new List<(PurchaseFinishedPlan, WoEntity)> { (plan, workOrder) });
    }

    // ==============================
    // 5. 批量打印 - 原料采购汇总
    // ==============================
    public static Document CreateBatchSemiPlanDocument(List<(PurchaseSemiPlan plan, WoEntity workOrder)> items)
    {
        if (!items.Any()) throw new BusinessException("打印数据不能为空");
        var rows = items.Select(i =>
        {
            var (plan, workOrder) = i;
            return new Dictionary<string, object>
            {
                ["WorkOrderNo"] = workOrder.WorkOrderNo,
                ["PlanDate"] = plan.PlanDate.ToString("yyyy-MM-dd"),
                ["RawMaterialType"] = EnumHelper.GetDisplayName(plan.RawMaterialType),
                ["PlantGrade"] = plan.PlantGrade,
                ["RawMaterialSpec"] = plan.RawMaterialSpec,
                ["RequiredUnitWeight"] = plan.RequiredUnitWeight?.ToString("G29") is string uw ? $"{uw} kg/支" : "-",
                ["RequiredPieces"] = plan.RequiredPieces?.ToString() is string rp ? $"{rp} 支" : "-",
                ["RequiredWeight"] = $"{plan.RequiredWeight:G29} kg",
                ["InputMultiple"] = $"{plan.InputMultiple}",
                ["RequiredDate"] = plan.RequiredDate.ToString("yyyy-MM-dd"),
                ["Remark"] = plan.Remark ?? "-"
            };
        }).ToList();

        return TablePrintHelper.CreateDocument("原料采购计划", rows, new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号" },
            new() { Key = "PlanDate", Label = "计划日期" },
            new() { Key = "RawMaterialType", Label = "原料类型" },
            new() { Key = "PlantGrade", Label = "工厂牌号" },
            new() { Key = "RawMaterialSpec", Label = "原料规格" },
            new() { Key = "RequiredUnitWeight", Label = "需求单重" },
            new() { Key = "RequiredPieces", Label = "需求支数" },
            new() { Key = "RequiredWeight", Label = "需求重量" },
            new() { Key = "InputMultiple", Label = "投料制成倍" },
            new() { Key = "RequiredDate", Label = "要求到货日" },
            new() { Key = "Remark", Label = "备注" }
        });
    }

    // ==============================
    // 6. 批量打印 - 成品采购汇总
    // ==============================
    public static Document CreateBatchFinishPlanDocument(List<(PurchaseFinishedPlan plan, WoEntity workOrder)> items)
    {
        if (!items.Any()) throw new BusinessException("打印数据不能为空");
        var rows = items.Select(i =>
        {
            var (plan, workOrder) = i;
            var lengthStatusText = EnumHelper.GetDisplayName(plan.LengthStatus);
            var lengthStr = (plan.MinLength, plan.MaxLength) switch
            {
                (null, null) => lengthStatusText,
                (null, var max) => $"{lengthStatusText} ≤{max:G29}",
                (var min, null) => $"{lengthStatusText} ≥{min:G29}",
                (var min, var max) => $"{lengthStatusText} {min:G29}~{max:G29}"
            };
            return new Dictionary<string, object>
            {
                ["WorkOrderNo"] = workOrder.WorkOrderNo,
                ["PlanDate"] = plan.PlanDate.ToString("yyyy-MM-dd"),
                ["FinishOwnership"] = EnumHelper.GetDisplayName(OrderMatchHelper.ResolveByDelivery(
                    plan.DeliveryState, plan.DeliveryStateAppendix,
                    workOrder.DeliveryState, workOrder.DeliveryStateAppendix)),
                ["PlantGrade"] = plan.PlantGrade,
                ["Specification"] = plan.Specification,
                ["OdTol"] = $"-{plan.OuterDiameterNegative:G29}/+{plan.OuterDiameterPositive:G29}",
                ["WtTol"] = $"-{plan.WallThicknessNegative:G29}/+{plan.WallThicknessPositive:G29}",
                ["LengthStatus"] = lengthStatusText,
                ["LengthStr"] = lengthStr,
                ["DeliveryState"] = EnumHelper.GetDisplayName(plan.DeliveryState),
                ["DeliveryStateAppendix"] = plan.DeliveryStateAppendix ?? "-",
                ["RequiredPiece"] = plan.RequiredPiece?.ToString() is string rp ? $"{rp} 支" : "-",
                ["RequiredWeight"] = $"{plan.RequiredWeight:G29} kg",
                ["InputMultiple"] = plan.InputMultiple?.ToString() ?? "-",
                ["RequiredDate"] = plan.RequiredDate?.ToString("yyyy-MM-dd") ?? "-",
                ["Remark"] = plan.Remark ?? "-"
            };
        }).ToList();

        return TablePrintHelper.CreateDocument("成品采购计划", rows, new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号" },
            new() { Key = "PlanDate", Label = "计划日期" },
            new() { Key = "FinishOwnership", Label = "成品归属" },
            new() { Key = "PlantGrade", Label = "工厂牌号" },
            new() { Key = "Specification", Label = "规格" },
            new() { Key = "OdTol", Label = "外径公差" },
            new() { Key = "WtTol", Label = "壁厚公差" },
            new() { Key = "LengthStatus", Label = "长度状态" },
            new() { Key = "LengthStr", Label = "长度(mm)" },
            new() { Key = "DeliveryState", Label = "交货状态" },
            new() { Key = "DeliveryStateAppendix", Label = "交态附录" },
            new() { Key = "RequiredPiece", Label = "需用支数" },
            new() { Key = "RequiredWeight", Label = "需用重量" },
            new() { Key = "InputMultiple", Label = "投料制成倍" },
            new() { Key = "RequiredDate", Label = "要求到货日" },
            new() { Key = "Remark", Label = "备注" }
        });
    }

    // ==============================
    // 5. 圆棒穿孔申请单
    // ==============================
    public static byte[] GeneratePiercingPlanPdf(RoundBarPiercingPlan plan, WoEntity workOrder)
    {
        return CreatePiercingPlanDocument(plan, workOrder).GeneratePdf();
    }

    public static Document CreatePiercingPlanDocument(RoundBarPiercingPlan plan, WoEntity workOrder)
    {
        return CreateBatchPiercingPlanDocument(new List<(RoundBarPiercingPlan, WoEntity)> { (plan, workOrder) });
    }

    // ==============================
    // 9. 批量打印 - 圆棒穿孔汇总
    // ==============================
    public static Document CreateBatchPiercingPlanDocument(List<(RoundBarPiercingPlan plan, WoEntity workOrder)> items)
    {
        if (!items.Any()) throw new BusinessException("打印数据不能为空");
        var rows = items.Select(i =>
        {
            var (plan, workOrder) = i;
            return new Dictionary<string, object>
            {
                ["WorkOrderNo"] = workOrder.WorkOrderNo,
                ["PlanDate"] = plan.PlanDate.ToString("yyyy-MM-dd"),
                ["RawMaterialType"] = EnumHelper.GetDisplayName(plan.RawMaterialType),
                ["PlantGrade"] = plan.PlantGrade,
                ["RoundBarSpec"] = plan.RoundBarSpec,
                ["PiercingSpec"] = plan.PiercingSpec,
                ["RequiredUnitWeight"] = plan.RequiredUnitWeight?.ToString("G29") is string uw ? $"{uw} kg/支" : "-",
                ["RequiredPieces"] = plan.RequiredPieces?.ToString() is string rp ? $"{rp} 支" : "-",
                ["RequiredWeight"] = $"{plan.RequiredWeight:G29} kg",
                ["InputMultiple"] = $"{plan.InputMultiple}",
                ["RequiredDate"] = plan.RequiredDate.ToString("yyyy-MM-dd"),
                ["Remark"] = plan.Remark ?? "-"
            };
        }).ToList();

        return TablePrintHelper.CreateDocument("圆棒穿孔计划", rows, new List<PrintColumnDef>
        {
            new() { Key = "WorkOrderNo", Label = "工单号" },
            new() { Key = "PlanDate", Label = "计划日期" },
            new() { Key = "RawMaterialType", Label = "原料类型" },
            new() { Key = "PlantGrade", Label = "工厂牌号" },
            new() { Key = "RoundBarSpec", Label = "圆棒规格" },
            new() { Key = "PiercingSpec", Label = "穿孔规格" },
            new() { Key = "RequiredUnitWeight", Label = "需求单重" },
            new() { Key = "RequiredPieces", Label = "需求支数" },
            new() { Key = "RequiredWeight", Label = "需求重量" },
            new() { Key = "InputMultiple", Label = "投料制成倍" },
            new() { Key = "RequiredDate", Label = "要求到货日" },
            new() { Key = "Remark", Label = "备注" }
        });
    }

}
