using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using MES.Api.Controllers.DataExchange;
using MES.Core.Models;
using MES.Core.Interfaces.DataExchange;

namespace MES.Tests.Controllers;

public class DataExchangeControllerTests : ControllerTestBase
{
    private readonly Mock<IDataExchangeService> _serviceMock;
    private readonly Mock<IDataClearService> _clearServiceMock;
    private readonly Mock<ILogger<DataExchangeController>> _loggerMock;
    private readonly DataExchangeController _controller;

    public DataExchangeControllerTests()
    {
        _serviceMock = new Mock<IDataExchangeService>();
        _clearServiceMock = new Mock<IDataClearService>();
        _loggerMock = CreateLoggerMock<DataExchangeController>();
        _controller = new DataExchangeController(_serviceMock.Object, _clearServiceMock.Object, _loggerMock.Object);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(
                    new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "admin") }))
            }
        };
    }

    [Fact]
    public async Task GetEntities_ReturnsOk()
    {
        // Arrange
        var list = new List<EntityInfo> { new() { Key = "batch", Name = "batch" } };
        _serviceMock.Setup(x => x.GetEntitiesAsync()).ReturnsAsync(list);

        // Act
        var result = await _controller.GetEntities();

        // Assert
        var (_, response) = AssertOk<ApiResponse<List<EntityInfo>>>(result);
        Assert.Single(response.Data!);
    }

    [Fact]
    public async Task Export_ReturnsFile()
    {
        // Arrange
        _serviceMock.Setup(x => x.ExportAsync("batch")).ReturnsAsync(new byte[] { 0x50, 0x4B });
        _serviceMock.Setup(x => x.GetEntityDisplayName("batch")).Returns("批次");

        // Act
        var result = await _controller.Export("batch");

        // Assert
        var fileResult = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileResult.ContentType);
    }

    [Fact]
    public async Task Template_ReturnsFile()
    {
        // Arrange
        _serviceMock.Setup(x => x.GenerateTemplateAsync("batch")).ReturnsAsync(new byte[] { 0x50, 0x4B });
        _serviceMock.Setup(x => x.GetEntityDisplayName("batch")).Returns("批次");

        // Act
        var result = await _controller.Template("batch");

        // Assert
        var fileResult = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileResult.ContentType);
    }

    [Fact]
    public async Task Preview_NullFile_ReturnsBadRequest()
    {
        // Act
        var result = await _controller.Preview("batch", null!);

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<ImportPreviewResult>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task Preview_ReturnsOk()
    {
        // Arrange
        var previewResult = new ImportPreviewResult { TotalRows = 5, ValidCount = 3, ErrorCount = 2 };
        _serviceMock.Setup(x => x.PreviewAsync("batch", It.IsAny<byte[]>(), It.IsAny<string?>()))
            .ReturnsAsync(previewResult);

        using var ms = new MemoryStream(new byte[] { 0x01, 0x02 });
        var file = new FormFile(ms, 0, ms.Length, "file", "test.xlsx");

        // Act
        var result = await _controller.Preview("batch", file);

        // Assert
        var (_, response) = AssertOk<ApiResponse<ImportPreviewResult>>(result);
        Assert.Equal(5, response.Data!.TotalRows);
        Assert.Equal(3, response.Data.ValidCount);
    }

    [Fact]
    public async Task Import_NullFile_ReturnsBadRequest()
    {
        // Act
        var result = await _controller.Import("batch", null!);

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<ImportResult>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task Import_ReturnsOk()
    {
        // Arrange
        var importResult = new ImportResult { TotalRows = 5, SuccessCount = 4, FailedCount = 1 };
        _serviceMock.Setup(x => x.ImportAsync("batch", It.IsAny<byte[]>(), It.IsAny<string?>()))
            .ReturnsAsync(importResult);

        using var ms = new MemoryStream(new byte[] { 0x01, 0x02 });
        var file = new FormFile(ms, 0, ms.Length, "file", "test.xlsx");

        // Act
        var result = await _controller.Import("batch", file);

        // Assert
        var (_, response) = AssertOk<ApiResponse<ImportResult>>(result);
        Assert.Equal(5, response.Data!.TotalRows);
        Assert.Equal(4, response.Data.SuccessCount);
    }

    [Fact]
    public async Task Import_WithRollback_ReturnsOk()
    {
        // Arrange
        var importResult = new ImportResult { TotalRows = 5, SuccessCount = 0, FailedCount = 5, HasRolledBack = true };
        _serviceMock.Setup(x => x.ImportAsync("batch", It.IsAny<byte[]>(), It.IsAny<string?>()))
            .ReturnsAsync(importResult);

        using var ms = new MemoryStream(new byte[] { 0x01, 0x02 });
        var file = new FormFile(ms, 0, ms.Length, "file", "test.xlsx");

        // Act
        var result = await _controller.Import("batch", file);

        // Assert
        var (_, response) = AssertOk<ApiResponse<ImportResult>>(result);
        Assert.True(response.Data!.HasRolledBack);
        Assert.Contains("已回滚", response.Message);
    }

    [Fact]
    public async Task FixAllSystemFields_ReturnsOk()
    {
        // Arrange
        var report = new DataFixReport
        {
            SequenceNumbersFixed = 5,
            OutsourceStatusFixed = 3,
            BatchTrackingFixed = 2,
            EquipmentFixed = 1
        };
        _serviceMock.Setup(x => x.FixAllSystemFieldsAsync()).ReturnsAsync(report);

        // Act
        var result = await _controller.FixAllSystemFields();

        // Assert
        var (_, response) = AssertOk<ApiResponse<DataFixReport>>(result);
        Assert.True(response.Success);
        Assert.Equal(5, response.Data!.SequenceNumbersFixed);
        Assert.Equal(3, response.Data.OutsourceStatusFixed);
        Assert.Equal(2, response.Data.BatchTrackingFixed);
        Assert.Equal(1, response.Data.EquipmentFixed);
        Assert.Equal(11, response.Data.Total);
        Assert.Contains("组内序号", response.Message);
        Assert.Contains("设备日期", response.Message);
        Assert.Contains("运行状态", response.Message);
        Assert.Contains("订单快照", response.Message);
    }

    [Fact]
    public async Task FixAllSystemFields_含新增计数_消息与总计覆盖新增字段()
    {
        // Arrange
        var report = new DataFixReport
        {
            OrderItemDerivedFixed = 1,
            WorkOrderDerivedFixed = 2,
            SubcontractFinishedStatusFixed = 3,
            InventoryCutLengthMatchFixed = 4,
            MaterialPlanDerivedFixed = 5,
            EntrustedInventoryFixed = 6
        };
        _serviceMock.Setup(x => x.FixAllSystemFieldsAsync()).ReturnsAsync(report);

        // Act
        var result = await _controller.FixAllSystemFields();

        // Assert
        var (_, response) = AssertOk<ApiResponse<DataFixReport>>(result);
        Assert.Equal(21, response.Data!.Total);
        Assert.Contains("订单项次派生", response.Message);
        Assert.Contains("工单派生", response.Message);
        Assert.Contains("委外制成品状态", response.Message);
        Assert.Contains("库存定尺匹配", response.Message);
        Assert.Contains("用料计划派生", response.Message);
        Assert.Contains("对外加工库结余", response.Message);
    }

    [Fact]
    public async Task ClearPreview_NullRequest_ReturnsBadRequest()
    {
        // Act
        var result = await _controller.ClearPreview(null!);

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<DataClearPreview>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task ClearPreview_ReturnsOk()
    {
        // Arrange
        var preview = new DataClearPreview
        {
            Mode = "Group",
            Group = "Business",
            Title = "档4 · 业务数据",
            TotalRows = 12,
        };
        _clearServiceMock.Setup(x => x.PreviewAsync(It.IsAny<DataClearRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(preview);

        // Act
        var result = await _controller.ClearPreview(new DataClearRequest { Group = "Business" });

        // Assert
        var (_, response) = AssertOk<ApiResponse<DataClearPreview>>(result);
        Assert.Equal(12, response.Data!.TotalRows);
        Assert.Contains("12 行", response.Message);
    }

    [Fact]
    public async Task ClearPreview_Blocked_MessageShowsBlock()
    {
        // Arrange
        var preview = new DataClearPreview
        {
            Mode = "Group",
            Group = "Partner",
            Title = "档3",
            Blocks = new List<DataClearBlock> { new() { Message = "被采购订单引用" } },
            Message = "存在 1 项阻塞，无法执行清空",
        };
        _clearServiceMock.Setup(x => x.PreviewAsync(It.IsAny<DataClearRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(preview);

        // Act
        var result = await _controller.ClearPreview(new DataClearRequest { Group = "Partner" });

        // Assert
        var (_, response) = AssertOk<ApiResponse<DataClearPreview>>(result);
        Assert.False(response.Data!.CanExecute);
        Assert.Contains("阻塞", response.Message);
    }

    [Fact]
    public async Task Clear_NullRequest_ReturnsBadRequest()
    {
        // Act
        var result = await _controller.Clear(null!);

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<DataClearResult>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task Clear_ReturnsOk()
    {
        // Arrange
        var clearResult = new DataClearResult
        {
            Mode = "Entity",
            EntityKey = "WorkshopArea",
            Title = "基础资料-区域车间",
            TotalDeleted = 3,
        };
        _clearServiceMock.Setup(x => x.ClearAsync(It.IsAny<DataClearRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(clearResult);

        // Act
        var result = await _controller.Clear(new DataClearRequest { EntityKey = "WorkshopArea" });

        // Assert
        var (_, response) = AssertOk<ApiResponse<DataClearResult>>(result);
        Assert.Equal(3, response.Data!.TotalDeleted);
        Assert.Contains("清空完成", response.Message);
        Assert.Contains("3 行", response.Message);
    }
}
