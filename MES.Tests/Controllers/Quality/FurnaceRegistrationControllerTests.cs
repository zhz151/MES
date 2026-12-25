using Microsoft.AspNetCore.Mvc;
using MES.Api.Controllers.Quality;
using MES.Core.Models;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;

namespace MES.Tests.Controllers;

public class FurnaceRegistrationControllerTests : ControllerTestBase
{
    private readonly Mock<IFurnaceRegistrationService> _serviceMock;
    private readonly FurnaceRegistrationController _controller;

    public FurnaceRegistrationControllerTests()
    {
        _serviceMock = new Mock<IFurnaceRegistrationService>();
        _controller = new FurnaceRegistrationController(_serviceMock.Object);
    }

    [Fact]
    public async Task GetAll_ReturnsOk()
    {
        // Arrange
        var pagedResult = new PagedResult<FurnaceRegistrationDto>
        {
            Items = new List<FurnaceRegistrationDto> { new() { Id = 1, RawMaterialUnit = "原料厂" } },
            TotalCount = 1,
            PageIndex = 1,
            PageSize = 20
        };
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>())).ReturnsAsync(pagedResult);

        // Act
        var result = await _controller.GetAll();

        // Assert
        var (_, response) = AssertOk<ApiResponse<PagedResult<FurnaceRegistrationDto>>>(result);
        Assert.True(response.Success);
        Assert.Single(response.Data!.Items);
    }

    [Fact]
    public async Task GetAll_LimitsPageSize()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>()))
            .ReturnsAsync(new PagedResult<FurnaceRegistrationDto> { Items = new List<FurnaceRegistrationDto>() });

        // Act
        var result = await _controller.GetAll(pageSize: 10000);

        // Assert
        AssertOk<ApiResponse<PagedResult<FurnaceRegistrationDto>>>(result);
        _serviceMock.Verify(x => x.GetAllAsync(It.Is<QueryParams>(q => q.PageSize == 5000)), Times.Once);
    }

    [Fact]
    public async Task GetById_ReturnsOk()
    {
        // Arrange
        var dto = new FurnaceRegistrationDto { Id = 1, RawMaterialUnit = "原料厂" };
        _serviceMock.Setup(x => x.GetByIdAsync(1)).ReturnsAsync(dto);

        // Act
        var result = await _controller.GetById(1);

        // Assert
        var (_, response) = AssertOk<ApiResponse<FurnaceRegistrationDto>>(result);
        Assert.Equal("原料厂", response.Data?.RawMaterialUnit);
    }

    [Fact]
    public async Task GetById_ReturnsNotFound()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetByIdAsync(999)).ReturnsAsync((FurnaceRegistrationDto?)null);

        // Act
        var result = await _controller.GetById(999);

        // Assert
        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result.Result);
        var response = Assert.IsType<ApiResponse<FurnaceRegistrationDto>>(notFoundResult.Value);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task BatchCreate_ReturnsOk()
    {
        // Arrange
        var requests = new List<CreateFurnaceRegistrationRequest>
        {
            new() { RawMaterialUnit = "新原料" }
        };
        var dtos = new List<FurnaceRegistrationDto>
        {
            new() { Id = 1, RawMaterialUnit = "新原料" }
        };
        _serviceMock.Setup(x => x.BatchCreateAsync(It.IsAny<List<CreateFurnaceRegistrationRequest>>()))
            .ReturnsAsync(dtos);

        // Act
        var result = await _controller.BatchCreate(requests);

        // Assert
        var (_, response) = AssertOk<ApiResponse<List<FurnaceRegistrationDto>>>(result);
        Assert.Single(response.Data!);
    }

    [Fact]
    public async Task BatchCreate_ReturnsBadRequest_WhenModelInvalid()
    {
        // Arrange
        AddModelError(_controller);

        // Act
        var result = await _controller.BatchCreate(new List<CreateFurnaceRegistrationRequest>());

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<List<FurnaceRegistrationDto>>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task Update_ReturnsOk()
    {
        // Arrange
        var request = new UpdateFurnaceRegistrationRequest { RawMaterialUnit = "更新原料" };
        var dto = new FurnaceRegistrationDto { Id = 1, RawMaterialUnit = "更新原料" };
        _serviceMock.Setup(x => x.UpdateAsync(1, request)).ReturnsAsync(dto);

        // Act
        var result = await _controller.Update(1, request);

        // Assert
        var (_, response) = AssertOk<ApiResponse<FurnaceRegistrationDto>>(result);
        Assert.Equal("更新原料", response.Data?.RawMaterialUnit);
    }

    [Fact]
    public async Task Update_ReturnsBadRequest_WhenModelInvalid()
    {
        // Arrange
        AddModelError(_controller);

        // Act
        var result = await _controller.Update(1, new UpdateFurnaceRegistrationRequest());

        // Assert
        var (_, response) = AssertBadRequest<ApiResponse<FurnaceRegistrationDto>>(result);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task Delete_ReturnsOk()
    {
        // Arrange
        _serviceMock.Setup(x => x.DeleteAsync(1)).Returns(Task.CompletedTask);

        // Act
        var result = await _controller.Delete(1);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ApiResponse>(okResult.Value);
        Assert.True(response.Success);
    }

    [Fact]
    public async Task LookupPlantGrade_ReturnsOk()
    {
        // Arrange
        _serviceMock.Setup(x => x.LookupPlantGradeAsync("304")).ReturnsAsync("304H");

        // Act
        var result = await _controller.LookupPlantGrade("304");

        // Assert
        var (_, response) = AssertOk<ApiResponse<string?>>(result);
        Assert.Equal("304H", response.Data);
    }

    [Fact]
    public async Task LookupPlantGrade_ReturnsOk_WhenNotFound()
    {
        // Arrange
        _serviceMock.Setup(x => x.LookupPlantGradeAsync("UNKNOWN")).ReturnsAsync((string?)null);

        // Act
        var result = await _controller.LookupPlantGrade("UNKNOWN");

        // Assert
        var (_, response) = AssertOk<ApiResponse<string?>>(result);
        Assert.Null(response.Data);
    }

    [Fact]
    public async Task GetFilterContexts_ReturnsOk()
    {
        // Arrange
        var filterContexts = new Dictionary<string, List<string>>
        {
            ["Field1"] = new() { "A", "B" }
        };
        _serviceMock.Setup(x => x.GetFilterContextsAsync()).ReturnsAsync(filterContexts);

        // Act
        var result = await _controller.GetFilterContexts();

        // Assert
        var (_, response) = AssertOk<ApiResponse<Dictionary<string, List<string>>>>(result);
        Assert.True(response.Success);
        Assert.Single(response.Data!);
    }

    [Fact]
    public async Task GetAll_PassesKeyword_ToService()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>()))
            .ReturnsAsync(new PagedResult<FurnaceRegistrationDto> { Items = new List<FurnaceRegistrationDto>() });

        // Act
        await _controller.GetAll(keyword: "测试搜索");

        // Assert
        _serviceMock.Verify(x => x.GetAllAsync(It.Is<QueryParams>(q => q.Keyword == "测试搜索")), Times.Once);
    }

    [Fact]
    public async Task GetAll_PassesSortBy_ToService()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>()))
            .ReturnsAsync(new PagedResult<FurnaceRegistrationDto> { Items = new List<FurnaceRegistrationDto>() });

        // Act
        await _controller.GetAll(sortBy: "RawMaterialUnit", isDescending: false);

        // Assert
        _serviceMock.Verify(x => x.GetAllAsync(It.Is<QueryParams>(q => q.SortBy == "RawMaterialUnit" && q.IsDescending == false)), Times.Once);
    }

    [Fact]
    public async Task GetAll_DefaultSortBy_IsFurnaceNumber()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>()))
            .ReturnsAsync(new PagedResult<FurnaceRegistrationDto> { Items = new List<FurnaceRegistrationDto>() });

        // Act
        await _controller.GetAll();

        // Assert
        _serviceMock.Verify(x => x.GetAllAsync(It.Is<QueryParams>(q => q.SortBy == "furnacenumber")), Times.Once);
    }

    [Fact]
    public async Task GetAll_PassesFiltersJson_ToService()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetAllAsync(It.IsAny<QueryParams>()))
            .ReturnsAsync(new PagedResult<FurnaceRegistrationDto> { Items = new List<FurnaceRegistrationDto>() });

        var filtersJson = "[{\"Field\":\"RawMaterialUnit\",\"Operator\":\"contains\",\"Value\":\"test\"}]";

        // Act
        await _controller.GetAll(filters: filtersJson);

        // Assert
        _serviceMock.Verify(x => x.GetAllAsync(It.Is<QueryParams>(q =>
            q.Filters != null && q.Filters.Count == 1 && q.Filters[0].Field == "RawMaterialUnit")), Times.Once);
    }

    [Fact]
    public async Task GetFilterContexts_Empty_ReturnsEmpty()
    {
        // Arrange
        _serviceMock.Setup(x => x.GetFilterContextsAsync()).ReturnsAsync(new Dictionary<string, List<string>>());

        // Act
        var result = await _controller.GetFilterContexts();

        // Assert
        var (_, response) = AssertOk<ApiResponse<Dictionary<string, List<string>>>>(result);
        Assert.True(response.Success);
        Assert.Empty(response.Data!);
    }

    [Fact]
    public async Task CheckComposition_ReturnsOk()
    {
        // Arrange
        var rows = new List<FurnaceCompositionCheckRow>
        {
            new() { RowIndex = 1, RegisteredGrade = "S30403", Chromium = 19m }
        };
        var results = new List<FurnaceCompositionCheckResult>
        {
            new() { RowIndex = 1, Messages = new List<string> { "此登记牌号不是标准牌号，请确认" } }
        };
        _serviceMock.Setup(x => x.CheckCompositionAsync(rows)).ReturnsAsync(results);

        // Act
        var result = await _controller.CheckComposition(rows);

        // Assert
        var (_, response) = AssertOk<ApiResponse<List<FurnaceCompositionCheckResult>>>(result);
        Assert.True(response.Success);
        Assert.Single(response.Data!);
        Assert.Single(response.Data![0].Messages);
    }

    [Fact]
    public async Task CheckComposition_EmptyRows_ReturnsOkWithoutCallingService()
    {
        // Act
        var result = await _controller.CheckComposition(new List<FurnaceCompositionCheckRow>());

        // Assert
        var (_, response) = AssertOk<ApiResponse<List<FurnaceCompositionCheckResult>>>(result);
        Assert.Empty(response.Data!);
        _serviceMock.Verify(x => x.CheckCompositionAsync(It.IsAny<List<FurnaceCompositionCheckRow>>()), Times.Never);
    }
}
