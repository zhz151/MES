using Bunit;
using FluentAssertions;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Order;
using MES.Core.Models;

namespace MES.Tests.Components;

/// <summary>
/// 首页两张查询卡：
///  ① 订单进度查询卡 → 按订单号 / 客户简称 / 业务员模糊搜索；精确订单号命中直接就地渲染订单进度树
///     （不是链接跳转），全部工单默认折叠，点工单才展开分支；非精确命中列出候选订单，点选后渲染进度树；
///  ② 生产批次进度查询卡 → 生产批号归一化（去空格/连字符/忽略大小写）模糊搜索；归一化精确命中
///     直接渲染进度卡，否则列出候选批号，点选后再渲染；查不到时给业务提示且不渲染进度卡。
/// 两卡均有「清除」按钮（取消查询）：清空输入与结果、回到未查询空态（用户反馈原无取消入口）。
/// 数据源端点（api/order/progress(/search)、api/batch/by-batch-no(/search)、api/batch/{id}/tracking）的授权口径
/// 另由 <see cref="MES.Tests.Controllers.HomeQueryEndpointAuthorizationTests"/> 锁定。
/// </summary>
public class HomeQueryCardsTests : TestBase
{
    public HomeQueryCardsTests()
    {
        RegisterServices(typeof(OrderProgressService), typeof(BatchService), typeof(ProductionRecordService));
    }

    private static List<OrderProgressSearchItemDto> ExactOrderSearch(string orderNumber = "SO-001") => new()
    {
        new() { OrderNumber = orderNumber, CustomerShortName = "测试客户", Salesman = "测试业务员", IsExactMatch = true }
    };

