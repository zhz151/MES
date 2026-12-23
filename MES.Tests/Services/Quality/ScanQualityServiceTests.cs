using FluentAssertions;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Quality;
using MES.Services.Quality;

namespace MES.Tests;

/// <summary>
/// 扫码链质量服务测试：锁定「巡检人 / 反馈人」取值口径（2026-12-12 修复）。
///
/// 根因：原实现无条件用登录账号覆写巡检人/反馈人 → 无员工档案账号（如 admin@mes.com）
/// 会把登录邮箱写进巡检人，撞下游 InspectionPatrolService 的启用员工硬校验，
/// 报「操作人「admin@mes.com」不在启用员工表中」。修复后客户端所选优先，仅未提供时回退登录账号。
/// </summary>
public class ScanQualityServiceTests
{
    private readonly Mock<IInspectionPatrolService> _patrol = new();
    private readonly Mock<INonconformingFeedbackService> _feedback = new();
    private readonly Mock<IColdRollDrawFirstInspectionService> _firstInspection = new();
    private readonly Mock<IEmployeeService> _employee = new();
    private readonly Mock<ICurrentUser> _currentUser = new();

    public ScanQualityServiceTests()
    {
        _currentUser.Setup(u => u.GetUserName()).Returns("admin@mes.com");

        _patrol.Setup(p => p.CreateAsync(It.IsAny<CreateInspectionPatrolRequest>()))
            .ReturnsAsync(new InspectionPatrolDto());
        _feedback.Setup(f => f.CreateAsync(It.IsAny<CreateNonconformingFeedbackRequest>()))
            .ReturnsAsync(new NonconformingFeedbackDto());
    }

    private ScanQualityService CreateService() => new(
        _patrol.Object, _feedback.Object, _firstInspection.Object, _employee.Object, _currentUser.Object);

    private static CreateInspectionPatrolRequest PatrolRequest(string? inspector = null) => new()
    {
        PatrolDate = new DateTime(2026, 12, 12),
        Inspector = inspector ?? string.Empty,
        ProductionBatchNo = "2612-0001",
        ProcessName = "冷轧",
        SectionName = "冷轧",
        InspectionContent = "外观检查无异常",
    };

    private static CreateNonconformingFeedbackRequest FeedbackRequest(string? reporter = null) => new()
    {
        ReportDate = new DateTime(2026, 12, 12),
        Reporter = reporter ?? string.Empty,
        ProductionBatchNo = "2612-0001",
        ProcessName = "冷轧",
        SectionName = "冷轧",
        ProblemDescription = "表面轻微划伤",
    };

    [Fact]
    public async Task CreatePatrolAsync_客户端已选巡检人_保留所选不被登录账号覆盖()
    {
        var request = PatrolRequest("张炎");

        await CreateService().CreatePatrolAsync(request);

        request.Inspector.Should().Be("张炎");
        request.DataSource.Should().Be("SCAN");
        // 客户端已提供巡检人时不应再去查登录账号对应员工
        _employee.Verify(e => e.GetByCodeAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreatePatrolAsync_巡检人为空_回退登录账号对应员工姓名()
    {
        _employee.Setup(e => e.GetByCodeAsync("admin@mes.com"))
            .ReturnsAsync(new EmployeeDto { Code = "admin@mes.com", Name = "管理员" });
        var request = PatrolRequest();

        await CreateService().CreatePatrolAsync(request);

        request.Inspector.Should().Be("管理员");
        request.DataSource.Should().Be("SCAN");
    }

    [Fact]
    public async Task CreatePatrolAsync_巡检人为空且账号无员工档案_回退登录名()
    {
        _employee.Setup(e => e.GetByCodeAsync(It.IsAny<string>()))
            .ReturnsAsync((EmployeeDto?)null);
        var request = PatrolRequest();

        await CreateService().CreatePatrolAsync(request);

        request.Inspector.Should().Be("admin@mes.com");
    }

    [Fact]
    public async Task CreateFeedbackAsync_客户端已传反馈人_保留所选不被登录账号覆盖()
    {
        var request = FeedbackRequest("赵芳");

        await CreateService().CreateFeedbackAsync(request);

        request.Reporter.Should().Be("赵芳");
        request.DataSource.Should().Be("SCAN");
        _employee.Verify(e => e.GetByCodeAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreateFeedbackAsync_反馈人为空_回退登录账号对应员工姓名()
    {
        _employee.Setup(e => e.GetByCodeAsync("admin@mes.com"))
            .ReturnsAsync(new EmployeeDto { Code = "admin@mes.com", Name = "管理员" });
        var request = FeedbackRequest();

        await CreateService().CreateFeedbackAsync(request);

        request.Reporter.Should().Be("管理员");
        request.DataSource.Should().Be("SCAN");
    }
}
