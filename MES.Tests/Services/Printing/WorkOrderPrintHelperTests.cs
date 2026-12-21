using FluentAssertions;
using MES.Services.Printing;
using QuestPDF.Infrastructure;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Tests.Services.Printing;

/// <summary>
/// 工单详情卡打印版式回归：
/// 1) 单工单恒 1 页；
/// 2) 批量打印改为按订单流式分页（ShowEntire 包裹卡片，卡片整体不跨页），不再「每页 2 个」硬分页；
/// 3) 「明细」整行跨 2 列（ColumnSpan），长明细正常渲染。
/// </summary>
public class WorkOrderPrintHelperTests
{
    static WorkOrderPrintHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void GeneratePdf_单工单_一页()
    {
        var pdf = WorkOrderPrintHelper.GeneratePdf(BuildWorkOrder("D26Z2200001:1", null));

        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GeneratePdf_超长明细_可正常渲染()
    {
        // 真库最长样本：32 项次 / 592 字符（整行跨列后约 12 行）
        var pdf = WorkOrderPrintHelper.GeneratePdf(BuildWorkOrder("D26Z2200001:1", BuildDetail(32)));

        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GenerateBatchPdf_短明细两个工单_流式排在同一页()
    {
        var list = new List<WoEntity>
        {
            BuildWorkOrder("D26Z2200001:1", null),
            BuildWorkOrder("D26Z2200001:2", null),
        };

        var pdf = WorkOrderPrintHelper.GenerateBatchPdf("D26Z2200001", list);

        PrintTestAssets.CountPdfPages(pdf).Should().Be(1);
    }

    [Fact]
    public void GenerateBatchPdf_长明细三个工单_卡片整体不跨页()
    {
        var list = new List<WoEntity>
        {
            BuildWorkOrder("D26Z2200001:1", BuildDetail(32)),
            BuildWorkOrder("D26Z2200001:2", BuildDetail(32)),
            BuildWorkOrder("D26Z2200001:3", BuildDetail(32)),
        };

        var pdf = WorkOrderPrintHelper.GenerateBatchPdf("D26Z2200001", list);

        // 长明细卡片超过半页 → ShowEntire 使每页只放 1 张，3 张卡片 = 3 页（旧版按每页 2 个硬分页）
        PrintTestAssets.CountPdfPages(pdf).Should().Be(3);
    }

    [Fact]
    public void GenerateMultiBatchPdf_两个订单分组_各自独立流式分页()
    {
        var list = new List<WoEntity>
        {
            BuildWorkOrder("D26Z2200001:1", null),
            BuildWorkOrder("D26Z2200002:1", null),
        };

        var pdf = WorkOrderPrintHelper.GenerateMultiBatchPdf(list);

        // 每个订单组一个 Page 容器 → 各占 1 页
        PrintTestAssets.CountPdfPages(pdf).Should().Be(2);
    }

    private static WoEntity BuildWorkOrder(string workOrderNo, string? itemDetails) => new()
    {
        WorkOrderNo = workOrderNo,
        SalesOrderNo = workOrderNo.Split(':')[0],
        OrderItemIds = "1",
        Salesman = "杨建平",
        CustomerShortName = "中原油田",
        SignDate = new DateTime(2026, 2, 9),
        DeliveryDate = new DateTime(2026, 3, 9),
        DeliveryStateAppendix = "冷拔",
        StandardGrade = "20#",
        StandardCode = "GB/T 8163",
        PlantGrade = "20G",
        Specification = "60*5",
        MaxLength = 8000,
        TotalQuantity = 65,
        TotalMeters = 780,
        TotalWeight = 12345.6m,
        TotalItemCount = itemDetails == null ? 1 : 32,
        ItemDetails = itemDetails,
    };

    private static string BuildDetail(int count)
    {
        var parts = new List<string>(count);
        for (var i = 3; i < 3 + count; i++)
            parts.Add($"#{i}-{12000.66 + i * 3.21:F2}mm,65支");
        return string.Join("；", parts) + "；";
    }
}
