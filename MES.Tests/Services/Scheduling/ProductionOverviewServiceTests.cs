using FluentAssertions;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Scheduling;
using MES.Core.Enums;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.WorkOrder;
using MES.Services.Scheduling;
using MES.Tests.Tests;
using Moq;

namespace MES.Tests.Services.Scheduling;

/// <summary>
/// 订单负荷总量（原「负载总览」）测试：行重排（原料锁定-完善用料-原料类/执行用料-原料类/执行用料-成购类/原料锁定汇总/生产工段/生产汇总/成检/成检汇总/整体完工预计）、
/// 完善用料-原料类 = 全部完善用料工单的粗略补料量（2026-12 改版：工单总重 × 投料倍率 × Max(0, 1.05 − 估算投料总比/100)，不分未计划/已计划）、
/// 执行用料-原料类 = 执行用料工单的原料侧未购量 + 在途量（2026-12 改版：不再含完善档已计划）、
/// 执行用料-成购类 = 执行档 + 完善档部分/满足/超量的成品未购量 + 成品在途量、待产量列删除、
/// 类别汇总行（原料/生产/成检小计）：生产汇总按批次去重（未产+在产），区别于工段行按节点匹配的重复统计。
/// </summary>
public class ProductionOverviewServiceTests : TestBase
{
    // 段落日产（2026-12 合并机台组后）测试固定段落集：荒管抛光 + 7 个冷轧/冷拔生产模式逐行。
    // 行索引：原料 4 行(0-3) 之后 [4]=荒管抛光、[5]=冷轧110、[6]=冷轧60、[7]=冷轧50、[8]=冷轧30、
    // [9]=冷轧20、[10]=三辊冷轧、[11]=冷拔、[12]=生产汇总、[13]=成检、[14]=成检汇总、[15]=整体完工、[16-18]=订单交期负荷。
    private static List<SectionParagraphConfigDto> BuildParagraphs()
    {
        var list = new List<SectionParagraphConfigDto>
        {
            new() { Id = 1, ParagraphName = "荒管抛光", ParagraphKey = SectionKeys.OuterPolish, CategoryType = ParagraphCategoryTypes.Section, DisplayOrder = 0, DailyFlowTarget = null },
        };
        var modes = new (string Key, string Name)[]
        {
            (ProcessKeys.ColdRoll110, "冷轧110"),
            (ProcessKeys.ColdRoll60, "冷轧60"),
            (ProcessKeys.ColdRoll50, "冷轧50"),
            (ProcessKeys.ColdRoll30, "冷轧30"),
            (ProcessKeys.ColdRoll20, "冷轧20"),
            (ProcessKeys.ThreeRollColdRoll, "三辊冷轧"),
            (ProcessKeys.ColdDraw, "冷拔"),
        };
        var order = 1;
        foreach (var (key, name) in modes)
        {
            list.Add(new SectionParagraphConfigDto
            {
                Id = order + 1,
                ParagraphName = name,
                ParagraphKey = key,
                CategoryType = ParagraphCategoryTypes.Cold,
                DisplayOrder = order++,
                DailyFlowTarget = null,
                // 有向替代：50 可被 60 代产、20 可被 30 代产
                SubstituteByMode = key == ProcessKeys.ColdRoll50 ? ProcessKeys.ColdRoll60
                    : key == ProcessKeys.ColdRoll20 ? ProcessKeys.ColdRoll30
                    : null,
            });
        }
        return list;
    }

    private ProductionOverviewService CreateService(AppDbContext ctx, List<FinalInspectionPlanDto>? kanban = null)
    {
        var configMock = new Mock<IConfigParameterService>();
        configMock.Setup(x => x.GetConfigMapAsync(It.IsAny<string>()))
            .ReturnsAsync(new Dictionary<string, decimal>());
        var paragraphMock = new Mock<ISectionParagraphConfigService>();
        paragraphMock.Setup(x => x.GetSettingsAsync()).ReturnsAsync(BuildParagraphs());
        var fiMock = new Mock<IInspectionBoardQueryService>();
        fiMock.Setup(x => x.GetKanbanAsync())
            .ReturnsAsync(kanban ?? new List<FinalInspectionPlanDto>());
        return new ProductionOverviewService(ctx, configMock.Object, paragraphMock.Object, fiMock.Object);
    }

    private static OverviewRowDto RowBySection(ProductionOverviewDto result, string section)
        => result.Rows.Single(r => r.Section == section);

    private static WorkOrderExecutionSummary SeedSummary(AppDbContext ctx, string workOrderNo,
        int scheduleStage, decimal totalWeight = 0m,
        decimal finishPlanWeight = 0m, decimal finishInWeight = 0m,
        decimal inputWeight = 0m, decimal flowOutputRatio = 0m,
        string? rawMaterialLockRemark = null,
        DateTime? deliveryDate = null, DateTime? estimatedProcessCompletionDate = null,
        // 非 0 即表示「非单一成品采购」工单（不被待投料口径排除）；默认 0 = 模拟纯成品外购单
        decimal piercingPlanWeight = 0m,
        // 其余字段（用料计划态 MaterialPlanStatus / 「原料未至」分解所需的计划与到位量）按需覆写
        Action<WorkOrderExecutionSummary>? configure = null)
    {
        var s = new WorkOrderExecutionSummary
        {
            PiercingPlanWeight = piercingPlanWeight,
            WorkOrderNo = workOrderNo,
            Salesman = "业务员",
            CustomerShortName = "客户",
            SettlementMethod = "Theoretical",
            SalesOrderNo = "SO001",
            MaterialName = "无缝管",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "219*8",
            LengthStatus = "Fixed",
            DeliveryDate = deliveryDate ?? DateTime.Today,
            EstimatedProcessCompletionDate = estimatedProcessCompletionDate,
            ScheduleStage = scheduleStage,
            TotalWeight = totalWeight,
            FinishPlanWeight = finishPlanWeight,
            FinishInWeight = finishInWeight,
            InputWeight = inputWeight,
            FlowOutputRatio = flowOutputRatio,
            RawMaterialLockRemark = rawMaterialLockRemark,
        };
        configure?.Invoke(s);
        ctx.Set<WorkOrderExecutionSummary>().Add(s);
        return s;
    }

