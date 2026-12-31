using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Auth;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;
using MES.Services.DataExchange;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 数据工具「清空数据」服务测试：分档策略完整性、预览、阻塞、级联、账号联动、读模型与缓存、一键删除。
/// </summary>
public class DataClearServiceTests : TestBase
{
    private static DataClearService CreateService(
        AppDbContext ctx,
        IUserManagementService? userService = null,
        IMemoryCache? cache = null)
        => new(
            ctx,
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            userService ?? Mock.Of<IUserManagementService>(),
            Mock.Of<ILogger<DataClearService>>());

    private static Employee NewEmployee(string code) => new() { Code = code, Name = "员工" + code, IsActive = true };

    private static Equipment NewEquipment(string code = "EQ001") => new()
    {
        EquipmentCode = code,
        EquipmentName = "设备" + code,
        Location = "一厂",
    };

    private static SupplierProfile NewSupplier(string code = "SU0001") => new()
    {
        SupplierCode = code,
        SupplierFullName = "供应商" + code,
        SupplierName = "供应商" + code,
        IsActive = true,
    };

    private static PurchaseOrder NewPurchaseOrder(int supplierId, string orderNo = "CG260101001") => new()
    {
        OrderNo = orderNo,
        SupplierId = supplierId,
        OrderDate = new DateTime(2026, 1, 1),
        MaterialCategory = MaterialForm.Finished,
        PlantGrade = "20",
        Specification = "Φ50",
        Weight = 100m,
        RequiredDate = new DateTime(2026, 2, 1),
    };

    private static QualityTestAttachment NewQualityAttachment(QualityTestType type) => new()
    {
        TestType = type,
        RecordId = 1,
        FileName = "a.jpg",
        StoredName = "stored.jpg",
        ContentType = "image/jpeg",
        SizeBytes = 1024,
    };

    // ========== 分档策略 ==========

    [Fact]
    public void 分档策略_覆盖全部92个注册实体且计数正确()
    {
        DataExchangeRegistry.Registry.Count.Should().Be(92);

        DataClearPolicy.StaffKeys.Should().HaveCount(2);
        DataClearPolicy.EquipmentKeys.Should().HaveCount(4);
        DataClearPolicy.PartnerKeys.Should().HaveCount(3);
        DataClearPolicy.BusinessKeys.Should().HaveCount(51);
        // 不可清空档（原 NoneKeys 32 个）按性质拆二：行业基础 13 + 单位配置 19
        DataClearPolicy.IndustryBaseKeys.Should().HaveCount(13);
        DataClearPolicy.UnitConfigKeys.Should().HaveCount(19);

        var policyKeys = DataClearPolicy.StaffKeys
            .Concat(DataClearPolicy.EquipmentKeys)
            .Concat(DataClearPolicy.PartnerKeys)
            .Concat(DataClearPolicy.BusinessKeys)
            .Concat(DataClearPolicy.IndustryBaseKeys)
            .Concat(DataClearPolicy.UnitConfigKeys)
            .ToList();
        policyKeys.Should().OnlyHaveUniqueItems();
        policyKeys.Should().BeEquivalentTo(DataExchangeRegistry.Registry.Keys);

        foreach (var info in DataExchangeRegistry.GetEntities())
        {
            info.ClearGroup.Should().Be(DataClearPolicy.GetGroup(info.Key), $"实体 {info.Key} 的 ClearGroup 与策略不一致");
        }
        DataExchangeRegistry.GetEntities().Should().OnlyContain(e => e.ClearGroup != string.Empty);
        DataClearPolicy.GetGroup("不存在的实体").Should().Be(DataClearGroups.None);
    }

    // ========== 入参校验 ==========