    private static OrderProgressTreeDto BuildTree() => new()
    {
        SalesOrderNo = "SO-001",
        CustomerShortName = "测试客户",
        OrderTotalWeightKg = 12000m,
        ItemCount = 2,
        WorkOrders = new List<OrderWorkOrderProgressDto>
        {
            new()
            {
                WorkOrderNo = "X01",
                ScheduleStage = 1,          // 已完结
                TotalWeightKg = 6000m,
                FinishedGoods = new ProgressBranchDto
                {
                    Key = "Warehousing",
                    Title = "成品入库",
                    Leaves = new List<ProgressLeafDto>
                    {
                        new() { Key = "OrderFinished", Text = "检验入库", ValueText = "590 支 · 5900 kg" }
                    }
                }
            },
            new()
            {
                WorkOrderNo = "X02",
                ScheduleStage = 3,          // 产检执行（未完结）
                TotalWeightKg = 6000m,
                ProductionInspection = new ProgressBranchDto
                {
                    Key = "ProductionInspection",
                    Title = "产检执行",
                    Leaves = new List<ProgressLeafDto>
                    {
                        new()
                        {
                            Key = "ColdRoll60",
                            Text = "60冷轧",
                            WeightKg = 1200m,
                            BatchCount = 1,
                            BatchSegments = new List<LeafBatchSegmentDto>
                            {
                                new()
                                {
                                    Key = "InProduction",
                                    Label = "在产",
                                    WeightKg = 1200m,
                                    BatchCount = 1,
                                    Batches = new List<LeafBatchItemDto>
                                    {
                                        new() { BatchId = 1, ProductionBatchNo = "2609-001", WeightKg = 1200m }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    };

    [Fact]
    public void 订单进度查询卡_点击查询_就地渲染进度树且全部工单默认折叠()
    {
        ConfigureResponse("/api/order/progress/search", ApiResponse<List<OrderProgressSearchItemDto>>.Ok(ExactOrderSearch()));
        ConfigureResponse("/api/order/progress", ApiResponse<OrderProgressTreeDto?>.Ok(BuildTree()));

        var cut = RenderPage<OrderProgressQueryCard>();

        cut.Markup.Should().Contain("订单进度查询");
        cut.FindAll(".op-root").Should().BeEmpty("未查询前不渲染任何树");

        cut.Find("input").Change("SO-001");
        cut.FindAll("button")[0].Click();   // [0]=查询 [1]=清除

        cut.WaitForAssertion(() => cut.FindAll(".op-root").Count.Should().Be(1));

        // 含未完结的 X02 在内**所有工单默认折叠** → 三级分支一条都不渲染
        cut.FindAll(".op-main-head").Count.Should().Be(2);
        cut.FindAll(".op-stage").Should().BeEmpty("首页紧凑态下所有工单默认折叠，展开才出分支");

        // 点开未完结工单：分支与叶子就地出现（证明是就地展开，不是跳转到 /orders/progress）
        cut.FindAll(".op-main-head")[1].Click();
        // 展开后恒出三大结构块：原料锁定 / 产检执行 / 成品入库
        cut.WaitForAssertion(() => cut.FindAll(".op-stage").Count.Should().Be(3));
        cut.Markup.Should().Contain("产检执行");
        cut.Markup.Should().Contain("在产");
    }

    [Fact]
    public void 订单进度查询卡_查不到订单_给业务提示()
    {
        ConfigureResponse("/api/order/progress/search", ApiResponse<List<OrderProgressSearchItemDto>>.Ok(new List<OrderProgressSearchItemDto>()));

        var cut = RenderPage<OrderProgressQueryCard>();
        cut.Find("input").Change("NO-SUCH-ORDER");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("未找到匹配的订单"));
        cut.FindAll(".op-root").Should().BeEmpty();
    }

    [Fact]
    public void 订单进度查询卡_关键字不足最小长度_给提示且不发请求()
    {
        var cut = RenderPage<OrderProgressQueryCard>();
        cut.Find("input").Change("S");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("请输入至少 2 个字符"));
        HttpHandler.CapturedRequests.Should().NotContain(r => r.Path.Contains("/search"));
    }

    [Fact]
    public void 订单进度查询卡_模糊命中多条_先列候选再点选渲染进度树()
    {
        ConfigureResponse("/api/order/progress/search", ApiResponse<List<OrderProgressSearchItemDto>>.Ok(new List<OrderProgressSearchItemDto>
        {
            new() { OrderNumber = "SO-001", CustomerShortName = "测试客户", Salesman = "张三", DeliveryEnd = new DateTime(2026, 12, 1), ScheduleStage = 3 },
            new() { OrderNumber = "SO-002", CustomerShortName = "测试客户B", Salesman = "李四", DeliveryEnd = new DateTime(2027, 1, 1), ScheduleStage = 2 }
        }));
        ConfigureResponse("/api/order/progress", ApiResponse<OrderProgressTreeDto?>.Ok(BuildTree()));

        var cut = RenderPage<OrderProgressQueryCard>();
        cut.Find("input").Change("测试客户");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.FindAll(".candidate-row").Count.Should().Be(2));
        cut.FindAll(".op-root").Should().BeEmpty("非精确命中时先列候选，不直接渲染树");

        cut.FindAll(".candidate-row")[0].Click();
        cut.WaitForAssertion(() => cut.FindAll(".op-root").Count.Should().Be(1));
        cut.FindAll(".candidate-row").Should().BeEmpty();
    }

    [Fact]
    public void 订单进度查询卡_点清除_取消查询并复位为空态()
    {
        ConfigureResponse("/api/order/progress/search", ApiResponse<List<OrderProgressSearchItemDto>>.Ok(ExactOrderSearch()));
        ConfigureResponse("/api/order/progress", ApiResponse<OrderProgressTreeDto?>.Ok(BuildTree()));

        var cut = RenderPage<OrderProgressQueryCard>();
        cut.Find("input").Change("SO-001");
        cut.FindAll("button")[0].Click();
        cut.WaitForAssertion(() => cut.FindAll(".op-root").Count.Should().Be(1));

        // 点「清除」→ 结果区清空（回到未查询态，不是把树上某些节点收起）
        // ⚠️ 渲染树后卡头会多出「打印」按钮，按钮序号不再是固定 [0]/[1]，按文案定位
        cut.FindAll("button").First(b => b.TextContent.Contains("清除")).Click();
        cut.FindAll(".op-root").Should().BeEmpty();

        // 再点「查询」不应把结果查回来 —— 证明输入框也已被清空（否则会重新发起查询）
        cut.FindAll("button").First(b => b.TextContent.Contains("查询")).Click();
        cut.FindAll(".op-root").Should().BeEmpty("清除后输入框为空，再点查询应直接返回、不发起请求");
    }

    [Fact]
    public void 生产批次进度查询卡_查不到生产批号_给业务提示且不渲染进度卡()
    {
        // 未配置路由 → FakeHttpMessageHandler 默认 404 → BatchService 返回 Fail → _batchId 保持 0
        var cut = RenderPage<BatchProgressQueryCard>();

        cut.Markup.Should().Contain("生产批次进度查询");

        cut.Find("input").Change("NO-SUCH-BATCH");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("未找到该生产批号的批次"));
        cut.FindComponents<BatchProgressCard>().Should().BeEmpty();
    }

    [Fact]
    public void 生产批次进度查询卡_点清除_取消查询并复位为空态()
    {
        var cut = RenderPage<BatchProgressQueryCard>();
        cut.Find("input").Change("NO-SUCH-BATCH");
        cut.FindAll("button")[0].Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("未找到该生产批号的批次"));

        cut.FindAll("button")[1].Click();

        cut.Markup.Should().NotContain("未找到该生产批号的批次");
        cut.FindComponents<BatchProgressCard>().Should().BeEmpty();
    }

    private static ProductionBatchDetailDto BuildBatchDetail() => new()
    {
        Id = 1,
        ProductionBatchNo = "2612-0011",
        WorkOrderNo = "WO-001",
        SalesOrderNo = "SO-001",
        Salesman = "测试业务员",
        MaterialName = "无缝管"
    };

    [Fact]
    public void 生产批次进度查询卡_归一化精确命中_直接渲染进度卡()
    {
        // 输入漏连字符 → 服务端归一化后精确命中
        ConfigureResponse("/api/batch/by-batch-no/search", ApiResponse<List<BatchProgressSearchItemDto>>.Ok(new List<BatchProgressSearchItemDto>
        {
            new() { Id = 1, ProductionBatchNo = "2612-0011", WorkOrderNo = "WO-001", IsExactMatch = true }
        }));
        ConfigureResponse("/api/batch/by-batch-no/2612-0011", ApiResponse<ProductionBatchDetailDto>.Ok(BuildBatchDetail()));

        var cut = RenderPage<BatchProgressQueryCard>();
        cut.Find("input").Change("26120011");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.FindComponents<BatchProgressCard>().Should().ContainSingle());
        cut.FindAll(".candidate-row").Should().BeEmpty("精确命中直接渲染进度卡，不列候选");
        cut.Markup.Should().Contain("2612-0011");
    }

    [Fact]
    public void 生产批次进度查询卡_模糊命中多条_先列候选再点选渲染进度卡()
    {
        ConfigureResponse("/api/batch/by-batch-no/search", ApiResponse<List<BatchProgressSearchItemDto>>.Ok(new List<BatchProgressSearchItemDto>
        {
            new() { Id = 1, ProductionBatchNo = "2612-0011", WorkOrderNo = "WO-001", IsExactMatch = false },
            new() { Id = 2, ProductionBatchNo = "2612-0012", WorkOrderNo = "WO-002", IsExactMatch = false }
        }));
        ConfigureResponse("/api/batch/by-batch-no/2612-0011", ApiResponse<ProductionBatchDetailDto>.Ok(BuildBatchDetail()));

        var cut = RenderPage<BatchProgressQueryCard>();
        cut.Find("input").Change("2612");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.FindAll(".candidate-row").Count.Should().Be(2));
        cut.FindComponents<BatchProgressCard>().Should().BeEmpty("非精确命中时先列候选");

        cut.FindAll(".candidate-row")[0].Click();
        cut.WaitForAssertion(() => cut.FindComponents<BatchProgressCard>().Should().ContainSingle());
        cut.FindAll(".candidate-row").Should().BeEmpty();
    }

    [Fact]
    public void 生产批次进度查询卡_归一化后不足最小长度_给提示且不发请求()
    {
        var cut = RenderPage<BatchProgressQueryCard>();
        cut.Find("input").Change("26-");
        cut.FindAll("button")[0].Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("请输入至少 3 个字符"));
        HttpHandler.CapturedRequests.Should().NotContain(r => r.Path.Contains("/search"));
    }
}