    private static ProductionBatch SeedBatch(AppDbContext ctx, string batchNo,
        BatchStatus status, int currentValidWeight, DateTime? deliveryDate = null,
        string? workOrderNo = null, int? theoreticalOutputWeight = null,
        OrderMatch? manufacturingItem = null, string? specification = null)
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "不锈钢管",
            PlantGrade = "304",
            Specification = specification ?? "219*8",
            Status = status,
            ProductionType = "Internal",
            ManufacturingItem = manufacturingItem ?? OrderMatch.Order,
            WorkOrderNo = workOrderNo ?? "WO-B1",
            SalesOrderNo = "SO-B1",
            Salesman = "张三",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 14976",
            DeliveryState = "Hard",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "无",
            SignDate = DateTime.Today,
            DeliveryDate = deliveryDate ?? DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.3m,
            WallThicknessPositive = 0.3m,
            TotalQuantity = 100,
            TotalMeters = 1000m,
            TotalWeight = 5000m,
            TotalItemCount = 1,
            CurrentValidWeight = currentValidWeight,
            TheoreticalOutputWeight = theoreticalOutputWeight
        };
        ctx.ProductionBatches.Add(batch);
        return batch;
    }

    private static void SeedProcessGroup(AppDbContext ctx, ProductionBatch batch, int seq, string processName, int? outerPolish = null, string? manufacturingSpec = null, int? coldRollDraw = null)
    {
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            SequenceNumber = seq,
            ProcessName = processName,
            OuterPolish = outerPolish,
            ManufacturingSpec = manufacturingSpec,
            ColdRolling = coldRollDraw
        });
    }

    [Fact]
    public async Task GetOverviewAsync_行序_原料生产成检随后_整体完工预计_订单交期负荷最后()
    {
        using var ctx = CreateDbContext();
        SeedSummary(ctx, "WO-D1", 2, totalWeight: 10000m, finishPlanWeight: 2000m, finishInWeight: 0m,
            inputWeight: 1000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan);
        SeedSummary(ctx, "WO-D2", 2, totalWeight: 5000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 500m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan);
        SeedSummary(ctx, "WO-A", 2, totalWeight: 8000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 0m, flowOutputRatio: 50m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.QualityReplenish);
        SeedSummary(ctx, "WO-X", 3, totalWeight: 2000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        result.Rows.Should().HaveCount(19);
        // 行 1: 完善用料-原料类（序号 1-1）
        result.Rows[0].Seq.Should().Be(1);
        result.Rows[0].Category.Should().Be("原料锁定");
        result.Rows[0].Section.Should().Be("完善用料-原料类");
        result.Rows[0].CategoryNo.Should().Be(1);
        result.Rows[0].RowNo.Should().Be(1);
        // 行 2: 执行用料-原料类（序号 1-2）
        result.Rows[1].Seq.Should().Be(2);
        result.Rows[1].Category.Should().Be("原料锁定");
        result.Rows[1].Section.Should().Be("执行用料-原料类");
        result.Rows[1].CategoryNo.Should().Be(1);
        result.Rows[1].RowNo.Should().Be(2);
        // 行 3: 执行用料-成购类（序号 1-3）
        result.Rows[2].Seq.Should().Be(3);
        result.Rows[2].Category.Should().Be("原料锁定");
        result.Rows[2].Section.Should().Be("执行用料-成购类");
        result.Rows[2].CategoryNo.Should().Be(1);
        result.Rows[2].RowNo.Should().Be(3);
        // 行 4: 原料锁定汇总（序号留空）
        result.Rows[3].Seq.Should().Be(4);
        result.Rows[3].Category.Should().Be("原料锁定");
        result.Rows[3].Section.Should().Be("汇总");
        result.Rows[3].IsSummary.Should().BeTrue();
        // 行 5-12: 生产工段（荒管抛光 + 7 个冷轧/冷拔生产模式，序号 2-1~2-8）
        result.Rows[4].Seq.Should().Be(5);
        result.Rows[4].Category.Should().Be("投料-在产");
        result.Rows[4].CategoryNo.Should().Be(2);
        result.Rows[4].RowNo.Should().Be(1);
        for (int i = 5; i <= 11; i++)
        {
            result.Rows[i].Seq.Should().Be(i + 1);
            result.Rows[i].CategoryNo.Should().Be(2);
            result.Rows[i].RowNo.Should().Be(i - 3);
        }
        // 行 13: 生产汇总
        result.Rows[12].Seq.Should().Be(13);
        result.Rows[12].Category.Should().Be("投料-在产");
        result.Rows[12].Section.Should().Be("汇总");
        result.Rows[12].IsSummary.Should().BeTrue();
        // 行 14: 成检（序号 3-1）/ 行 15: 成检汇总（序号留空）
        result.Rows[13].Seq.Should().Be(14);
        result.Rows[13].Category.Should().Be("投料-成检");
        result.Rows[13].CategoryNo.Should().Be(3);
        result.Rows[13].RowNo.Should().Be(1);
        result.Rows[14].Seq.Should().Be(15);
        result.Rows[14].Category.Should().Be("投料-成检");
        result.Rows[14].Section.Should().Be("汇总");
        result.Rows[14].IsSummary.Should().BeTrue();
        // 行 16: 整体完工预计（序号 4-0）
        result.Rows[15].Seq.Should().Be(16);
        result.Rows[15].Category.Should().Be("整体完工预计");
        result.Rows[15].CategoryNo.Should().Be(4);
        result.Rows[15].RowNo.Should().Be(0);
        // 行 17-19: 订单延期-原料/在产/成检（序号 5-1/5-2/5-3，日期桶格仅显示副值）
        result.Rows[16].Seq.Should().Be(17);
        result.Rows[16].Category.Should().Be("订单交期负荷");
        result.Rows[16].Section.Should().Be("订单延期-原料");
        result.Rows[16].CategoryNo.Should().Be(5);
        result.Rows[16].RowNo.Should().Be(1);
        result.Rows[16].SubValuePrefix.Should().Be("待料");
        result.Rows[16].DateBucketSubOnly.Should().BeTrue();
        result.Rows[17].Seq.Should().Be(18);
        result.Rows[17].Category.Should().Be("订单交期负荷");
        result.Rows[17].Section.Should().Be("订单延期-在产");
        result.Rows[17].CategoryNo.Should().Be(5);
        result.Rows[17].RowNo.Should().Be(2);
        result.Rows[17].SubValuePrefix.Should().Be("在产");
        result.Rows[17].DateBucketSubOnly.Should().BeTrue();
        result.Rows[18].Seq.Should().Be(19);
        result.Rows[18].Category.Should().Be("订单交期负荷");
        result.Rows[18].Section.Should().Be("订单延期-成检");
        result.Rows[18].CategoryNo.Should().Be(5);
        result.Rows[18].RowNo.Should().Be(3);
        result.Rows[18].SubValuePrefix.Should().Be("在检");
        result.Rows[18].DateBucketSubOnly.Should().BeTrue();
    }

    [Fact]
    public async Task GetOverviewAsync_完善用料单行_全部完善档工单粗略补料量_不分未计划与已计划()
    {
        using var ctx = CreateDbContext();
        // 2026-12 改版：完善用料收敛为单行 = 工单总重 × 投料倍率 × Max(0, 1.05 − 估算投料总比/100)，不门控；
        // 夹具各单估算投料总比均为 0 → 系数 1.1 × 1.05 = 1.155
        // WO-D1 未计划 10000×1.155=11550、WO-D2 部分 5000×1.155=5775、WO-D3 满足 5000×1.155=5775 → 合计 23100kg → 23 吨
        // 注：piercingPlanWeight>0 → 非「单一成品采购」，待投料口径不排除（否则整单不计）
        SeedSummary(ctx, "WO-D1", 2, totalWeight: 10000m, finishPlanWeight: 2000m, finishInWeight: 0m,
            inputWeight: 1000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan, piercingPlanWeight: 5000m);
        SeedSummary(ctx, "WO-D2", 2, totalWeight: 5000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 500m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan,
            configure: s => s.MaterialPlanStatus = (int)MaterialPlanStatus.Partial);
        // 满足档（原「已计划」）在本行不再单列，与未计划/部分同落「完善用料-原料类」，避免重复计量
        SeedSummary(ctx, "WO-D3", 2, totalWeight: 5000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 0m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan, piercingPlanWeight: 5000m,
            configure: s => s.MaterialPlanStatus = (int)MaterialPlanStatus.Satisfied);
        // A质量补料不计入（2026-09-17 用户拍板：本页不展示该档）
        SeedSummary(ctx, "WO-A", 2, totalWeight: 8000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 0m, flowOutputRatio: 50m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.QualityReplenish);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        var row = result.Rows[0];
        row.PendingPlanTons.Should().Be(23m);           // (11550+5775+5775)/1000=23.1 → 23
        row.TotalRemainingTons.Should().BeNull();       // 待产量（待投料量）已删除
        row.InProcurementTons.Should().BeNull();
    }

    [Fact]
    public async Task GetOverviewAsync_执行用料原料类_未购与在途分解_成购行取成品未购与在途()
    {
        using var ctx = CreateDbContext();
        // WO-C1 原料全在途：计划 10000 全部委外下单、到货 4000 → 原料未至 6000、未购 0 → 在途 6000
        SeedSummary(ctx, "WO-C1", 2, totalWeight: 6000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan,
            piercingPlanWeight: 10000m,
            configure: s => { s.PiercingSubOutWeight = 10000m; s.PiercingSubInWeight = 4000m; });
        // WO-C2 未购与在途各半：计划 10000、下单 3000、到货 1000 → 未购 7000、原料未至 9000 → 在途 2000
        SeedSummary(ctx, "WO-C2", 2, totalWeight: 6000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan,
            piercingPlanWeight: 10000m,
            configure: s => { s.PiercingSubOutWeight = 3000m; s.PiercingSubInWeight = 1000m; });
        // WO-C3 原料到位、成品在途：原料未至 0；成品计划 3000 已下单 3000 到货 1000 → 成品在途 2000
        SeedSummary(ctx, "WO-C3", 2, totalWeight: 5000m, finishPlanWeight: 3000m, finishInWeight: 1000m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan, piercingPlanWeight: 5000m,
            configure: s => { s.PiercingSubOutWeight = 5000m; s.PiercingSubInWeight = 5000m; s.FinishOrderWeight = 3000m; });
        // WO-D1 完善档「已计划」在本行（单行）也计入：工单总重 6000 × 1.155 = 6930kg（不门控，不再落「执行用料-原料类」）
        SeedSummary(ctx, "WO-D1", 2, totalWeight: 6000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan,
            piercingPlanWeight: 6000m,
            configure: s => { s.MaterialPlanStatus = (int)MaterialPlanStatus.Satisfied; s.PiercingSubOutWeight = 6000m; s.PiercingSubInWeight = 2000m; });
        // WO-D2 完善档「未计划」也落行 1：工单总重 10000 × 1.155 = 11550kg
        SeedSummary(ctx, "WO-D2", 2, totalWeight: 10000m, finishPlanWeight: 2000m, finishInWeight: 0m,
            inputWeight: 1000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan, piercingPlanWeight: 5000m);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 行 1 完善用料-原料类 = 全部完善档工单粗略补料量 = 6930 + 11550 = 18480kg → 18 吨
        result.Rows[0].PendingPlanTons.Should().Be(18m);
        // 行 2 执行用料-原料类 = 仅执行档(6000+9000+0) = 15000kg → 15 吨（完善档已归行 1，不再重复计量）
        result.Rows[1].PendingPlanTons.Should().BeNull();
        result.Rows[1].InProcurementTons.Should().Be(15m);
        // 行 3 执行用料-成购类 = 成品未购量 0 + 成品在途量 2000kg → 2 吨（与行 2 互补不重复）
        result.Rows[2].InProcurementTons.Should().Be(2m);
    }

    [Fact]
    public async Task GetOverviewAsync_单一成品采购单_不进原料类_只进成购行()
    {
        using var ctx = CreateDbContext();
        // 纯成购单（其余 6 类计划量全 ≤0）→ 待投料口径整单排除，不计入 1-1/1-2，只计入 1-3
        // 成品在途 = 已下单 3000 − 已到货 0 = 3000kg → 3 吨
        SeedSummary(ctx, "WO-P1", 2, totalWeight: 4000m, finishPlanWeight: 3000m, finishInWeight: 0m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan,
            configure: s => s.FinishOrderWeight = 3000m);
        // 普通执行计划单（有穿孔计划量 → 非单一成品采购）：计划 5000 全部下单未到 → 原料未至 5000 → 在途 5000
        SeedSummary(ctx, "WO-C1", 2, totalWeight: 5000m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan,
            piercingPlanWeight: 5000m,
            configure: s => { s.PiercingSubOutWeight = 5000m; s.PiercingSubInWeight = 0m; });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 1-2 执行用料-原料类 = 仅普通单原料未至 5000kg → 5 吨（纯成购单已整单排除）
        result.Rows[1].InProcurementTons.Should().Be(5m);
        // 1-3 执行用料-成购类 = 纯成购单成品在途 3000kg → 3 吨
        result.Rows[2].InProcurementTons.Should().Be(3m);
        // 汇总待落实量 = 5 + 3 = 8 吨（两行互斥不重复）
        result.Rows[3].InProcurementTons.Should().Be(8m);
    }

    [Fact]
    public async Task GetOverviewAsync_完善计划行日期桶_按D完善计划工单交货日期分布()
    {
        using var ctx = CreateDbContext();
        // WO-D1：D完善计划，交期今天 → 桶1（10000×1.155=11550kg → 12 吨）
        SeedSummary(ctx, "WO-D1", 2, deliveryDate: DateTime.Today,
            totalWeight: 10000m, finishPlanWeight: 2000m, finishInWeight: 0m, inputWeight: 1000m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan, piercingPlanWeight: 5000m);
        // WO-D2：D完善计划，交期 20 天后 → 桶3（16~30 天，5000×1.155=5775kg → 6 吨）
        SeedSummary(ctx, "WO-D2", 2, deliveryDate: DateTime.Today.AddDays(20),
            totalWeight: 5000m, finishPlanWeight: 0m, finishInWeight: 0m, inputWeight: 500m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan);
        // WO-A：A质量补料，交期今天，非 D完善计划不计入待计划行日期桶
        SeedSummary(ctx, "WO-A", 2, deliveryDate: DateTime.Today,
            totalWeight: 8000m, finishPlanWeight: 0m, finishInWeight: 0m, inputWeight: 0m,
            flowOutputRatio: 50m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.QualityReplenish);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();
        var row = result.Rows[0];

        row.DateBucketTons.Count.Should().Be(7);
        row.DateBucketTons[0].Should().Be(12m);  // 交期截止-今日桶（≤今日）：仅 D 工单 WO-D1，A 质量补料不计入
        row.DateBucketTons[3].Should().Be(6m);   // 今日+16~+30 桶：WO-D2
        row.DateBucketTons.Where((_, i) => i is not 0 and not 3).Should().OnlyContain(v => v == 0m);
    }

    // ========== 类别汇总行 ==========

    [Fact]
    public async Task GetOverviewAsync_原料汇总_完善执行计划与在购量及日期桶_等于三明细行合计()
    {
        using var ctx = CreateDbContext();
        // D完善计划：WO-D1 今日（10000×1.155=11550kg → 12 吨）、WO-D2 20 天后（5000×1.155=5775kg → 6 吨），合计 17 吨
        SeedSummary(ctx, "WO-D1", 2, deliveryDate: DateTime.Today,
            totalWeight: 10000m, finishPlanWeight: 2000m, finishInWeight: 0m, inputWeight: 1000m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan, piercingPlanWeight: 5000m);
        SeedSummary(ctx, "WO-D2", 2, deliveryDate: DateTime.Today.AddDays(20),
            totalWeight: 5000m, finishPlanWeight: 0m, finishInWeight: 0m, inputWeight: 500m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ImprovePlan);
        // C执行计划：WO-C1 20 天后（穿孔计划 10000 已全下单、到货 4000 → 原料未至 6000，未购 0 → 全在途 6000kg → 6 吨）
        SeedSummary(ctx, "WO-C1", 2, deliveryDate: DateTime.Today.AddDays(20),
            totalWeight: 6000m, finishPlanWeight: 0m, finishInWeight: 0m, inputWeight: 1000m,
            rawMaterialLockRemark: RawMaterialLockRemarkKeys.ExecutePlan, piercingPlanWeight: 10000m,
            configure: s => { s.PiercingSubOutWeight = 10000m; s.PiercingSubInWeight = 4000m; });
        // A质量补料不计入完善/执行/外购任何明细行
        SeedSummary(ctx, "WO-A", 2, deliveryDate: DateTime.Today,
            totalWeight: 8000m, finishPlanWeight: 0m, finishInWeight: 0m, inputWeight: 0m,
            flowOutputRatio: 50m, rawMaterialLockRemark: RawMaterialLockRemarkKeys.QualityReplenish);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();
        var raw = result.Rows[3];

        raw.IsSummary.Should().BeTrue();
        // 未编制计划 = 完善用料-原料类 = 17 吨（2026-09-10 用户决策：执行用料-原料类改由「待落实量」列承载）
        raw.PendingPlanTons.Should().Be(17m);
        raw.PendingPlanTons.Should().Be(result.Rows[0].PendingPlanTons);
        // 待落实量 = 执行用料-原料类 + 执行用料-成购类 = 6 + 0 = 6 吨（成购仅 ExecutePlan 且有成品计划，本用例无）
        raw.InProcurementTons.Should().Be(6m);
        raw.InProcurementTons.Should().Be((result.Rows[1].InProcurementTons ?? 0) + (result.Rows[2].InProcurementTons ?? 0));
        // 待产量列不参与原料锁定汇总
        raw.TotalRemainingTons.Should().BeNull();
        raw.EstDays.Should().BeNull();
        raw.EstDeadline.Should().BeNull();
        // 日期桶 = 完善用料-原料类 + 执行用料-原料类 + 执行用料-成购类 对应桶求和
        for (int i = 0; i < result.DateBuckets.Count; i++)
        {
            var expected = result.Rows[0].DateBucketTons[i]
                + result.Rows[1].DateBucketTons[i]
                + result.Rows[2].DateBucketTons[i];
            raw.DateBucketTons[i].Should().Be(expected);
        }
        // 桶内合计校验：桶1（交期截止-今日）= 完善 12；桶4（今日+16~+30）= 完善 6 + 执行 6 = 12
        raw.DateBucketTons[0].Should().Be(12m);
        raw.DateBucketTons[3].Should().Be(12m);
    }

    [Fact]
    public async Task GetOverviewAsync_逐生产模式行_同批次60与50两道次未到达_各模式行各计一次()
    {
        using var ctx = CreateDbContext();
        // 批次流转 1000kg：生产模式 荒管处理(1)→冷轧60(2)→冷轧50(3)，未开始生产（CurrentGroupName 空）：
        // 逐模式行：冷轧60 行计 1 吨、冷轧50 行计 1 吨（不再合并为 5060 组合行）
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, batch, 1, ProcessKeys.RoughTubeProcessing, outerPolish: 1);
        SeedProcessGroup(ctx, batch, 2, ProcessKeys.ColdRoll60, manufacturingSpec: "180*6");
        SeedProcessGroup(ctx, batch, 3, ProcessKeys.ColdRoll50, manufacturingSpec: "219*8");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        RowBySection(result, "[累]冷轧60").TotalRemainingTons.Should().Be(1m);
        RowBySection(result, "[累]冷轧50").TotalRemainingTons.Should().Be(1m);
        // 冷轧30/20/三辊/冷拔/110 行无匹配生产模式 → 0
        RowBySection(result, "[累]冷轧30").TotalRemainingTons.Should().Be(0m);
        RowBySection(result, "[累]冷轧20").TotalRemainingTons.Should().Be(0m);
        RowBySection(result, "[累]三辊冷轧").TotalRemainingTons.Should().Be(0m);
        RowBySection(result, "[累]冷拔").TotalRemainingTons.Should().Be(0m);
        RowBySection(result, "[累]冷轧110").TotalRemainingTons.Should().Be(0m);
    }

    [Fact]
    public async Task GetOverviewAsync_逐生产模式行_同批次多次60多次50各道次各计待产量()
    {
        using var ctx = CreateDbContext();
        // 批次流转 1000kg：生产模式 荒管(1)→60(2)→50(3)→60(4)→50(5)，未开始生产：
        // 每道未到达的 60 / 50 各计一次 → 冷轧60 行 = 2×1000、冷轧50 行 = 2×1000
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, batch, 1, ProcessKeys.RoughTubeProcessing, outerPolish: 1);
        SeedProcessGroup(ctx, batch, 2, ProcessKeys.ColdRoll60, manufacturingSpec: "180*6");
        SeedProcessGroup(ctx, batch, 3, ProcessKeys.ColdRoll50, manufacturingSpec: "159*6");
        SeedProcessGroup(ctx, batch, 4, ProcessKeys.ColdRoll60, manufacturingSpec: "114*4");
        SeedProcessGroup(ctx, batch, 5, ProcessKeys.ColdRoll50, manufacturingSpec: "89*3");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        RowBySection(result, "[累]冷轧60").TotalRemainingTons.Should().Be(2m);
        RowBySection(result, "[累]冷轧50").TotalRemainingTons.Should().Be(2m);
    }

    [Fact]
    public async Task GetOverviewAsync_拉机行_同批次多次冷拔规格不同_各计一次待产量()
    {
        using var ctx = CreateDbContext();
        // 批次流转 1000kg：生产模式 荒管(1)→冷拔(2,规格180*6)→冷轧30(3)→冷拔(4,规格219*8)，未开始生产：
        // 多次冷拔每次规格不同，属独立加工道次 → 拉机行两道次各计入 1000kg → 2000kg
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, batch, 1, ProcessKeys.RoughTubeProcessing, outerPolish: 1);
        SeedProcessGroup(ctx, batch, 2, ProcessKeys.ColdDraw, coldRollDraw: 1, manufacturingSpec: "180*6");
        SeedProcessGroup(ctx, batch, 3, ProcessKeys.ColdRoll30, manufacturingSpec: "159*6");
        SeedProcessGroup(ctx, batch, 4, ProcessKeys.ColdDraw, coldRollDraw: 1, manufacturingSpec: "219*8");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 冷拔行：两次冷拔各计 1 吨 → 2 吨
        RowBySection(result, "[累]冷拔").TotalRemainingTons.Should().Be(2m);
    }

    [Fact]
    public async Task GetOverviewAsync_冷轧5060_当前生产模式内已过冷轧拔做脱脂未完工_不计入待产()
    {
        using var ctx = CreateDbContext();
        // 批次流转 1000kg，生产模式 冷轧50(2)：冷轧拔=序号6、脱脂=序号8；当前在 ColdRoll50 组内脱脂工段未完工。
        // 冷轧拔(第一道工段)已完成 → 已轧完、不再占用 50/60 机台 → 不计入 5060 行待产
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.ColdRoll50,
            ColdRolling = 6,
            Degrease = 8
        });
        batch.CurrentGroupName = ProcessKeys.ColdRoll50;
        batch.CurrentSectionName = SectionKeys.Degrease;
        batch.CurrentSectionCompleted = false;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 冷轧50 行：已轧完 → 不计入
        RowBySection(result, "[累]冷轧50").TotalRemainingTons.Should().Be(0m);
    }

    [Fact]
    public async Task GetOverviewAsync_冷轧5060_当前生产模式内冷轧拔生产中_计入待产()
    {
        using var ctx = CreateDbContext();
        // 批次流转 1000kg，当前在 ColdRoll50 组内冷轧拔(序号6)工段未完工（正在轧制）→ 计入 5060 行待产
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            SequenceNumber = 2,
            ProcessName = ProcessKeys.ColdRoll50,
            ColdRolling = 6,
            Degrease = 8
        });
        batch.CurrentGroupName = ProcessKeys.ColdRoll50;
        batch.CurrentSectionName = SectionKeys.ColdRolling;
        batch.CurrentSectionCompleted = false;
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 冷轧50 行：冷轧拔生产中 → 计入 1 吨
        RowBySection(result, "[累]冷轧50").TotalRemainingTons.Should().Be(1m);
    }

    [Fact]
    public async Task GetOverviewAsync_生产汇总_按批次去重_区别于工段行重复统计()
    {
        using var ctx = CreateDbContext();
        // 单批次含「荒管处理(带抛光) + 50冷轧」两个生产模式，且未开始生产（CurrentGroupName 空）：
        // 荒管抛光行与冷轧5060行均计入该批次 6000kg（节点重复统计），生产汇总行按批次只计一次
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 6000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, batch, 1, ProcessKeys.RoughTubeProcessing, outerPolish: 1);
        SeedProcessGroup(ctx, batch, 2, ProcessKeys.ColdRoll50);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 荒管抛光（行4）与冷轧50 行各计入 6000kg → 6 吨
        result.Rows[4].TotalRemainingTons.Should().Be(6m);
        RowBySection(result, "[累]冷轧50").TotalRemainingTons.Should().Be(6m);
        // 生产汇总（行12）= 批次去重 6000kg → 6 吨（非两节点之和 12）
        var prod = result.Rows[12];
        prod.IsSummary.Should().BeTrue();
        prod.TotalRemainingTons.Should().Be(6m);
        // 生产汇总行预计天数/完成日留空（用户决策），防与工段行口径混淆
        prod.EstDays.Should().BeNull();
        prod.EstDeadline.Should().BeNull();
    }

    // ========== 冷轧工段待产量按待生产产类拆分（2026-08-19 任务 E） ==========

    [Fact]
    public async Task GetOverviewAsync_冷轧工段待产量_按待生产产类拆分在制成品附加量()
    {
        using var ctx = CreateDbContext();
        // B1：冷轧20 制造规格 == 成品规格 219*8 且 制造物品 OrderFinished（成品类）→ 成品
        var b1 = SeedBatch(ctx, "B1", BatchStatus.InProgress, 5000, DateTime.Today);
        // B2：冷轧20 制造规格 ≠ 成品规格 → 在制
        var b2 = SeedBatch(ctx, "B2", BatchStatus.InProgress, 5000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, b1, 1, ProcessKeys.ColdRoll20, manufacturingSpec: "219*8");
        SeedProcessGroup(ctx, b2, 1, ProcessKeys.ColdRoll20, manufacturingSpec: "180*6");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 冷轧20 行：总量 10 吨，在制 5 吨，成品 5 吨
        var cr20 = RowBySection(result, "[累]冷轧20");
        cr20.TotalRemainingTons.Should().Be(10m);
        cr20.PendingInProgressTons.Should().Be(5m);
        cr20.PendingFinishedTons.Should().Be(5m);
        // 冷轧50 行：无匹配批次 → 总量 0，附加量 0（前端不显示）
        var cr50 = RowBySection(result, "[累]冷轧50");
        cr50.TotalRemainingTons.Should().Be(0m);
        cr50.PendingInProgressTons.Should().Be(0m);
        cr50.PendingFinishedTons.Should().Be(0m);
        // 荒管抛光行（序号 2-1）不拆分产类 → 附加量恒 null（区别于冷轧行的 0）
        result.Rows[4].PendingInProgressTons.Should().BeNull();
        result.Rows[4].PendingFinishedTons.Should().BeNull();
    }

    [Fact]
    public async Task GetOverviewAsync_冷轧工段待产量_制造规格匹配判成品_不匹配判在制()
    {
        using var ctx = CreateDbContext();
        // B1：制造规格 == 批次成品规格 → 成品
        // （三维模型下制造物品恰为 OrderMatch 三档、均属成品类，原「非成品物品」分支已不可构造）
        var b1 = SeedBatch(ctx, "B1", BatchStatus.InProgress, 5000, DateTime.Today);
        // B2：制造规格 ≠ 批次成品规格 → 在制
        var b2 = SeedBatch(ctx, "B2", BatchStatus.InProgress, 5000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, b1, 1, ProcessKeys.ColdRoll50, manufacturingSpec: "219*8");
        SeedProcessGroup(ctx, b2, 1, ProcessKeys.ColdRoll50, manufacturingSpec: "180*6");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 冷轧50 行：B1 成品 5 吨、B2 在制 5 吨
        var cr50 = RowBySection(result, "[累]冷轧50");
        cr50.TotalRemainingTons.Should().Be(10m);
        cr50.PendingInProgressTons.Should().Be(5m);
        cr50.PendingFinishedTons.Should().Be(5m);
    }

    [Fact]
    public async Task GetOverviewAsync_生产汇总_未产与在产计入_完成不计入()
    {
        using var ctx = CreateDbContext();
        // 在产 6000kg + 未产 4000kg 计入；完成批次不计入
        SeedBatch(ctx, "B1", BatchStatus.InProgress, 6000, DateTime.Today);
        SeedBatch(ctx, "B2", BatchStatus.None, 4000, DateTime.Today);
        SeedBatch(ctx, "B3", BatchStatus.Completed, 99999, DateTime.Today);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();
        var prod = result.Rows[12];

        prod.TotalRemainingTons.Should().Be(10m); // (6000+4000)/1000 = 10
    }

    [Fact]
    public async Task GetOverviewAsync_生产汇总日期桶_按批次交货日期分布()
    {
        using var ctx = CreateDbContext();
        // 在产 6000kg 交期今天 → 桶1；未产 4000kg 交期 20 天后 → 桶3（16~30 天）
        SeedBatch(ctx, "B1", BatchStatus.InProgress, 6000, DateTime.Today);
        SeedBatch(ctx, "B2", BatchStatus.None, 4000, DateTime.Today.AddDays(20));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();
        var prod = result.Rows[12];

        prod.DateBucketTons.Count.Should().Be(7);
        prod.DateBucketTons[0].Should().Be(6m);
        prod.DateBucketTons[3].Should().Be(4m);   // 今日+16~+30 桶：B2（20 天后）
        prod.DateBucketTons.Where((_, i) => i is not 0 and not 3).Should().OnlyContain(v => v == 0m);
    }

    [Fact]
    public async Task GetOverviewAsync_成检汇总_等于成检行自身()
    {
        using var ctx = CreateDbContext();
        var kanban = new List<FinalInspectionPlanDto>
        {
            new() { ProductionBatchId = 1, KanbanStage = "待检验", ProductionWeight = 3000m },
            new() { ProductionBatchId = 2, KanbanStage = "检验中", ProductionWeight = 2000m },
            new() { ProductionBatchId = 3, KanbanStage = "完成检验待入库", ProductionWeight = 9999m },   // 非待检验/检验中不计
            new() { ProductionBatchId = 1, KanbanStage = "检验中", ProductionWeight = 9999m },   // 同批次去重
        };
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx, kanban);
        var result = await svc.GetOverviewAsync();

        // 成检行（行13）与成检汇总（行14）均为 (3000+2000)/1000 = 5 吨
        var fi = result.Rows[13];
        fi.TotalRemainingTons.Should().Be(5m);
        var fiSum = result.Rows[14];
        fiSum.IsSummary.Should().BeTrue();
        fiSum.TotalRemainingTons.Should().Be(5m);
    }

    [Fact]
    public async Task GetOverviewAsync_订单延期原料_主值工单重量_副值投料缺少量()
    {
        using var ctx = CreateDbContext();
        // WO-R1：原料锁定(2)、延期（交期今天、预计+10）→ 桶1
        // 主值 10000kg → 10 吨；副值 CalcPending=(10000−0)×1.1−2000=9000kg → 9 吨
        SeedSummary(ctx, "WO-R1", 2, totalWeight: 10000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 2000m, deliveryDate: DateTime.Today,
            estimatedProcessCompletionDate: DateTime.Today.AddDays(10));
        // WO-R2：原料锁定(2)、非延期（预计完成今天）→ 不计
        SeedSummary(ctx, "WO-R2", 2, totalWeight: 3000m, finishPlanWeight: 0m, finishInWeight: 0m,
            inputWeight: 0m, deliveryDate: DateTime.Today,
            estimatedProcessCompletionDate: DateTime.Today);
        // WO-P：生产执行(3)、延期 → 不计入原料行
        SeedSummary(ctx, "WO-P", 3, totalWeight: 5000m, deliveryDate: DateTime.Today.AddDays(5),
            estimatedProcessCompletionDate: DateTime.Today.AddDays(20));
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        var row = result.Rows[16];
        row.Seq.Should().Be(17);
        row.Category.Should().Be("订单交期负荷");
        row.CategoryNo.Should().Be(5);
        row.RowNo.Should().Be(1);
        row.Section.Should().Be("订单延期-原料");
        row.SubValuePrefix.Should().Be("待料");
        row.DateBucketSubOnly.Should().BeTrue();
        row.DateBucketTons.Count.Should().Be(7);
        row.DateBucketTons[0].Should().Be(10m);
        row.DateBucketSubTons[0].Should().Be(9m);
        row.DateBucketTons[1].Should().Be(0m);
        row.DateBucketSubTons[1].Should().Be(0m);
    }

    [Fact]
    public async Task GetOverviewAsync_订单延期生产_副值在产未产批次理论成品重量()
    {
        using var ctx = CreateDbContext();
        // WO-P1：生产执行(3)、延期（交期+5、预计+20）→ 桶2
        SeedSummary(ctx, "WO-P1", 3, totalWeight: 5000m, deliveryDate: DateTime.Today.AddDays(5),
            estimatedProcessCompletionDate: DateTime.Today.AddDays(20));
        // 在产 4000kg + 未产 2000kg 理论成品重量 → 副值 6 吨；完成批次（查询已排除）不计
        SeedBatch(ctx, "B-P1", BatchStatus.InProgress, 6000, workOrderNo: "WO-P1", theoreticalOutputWeight: 4000);
        SeedBatch(ctx, "B-P2", BatchStatus.None, 3000, workOrderNo: "WO-P1", theoreticalOutputWeight: 2000);
        SeedBatch(ctx, "B-P3", BatchStatus.Completed, 99999, workOrderNo: "WO-P1", theoreticalOutputWeight: 9999);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        var row = result.Rows[17];
        row.Seq.Should().Be(18);
        row.Section.Should().Be("订单延期-在产");
        row.CategoryNo.Should().Be(5);
        row.RowNo.Should().Be(2);
        row.SubValuePrefix.Should().Be("在产");
        row.DateBucketSubOnly.Should().BeTrue();
        row.DateBucketTons[1].Should().Be(5m);    // 主值 5000kg → 5 吨
        row.DateBucketSubTons[1].Should().Be(6m); // 4000+2000 → 6 吨
        row.DateBucketTons[0].Should().Be(0m);    // WO-P1 交期+5 不在桶1区间
        row.DateBucketSubTons[0].Should().Be(0m);
    }

    [Fact]
    public async Task GetOverviewAsync_订单延期成检_副值成检批次理论成品重量()
    {
        using var ctx = CreateDbContext();
        // WO-F1：成品检验(4)、延期（交期今天、预计+10）→ 桶1
        SeedSummary(ctx, "WO-F1", 4, totalWeight: 6000m, deliveryDate: DateTime.Today,
            estimatedProcessCompletionDate: DateTime.Today.AddDays(10));
        // 成检批次 2000kg 理论成品重量 → 副值 2 吨；在产批次不计入成检行
        SeedBatch(ctx, "B-F1", BatchStatus.InFinalInspection, 5000, workOrderNo: "WO-F1", theoreticalOutputWeight: 2000);
        SeedBatch(ctx, "B-F2", BatchStatus.InProgress, 99999, workOrderNo: "WO-F1", theoreticalOutputWeight: 9999);
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        var row = result.Rows[18];
        row.Seq.Should().Be(19);
        row.Section.Should().Be("订单延期-成检");
        row.CategoryNo.Should().Be(5);
        row.RowNo.Should().Be(3);
        row.SubValuePrefix.Should().Be("在检");
        row.DateBucketSubOnly.Should().BeTrue();
        row.DateBucketTons[0].Should().Be(6m);
        row.DateBucketSubTons[0].Should().Be(2m);
        row.DateBucketTons[1].Should().Be(0m);
        row.DateBucketSubTons[1].Should().Be(0m);
    }

    [Fact]
    public async Task GetOverviewAsync_冷轧110模式_逐模式出行且计入待产_日产未配则预计天数空()
    {
        using var ctx = CreateDbContext();
        // 批次 1000kg：生产模式 荒管(1)→冷轧110(2)，未开始生产 → 冷轧110 行应计入 1 吨
        var batch = SeedBatch(ctx, "B1", BatchStatus.InProgress, 1000, DateTime.Today);
        await ctx.SaveChangesAsync();
        SeedProcessGroup(ctx, batch, 1, ProcessKeys.RoughTubeProcessing, outerPolish: 1);
        SeedProcessGroup(ctx, batch, 2, "ColdRoll110", manufacturingSpec: "110*6");
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var result = await svc.GetOverviewAsync();

        // 行序：原料4 + [荒管抛光,冷轧110,冷轧60,冷轧50,冷轧30,冷轧20,三辊冷轧,冷拔] + 生产汇总 + 成检 + 成检汇总 + 整体完工 + 延期3 = 19 行
        result.Rows.Should().HaveCount(19);
        result.Rows[5].Section.Should().Be("[累]冷轧110");
        result.Rows[5].TotalRemainingTons.Should().Be(1m);
        RowBySection(result, "[累]冷轧60").TotalRemainingTons.Should().Be(0m);
        RowBySection(result, "[累]冷拔").TotalRemainingTons.Should().Be(0m);
        // 冷轧110 日产未配置（DailyFlowTarget 空）→ 预计天数空
        result.Rows[5].EstDays.Should().BeNull();
    }
}
