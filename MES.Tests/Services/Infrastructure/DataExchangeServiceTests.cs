using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Constants;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities;
using MES.Services.DataExchange;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Warehouse;
using MES.Core.Interfaces.DataExchange;
using Moq;
using OfficeOpenXml;

namespace MES.Tests.Services;

/// <summary>
/// 数据导入导出服务测试：注册表验证、导出、模板生成、预览
/// </summary>
public class DataExchangeServiceTests : TestBase
{
    private DataExchangeService CreateService(AppDbContext ctx)
    {
        var loggerMock = new Mock<ILogger<DataExchangeService>>();
        var exportLoggerMock = new Mock<ILogger<DataExportService>>();
        var importLoggerMock = new Mock<ILogger<DataImportService>>();
        var fixServiceMock = new Mock<IDataFixService>();
        var sectionNameDisplayMock = new Mock<ISectionNameDisplayService>();
        sectionNameDisplayMock.Setup(x => x.ToDisplayAsync(It.IsAny<string?>()))
            .ReturnsAsync((string? v) => SectionKeys.ToChinese(v));
        sectionNameDisplayMock.Setup(x => x.GetSectionNameMapAsync())
            .ReturnsAsync(SectionKeys.KeyToChinese);
        var exportService = new DataExportService(ctx, exportLoggerMock.Object, sectionNameDisplayMock.Object, CreateProcessDefinitionServiceMock());
        var importService = new DataImportService(ctx, importLoggerMock.Object);
        return new DataExchangeService(importService, exportService, fixServiceMock.Object, loggerMock.Object);
    }

    // ========== Registry 验证 ==========

    [Fact]
    public void Registry_包含所有83个实体()
    {
        // 2026-10-15：删「工单-原锁预执行」（RawMaterialLockPreExecution）→ 91 → 90
        // 2026-10-15：删「工单-在产改制计划」「工单-在产主工单计划」及其工序组子表 → 90 → 87
        // 2026-10-15：删「仓库-库存使用计划工序组」（InventoryPlanProcessGroup）→ 87 → 86
        // 2026-10-18：删「质量-成检到料」（MaterialReceiveCheck）→ 86 → 85
        // 2026-10-18：去油/酸洗入缸、出缸并入「批次-生产记录」→ 85 → 83
        // 2026-10-18：过程检验 + 成品检验合并为「质量-检验记录」→ 83 → 82
        // 2026-11-01：新增「质量-无损检验报告」（NdtInspectionReport）→ 82 → 83
        // 2026-11-02：工资结算上下文整体删除（考勤表 + 计件类别/维档 + 8 张工资表）→ 83 → 75
        // 2026-11-04：计划排程上下文删除（WorkOrderPlan / BatchPlanSchedule / ColdRollSpecSchedule）→ 75 → 72
        // 2026-11-04：配置上下文删除「交货状态附加天数」（StandardWorkDayDeliveryState）→ 72 → 71
        // 2026-11-04：新增「周期-工段天数」（SectionStandardDay）+「周期-默认天数」（ProcessCycleDefault）→ 71 → 73
        // 2026-11-04：新增「系统-附件保留期」（AttachmentRetentionConfig，自全局参数拆出）→ 73 → 74
        // 2026-11-08：新增「批次-投料来源明细」（ProductionBatchInventory）→ 74 → 75
        // 2026-11-10：删「工单-库存使用计划」（InventoryPlan，库存使用/库料改制计划类型整体删除）→ 75 → 74
        DataExchangeRegistry.Registry.Should().HaveCount(74);
    }

    [Fact]
    public void Registry_每个实体都有列定义()
    {
        foreach (var (key, def) in DataExchangeRegistry.Registry)
        {
            def.Columns.Should().NotBeEmpty($"实体 {key} 缺少列定义");
        }
    }

    [Fact]
    public void Registry_每个实体列定义_Header不重复()
    {
        foreach (var (key, def) in DataExchangeRegistry.Registry)
        {
            var headers = def.Columns.Select(c => c.Header).ToList();
            headers.Should().OnlyHaveUniqueItems($"实体 {key} 存在重复表头");
        }
    }

    [Fact]
    public void Registry_实体顺序与EntityOrder一致()
    {
        var registryKeys = DataExchangeRegistry.Registry.Keys.ToList();
        var orderKeys = DataExchangeRegistry.EntityOrder;

        orderKeys.Should().HaveCount(registryKeys.Count);
        foreach (var key in orderKeys)
        {
            registryKeys.Should().Contain(key);
        }
    }

    [Fact]
    public void Registry_所有实体DisplayName_按命名规则带上下文前缀()
    {
        var ctxPrefixes = string.Join("|", DataExchangeRegistry.ContextOrder.Select(c => System.Text.RegularExpressions.Regex.Escape(c)));
        foreach (var (key, def) in DataExchangeRegistry.Registry)
        {
            def.DisplayName.Should().MatchRegex($"^({ctxPrefixes})-",
                $"实体 {key} 的 DisplayName「{def.DisplayName}」未按命名规则「上下文-实体名」加前缀");
            DataExchangeRegistry.GetContext(def.DisplayName).Should().NotBe("其他",
                $"实体 {key} 的上下文前缀不在 ContextOrder 中");
        }
    }

    [Fact]
    public void GetEntities_按上下文顺序排序()
    {
        var entities = DataExchangeRegistry.GetEntities();
        entities.Should().HaveCount(74); // 2026-11-02 工资结算删除后 83 → 75；2026-11-04 计划排程删除后 75 → 72、交货状态附加天数删除后 72 → 71、工段天数/默认天数拆出（+2）后 71 → 73、附件保留期拆出（+1）后 73 → 74；2026-11-08 新增「批次-投料来源明细」后 74 → 75；2026-11-10 删「工单-库存使用计划」后 75 → 74

        // 上下文分组出现顺序须与 ContextOrder 完全一致（组内按名称升序）
        var actual = entities.Select(e => e.Context).ToList();
        var expected = DataExchangeRegistry.ContextOrder
            .SelectMany(c => entities.Where(e => e.Context == c))
            .Select(e => e.Context)
            .ToList();
        actual.Should().Equal(expected, "上下文分组应按 ContextOrder 顺序排列");

        // 每个实体都解析出合法上下文，且组内名称升序
        entities.Select(e => e.Context).Should().NotContain("其他");
        foreach (var grp in entities.GroupBy(e => e.Context))
        {
            grp.Select(e => e.Name).ToList().Should().BeInAscendingOrder();
        }
    }

    [Fact]
    public void Registry_InventoryBatch_包含缺陷字段()
    {
        var def = DataExchangeRegistry.Registry["InventoryBatch"];
        var headers = def.Columns.Select(c => c.Header).ToList();

        headers.Should().Contain("次品原因");
        headers.Should().Contain("责任类型");
        headers.Should().Contain("原始来料单位");
        headers.Should().Contain("挂牌号");
        headers.Should().Contain("次品备注");
        headers.Should().Contain("来源单号");
    }

    [Fact]
    public void Registry_ProductionBatch_包含系统跟踪字段()
    {
        var def = DataExchangeRegistry.Registry["ProductionBatch"];
        var headers = def.Columns.Select(c => c.Header).ToList();

        headers.Should().Contain("当前工段完工");
        headers.Should().Contain("剩余工量(天)");
    }

    [Fact]
    public void Registry_SubcontractReturnItem_包含回收执行字段()
    {
        var def = DataExchangeRegistry.Registry["SubcontractReturnItem"];
        var headers = def.Columns.Select(c => c.Header).ToList();

        headers.Should().Contain("回收支数");
        headers.Should().Contain("回收重量(kg)");
        headers.Should().Contain("加工状态");
        headers.Should().Contain("强制完成");
    }

    [Fact]
    public void Registry_ProductionBatch_系统跟踪字段标记为IsSystem()
    {
        var def = DataExchangeRegistry.Registry["ProductionBatch"];

        def.Columns.First(c => c.Header == "当前工段完工").IsSystem.Should().BeTrue();
        def.Columns.First(c => c.Header == "剩余工量(天)").IsSystem.Should().BeTrue();
    }

    [Fact]
    public void Registry_SubcontractReturnItem_IsForceCompleted非系统字段()
    {
        var def = DataExchangeRegistry.Registry["SubcontractReturnItem"];

        def.Columns.First(c => c.Header == "回收支数").IsSystem.Should().BeTrue();
        def.Columns.First(c => c.Header == "回收重量(kg)").IsSystem.Should().BeTrue();
        def.Columns.First(c => c.Header == "加工状态").IsSystem.Should().BeTrue();
        def.Columns.First(c => c.Header == "强制完成").IsSystem.Should().BeFalse("强制完成是用户可设置的字段，应允许导入");
    }

    [Fact]
    public void Registry_质保书薄表_均已注册()
    {
        // 2026-09-15 补齐的 7 个业务实体（2026-10-15 删 RawMaterialLockPreExecution、InMainWorkOrderPlan；
        // 2026-11-04 计划排程上下文删除 WorkOrderPlan / BatchPlanSchedule / ColdRollSpecSchedule → 仅余质保书两表）
        DataExchangeRegistry.Registry.Keys.Should().Contain(new[]
        {
            "Certificate", "CertificateItem",
        });
    }

    [Fact]
    public void Registry_排程上下文实体_已随计划排程删除()
    {
        // 2026-11-04：计划排程上下文解耦完成，三实体一并移除
        // ⚠️ 「排程」前缀本身仍有效——同日起作为冷轧排程类配置（排程-冷轧产能档案 等）的上下文前缀
        DataExchangeRegistry.Registry.Keys.Should().NotContain(new[]
        {
            "WorkOrderPlan", "BatchPlanSchedule", "ColdRollSpecSchedule",
        });
        DataExchangeRegistry.ContextOrder.Should().Contain("排程");
    }

    [Fact]
    public void Registry_基础资料与全局参数_显示名与菜单正名同步()
    {
        // 2026-09-16 批四十：① 工位/员工档案自「扫码管理」迁入新增一级菜单「基础资料」→ 显示名前缀改「基础资料」；
        // ② 一级菜单「参数表」更名「系统参数」后，组内同名叶子去重名改「全局参数」→ ConfigParameter 显示名同步去重名。
        // ⚠️ 仅 DisplayName：实体 Key / 表名 / EntityOrder 位置 / 端点 / 权限一律不变（导入识别按 Key + 列头名）。
        DataExchangeRegistry.Registry["Workstation"].DisplayName.Should().Be("基础资料-工位管理");
        DataExchangeRegistry.Registry["Employee"].DisplayName.Should().Be("基础资料-员工管理");
        DataExchangeRegistry.Registry["ConfigParameter"].DisplayName.Should().Be("系统-全局参数");
        // ContextOrder 同步：新增「基础资料」组；「扫码」组已无任何注册实体 → 死前缀一并移除
        DataExchangeRegistry.ContextOrder.Should().Contain("基础资料");
        DataExchangeRegistry.ContextOrder.Should().NotContain("扫码");
    }