    [Theory]
    [InlineData("Workstation")]
    [InlineData("ConfigParameter")]
    [InlineData("NdtInspectionParamConfig")]
    public async Task Preview_不可清空档_抛BusinessException(string entityKey)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.PreviewAsync(new DataClearRequest { EntityKey = entityKey });

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不允许清空*");
    }

    [Fact]
    public async Task Preview_未知实体或档位或空请求_抛BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        await svc.Invoking(s => s.PreviewAsync(new DataClearRequest { EntityKey = "NotExists" }))
            .Should().ThrowAsync<BusinessException>().WithMessage("*不支持的实体类型*");
        await svc.Invoking(s => s.PreviewAsync(new DataClearRequest { Group = "Unknown" }))
            .Should().ThrowAsync<BusinessException>().WithMessage("*未知的清空档位*");
        await svc.Invoking(s => s.PreviewAsync(new DataClearRequest()))
            .Should().ThrowAsync<BusinessException>().WithMessage("*请指定要清空的档位或数据表*");
    }

    [Fact]
    public async Task Preview_实体键与档位键_大小写不敏感()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var byEntity = await svc.PreviewAsync(new DataClearRequest { EntityKey = "workshoparea" });
        byEntity.Mode.Should().Be("Entity");
        byEntity.EntityKey.Should().Be("WorkshopArea");

        var byGroup = await svc.PreviewAsync(new DataClearRequest { Group = "business" });
        byGroup.Mode.Should().Be("Group");
        byGroup.Group.Should().Be(DataClearGroups.Business);
    }

    // ========== 预览 ==========

    [Fact]
    public async Task Preview_单表_返回行数且关联账号数按工号忽略大小写统计()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(new WorkshopArea { Name = "一厂", DisplayOrder = 1 });
        ctx.WorkshopAreas.Add(new WorkshopArea { Name = "3#车间", DisplayOrder = 2 });
        ctx.Employees.Add(NewEmployee("E001"));
        ctx.Users.Add(new AppUser { Id = "u1", UserName = "e001" });
        ctx.Users.Add(new AppUser { Id = "u2", UserName = "admin" });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var workshop = await svc.PreviewAsync(new DataClearRequest { EntityKey = "WorkshopArea" });
        workshop.Mode.Should().Be("Entity");
        workshop.Group.Should().Be(DataClearGroups.Staff);
        workshop.Tables.Should().ContainSingle();
        workshop.Tables[0].EntityKey.Should().Be("WorkshopArea");
        workshop.Tables[0].RowCount.Should().Be(2);
        workshop.TotalRows.Should().Be(2);
        workshop.RelatedAccountCount.Should().Be(0);
        workshop.CanExecute.Should().BeTrue();

        var employee = await svc.PreviewAsync(new DataClearRequest { EntityKey = "Employee" });
        employee.Tables.Should().ContainSingle();
        employee.Tables[0].RowCount.Should().Be(1);
        employee.RelatedAccountCount.Should().Be(1);
    }

    [Fact]
    public async Task Preview_档4_按外键倒序排列并预告读模型清空()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var preview = await svc.PreviewAsync(new DataClearRequest { Group = DataClearGroups.Business });

        preview.Mode.Should().Be("Group");
        preview.Group.Should().Be(DataClearGroups.Business);
        preview.Tables.Should().HaveCount(51);
        preview.Blocks.Should().BeEmpty();
        preview.CanExecute.Should().BeTrue();
        preview.Tables.Should().OnlyContain(t => t.ClearGroup == DataClearGroups.Business);
        foreach (var table in preview.Tables)
        {
            var def = DataExchangeRegistry.Registry[table.EntityKey];
            table.DisplayName.Should().Be(def.DisplayName);
        }

        int Idx(string key) => preview.Tables.FindIndex(t => t.EntityKey == key);
        // 子表先于父表
        Idx("ProductRequirement").Should().BeLessThan(Idx("OrderItem"));
        Idx("OrderItem").Should().BeLessThan(Idx("SalesOrder"));
        Idx("OutboundRecord").Should().BeLessThan(Idx("InventoryBatch"));
        Idx("ProcessGroup").Should().BeLessThan(Idx("ProductionBatch"));
        Idx("ProductionBatchInventory").Should().BeLessThan(Idx("InventoryBatch"));
        Idx("ProductionBatchInventory").Should().BeLessThan(Idx("ProductionBatch"));
        Idx("SubcontractReturnItem").Should().BeLessThan(Idx("SubcontractOrder"));
        Idx("CertificateItem").Should().BeLessThan(Idx("Certificate"));

        preview.Cascades.Should().Contain(c => c.TableName == nameof(OrderListSummary));
        preview.Cascades.Should().Contain(c => c.TableName == nameof(WorkOrderListSummary));
        preview.Cascades.Should().Contain(c => c.TableName == nameof(WorkOrderExecutionSummary));
    }

    [Fact]
    public async Task Preview_档2_含非注册级联附件表且维修单先于设备删除()
    {
        var ctx = CreateDbContext();
        var eq = NewEquipment();
        ctx.Equipment.Add(eq);
        await ctx.SaveChangesAsync();
        var repair = new RepairOrder
        {
            RepairOrderNo = "WX001",
            EquipmentId = eq.Id,
            FaultDescription = "故障",
            ReportPerson = "张三",
            ReportTime = DateTime.Now,
        };
        ctx.RepairOrders.Add(repair);
        await ctx.SaveChangesAsync();
        ctx.RepairOrderAttachments.Add(new RepairOrderAttachment
        {
            RepairOrderId = repair.Id,
            FileName = "a.jpg",
            StoredName = "s.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 100,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var preview = await svc.PreviewAsync(new DataClearRequest { Group = DataClearGroups.Equipment });

        preview.Tables.Should().HaveCount(4);
        preview.CanExecute.Should().BeTrue();
        int Idx(string key) => preview.Tables.FindIndex(t => t.EntityKey == key);
        Idx("RepairOrder").Should().BeLessThan(Idx("Equipment"));

        preview.Cascades.Should().ContainSingle(c =>
            c.TableName == nameof(RepairOrderAttachment)
            && c.DisplayName == "设备-维修记录附件"
            && c.RowCount == 1);
    }

    [Fact]
    public async Task Preview_档3_被采购订单引用时产生阻塞()
    {
        var ctx = CreateDbContext();
        var sup = NewSupplier();
        ctx.SupplierProfiles.Add(sup);
        await ctx.SaveChangesAsync();
        ctx.PurchaseOrders.Add(NewPurchaseOrder(sup.Id));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var preview = await svc.PreviewAsync(new DataClearRequest { Group = DataClearGroups.Partner });

        preview.CanExecute.Should().BeFalse();
        preview.Message.Should().Contain("阻塞");
        preview.Blocks.Should().ContainSingle(b =>
            b.EntityKey == "SupplierProfile"
            && b.ReferencedByEntityKey == "PurchaseOrder"
            && b.RowCount == 1);
        preview.Blocks[0].Message.Should().Contain("供应商档案").And.Contain("采购订单");

        await svc.Invoking(s => s.ClearAsync(new DataClearRequest { Group = DataClearGroups.Partner }))
            .Should().ThrowAsync<BusinessException>().WithMessage("*存在阻塞项*");
    }

    // ========== 单表清空 ==========

    [Fact]
    public async Task Clear_单表区域车间_仅删除目标表并保留其它数据()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(new WorkshopArea { Name = "一厂", DisplayOrder = 1 });
        ctx.WorkshopAreas.Add(new WorkshopArea { Name = "3#车间", DisplayOrder = 2 });
        ctx.SupplierProfiles.Add(NewSupplier());
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var result = await svc.ClearAsync(new DataClearRequest { EntityKey = "WorkshopArea" });

        result.Mode.Should().Be("Entity");
        result.TotalDeleted.Should().Be(2);
        result.Tables.Should().ContainSingle(t => t.EntityKey == "WorkshopArea" && t.DeletedCount == 2);
        result.AccountsDeleted.Should().Be(0);
        result.ReadModelsCleared.Should().BeFalse();
        (await ctx.WorkshopAreas.CountAsync()).Should().Be(0);
        (await ctx.SupplierProfiles.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Clear_员工_联动删除登录账号并记录跳过项()
    {
        var ctx = CreateDbContext();
        ctx.Employees.Add(NewEmployee("E001"));
        ctx.Employees.Add(NewEmployee("E002"));
        ctx.Users.Add(new AppUser { Id = "u1", UserName = "e001" });
        ctx.Users.Add(new AppUser { Id = "u2", UserName = "E002" });
        await ctx.SaveChangesAsync();

        var userMock = new Mock<IUserManagementService>();
        userMock.Setup(x => x.DeleteAsync("u1"))
            .ReturnsAsync(new ApiResponse<object> { Success = true, Message = "删除成功" });
        userMock.Setup(x => x.DeleteAsync("u2"))
            .ReturnsAsync(new ApiResponse<object> { Success = false, Message = "末位管理员不能删除" });
        var svc = CreateService(ctx, userMock.Object);

        var result = await svc.ClearAsync(new DataClearRequest { EntityKey = "Employee" });

        result.TotalDeleted.Should().Be(2);
        result.AccountsDeleted.Should().Be(1);
        result.SkippedAccounts.Should().ContainSingle(s => s.Contains("E002") && s.Contains("末位管理员不能删除"));
        userMock.Verify(x => x.DeleteAsync("u1"), Times.Once);
        userMock.Verify(x => x.DeleteAsync("u2"), Times.Once);
        (await ctx.Employees.CountAsync()).Should().Be(0);
    }

    // ========== 档4：级联/软引用/读模型/缓存 ==========

    private static async Task SeedBusinessDataAsync(AppDbContext ctx)
    {
        var sup = NewSupplier();
        ctx.SupplierProfiles.Add(sup);
        await ctx.SaveChangesAsync();
        ctx.PurchaseOrders.Add(NewPurchaseOrder(sup.Id));
        ctx.QualityTestAttachments.Add(NewQualityAttachment(QualityTestType.ChemicalAnalysis));
        ctx.QualityTestAttachments.Add(NewQualityAttachment(QualityTestType.HardnessTest));
        ctx.Notifications.Add(new Notification
        {
            NotificationType = "Test",
            Title = "通知",
            Content = "内容",
            Receiver = "admin",
            CreatedTime = DateTimeOffset.Now,
        });
        ctx.OrderListSummaries.Add(new OrderListSummary
        {
            OrderNumber = "SO260101001",
            Salesman = "张三",
            CustomerShortName = "客户A",
        });
        ctx.WorkOrderListSummaries.Add(new WorkOrderListSummary
        {
            WorkOrderNo = "WO001",
            SalesOrderNo = "SO260101001",
            Salesman = "张三",
            DeliveryDate = new DateTime(2026, 3, 1),
            SettlementMethod = "Weighing",
            MaterialName = "钢管",
            DeliveryState = "Bare",
            PlantGrade = "20",
            Specification = "Φ50",
            LengthStatus = "NonFixed",
            TechnicalRequirements = "",
        });
        ctx.WorkOrderExecutionSummaries.Add(new WorkOrderExecutionSummary
        {
            WorkOrderNo = "WO001",
            Salesman = "张三",
            CustomerShortName = "客户A",
            SettlementMethod = "Weighing",
            SalesOrderNo = "SO260101001",
            MaterialName = "钢管",
            DeliveryState = "Bare",
            PlantGrade = "20",
            Specification = "Φ50",
            LengthStatus = "NonFixed",
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Clear_档4_清业务表并清读模型缓存附件与通知()
    {
        var ctx = CreateDbContext();
        await SeedBusinessDataAsync(ctx);
        var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("cached-key", "value");
        var svc = CreateService(ctx, cache: cache);

        var result = await svc.ClearAsync(new DataClearRequest { Group = DataClearGroups.Business });

        result.Mode.Should().Be("Group");
        result.Group.Should().Be(DataClearGroups.Business);
        result.TotalDeleted.Should().Be(1); // 仅采购订单 1 行（供应商档案不在档4）
        result.Tables.Should().Contain(t => t.EntityKey == "PurchaseOrder" && t.DeletedCount == 1);
        result.ReadModelsCleared.Should().BeTrue();
        result.ReadModelsDeleted.Should().Be(3);
        result.CacheCleared.Should().BeTrue();
        result.Cascades.Should().Contain(c => c.TableName == nameof(QualityTestAttachment) && c.RowCount == 2);
        result.Cascades.Should().Contain(c => c.TableName == nameof(Notification) && c.RowCount == 1);
        result.Cascades.Should().Contain(c => c.TableName == nameof(OrderListSummary) && c.RowCount == 1);

        (await ctx.PurchaseOrders.CountAsync()).Should().Be(0);
        (await ctx.SupplierProfiles.CountAsync()).Should().Be(1);
        (await ctx.QualityTestAttachments.CountAsync()).Should().Be(0);
        (await ctx.Notifications.CountAsync()).Should().Be(0);
        (await ctx.OrderListSummaries.CountAsync()).Should().Be(0);
        (await ctx.WorkOrderListSummaries.CountAsync()).Should().Be(0);
        (await ctx.WorkOrderExecutionSummaries.CountAsync()).Should().Be(0);
        cache.TryGetValue("cached-key", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Clear_单表理化检验_仅删该类型附件并清读模型()
    {
        var ctx = CreateDbContext();
        ctx.QualityTestAttachments.Add(NewQualityAttachment(QualityTestType.ChemicalAnalysis));
        ctx.QualityTestAttachments.Add(NewQualityAttachment(QualityTestType.HardnessTest));
        await ctx.SaveChangesAsync();
        var svc = CreateService(ctx);

        var proof = await svc.PreviewAsync(new DataClearRequest { EntityKey = "ChemicalAnalysis" });
        proof.Cascades.Should().Contain(c =>
            c.TableName == nameof(QualityTestAttachment) && c.RowCount == 1);

        var result = await svc.ClearAsync(new DataClearRequest { EntityKey = "ChemicalAnalysis" });

        result.ReadModelsCleared.Should().BeTrue();
        result.Cascades.Should().Contain(c => c.TableName == nameof(QualityTestAttachment) && c.RowCount == 1);
        (await ctx.QualityTestAttachments.CountAsync()).Should().Be(1);
        (await ctx.QualityTestAttachments.SingleAsync()).TestType.Should().Be(QualityTestType.HardnessTest);
    }

    // ========== 一键删除（全部四档） ==========

    [Fact]
    public async Task Preview与Clear_一键删除_覆盖全部四档且无阻塞()
    {
        var ctx = CreateDbContext();
        ctx.WorkshopAreas.Add(new WorkshopArea { Name = "一厂", DisplayOrder = 1 });
        ctx.Employees.Add(NewEmployee("E001"));
        ctx.Users.Add(new AppUser { Id = "u1", UserName = "E001" });
        ctx.Equipment.Add(NewEquipment());
        var sup = NewSupplier();
        ctx.SupplierProfiles.Add(sup);
        await ctx.SaveChangesAsync();
        ctx.PurchaseOrders.Add(NewPurchaseOrder(sup.Id));
        await ctx.SaveChangesAsync();

        var userMock = new Mock<IUserManagementService>();
        userMock.Setup(x => x.DeleteAsync("u1"))
            .ReturnsAsync(new ApiResponse<object> { Success = true, Message = "删除成功" });
        var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("k", "v");
        var svc = CreateService(ctx, userMock.Object, cache);

        var preview = await svc.PreviewAsync(new DataClearRequest { Group = DataClearGroups.All });
        preview.Mode.Should().Be("All");
        preview.Group.Should().Be(DataClearGroups.All);
        preview.Tables.Should().HaveCount(60); // 2 + 4 + 3 + 51
        preview.Blocks.Should().BeEmpty();
        preview.CanExecute.Should().BeTrue();
        preview.RelatedAccountCount.Should().Be(1);
        preview.TotalRows.Should().Be(5); // 区域车间1 + 员工1 + 设备1 + 供应商1 + 采购订单1

        var result = await svc.ClearAsync(new DataClearRequest { Group = DataClearGroups.All });
        result.Mode.Should().Be("All");
        result.Tables.Should().HaveCount(60);
        result.TotalDeleted.Should().Be(5);
        result.AccountsDeleted.Should().Be(1);
        result.ReadModelsCleared.Should().BeTrue();
        result.CacheCleared.Should().BeTrue();

        (await ctx.WorkshopAreas.CountAsync()).Should().Be(0);
        (await ctx.Employees.CountAsync()).Should().Be(0);
        (await ctx.Equipment.CountAsync()).Should().Be(0);
        (await ctx.SupplierProfiles.CountAsync()).Should().Be(0);
        (await ctx.PurchaseOrders.CountAsync()).Should().Be(0);
        cache.TryGetValue("k", out _).Should().BeFalse();
        userMock.Verify(x => x.DeleteAsync("u1"), Times.Once);
    }
}