    [Fact]
    public void Registry_CertificateItem_含质保书外键列()
    {
        var def = DataExchangeRegistry.Registry["CertificateItem"];
        var fkCol = def.Columns.First(c => c.FkEntityKey == "Certificate");

        fkCol.IsFkColumn.Should().BeTrue();
        fkCol.FkLookupProperty.Should().Be("CertificateNo");
        fkCol.FkTargetProperty.Should().Be("CertificateId");
    }

    [Fact]
    public void Registry_Ncr_含来源不合格反馈单外键列()
    {
        var def = DataExchangeRegistry.Registry["Ncr"];
        var fkCol = def.Columns.First(c => c.FkEntityKey == "NonconformingFeedback");

        fkCol.IsFkColumn.Should().BeTrue();
        fkCol.FkLookupProperty.Should().Be("Id");
        fkCol.FkTargetProperty.Should().Be("NonconformingFeedbackId");
    }

    [Fact]
    public void Registry_工段委外_含计价三字段()
    {
        var def = DataExchangeRegistry.Registry["SectionOutsource"];
        var headers = def.Columns.Select(c => c.Header).ToList();

        headers.Should().Contain("计价单位");
        headers.Should().Contain("单价");
        headers.Should().Contain("总金额");
    }

    [Fact]
    public void Registry_不合格反馈与巡检_产类标记为IsSystem()
    {
        // 产类由服务端按批次自动计算（非用户录入）→ 仅可导出，导入不得覆盖
        foreach (var key in new[] { "NonconformingFeedback", "InspectionPatrol" })
        {
            var def = DataExchangeRegistry.Registry[key];
            def.Columns.FirstOrDefault(c => c.Property == "ProductStatus")
                ?.IsSystem.Should().BeTrue($"实体 {key} 的产类由服务端计算，应标记为系统列");
        }
    }

    // ========== GenerateTemplateAsync ==========

    [Fact]
    public async Task GenerateTemplateAsync_仓库_生成有效Excel()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.GenerateTemplateAsync("Warehouse");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        sheet.Should().NotBeNull();
        // 模板含 ID 系统列（第1列，与"下载数据"列完全一致）
        sheet.Cells[1, 1].Value.Should().Be("ID");
        sheet.Cells[1, 2].Value.Should().Be("仓库编码");
        sheet.Cells[1, 3].Value.Should().Be("仓库名称");
    }

    [Fact]
    public async Task GenerateTemplateAsync_客户档案_生成有效Excel()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.GenerateTemplateAsync("CustomerProfile");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        sheet.Should().NotBeNull();
        // 模板含 ID 系统列（第1列，与"下载数据"列完全一致）
        sheet.Cells[1, 1].Value.Should().Be("ID");
        sheet.Cells[1, 2].Value.Should().Be("客户编码");
        sheet.Cells[1, 3].Value.Should().Be("客户单位");
    }

    [Fact]
    public async Task GenerateTemplateAsync_不支持的实体_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.GenerateTemplateAsync("NonExistent");
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不支持*");
    }

    [Fact]
    public async Task GenerateTemplateAsync_含示例数据()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.GenerateTemplateAsync("Warehouse");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 第2行应有示例数据：ID 列（第1列）留空，业务列（第2列起）有示例值
        sheet.Cells[2, 1].Value.Should().BeNull();
        sheet.Cells[2, 2].Value.Should().NotBeNull();
    }

    // ========== ExportAsync ==========

    [Fact]
    public async Task ExportAsync_仓库_导出包含种子数据()
    {
        var ctx = CreateDbContext();
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "测试仓库", SortOrder = 1, IsActive = true });
        ctx.Warehouses.Add(new Warehouse { Code = "WH002", Name = "二号仓库", SortOrder = 2, IsActive = true });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Warehouse");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 表头 + 2行数据 = 3行
        sheet.Dimension.Rows.Should().Be(3);
        // 导出含 ID 系统列（第1列），业务列从第2列开始
        sheet.Cells[2, 1].Value.ToString().Should().Be("1");
        sheet.Cells[2, 2].Value.Should().Be("WH001");
        sheet.Cells[2, 3].Value.Should().Be("测试仓库");
        sheet.Cells[3, 1].Value.ToString().Should().Be("2");
        sheet.Cells[3, 2].Value.Should().Be("WH002");
    }

    [Fact]
    public async Task ExportAsync_无数据_导出仅表头()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.ExportAsync("Warehouse");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 只有表头行
        sheet.Dimension.Rows.Should().Be(1);
    }

    [Fact]
    public async Task ExportAsync_不支持的实体_抛出BusinessException()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var act = () => svc.ExportAsync("NonExistent");
        await act.Should().ThrowAsync<BusinessException>().WithMessage("*不支持*");
    }

    [Fact]
    public async Task ExportAsync_牌号对照_导出含枚举转换()
    {
        var ctx = CreateDbContext();
        ctx.StandardGradeMappings.Add(new StandardGradeMapping
        {
            StandardGrade = "Q345B",
            PlantGrade = "Q345B",
            Density = 7.85m,
            SpecialMaterial = true
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("StandardGradeMapping");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 验证表头包含特殊材料列
        var headers = new List<string>();
        for (int c = 1; c <= sheet.Dimension.Columns; c++)
            headers.Add(sheet.Cells[1, c].Value?.ToString() ?? "");

        headers.Should().Contain("特殊材料");
    }

    [Fact]
    public async Task ExportAsync_客户档案_含状态枚举中文值()
    {
        var ctx = CreateDbContext();
        ctx.CustomerProfiles.Add(new CustomerProfile
        {
            CustomerCode = "C001",
            CustomerUnit = "测试客户",
            CustomerShortName = "测试客户简称",
            Salesman = "张三",
            Status = Core.Enums.CustomerStatus.Active
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("CustomerProfile");

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 表头 + 1行数据
        sheet.Dimension.Rows.Should().Be(2);
    }

    // ========== 所有实体可导出 ==========

    public static IEnumerable<object[]> AllEntityKeys =>
        DataExchangeRegistry.Registry.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(AllEntityKeys))]
    public async Task ExportAsync_所有实体_无数据时不报错(string entityKey)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.ExportAsync(entityKey);

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        sheet.Should().NotBeNull();
        // 至少表头行
        sheet.Dimension.Rows.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(AllEntityKeys))]
    public async Task GenerateTemplateAsync_所有实体_不报错(string entityKey)
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var bytes = await svc.GenerateTemplateAsync(entityKey);

        bytes.Should().NotBeNullOrEmpty();
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        sheet.Should().NotBeNull();
    }

    // ========== 导入测试（使用 TestableDataExchangeService 跳过原生 SQL 约束管理） ==========

    /// <summary>
    /// 创建测试 Excel 文件的 byte[]
    /// </summary>
    private static byte[] CreateTestExcel(string sheetName, List<string> headers, List<List<string?>> rows)
    {
        using var package = new ExcelPackage();
        var sheet = package.Workbook.Worksheets.Add(sheetName);
        for (int c = 0; c < headers.Count; c++)
            sheet.Cells[1, c + 1].Value = headers[c];
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < headers.Count && c < rows[r].Count; c++)
            {
                if (rows[r][c] != null)
                    sheet.Cells[r + 2, c + 1].Value = rows[r][c];
            }
        }
        return package.GetAsByteArray();
    }

    private TestableDataImportService CreateTestableService(AppDbContext ctx)
    {
        var loggerMock = new Mock<ILogger<DataImportService>>();
        return new TestableDataImportService(ctx, loggerMock.Object);
    }

    [Fact]
    public async Task ImportAsync_仓库_基础导入()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("仓库档案", new() { "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() { new() { "WH001", "一号仓库", "1", "是" } });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();
        var saved = await ctx.Warehouses.FirstOrDefaultAsync(w => w.Code == "WH001");
        saved.Should().NotBeNull();
        saved!.Name.Should().Be("一号仓库");
        saved.SortOrder.Should().Be(1);
        saved.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_仓库_覆盖已有记录()
    {
        var ctx = CreateDbContext();
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "旧名称", SortOrder = 1, IsActive = true });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("仓库档案", new() { "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() { new() { "WH001", "新名称", "2", "是" } });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();

        var saved = await ctx.Warehouses.FirstAsync(w => w.Code == "WH001");
        saved.Name.Should().Be("新名称");
        saved.SortOrder.Should().Be(2);
    }

    [Fact]
    public async Task ImportAsync_仓库_带ID但ID不存在_报错()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 模板含 ID 列：填写库中不存在的 ID → 报错（防静默变新增导致重复）
        var bytes = CreateTestExcel("仓库档案", new() { "ID", "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() { new() { "9999", "WH001", "不存在ID", "1", "是" } });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.Errors.Should().Contain(e => e.Message.Contains("ID 为 9999"));
        // 全部行失败 → 整体回滚（不再提交空变更），避免"先删后插"清理已删记录被固化
        result.HasRolledBack.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_订单项次_先删后插_带旧ID回导不丢数据()
    {
        var ctx = CreateDbContext();
        var order = new SalesOrder
        {
            OrderNumber = "SO001",
            SignDate = new DateTime(2026, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "张三",
        };
        ctx.SalesOrders.Add(order);
        await ctx.SaveChangesAsync();

        ctx.OrderItems.Add(new OrderItem
        {
            SalesOrderId = order.Id,
            OrderNumber = "SO001",
            Sequence = 1,
            DeliveryDate = new DateTime(2026, 3, 1),
            SettlementMethod = SettlementMethod.Weighing,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            StandardNo = "GB/T14976",
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            StandardGrade = "304",
            PlantGrade = "304",
            Density = 7.93m,
            OuterDiameter = 89m,
            WallThickness = 5m,
            Specification = "89x5",
            LengthStatus = LengthStatus.Fixed,
            ContractWeight = 1000m,
            TheoreticalWeight = 1000m,
        });
        await ctx.SaveChangesAsync();
        var oldId = await ctx.OrderItems.Select(i => i.Id).FirstAsync();

        var svc = CreateTestableService(ctx);

        // 模拟"下载数据后原样回导"：ID 列填旧记录 ID。
        // OrderItem 属"先删后插"实体，导入前会清空该订单下全部项次并登记被删 ID，
        // 带这些 ID 的行必须按新增写入，否则会报"ID 不存在"→ 清理已落库而重建全失败 = 静默删数据。
        var bytes = CreateTestExcel("订单项次",
            new() { "ID", "订单号", "项次号", "交货日期", "延期罚款", "结算方式", "物料名称", "产品标准编码",
                    "交货状态", "标准牌号", "工厂牌号", "密度(g/cm³)", "外径(mm)", "壁厚(mm)", "规格",
                    "外径下偏差(mm)", "外径上偏差(mm)", "壁厚下偏差(mm)", "壁厚上偏差(mm)", "长度状态",
                    "合同重量(kg)", "理算重量(kg)" },
            new() { new() { oldId.ToString(), "SO001", "1", "2026-03-01", "否", "Weighing", "SeamlessPipe", "GB/T14976",
                            "SolutionAnnealedAndPickled", "304", "304", "7.93", "89", "5", "89x5",
                            "-0.5", "0.5", "-0.4", "0.4", "Fixed", "1200", "1200" } });

        var result = await svc.ImportAsync("OrderItem", bytes, "test");

        result.SuccessCount.Should().Be(1, "先删后插实体的带旧 ID 行应按新增写入，而非报 ID 不存在");
        result.FailedCount.Should().Be(0);
        result.HasRolledBack.Should().BeFalse();

        var items = await ctx.OrderItems.Where(i => i.SalesOrderId == order.Id).ToListAsync();
        items.Should().HaveCount(1, "整组替换后订单下仍应有 1 条项次，不能因 ID 校验失败而清空");
        items[0].Sequence.Should().Be(1);
        items[0].ContractWeight.Should().Be(1200m);
    }

    [Fact]
    public async Task ImportAsync_订单项次_先删后插_全部行失败_整体回滚()
    {
        var ctx = CreateDbContext();
        var order = new SalesOrder
        {
            OrderNumber = "SO001",
            SignDate = new DateTime(2026, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "张三",
        };
        ctx.SalesOrders.Add(order);
        await ctx.SaveChangesAsync();

        ctx.OrderItems.Add(new OrderItem
        {
            SalesOrderId = order.Id,
            OrderNumber = "SO001",
            Sequence = 1,
            DeliveryDate = new DateTime(2026, 3, 1),
            SettlementMethod = SettlementMethod.Weighing,
            PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
            DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
            StandardGrade = "304",
            PlantGrade = "304",
            Density = 7.93m,
            OuterDiameter = 89m,
            WallThickness = 5m,
            Specification = "89x5",
            LengthStatus = LengthStatus.Fixed,
            ContractWeight = 1000m,
            TheoreticalWeight = 1000m,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);

        // 长度状态填非法档位 → 该行必然失败；清理块已删除旧项次，全部行失败时必须整体回滚
        var bytes = CreateTestExcel("订单项次",
            new() { "订单号", "项次号", "交货日期", "延期罚款", "结算方式", "物料名称", "产品标准编码",
                    "交货状态", "标准牌号", "工厂牌号", "密度(g/cm³)", "外径(mm)", "壁厚(mm)", "规格",
                    "外径下偏差(mm)", "外径上偏差(mm)", "壁厚下偏差(mm)", "壁厚上偏差(mm)", "长度状态",
                    "合同重量(kg)", "理算重量(kg)" },
            new() { new() { "SO001", "1", "2026-03-01", "否", "Weighing", "SeamlessPipe", "GB/T14976",
                            "SolutionAnnealedAndPickled", "304", "304", "7.93", "89", "5", "89x5",
                            "-0.5", "0.5", "-0.4", "0.4", "不存在的长度档位", "1200", "1200" } });

        var result = await svc.ImportAsync("OrderItem", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.HasRolledBack.Should().BeTrue("全部行失败时必须整体回滚，避免'先删后插'清理已删的旧记录被提交");
    }

    [Fact]
    public async Task ImportAsync_仓库_多行批量导入()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("仓库档案", new() { "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() {
                new() { "WH001", "一号仓库", "1", "是" },
                new() { "WH002", "二号仓库", "2", "是" },
                new() { "WH003", "三号仓库", "3", "否" },
            });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.SuccessCount.Should().Be(3);
        var count = await ctx.Warehouses.CountAsync();
        count.Should().Be(3);
    }

    [Fact]
    public async Task ImportAsync_仓库_可空字段不填()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 备注是可空字段，不填应正常导入
        var bytes = CreateTestExcel("仓库档案", new() { "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() { new() { "WH001", "无备注仓库", "1", "是" } });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();
    }

    [Fact]
    public async Task ImportAsync_客户档案_含枚举状态()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("客户档案", new() { "客户编码", "客户单位", "业务员", "客户简称", "状态", "备注" },
            new() { new() { "C001", "测试客户", "张三", "测试客户简称", "启用", "" } });

        var result = await svc.ImportAsync("CustomerProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.CustomerProfiles.FirstAsync(c => c.CustomerCode == "C001");
        saved.Status.Should().Be(CustomerStatus.Active);
        saved.CustomerShortName.Should().Be("测试客户简称");
    }

    [Fact]
    public async Task ImportAsync_牌号对照_含枚举和decimal()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("牌号对照", new() { "标准牌号", "工厂牌号", "密度(g/cm³)", "特殊材料" },
            new() { new() { "Q345B", "Q345B", "7.85", "是" } });

        var result = await svc.ImportAsync("StandardGradeMapping", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.StandardGradeMappings.FirstAsync(s => s.StandardGrade == "Q345B");
        saved.PlantGrade.Should().Be("Q345B");
        saved.Density.Should().Be(7.85m);
        saved.SpecialMaterial.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_供应商_自动生成编码()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 供应商编码是系统字段（SupplierCode → SU），不应在Excel中填
        var bytes = CreateTestExcel("供应商档案", new() { "供应商全称", "供应商", "物料分类", "是否启用" },
            new() { new() { "测试供应商有限公司", "测试供应商", "备料成品", "是" } });

        var result = await svc.ImportAsync("SupplierProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.SupplierProfiles.FirstAsync(s => s.SupplierFullName == "测试供应商有限公司");
        saved.SupplierName.Should().Be("测试供应商");
        saved.SupplierCode.Should().Be("SU0001");
        saved.MaterialCategory.Should().Be("Finished", "物料分类中文应落库为 MaterialType 枚举名英文");
        saved.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_供应商_自动编码递增()
    {
        var ctx = CreateDbContext();
        ctx.SupplierProfiles.Add(new SupplierProfile
        {
            SupplierCode = "SU0001",
            SupplierFullName = "已有供应商",
            SupplierName = "已有供应商",
            MaterialCategory = "Finished",
            IsActive = true
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("供应商档案", new() { "供应商全称", "供应商", "物料分类", "是否启用" },
            new() { new() { "新供应商有限公司", "新供应商", "备料成品", "是" } });

        var result = await svc.ImportAsync("SupplierProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.SupplierProfiles.FirstAsync(s => s.SupplierFullName == "新供应商有限公司");
        saved.SupplierCode.Should().Be("SU0002");
    }

    [Fact]
    public async Task ImportAsync_设备_FK引用和复合字段()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("设备", new() { "设备编号", "设备名称", "型号规格", "是否需点检", "是否需保养", "生命周期", "作用类型" },
            new() { new() { "EQ001", "冷拔机", "LB-100", "是", "是", "在用", "主生产设备" } });

        var result = await svc.ImportAsync("Equipment", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.Equipment.FirstAsync(e => e.EquipmentCode == "EQ001");
        saved.EquipmentName.Should().Be("冷拔机");
        saved.NeedInspection.Should().BeTrue();
        saved.NeedMaintenance.Should().BeTrue();
        saved.LifecycleStatus.Should().Be("Active");
        saved.UsageType.Should().Be("Primary");
    }

    [Fact]
    public async Task ImportAsync_返回统计正确()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("仓库档案", new() { "仓库编码", "仓库名称", "显示顺序", "是否启用" },
            new() {
                new() { "WH001", "一号", "1", "是" },
                new() { "WH002", "二号", "2", "是" },
            });

        var result = await svc.ImportAsync("Warehouse", bytes, "test");

        result.TotalRows.Should().Be(2);
        result.SuccessCount.Should().Be(2);
        result.FailedCount.Should().Be(0);
        result.Errors.Should().BeEmpty();
    }

    // ========== 进口增强测试 ==========

    [Fact]
    public async Task ImportAsync_生产批次_含多FK和枚举()
    {
        var ctx = CreateDbContext();
        // 先建仓库（FK 依赖）
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "原料仓", SortOrder = 1, IsActive = true });
        await ctx.SaveChangesAsync();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("生产批次", new()
        {
            "生产批号", "状态", "制造物品", "强制完成",
            "工单号", "订单号",
            "签订日期", "业务员", "交货日期",
            "物料名称", "结算方式", "标准编码", "交货状态", "工厂牌号", "规格",
            "长度状态", "总数量(支)", "总米数(m)", "总重量(kg)", "总项次数", "技术要求",
            "仓库编码", "延期罚款",
        }, new()
        {
            new()
            {
                "B2026001",
                EnumHelper.GetDisplayName(typeof(BatchStatus), BatchStatus.InProgress),       // 状态
                EnumHelper.GetDisplayName(typeof(MaterialType), MaterialType.OrderFinished), // 制造物品
                "是",                                                                         // 强制完成
                "WO001", "SO2026001",
                "2026-01-15", "张三", "2026-06-01",
                EnumHelper.GetDisplayName(typeof(PipeManufacturingType), PipeManufacturingType.SeamlessPipe),     // 物料名称
                EnumHelper.GetDisplayName(typeof(SettlementMethod), SettlementMethod.Weighing), // 结算方式
                "GB/T 14976",
                EnumHelper.GetDisplayName(typeof(DeliveryState), DeliveryState.SolutionAnnealedAndPickled),
                "304", "48*4",
                EnumHelper.GetDisplayName(typeof(LengthStatus), LengthStatus.Fixed),           // 长度状态
                "100", "600", "5000", "2",
                EnumHelper.GetDisplayName(typeof(RequirementType), RequirementType.Special),   // 技术要求
                "WH001",                                                                       // FK→Warehouse
                "是",                                                                          // 延期罚款
            },
        });

        var result = await svc.ImportAsync("ProductionBatch", bytes, "test");

        result.HasRolledBack.Should().BeFalse();
        result.Errors.Should().BeEmpty();
        result.SuccessCount.Should().Be(1);
        result.FailedCount.Should().Be(0);

        var saved = await ctx.ProductionBatches.FirstAsync(b => b.ProductionBatchNo == "B2026001");
        saved.ProductionBatchNo.Should().Be("B2026001");
        saved.Status.Should().Be(BatchStatus.InProgress);
        saved.ManufacturingItem.Should().Be(nameof(MaterialType.OrderFinished));
        saved.IsForceCompleted.Should().BeTrue();
        saved.WorkOrderNo.Should().Be("WO001");
        saved.SalesOrderNo.Should().Be("SO2026001");
        saved.MaterialName.Should().Be(nameof(PipeManufacturingType.SeamlessPipe));
        saved.SettlementMethod.Should().Be(nameof(SettlementMethod.Weighing));
        saved.StandardCode.Should().Be("GB/T 14976");
        saved.DeliveryState.Should().Be(nameof(DeliveryState.SolutionAnnealedAndPickled));
        saved.PlantGrade.Should().Be("304");
        saved.Specification.Should().Be("48*4");
        saved.LengthStatus.Should().Be(nameof(LengthStatus.Fixed));
        saved.TotalQuantity.Should().Be(100);
        saved.TotalMeters.Should().Be(600m);
        saved.TotalWeight.Should().Be(5000m);
        saved.TotalItemCount.Should().Be(2);
        saved.TechnicalRequirements.Should().Be(nameof(RequirementType.Special));
        saved.DelayPenalty.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_非法枚举值_失败()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 客户档案的"状态"列传入不存在的枚举值
        var bytes = CreateTestExcel("客户档案", new() { "客户编码", "客户单位", "业务员", "状态" },
            new() { new() { "C001", "测试客户", "张三", "未知状态" } });

        var result = await svc.ImportAsync("CustomerProfile", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.Errors.Should().Contain(e => e.Message.Contains("无法识别值") || e.Message.Contains("未知状态"));
    }

    [Fact]
    public async Task ImportAsync_不存在的FK引用_导入失败()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 引用一个不存在的工单号（工单-成品采购计划 工单号 FK → WorkOrder.WorkOrderNo）
        var bytes = CreateTestExcel("工单-成品采购计划",
            new() { "工单号", "计划日期", "成品类型", "工厂牌号", "规格", "外径负公差(mm)", "外径正公差(mm)", "壁厚负公差(mm)", "壁厚正公差(mm)", "长度状态", "交货状态", "采购重量(kg)" },
            new() { new() { "WO-NOT-EXIST", "2026-08-26", "Order", "304", "48*4", "0.5", "0.5", "0.5", "0.5", "Fixed", "SolutionAnnealedAndPickled", "100" } });

        var result = await svc.ImportAsync("PurchaseFinishedPlan", bytes, "test");

        // FK 解析失败 → 行级错误，SuccessCount = 0 → 全部行失败触发整体回滚
        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.HasRolledBack.Should().BeTrue();
        result.Errors.Should().ContainSingle(e =>
            e.Message.Contains("外键解析失败") && e.Message.Contains("工单号"));

        // 数据库中没有新记录
        ctx.PurchaseFinishedPlans.Count().Should().Be(0);
    }

    // ========== 工段 SectionName 中文↔Key 往返 ==========

    [Fact]
    public async Task ExportAsync_工位_工段存储Key导出为中文()
    {
        var ctx = CreateDbContext();
        ctx.Workstations.Add(new Workstation
        {
            Code = "W001",
            Name = "1号抛光",
            EquipmentName = "抛光机",
            SectionName = SectionKeys.OuterPolish, // 存储为英文 Key
            ReportType = "ProductionRecord",
            IsActive = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Workstation");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 表头：ID/工位编码/工位名称/设备名称/工段/检验项/报工模板类型/是否启用 → 第 5 列（ID 为系统列前置）
        sheet.Cells[1, 5].Value.Should().Be("工段/检验项");
        sheet.Cells[2, 5].Value.Should().Be("外抛", "SectionName 存储 Key，导出应转显示中文");
        sheet.Cells[2, 2].Value.Should().Be("W001");
    }

    [Fact]
    public async Task ImportAsync_工位_工段中文落库为Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("配置-工位管理", new() { "工位编码", "工位名称", "设备名称", "工段/检验项", "报工模板类型", "是否启用" },
            new() { new() { "W001", "1号抛光", "抛光机", "外抛光", "ProductionRecord", "是" } });

        var result = await svc.ImportAsync("Workstation", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.Errors.Should().BeEmpty();
        var saved = await ctx.Workstations.FirstAsync(w => w.Code == "W001");
        saved.SectionName.Should().Be(SectionKeys.OuterPolish, "Excel 中文工段导入应落库为英文 Key");
        saved.Name.Should().Be("1号抛光");
        saved.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ImportAsync_工位_工段填Key值也兼容()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // Excel 中直接填英文 Key（SectionKeys.ToKey 幂等，原样通过）
        var bytes = CreateTestExcel("配置-工位管理", new() { "工位编码", "工段/检验项", "报工模板类型", "是否启用" },
            new() { new() { "W002", SectionKeys.CutToLength, "ProductionRecord", "是" } });

        var result = await svc.ImportAsync("Workstation", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.Workstations.FirstAsync(w => w.Code == "W002");
        saved.SectionName.Should().Be(SectionKeys.CutToLength);
    }

    [Fact]
    public async Task ImportAsync_工位_工段别名也归一()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // Excel 中填别名"切管"，应归一为 OilPipeCut
        var bytes = CreateTestExcel("配置-工位管理", new() { "工位编码", "工段/检验项", "报工模板类型", "是否启用" },
            new() { new() { "W003", "切管", "ProductionRecord", "是" } });

        var result = await svc.ImportAsync("Workstation", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.Workstations.FirstAsync(w => w.Code == "W003");
        saved.SectionName.Should().Be(SectionKeys.OilPipeCut);
    }

    [Fact]
    public async Task ImportAsync_工段定义_工段中文名原样保留不被归一为Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 本实体的 SectionName 存的是「中文显示名」（英文 Key 在 SectionKey 列），与工位/员工等存 Key 的实体不同；
        // 若走统一的工段 Key 归一，一次上传就会把配置页里的中文工段名全改写成英文（2026-09-26 事故）
        var bytes = CreateTestExcel("结构-工段",
            new() { "工段名称", "稳定Key", "显示顺序", "是否启用" },
            new() { new() { "固溶", SectionKeys.Solution, "5", "是" } });

        var result = await svc.ImportAsync("StandardWorkDay", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.Errors.Should().BeEmpty();
        var saved = await ctx.StandardWorkDays.FirstAsync(w => w.SectionKey == SectionKeys.Solution);
        saved.SectionName.Should().Be("固溶", "工段定义的工段名称是中文显示名，导入不得归一为英文 Key");
    }

    [Fact]
    public async Task ImportAsync_生产模式定义_生产模式名称中文原样保留不被归一为Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 同为「列名相同、语义不同」：本实体的 ProcessName 存的是「中文显示名」（英文 Key 在 ProcessKey 列），
        // 与员工 GroupName / ProcessGroup.ProcessGroupName 等存 Key 的列不同；
        // 若走统一的生产模式 Key 归一，「60冷轧」会被改写成「ColdRoll60」（2026-09-26 同类问题）
        var bytes = CreateTestExcel("结构-生产模式",
            new() { "稳定Key(ProcessKeys)", "生产模式显示名", "显示顺序", "是否启用" },
            new() { new() { ProcessKeys.ColdRoll60, "60冷轧", "3", "是" } });

        var result = await svc.ImportAsync("ProcessDefinition", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.Errors.Should().BeEmpty();
        var saved = await ctx.ProcessDefinitions.FirstAsync(w => w.ProcessKey == ProcessKeys.ColdRoll60);
        saved.ProcessName.Should().Be("60冷轧", "生产模式定义的生产模式名称是显示名，导入不得归一为英文 Key");
    }

    // ========== 枚举/字典列英文修复（V2.17） ==========

    [Fact]
    public void Registry_字典枚举列_已标isEnum并映射正确()
    {
        // 第一类：存英文枚举名的 string 属性列 → 标 isEnum，EnumHelper 已注册中文
        (string entity, string prop, Type enumType)[] cases =
        {
            ("SupplierProfile", "MaterialCategory", typeof(MaterialType)),
            ("PurchaseOrder", "MaterialCategory", typeof(MaterialType)),
            ("SubcontractReturnItem", "MaterialCategory", typeof(MaterialType)),
            ("Workstation", "ReportType", typeof(ReportTemplateType)),
            ("ProductionBatch", "CutDoubt", typeof(CutDoubtType)),
        };
        foreach (var (entity, prop, enumType) in cases)
        {
            var col = DataExchangeRegistry.Registry[entity].Columns.First(c => c.Property == prop);
            col.IsEnum.Should().BeTrue($"{entity}.{prop} 应标 isEnum");
            col.EnumType.Should().Be(enumType, $"{entity}.{prop} 枚举类型应为 {enumType.Name}");
        }
    }

    [Fact]
    public void DataExchangeValueHelper_字典字段_双向转换()
    {
        // 第二类：string 属性但存英文 Key 的字段，集中双向映射
        DataExchangeValueHelper.ToDisplay("DataSource", "SCAN").Should().Be("扫码");
        DataExchangeValueHelper.ToDisplay("DataSource", "MANUAL").Should().Be("手动");
        DataExchangeValueHelper.ToKey("DataSource", "扫码").Should().Be("SCAN");
        DataExchangeValueHelper.ToKey("DataSource", "手动").Should().Be("MANUAL");

        DataExchangeValueHelper.ToDisplay("UsageMode", "All").Should().BeNull(); // 使用模式字段已删除

        DataExchangeValueHelper.ToDisplay("ProcessType", "Piercing").Should().Be("穿孔");
        DataExchangeValueHelper.ToKey("ProcessType", "穿孔").Should().Be("Piercing");

        DataExchangeValueHelper.ToDisplay("Module", "Order").Should().Be("订单");
        DataExchangeValueHelper.ToDisplay("Module", "Batch").Should().Be("批次");
        DataExchangeValueHelper.ToDisplay("Module", "WorkOrder").Should().Be("工单");
        DataExchangeValueHelper.ToKey("Module", "订单").Should().Be("Order");

        // 不合格反馈「来源检验项目」仍走逗号枚举串翻译（员工成检项目资质字段已于 2026-10-19 删除）
        DataExchangeValueHelper.ToDisplay("SourceInspectionItem", "Ultrasonic,EddyCurrent").Should().Be("超声波,涡流");
        DataExchangeValueHelper.ToKey("SourceInspectionItem", "超声波,涡流").Should().Be("Ultrasonic,EddyCurrent");

        // 未识别属性/值 → null（原样兜底）
        DataExchangeValueHelper.ToDisplay("UnknownProp", "Any").Should().BeNull();
        DataExchangeValueHelper.ToKey("UnknownProp", "Any").Should().BeNull();
    }

    [Fact]
    public async Task ExportAsync_工位_报工模板类型导出中文()
    {
        var ctx = CreateDbContext();
        ctx.Workstations.Add(new Workstation
        {
            Code = "W001",
            Name = "1号抛光",
            SectionName = SectionKeys.OuterPolish,
            ReportType = "ProductionRecord", // 存 ReportTemplateType 枚举名英文
            IsActive = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Workstation");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colIdx = Enumerable.Range(1, sheet.Dimension.Columns).First(c => sheet.Cells[1, c].Value?.ToString() == "报工模板类型");
        sheet.Cells[2, colIdx].Value.Should().Be("普通报工", "ReportType 存英文枚举名，导出应转中文");
    }

    [Fact]
    public async Task ExportAsync_供应商_物料分类导出中文()
    {
        var ctx = CreateDbContext();
        ctx.SupplierProfiles.Add(new SupplierProfile
        {
            SupplierCode = "SUP001",
            SupplierFullName = "某供应商",
            SupplierName = "某供应商",
            MaterialCategory = "Finished", // 存 MaterialType 枚举名英文
            IsActive = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("SupplierProfile");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colIdx = Enumerable.Range(1, sheet.Dimension.Columns).First(c => sheet.Cells[1, c].Value?.ToString() == "物料分类");
        sheet.Cells[2, colIdx].Value.Should().Be("备料成品", "MaterialCategory 存英文枚举名，导出应转中文");
    }

    // ========== 字典/枚举列导出中文（2026-09-03 数据工具修复） ==========

    [Fact]
    public async Task ExportAsync_员工_岗位类别岗位直出生产模式工段多值导出中文()
    {
        var ctx = CreateDbContext();
        ctx.Employees.Add(new Employee
        {
            Code = "E-DICT",
            Name = "字典列",
            Department = "车间生产",              // 2026-11-02 起为自由文本，直存直出
            Position = "酸洗",                    // 同上
            GroupName = "ColdRoll60,ColdRoll50", // 生产模式逗号列表（曾整串单译失败 → 英文）
            SectionName = "CutToLength,OilPipeCut", // 工段逗号列表（曾整串单译失败 → 中英混淆）
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Employee");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        string Cell(string header) => sheet.Cells[2, Enumerable.Range(1, sheet.Dimension.Columns)
            .First(c => sheet.Cells[1, c].Value?.ToString() == header)].Value?.ToString() ?? "";

        Cell("岗位类别").Should().Be("车间生产", "岗位类别为自由文本，导出原样输出");
        Cell("岗位").Should().Be("酸洗", "岗位为自由文本，导出原样输出");
        Cell("生产模式").Should().Be(string.Join("、", new[] { "ColdRoll60", "ColdRoll50" }.Select(k => ProcessKeys.ToChinese(k))),
            "生产模式为逗号列表，导出应逐项转中文后用顿号连接");
        Cell("工段").Should().Be(string.Join("、", new[] { "CutToLength", "OilPipeCut" }.Select(k => SectionKeys.ToChinese(k))),
            "工段为逗号列表，导出应逐项转中文，避免中英混淆");
    }

    [Fact]
    public async Task ExportAsync_不合格报告_来源检验项目导出中文()
    {
        var ctx = CreateDbContext();
        ctx.Set<Ncr>().Add(new Ncr
        {
            ReportDate = DateTime.Today,
            ProductionBatchNo = "B-NCR-DICT",
            SourceInspectionItem = "VisualInspection", // 存量枚举名（2026-11-02 起检验项与工段并级，导出时归一为「表检」）
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Ncr");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colIdx = Enumerable.Range(1, sheet.Dimension.Columns).First(c => sheet.Cells[1, c].Value?.ToString() == "来源检验项目");
        sheet.Cells[2, colIdx].Value.Should().Be(SectionKeys.ToChinese(SectionKeys.Inspection),
            "来源检验项目导出应转中文（存量枚举名 VisualInspection 归一为「表检」）");
    }

    [Fact]
    public async Task ExportAsync_库存批次_定尺切割匹配为系统列不进入导出()
    {
        var ctx = CreateDbContext();
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB-CUT",
            CutLengthMatchType = "FullMatch", // 存 CutLengthMatchType 枚举名英文
            // InventoryBatch 模型有非空必填列（InMemory 会校验 required）
            InboundSource = "Purchase",
            MaterialType = "Finished",
            PlantGrade = "304",
            SourceName = "来源",
            Specification = "48*4",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("InventoryBatch");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var headers = Enumerable.Range(1, sheet.Dimension.Columns)
            .Select(c => sheet.Cells[1, c].Value?.ToString()).ToList();
        headers.Should().NotContain("定尺切割匹配",
            "定尺切割匹配是系统计算列，2026-10-15 起不进导出与模板");
    }

    [Fact]
    public async Task ImportAsync_员工_中文生产模式工段多值_归一为英文Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var groupCn = string.Join("、", new[] { "ColdRoll60", "ColdRoll50" }.Select(k => ProcessKeys.ToChinese(k)));
        var sectionCn = string.Join("、", new[] { "CutToLength", "OilPipeCut" }.Select(k => SectionKeys.ToChinese(k)));

        // 模拟把"下载数据"改好中文后再导入：顿号连接的多值工段/生产模式应回 Key；
        // 岗位类别/岗位自 2026-11-02 起为自由文本，原样落库不翻译
        var bytes = CreateTestExcel("基础资料-员工管理", new() { "工号", "姓名", "岗位类别", "岗位", "生产模式", "工段" },
            new() { new() { "E-IMP", "导入员", "车间生产", "酸洗", groupCn, sectionCn } });

        var result = await svc.ImportAsync("Employee", bytes, "test");
        var errDetail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, errDetail);
        result.FailedCount.Should().Be(0, errDetail);

        var saved = await ctx.Employees.AsNoTracking().SingleAsync(e => e.Code == "E-IMP");
        saved.Department.Should().Be("车间生产", "岗位类别为自由文本，原样落库");
        saved.Position.Should().Be("酸洗", "岗位为自由文本，原样落库");
        saved.GroupName.Should().Be("ColdRoll60,ColdRoll50", "生产模式顿号中文列表应归一为英文逗号 Key 串");
        saved.SectionName.Should().Be("CutToLength,OilPipeCut", "工段顿号中文列表应归一为英文逗号 Key 串，不得存中文");
    }

    [Fact]
    public async Task ImportAsync_不合格报告_来源检验项目中文_归一为英文()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("质量-不合格报告", new() { "反馈日期", "生产批号", "来源检验项目" },
            new() { new() { "2026-09-03", "B-NCR-IMP", SectionKeys.ToChinese(SectionKeys.Inspection) } });

        var result = await svc.ImportAsync("Ncr", bytes, "test");
        var ncrErrDetail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, ncrErrDetail);
        result.FailedCount.Should().Be(0, ncrErrDetail);

        var saved = await ctx.Set<Ncr>().AsNoTracking().SingleAsync(n => n.ProductionBatchNo == "B-NCR-IMP");
        saved.SourceInspectionItem.Should().Be(SectionKeys.Inspection, "来源检验项目中文应归一为检验工段英文 Key");
    }

    // ========== 综合复查回归测试（2026-08-26） ==========

    [Fact]
    public async Task ImportAsync_覆盖行转换失败_不污染已跟踪实体()
    {
        var ctx = CreateDbContext();
        await SeedProductionBatchAsync(ctx, "B-POLL");
        var svc = CreateTestableService(ctx);

        // 覆盖行：工厂牌号（registry 顺序在长度状态之前）可转换、长度状态非法枚举 → 收集-再应用整体失败，不污染已跟踪实体
        var bytes = CreateTestExcel("生产批次", new() { "生产批号", "工厂牌号", "长度状态" },
            new() { new() { "B-POLL", "改", "未知长度" } });

        var result = await svc.ImportAsync("ProductionBatch", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.HasRolledBack.Should().BeTrue();
        result.Errors.Should().Contain(e => e.Message.Contains("无法识别值") && e.Message.Contains("未知长度"));

        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.ProductionBatchNo == "B-POLL");
        reloaded.PlantGrade.Should().Be("304", "转换失败时不得把已收集的工厂牌号写入已跟踪实体");
    }

    [Fact]
    public async Task ImportAsync_复合键FK解析失败_报错而非静默跳过()
    {
        var ctx = CreateDbContext();
        await SeedProductionBatchAsync(ctx, "B-CFK");
        var svc = CreateTestableService(ctx);

        // ProductionRecord「组内序号」= ProcessGroup 复合键 FK：生产模式不存在 → 应行级报错，不得静默留空
        var bytes = CreateTestExcel("批次-生产记录", new()
        {
            "生产批号", "组内序号", "生产模式名称", "制造规格", "工段名称", "执行日期"
        }, new()
        {
            new() { "B-CFK", "999", "冷轧", "48*4", "冷轧拔", "2026-08-26" }
        });

        var result = await svc.ImportAsync("ProductionRecord", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.HasRolledBack.Should().BeTrue();
        result.Errors.Should().Contain(e => e.Message.Contains("外键解析失败") && e.Message.Contains("组内序号"));
        ctx.Set<ProductionRecord>().Count().Should().Be(0);
    }

    [Fact]
    public async Task ImportAsync_检验记录_定尺为否时定尺长度落空()
    {
        // 2026-11-13：数据工具直写 DbContext，绕过了 QualityInspectionRecordService 写入侧的
        // 「定尺 = 否 → 定尺长度置 null」归一，导入层补齐同口径
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-QIR");
        ctx.ProcessGroups.Add(new ProcessGroup
        {
            ProductionBatchId = batch.Id,
            SequenceNumber = 1,
            ProcessName = "60冷轧",
            ManufacturingSpec = "48*4"
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("质量-检验记录", new()
        {
            "生产批号", "组内序号", "生产模式名称", "制造规格", "工段名称", "检验日期", "检验员", "定尺", "定尺长度"
        }, new()
        {
            // 两行须落在不同复合键（批次+生产模式+制造规格+工段+检验日期），否则第二行会被当成覆盖
            new() { "B-QIR", "1", "60冷轧", "48*4", "冷轧拔", "2026-11-13", "张三", "否", "6000" },
            new() { "B-QIR", "1", "60冷轧", "48*4", "冷轧拔", "2026-11-14", "李四", "是", "6000" }
        });

        var result = await svc.ImportAsync("QualityInspectionRecord", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(2, detail);
        result.FailedCount.Should().Be(0, detail);

        var records = await ctx.Set<QualityInspectionRecord>().AsNoTracking()
            .Where(r => r.ProductionBatchNo == "B-QIR")
            .ToListAsync();
        records.Should().HaveCount(2);
        var notFixed = records.Single(r => r.Inspector == "张三");
        notFixed.IsFixedLength.Should().BeFalse();
        notFixed.FixedLength.Should().BeNull("定尺=否 时导入层应清空定尺长度");
        var isFixed = records.Single(r => r.Inspector == "李四");
        isFixed.IsFixedLength.Should().BeTrue();
        isFixed.FixedLength.Should().Be("6000", "定尺=是 时定尺长度应原样保留");
    }

    [Fact]
    public async Task ExportAsync_生产记录_已下沉子表的定尺字段不进入导出()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-CUT");
        var pg = new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = "60冷轧", ManufacturingSpec = "48*4" };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        ctx.Set<ProductionRecord>().Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "60冷轧",
            SectionName = "冷轧拔",
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("ProductionRecord");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var headers = Enumerable.Range(1, sheet.Dimension.Columns)
            .Select(c => sheet.Cells[1, c].Value?.ToString()).ToList();
        headers.Should().NotContain("定尺切割匹配");
        headers.Should().NotContain("成品切割长度");
        headers.Should().NotContain("切后支数");
    }

    [Fact]
    public async Task ExportAsync_去油酸洗完工_班次导出中文()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-PKL");
        var pg = new ProcessGroup { ProductionBatchId = batch.Id, SequenceNumber = 1, ProcessName = "Pickling", ManufacturingSpec = "48*4" };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();
        // 2026-10-18 合表：酸洗入缸/出缸已并入 ProductionRecord，原 PicklingOutRecord 实体不再注册
        ctx.Set<ProductionRecord>().Add(new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = pg.Id,
            ProcessName = "Pickling",
            SectionName = SectionKeys.Pickle,
            SequenceNumber = 1,
            ExecDate = DateTime.Today,
            CompletedDate = DateTime.Today,
            CompletedShift = "DayShift", // 存 ShiftType 枚举名英文
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("ProductionRecord");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colIdx = Enumerable.Range(1, sheet.Dimension.Columns).First(c => sheet.Cells[1, c].Value?.ToString() == "完工班次");
        sheet.Cells[2, colIdx].Value.Should().Be("白班", "CompletedShift 存 ShiftType 枚举名，导出应转中文");
    }

    private async Task<ProductionBatch> SeedProductionBatchAsync(AppDbContext ctx, string batchNo = "B-001")
    {
        var batch = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            MaterialName = "无缝管",
            PlantGrade = "304",
            Specification = "48*4",
            Status = BatchStatus.InProgress,
            ProductionType = "Internal",
            ManufacturingItem = "OrderFinished",
            WorkOrderNo = "WO-001",
            SalesOrderNo = "SO-001",
            Salesman = "测试",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            LengthStatus = "Fixed",
            TechnicalRequirements = "按标准",
            SignDate = DateTime.Today,
            DeliveryDate = DateTime.Today.AddMonths(1),
            OuterDiameterNegative = 0.5m,
            OuterDiameterPositive = 0.5m,
            WallThicknessNegative = 0.5m,
            WallThicknessPositive = 0.5m,
            TotalQuantity = 100,
            TotalMeters = 600m,
            TotalWeight = 5000m,
            TotalItemCount = 2
        };
        ctx.ProductionBatches.Add(batch);
        await ctx.SaveChangesAsync();
        return batch;
    }

    // ========== 订单项次：系统自动计算列（规格/工厂牌号/密度/理算重量/壁厚类型） ==========

    private async Task<SalesOrder> SeedSalesOrderAsync(AppDbContext ctx, string orderNumber = "SO001")
    {
        var order = new SalesOrder
        {
            OrderNumber = orderNumber,
            SignDate = new DateTime(2026, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "张三",
        };
        ctx.SalesOrders.Add(order);
        await ctx.SaveChangesAsync();
        return order;
    }

    [Fact]
    public void Registry_订单项次_五个系统列固定排在列尾且标记为系统列()
    {
        var def = DataExchangeRegistry.Registry["OrderItem"];
        var systemHeaders = new[] { "规格", "工厂牌号", "密度(g/cm³)", "理算重量(kg)", "壁厚类型" };

        def.Columns.Should().HaveCountGreaterThanOrEqualTo(systemHeaders.Length);
        def.Columns.TakeLast(systemHeaders.Length).Select(c => c.Header)
            .Should().Equal(systemHeaders, "系统自动计算列必须固定排在列尾（2026-10-15 起已不进入导出/模板，仅保留注册表声明与导入跳过语义）");
        def.Columns.TakeLast(systemHeaders.Length).Should().OnlyContain(c => c.IsSystem,
            "列尾五列必须是系统列：导入跳过并按系统口径重算覆盖");
        // ID 列由 EntityDef 统一注入且标记 isSystem，属既有约定，是本实体唯一的「非列尾系统列」
        def.Columns.Where(c => c.IsSystem).Select(c => c.Header)
            .Should().Equal(new[] { "ID" }.Concat(systemHeaders),
                "除统一注入的 ID 外，不应再有其它系统列；新增系统列必须同步本断言并置于列尾");
    }

    [Fact]
    public void 所有实体_导出与模板列_不含系统列且保留ID()
    {
        foreach (var (key, def) in DataExchangeRegistry.Registry)
        {
            // 导出/模板只呈现基础字段：注册表全部系统列剔除，唯一例外是主键 ID
            def.ExportColumns.Where(c => c.IsSystem).Should().OnlyContain(c => c.Property == "Id",
                $"{key}: 导出/模板只允许保留主键 ID 这一个系统列");
            def.ExportColumns.Select(c => c.Property).Should().Contain("Id",
                $"{key}: 导出/模板必须保留主键 ID（覆盖导入按 ID 匹配：有 ID 替换、无 ID 新增）");
            def.ExportColumns.Should().HaveCount(def.Columns.Count(c => !c.IsSystem || c.Property == "Id"),
                $"{key}: ExportColumns 口径与注册表不一致");
        }
    }

    [Fact]
    public async Task ExportAsync与模板_订单项次_均不含系统计算列且首列为ID()
    {
        var ctx = CreateDbContext();
        var svc = CreateService(ctx);

        var outputs = new[]
        {
            await svc.ExportAsync("OrderItem"),
            await svc.GenerateTemplateAsync("OrderItem"),
        };

        foreach (var bytes in outputs)
        {
            using var package = new ExcelPackage(new MemoryStream(bytes));
            var sheet = package.Workbook.Worksheets[0];
            var headers = Enumerable.Range(1, sheet.Dimension!.Columns)
                .Select(c => sheet.Cells[1, c].Value?.ToString() ?? string.Empty)
                .ToList();

            headers[0].Should().Be("ID", "主键 ID 是唯一保留在导出/模板中的系统列，且位于最前");
            headers.Should().NotContain(new[] { "规格", "工厂牌号", "密度(g/cm³)", "理算重量(kg)", "壁厚类型" },
                "订单项次的 5 个系统计算列不得出现在导出/模板中（避免误以为需先在 Excel 算好再上传）");
            headers.Should().Contain("标准牌号", "人工录入的基础字段必须照常导出");
        }
    }

    [Fact]
    public async Task ImportAsync_订单项次_派生字段按标准牌号对照表重算_Excel系统列被忽略()
    {
        var ctx = CreateDbContext();
        var order = await SeedSalesOrderAsync(ctx);
        await SeedGradeMappingAsync(ctx, standardGrade: "304", plantGrade: "304-厂", density: 7.93m);
        var svc = CreateTestableService(ctx);

        // Excel 里故意填错系统列（工厂牌号/密度/规格/理算重量），验证导入以系统重算为准
        var bytes = CreateTestExcel("订单项次",
            new() { "订单号", "项次号", "交货日期", "结算方式", "物料名称", "产品标准编码", "交货状态",
                    "标准牌号", "工厂牌号", "密度(g/cm³)", "外径(mm)", "壁厚(mm)", "规格",
                    "外径下偏差(mm)", "外径上偏差(mm)", "壁厚下偏差(mm)", "壁厚上偏差(mm)", "长度状态",
                    "最大长度(mm)", "数量(支)", "合同重量(kg)", "理算重量(kg)" },
            new() { new() { "SO001", "1", "2026-03-01", "Weighing", "SeamlessPipe", "GB/T14976",
                            "SolutionAnnealedAndPickled", "304", "乱填牌号", "1.23", "89", "5", "乱填规格",
                            "-0.5", "0.5", "-0.4", "0.4", "Fixed", "6000", "100", "1200.44", "9999" } });

        var result = await svc.ImportAsync("OrderItem", bytes, "test");

        result.HasRolledBack.Should().BeFalse();
        result.SuccessCount.Should().Be(1);
        result.Warnings.Should().BeEmpty("标准牌号已登记，不应产生警告");

        var item = await ctx.OrderItems.FirstAsync(i => i.SalesOrderId == order.Id);
        item.PlantGrade.Should().Be("304-厂", "工厂牌号取自牌号对照表，不取 Excel");
        item.Density.Should().Be(7.93m);
        item.Specification.Should().Be("89*5", "规格由外径*壁厚重算");
        // 7.93 × π × (5−0.5×(−0.4)+0.5×0.4) × (89−0.5×(−0.5)+0.5×0.5) × 600 / 1000 = 6788.36 → 四舍五入 6788.4
        item.TheoreticalWeight.Should().Be(6788.4m, "理算重量按密度/规格/米数重算（Excel 里的 9999 被忽略）");
        item.ContractWeight.Should().Be(1200.4m, "合同重量前端收敛到 1 位小数（四舍五入）");
        item.WallThicknessType.Should().Be(
            WallThicknessTypeHelper.Compute(item.WallThicknessNegative, item.WallThicknessPositive));
    }

    [Fact]
    public async Task ImportAsync_订单项次_标准牌号未登记_行级警告且工厂牌号以标准牌号兜底()
    {
        var ctx = CreateDbContext();
        var order = await SeedSalesOrderAsync(ctx);
        // 不种子牌号对照表 → 该标准牌号未登记
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("订单项次",
            new() { "订单号", "项次号", "交货日期", "结算方式", "物料名称", "产品标准编码", "交货状态",
                    "标准牌号", "外径(mm)", "壁厚(mm)", "长度状态", "合同重量(kg)" },
            new() { new() { "SO001", "1", "2026-03-01", "Weighing", "SeamlessPipe", "GB/T14976",
                            "SolutionAnnealedAndPickled", "TP304L", "89", "5", "Fixed", "1000" } });

        var result = await svc.ImportAsync("OrderItem", bytes, "test");

        result.HasRolledBack.Should().BeFalse("未登记牌号只警告不阻断导入");
        result.SuccessCount.Should().Be(1);
        result.FailedCount.Should().Be(0);
        result.Warnings.Should().ContainSingle(w => w.Message.Contains("TP304L"));

        var item = await ctx.OrderItems.FirstAsync(i => i.SalesOrderId == order.Id);
        item.PlantGrade.Should().Be("TP304L",
            "工厂牌号为必填，未登记牌号对照表时以标准牌号兜底，避免整行因缺必填值被拒");
        item.Specification.Should().Be("89*5", "规格不依赖牌号对照表，仍应重算");
    }

    // ========== 关联项次（OrderItemIds）纯项次号口径 ==========

    /// <summary>库存批次实体的「关联项次(项次号)」表头（工单/库存批次共用同一特殊列处理）。</summary>
    private const string OrderItemIdsHeader = "关联项次(项次号)";

    /// <summary>构造一行最小可导入的库存批次 Excel（含 订单号 / 关联项次 两列）。</summary>
    private static byte[] CreateInventoryBatchExcel(string? salesOrderNo, string? orderItemIds)
    {
        return CreateTestExcel("库存记录",
            new() { "入库号", "仓库编码", "物料类型", "厂内钢种", "名义规格", "入库来源", "来料单位", "入库日期",
                    "入库支数", "入库重量(kg)", "当前剩余支数", "当前剩余重量(kg)", "是否关联工单",
                    "订单号", OrderItemIdsHeader },
            new() { new() { "IB001", "WH001", "RoundBar", "45#", "89x5", "Purchase", "来料单位A", "2026-01-05",
                            "10", "1000", "10", "1000", "是",
                            salesOrderNo, orderItemIds } });
    }

    /// <summary>种子：仓库 + 订单 SO001（含项次号 1/2）+ 库存批次行所需的订单项次。</summary>
    private static async Task SeedWarehouseAndOrderItemsAsync(AppDbContext ctx)
    {
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "一号仓库", SortOrder = 1, IsActive = true });
        var order = new SalesOrder
        {
            OrderNumber = "SO001",
            SignDate = new DateTime(2026, 1, 1),
            Status = SalesOrderStatus.Confirmed,
            CustomerShortName = "测试客户",
            Salesman = "张三",
        };
        ctx.SalesOrders.Add(order);
        await ctx.SaveChangesAsync();

        for (var seq = 1; seq <= 2; seq++)
        {
            ctx.OrderItems.Add(new OrderItem
            {
                SalesOrderId = order.Id,
                OrderNumber = "SO001",
                Sequence = seq,
                DeliveryDate = new DateTime(2026, 3, 1),
                SettlementMethod = SettlementMethod.Weighing,
                PipeManufacturingType = PipeManufacturingType.SeamlessPipe,
                StandardNo = "GB/T14976",
                DeliveryState = DeliveryState.SolutionAnnealedAndPickled,
                StandardGrade = "304",
                PlantGrade = "304",
                Density = 7.93m,
                OuterDiameter = 89m,
                WallThickness = 5m,
                Specification = "89x5",
                LengthStatus = LengthStatus.Fixed,
                ContractWeight = 1000m,
                TheoreticalWeight = 1000m,
            });
        }
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public void Registry_关联项次列头_工单与库存批次均为项次号()
    {
        DataExchangeRegistry.Registry["WorkOrder"].Columns
            .Should().ContainSingle(c => c.Property == "OrderItemIds")
            .Which.Header.Should().Be(OrderItemIdsHeader, "2026-10-15 起由「关联项次(订单号|项次号)」改名为纯项次号");

        DataExchangeRegistry.Registry["InventoryBatch"].Columns
            .Should().ContainSingle(c => c.Property == "OrderItemIds")
            .Which.Header.Should().Be(OrderItemIdsHeader, "2026-10-15 起由「项次ID」更名并改口径");
    }

    [Fact]
    public async Task ExportAsync_库存批次_关联项次导出为纯项次号()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var warehouse = await ctx.Warehouses.FirstAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB001",
            WarehouseId = warehouse.Id,
            MaterialType = MaterialType.RoundBar.ToString(),
            PlantGrade = "45#",
            Specification = "89x5",
            InboundSource = InboundSource.Purchase.ToString(),
            SourceName = "来料单位A",
            InboundDate = new DateTime(2026, 1, 5),
            InitialQuantity = 10,
            InitialWeight = 1000m,
            RemainingQuantity = 10,
            RemainingWeight = 1000m,
            IsLinkedToWorkOrder = true,
            SalesOrderNo = "SO001",
            OrderItemIds = "1,2",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("InventoryBatch");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var col = -1;
        for (var c = 1; c <= sheet.Dimension.Columns; c++)
        {
            if (sheet.Cells[1, c].Value?.ToString() == OrderItemIdsHeader) { col = c; break; }
        }
        col.Should().BeGreaterThan(0, "导出表头应含「关联项次(项次号)」");
        sheet.Cells[2, col].Value?.ToString().Should().Be("1,2",
            "导出为纯项次号逗号串，不再带「订单号|」前缀（订单号已在同行「订单号」列）");
    }

    [Fact]
    public async Task ImportAsync_库存批次_纯项次号按行内订单号解析()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var svc = CreateTestableService(ctx);

        var result = await svc.ImportAsync("InventoryBatch", CreateInventoryBatchExcel("SO001", "1,2"), "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();
        result.Warnings.Should().BeEmpty("项次号均命中，无需警告");
        var saved = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB001");
        saved.OrderItemIds.Should().Be("1,2", "订单域取本行「订单号」列，直接落库为项次号逗号串");
    }

    [Fact]
    public async Task ImportAsync_库存批次_兼容旧复合键格式()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var svc = CreateTestableService(ctx);

        var result = await svc.ImportAsync("InventoryBatch",
            CreateInventoryBatchExcel("SO001", "SO001|1;SO001|2"), "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();
        result.Warnings.Should().BeEmpty();
        var saved = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB001");
        saved.OrderItemIds.Should().Be("1,2", "旧「订单号|项次号;订单号|项次号」格式仍可解析");
    }

    [Fact]
    public async Task ImportAsync_库存批次_解析不出的项次记行级警告且不阻断()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var svc = CreateTestableService(ctx);

        var result = await svc.ImportAsync("InventoryBatch", CreateInventoryBatchExcel("SO001", "1,99"), "test");

        result.SuccessCount.Should().Be(1, "个别项次解析不出不阻断整行导入");
        result.FailedCount.Should().Be(0);
        result.HasRolledBack.Should().BeFalse();
        result.Warnings.Should().ContainSingle(w => w.Message.Contains("99"),
            "原实现为静默丢弃，现改为行级警告（该列不再悄悄变空）");

        var saved = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB001");
        saved.OrderItemIds.Should().Be("1", "命中的项次照常保留");
    }

    [Fact]
    public async Task ImportAsync_库存批次_纯项次号但订单号为空_警告且该列清空()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var svc = CreateTestableService(ctx);

        var result = await svc.ImportAsync("InventoryBatch", CreateInventoryBatchExcel(null, "1"), "test");

        result.SuccessCount.Should().Be(1);
        result.HasRolledBack.Should().BeFalse();
        result.Warnings.Should().ContainSingle(w => w.Message.Contains("订单号"),
            "纯项次号缺少订单域时必须提示，绝不跨订单匹配");

        var saved = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB001");
        string.IsNullOrEmpty(saved.OrderItemIds).Should().BeTrue("无法定位订单域时该列按空处理");
    }

    // ========== 附加生产批号（多生产批号合并入库） ==========

    /// <summary>构造含「生产批号 / 附加生产批号」两列的最小可导入库存批次 Excel。</summary>
    private static byte[] CreateInventoryBatchWithAdditionalExcel(
        string? productionBatchNo, string? additionalBatchEntries, int initialQuantity = 1000)
    {
        return CreateTestExcel("库存记录",
            new() { "入库号", "仓库编码", "物料类型", "厂内钢种", "名义规格", "入库来源", "来料单位", "入库日期",
                    "生产批号", "附加生产批号", "入库支数", "入库重量(kg)", "当前剩余支数", "当前剩余重量(kg)",
                    "是否关联工单" },
            new() { new() { "IB001", "WH001", "RoundBar", "45#", "89x5", "Purchase", "来料单位A", "2026-01-05",
                            productionBatchNo, additionalBatchEntries,
                            initialQuantity.ToString(), "1000", initialQuantity.ToString(), "1000", "否" } });
    }

    [Fact]
    public async Task ImportAsync_库存批次_附加生产批号宽松文本_归一为持久化串()
    {
        var ctx = CreateDbContext();
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "一号仓库", SortOrder = 1, IsActive = true });
        await ctx.SaveChangesAsync();
        var svc = CreateTestableService(ctx);

        // 全角逗号/分号 + 批号与支数用全角逗号配对 → 导入侧宽松解析，落库为固定持久化串
        var bytes = CreateInventoryBatchWithAdditionalExcel("2026-123", "2026-154，100；2026-188，300；");
        var result = await svc.ImportAsync("InventoryBatch", bytes, "test");

        result.SuccessCount.Should().Be(1);
        result.FailedCount.Should().Be(0);
        result.HasRolledBack.Should().BeFalse();

        var saved = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB001");
        saved.AdditionalBatchEntries.Should().Be(",2026-154:100,2026-188:300,",
            "录入写法可宽松，落库形态固定为 ,批号:支数,（首尾逗号保证 LIKE 前缀精确匹配）");
    }

    [Fact]
    public async Task ImportAsync_库存批次_附加生产批号纯数字无对应批号_报错()
    {
        var ctx = CreateDbContext();
        ctx.Warehouses.Add(new Warehouse { Code = "WH001", Name = "一号仓库", SortOrder = 1, IsActive = true });
        await ctx.SaveChangesAsync();
        var svc = CreateTestableService(ctx);

        var bytes = CreateInventoryBatchWithAdditionalExcel("2026-123", "200；");
        var result = await svc.ImportAsync("InventoryBatch", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.Errors.Should().Contain(e => e.Message.Contains("纯数字"),
            "纯数字 token 视为支数，前面没有批号可吸附时必须报错而非静默丢弃");
        (await ctx.InventoryBatches.CountAsync()).Should().Be(0, "整行导入失败不应落库");
    }

    [Fact]
    public async Task ExportAsync_库存批次_附加生产批号导出为友好展示文本()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var warehouse = await ctx.Warehouses.FirstAsync();

        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB001",
            WarehouseId = warehouse.Id,
            MaterialType = MaterialType.RoundBar.ToString(),
            PlantGrade = "45#",
            Specification = "89x5",
            InboundSource = InboundSource.Purchase.ToString(),
            SourceName = "来料单位A",
            InboundDate = new DateTime(2026, 1, 5),
            InitialQuantity = 1000,
            InitialWeight = 1000m,
            RemainingQuantity = 1000,
            RemainingWeight = 1000m,
            IsLinkedToWorkOrder = false,
            ProductionBatchNo = "2026-123",
            AdditionalBatchEntries = ",2026-154:100,2026-188:300,",
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("InventoryBatch");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var col = -1;
        for (var c = 1; c <= sheet.Dimension.Columns; c++)
        {
            if (sheet.Cells[1, c].Value?.ToString() == "附加生产批号") { col = c; break; }
        }
        col.Should().BeGreaterThan(0, "导出表头应含「附加生产批号」");
        sheet.Cells[2, col].Value?.ToString().Should().Be("2026-154:100，2026-188:300",
            "导出为友好展示文本（与库存页展示口径一致），再次导入可按宽松文本重新解析归一，往返无损");
    }

    // ========== 批次-投料来源明细（ProductionBatchInventory）导入导出（2026-11-08） ==========
    // 出库记录 Id 是 bigint，且同一入库号可「分批多次出库」→ 单靠入库号无法定位，
    // 一律按「入库号 + 出库日期(yyyy-MM-dd) + 领料支数 + 领料重量」四元组反查。

    private static readonly string[] PbiHeaders =
    {
        "生产批号", "投料类型", "入库号", "源生产批号", "出库日期", "领料支数", "领料重量(kg)"
    };

    private static async Task<InventoryBatch> SeedPbiInventoryBatchAsync(
        AppDbContext ctx, string inventoryBatchNo = "IB-K1")
    {
        var warehouse = await ctx.Warehouses.FirstOrDefaultAsync(w => w.Code == "WH001");
        if (warehouse == null)
        {
            warehouse = new Warehouse { Code = "WH001", Name = "一号仓库", SortOrder = 1, IsActive = true };
            ctx.Warehouses.Add(warehouse);
            await ctx.SaveChangesAsync();
        }

        var ib = new InventoryBatch
        {
            InventoryBatchNo = inventoryBatchNo,
            WarehouseId = warehouse.Id,
            MaterialType = MaterialType.RoundBar.ToString(),
            PlantGrade = "45#",
            Specification = "89x5",
            InboundSource = InboundSource.Purchase.ToString(),
            SourceName = "来料单位A",
            HeatNo = "H-PBI",
            InboundDate = new DateTime(2026, 1, 5),
            InitialQuantity = 100,
            InitialWeight = 1000m,
            RemainingQuantity = 100,
            RemainingWeight = 1000m,
        };
        ctx.InventoryBatches.Add(ib);
        await ctx.SaveChangesAsync();
        return ib;
    }

    private static async Task<OutboundRecord> SeedPbiOutboundAsync(AppDbContext ctx, InventoryBatch ib,
        DateTime date, int quantity, decimal weight)
    {
        var record = new OutboundRecord
        {
            InventoryBatchId = ib.Id,
            InventoryBatchNo = ib.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            OutboundQuantity = quantity,
            OutboundWeight = weight,
            OutboundDate = date,
        };
        ctx.Set<OutboundRecord>().Add(record);
        await ctx.SaveChangesAsync();
        return record;
    }

    [Fact]
    public void Registry_投料来源明细_列定义与出库日期复合外键标志()
    {
        var def = DataExchangeRegistry.Registry["ProductionBatchInventory"];

        def.Columns.Select(c => c.Header).Should().Equal(new[]
        {
            "ID", "生产批号", "投料类型", "入库号", "源生产批号", "出库日期", "领料支数", "领料重量(kg)"
        });

        var outboundCol = def.Columns.First(c => c.Header == "出库日期");
        outboundCol.IsFkColumn.Should().BeTrue();
        outboundCol.FkEntityKey.Should().Be("OutboundRecord");
        outboundCol.FkTargetProperty.Should().Be("OutboundRecordId");
        outboundCol.FkRequiresJoin.Should().BeTrue(
            "OutboundRecord.Id 是 bigint 且同一入库号可分多次出库，必须按四元组反查，不能走通用 int FK 缓存");

        def.Columns.First(c => c.Header == "投料类型").IsRequired.Should().BeFalse(
            "留空按实体默认值 Warehouse（仓库投料）处理");

        def.Columns.Should().NotContain(c => c.Property != null && c.Property.StartsWith("Snapshot"),
            "7 个来源快照列由系统导入后回填，不进入导入导出");
    }

    [Fact]
    public async Task ExportAsync_投料来源明细_出库日期导出到日()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-PBI-EXP");
        var ib = await SeedPbiInventoryBatchAsync(ctx);
        var ob = await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 5, 14, 32, 0), 50, 500m);

        ctx.ProductionBatchInventories.Add(new ProductionBatchInventory
        {
            ProductionBatchId = batch.Id,
            SourceType = BatchInputType.Warehouse,
            InventoryBatchId = ib.Id,
            OutboundRecordId = ob.Id,
            InputQuantity = 50,
            InputWeight = 500m,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("ProductionBatchInventory");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var headers = Enumerable.Range(1, sheet.Dimension.Columns)
            .Select(c => sheet.Cells[1, c].Value?.ToString()).ToList();
        headers.Should().Contain("出库日期");
        headers.Should().NotContain(h => h != null && h.StartsWith("快照"));

        var col = headers.IndexOf("出库日期") + 1;
        sheet.Cells[2, col].Value?.ToString().Should().Be("2026-03-05",
            "导出只给到日，与导入反查口径（yyyy-MM-dd）一致");
    }

    [Fact]
    public async Task ImportAsync_投料来源明细_同一入库号分批多次出库_绑定不同出库记录()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-PBI-IMP");
        var ib = await SeedPbiInventoryBatchAsync(ctx);
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 5), 30, 300m);
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 6), 20, 200m);

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("批次-投料来源明细", PbiHeaders.ToList(), new()
        {
            new() { "B-PBI-IMP", "Warehouse", "IB-K1", null, "2026-03-05", "30", "300" },
            new() { "B-PBI-IMP", "Warehouse", "IB-K1", null, "2026-03-06", "20", "200" },
        });

        var result = await svc.ImportAsync("ProductionBatchInventory", bytes, "test");

        var errDetail = string.Join(" | ", result.Errors.Select(e => $"#{e.RowNumber} {e.Message}"));
        result.SuccessCount.Should().Be(2, errDetail);
        result.FailedCount.Should().Be(0, errDetail);

        var rows = await ctx.ProductionBatchInventories.AsNoTracking()
            .Where(p => p.ProductionBatchId == batch.Id).OrderBy(p => p.InputQuantity).ToListAsync();
        rows.Should().HaveCount(2);
        rows.Select(r => r.OutboundRecordId).Should().OnlyHaveUniqueItems(
            "同一入库号的两条部分出库应分别绑定各自的出库记录");

        // 导入后回填 7 个来源快照 + 生产批次「投料信息」区
        rows.Should().OnlyContain(r => r.SnapshotInventoryBatchNo == "IB-K1"
                                       && r.SnapshotHeatNo == "H-PBI"
                                       && r.SnapshotWarehouseName == "一号仓库");
        var reloaded = await ctx.ProductionBatches.AsNoTracking().FirstAsync(b => b.Id == batch.Id);
        reloaded.SourceInventoryBatchNo.Should().Be("IB-K1", "为空才回填，取首条非空快照");
    }

    [Fact]
    public async Task ImportAsync_投料来源明细_四元组命中多条出库记录_行级报错()
    {
        var ctx = CreateDbContext();
        await SeedProductionBatchAsync(ctx, "B-PBI-AMB");
        var ib = await SeedPbiInventoryBatchAsync(ctx);
        // 两条出库记录四元组完全相同 → 无法唯一确定归属，必须拒绝而非随便挑一条
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 5), 30, 300m);
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 5), 30, 300m);

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("批次-投料来源明细", PbiHeaders.ToList(), new()
        {
            new() { "B-PBI-AMB", "Warehouse", "IB-K1", null, "2026-03-05", "30", "300" },
        });

        var result = await svc.ImportAsync("ProductionBatchInventory", bytes, "test");

        result.SuccessCount.Should().Be(0);
        result.FailedCount.Should().Be(1);
        result.HasRolledBack.Should().BeTrue();
        result.Errors.Should().Contain(e => e.Message.Contains("外键解析失败") && e.Message.Contains("出库日期"));
        (await ctx.ProductionBatchInventories.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ImportAsync_投料来源明细_重复上传按生产批号整组替换_幂等()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-PBI-IDEM");
        var ib = await SeedPbiInventoryBatchAsync(ctx);
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 5), 30, 300m);
        await SeedPbiOutboundAsync(ctx, ib, new DateTime(2026, 3, 6), 20, 200m);

        var svc = CreateTestableService(ctx);

        var firstBytes = CreateTestExcel("批次-投料来源明细", PbiHeaders.ToList(), new()
        {
            new() { "B-PBI-IDEM", "Warehouse", "IB-K1", null, "2026-03-05", "30", "300" },
            new() { "B-PBI-IDEM", "Warehouse", "IB-K1", null, "2026-03-06", "20", "200" },
        });
        var first = await svc.ImportAsync("ProductionBatchInventory", firstBytes, "test");
        first.SuccessCount.Should().Be(2, string.Join(" | ", first.Errors.Select(e => e.Message)));
        (await ctx.ProductionBatchInventories.CountAsync(p => p.ProductionBatchId == batch.Id))
            .Should().Be(2);

        // 第二次只保留一行：本批次旧明细整组删除后重建（出库记录随之释放，可重新领用）
        var secondBytes = CreateTestExcel("批次-投料来源明细", PbiHeaders.ToList(), new()
        {
            new() { "B-PBI-IDEM", "Warehouse", "IB-K1", null, "2026-03-06", "20", "200" },
        });
        var second = await svc.ImportAsync("ProductionBatchInventory", secondBytes, "test");
        second.SuccessCount.Should().Be(1, string.Join(" | ", second.Errors.Select(e => e.Message)));

        var rows = await ctx.ProductionBatchInventories.AsNoTracking()
            .Where(p => p.ProductionBatchId == batch.Id).ToListAsync();
        rows.Should().ContainSingle("重复上传按生产批号整组先删后插，不得累加");
        rows[0].InputQuantity.Should().Be(20);
    }
}

/// <summary>
/// 可测试的 DataImportService：跳过 SQL Server 原生约束管理（InMemory 不支持原生 SQL）
/// </summary>
public class TestableDataImportService : DataImportService
{
    public TestableDataImportService(AppDbContext context, ILogger<DataImportService> logger)
        : base(context, logger) { }

    protected override Task DisableAllConstraintsAsync(DbConnection connection, DbTransaction transaction)
    {
        return Task.CompletedTask;
    }

    protected override Task<List<string>> EnableAndCheckConstraintsAsync(DbConnection connection, DbTransaction transaction)
    {
        return Task.FromResult(new List<string>());
    }

    protected override Task<(IDbContextTransaction transaction, DbTransaction? dbTransaction)> BeginImportTransactionAsync()
    {
        var mock = new Mock<IDbContextTransaction>();
        return Task.FromResult<(IDbContextTransaction transaction, DbTransaction? dbTransaction)>((mock.Object, null));
    }
}
