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
using MES.Core.Interfaces.Infrastructure;
using MES.Data;
using MES.Services.DataExchange;
using MES.Tests.Tests;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Infrastructure;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Warehouse;
using MES.Core.Interfaces.DataExchange;
using OfficeOpenXml;

namespace MES.Tests.Services;

/// <summary>
/// 数据导入导出服务测试：注册表验证、导出、模板生成、预览
/// </summary>
public class DataExchangeServiceTests : TestBase
{
    private DataExchangeService CreateService(AppDbContext ctx)
    {
        var importLoggerMock = new Mock<ILogger<DataImportService>>();
        var fixServiceMock = new Mock<IDataFixService>();
        var sectionNameDisplayMock = new Mock<ISectionNameDisplayService>();
        sectionNameDisplayMock.Setup(x => x.ToDisplayAsync(It.IsAny<string?>()))
            .ReturnsAsync((string? v) => SectionKeys.ToChinese(v));
        sectionNameDisplayMock.Setup(x => x.GetSectionNameMapAsync())
            .ReturnsAsync(SectionKeys.KeyToChinese);
        var exportService = new DataExportService(ctx, sectionNameDisplayMock.Object, CreateProcessDefinitionServiceMock());
        var importService = new DataImportService(ctx, importLoggerMock.Object);
        // 2026-12-28：单位授权过滤 —— 本类测试以超级管理员身份跑（不限制实体）
        var unitAccessMock = new Mock<IUnitAccessConfigService>();
        unitAccessMock.Setup(x => x.GetSnapshotAsync()).ReturnsAsync((UnitAccessConfigSnapshot?)null);
        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.Setup(x => x.IsAdmin()).Returns(true);
        currentUserMock.Setup(x => x.GetUserName()).Returns("admin");
        return new DataExchangeService(importService, exportService, fixServiceMock.Object,
            unitAccessMock.Object, currentUserMock.Object);
    }

    // ========== Registry 验证 ==========

    [Fact]
    public void Registry_包含所有93个实体()
    {
        // 实体数变更记录（最新在上）
        // 2026-12-11：巡检平铺化 —— 删「质量-巡检明细」（InspectionPatrolItem）→ 78 → 77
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
        // 2026-11-17：新增「批次-轧拉坯称重」（BatchWeighing）+「批次-定尺明细」（ProductionRecordCutLine）→ 74 → 76
        // 2026-11-17：新增「质量-成品包装」（FinishedPackagingRecord）+「质量-成品包装定尺明细」（FinishedPackagingCutLine）→ 76 → 78
        // 2026-11-23：新增「物料-委外制成品单」（SubcontractFinishedOrder）→ 78 → 79
        // 2026-12-02：冷轧排程重构 —— 删「结构-冷轧机台组」「排程-重点工段日产」→ 79 → 77
        // 2026-12-09：新增「周期-工作日历」（WorkCalendarDay）→ 77 → 78
        // 2026-12-11：巡检平铺化 —— 删「质量-巡检明细」（InspectionPatrolItem）→ 78 → 77
        // 2026-12-18：漏登记复查补齐 11 个实体（对外加工列表 / 对外加工库台账+出库记录 / 工单计划 / 批次计划 / 冷轧规格排程 / 无损检验参数 / 工艺卡与质保书打印配置 4 件；定尺工单 FixedLengthWorkOrder 属读模型，不注册）→ 77 → 88
        // 2026-12-20：新增「系统参数-打印配置」（PrintTitleGlobalConfig）+「系统参数-打印标题」（PrintTitleConfig）→ 88 → 90
        // 2026-12-20：PrintTitleGlobalConfig 补 14 列（统一页脚 3 开关 + 列表打印约定 3 项 + 列表打印字体与样式 8 项），实体数不变（仍 90）
        // 2026-12-21：新增「计划排程-关联冷轧排程」（BatchColdRollPlan，G11 薄表）→ 90 → 91
        // 2026-12-23：新增「质量-轧拉首检」（ColdRollDrawFirstInspection）→ 91 → 92
        // 2026-12-25：新增「用户管理-登录日志」（LoginLog），原「其它-操作日志」更名「用户管理-操作日志」→ 92 → 93
        // 2026-12-25：删除「产品标准-工厂牌号化学成分」（ChemicalComposition）→ 93 → 92
        // 2026-12-25：删除「产品标准-工厂牌号化分验证规则」（ChemicalValidationRule）→ 92 → 91
        // 2026-12-25：新增「基础资料-区域车间」（WorkshopArea，自字典迁出为实体表）→ 91 → 92
        DataExchangeRegistry.Registry.Should().HaveCount(92);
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
            var prefix = def.DisplayName[..def.DisplayName.IndexOf('-')];
            DataExchangeRegistry.ContextOrder.Should().Contain(prefix,
                $"实体 {key} 的上下文前缀不在 ContextOrder 中");
        }
    }

    [Fact]
    public void GetEntities_按上下文顺序排序()
    {
        var entities = DataExchangeRegistry.GetEntities();
        entities.Should().HaveCount(92); // 2026-12-25：删除「产品标准-工厂牌号化学成分」（ChemicalComposition）→ 93 → 92；删除「化分验证规则」（ChemicalValidationRule）→ 92 → 91；新增「基础资料-区域车间」（WorkshopArea）→ 91 → 92

        // 上下文分组出现顺序须与 ContextOrder 完全一致（组内按名称升序）
        var actual = entities.Select(e => e.Context).ToList();
        var expected = DataExchangeRegistry.ContextOrder
            .SelectMany(c => entities.Where(e => e.Context == c))
            .Select(e => e.Context)
            .ToList();
        actual.Should().Equal(expected, "上下文分组应按 ContextOrder 顺序排列");

        // 每个实体都解析出合法上下文，且组内名称升序
        entities.Select(e => e.Context).Should().OnlyContain(c => DataExchangeRegistry.ContextOrder.Contains(c));
        foreach (var grp in entities.GroupBy(e => e.Context))
        {
            grp.Select(e => e.Name).ToList().Should().BeInAscendingOrder();
        }
    }

    [Fact]
    public void Registry_InventoryBatch_不包括已删除的次品字段()
    {
        var def = DataExchangeRegistry.Registry["InventoryBatch"];
        var headers = def.Columns.Select(c => c.Header).ToList();

        // 2026-11-17：次品字段整体删除（TagNo/DefectReason/OriginalSupplier/LiabilityType/DefectRemark）
        headers.Should().NotContain("次品原因");
        headers.Should().NotContain("责任类型");
        headers.Should().NotContain("原始来料单位");
        headers.Should().NotContain("挂牌号");
        headers.Should().NotContain("次品备注");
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
    public void Registry_Equipment_最近维修日期标记为IsSystem()
    {
        var def = DataExchangeRegistry.Registry["Equipment"];

        def.Columns.First(c => c.Header == "最近维修日期").IsSystem.Should().BeTrue(
            "最近维修日期由维修记录自动回写、一键修复重算，不允许导入覆盖");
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
        // 2026-09-15 补齐业务实体，2026-12-18 恢复注册计划排程三表（WorkOrderPlan / BatchPlanSchedule / ColdRollSpecSchedule）
        DataExchangeRegistry.Registry.Keys.Should().Contain(new[]
        {
            "Certificate", "CertificateItem",
            "WorkOrderPlan", "BatchPlanSchedule", "ColdRollSpecSchedule",
        });
    }

    [Fact]
    public void Registry_排程上下文实体_已恢复注册()
    {
        // 2026-11-04：计划排程上下文解耦，三实体曾移除注册
        // 2026-12-18：漏登记复查 —— 三表实体仍在库内使用（工单计划覆盖 / 批次计划 / 冷轧规格排程），恢复注册，前缀归「计划排程」
        // 2026-12-21：新增 G11 薄表「计划排程-关联冷轧排程」（BatchColdRollPlan）
        DataExchangeRegistry.Registry.Keys.Should().Contain(new[]
        {
            "WorkOrderPlan", "BatchPlanSchedule", "BatchColdRollPlan", "ColdRollSpecSchedule",
        });
        DataExchangeRegistry.Registry["WorkOrderPlan"].DisplayName.Should().StartWith("计划排程-");
        DataExchangeRegistry.Registry["BatchPlanSchedule"].DisplayName.Should().StartWith("计划排程-");
        DataExchangeRegistry.Registry["BatchColdRollPlan"].DisplayName.Should().StartWith("计划排程-");
        DataExchangeRegistry.Registry["ColdRollSpecSchedule"].DisplayName.Should().StartWith("计划排程-");
        // 关联冷轧排程薄表：生产批号单列 FK → ProductionBatch.ProductionBatchNo / BatchId
        var coldPlanFk = DataExchangeRegistry.Registry["BatchColdRollPlan"]
            .Columns.First(c => c.FkTargetProperty == "BatchId");
        coldPlanFk.IsFkColumn.Should().BeTrue();
        coldPlanFk.FkEntityKey.Should().Be("ProductionBatch");
        coldPlanFk.FkLookupProperty.Should().Be("ProductionBatchNo");
        // 2026-12-18：前缀按菜单上下文全名统一 —— 「排程」不再单独成组（并入「生产参数」）
        DataExchangeRegistry.ContextOrder.Should().Contain("生产参数");
        DataExchangeRegistry.ContextOrder.Should().Contain("计划排程");
        DataExchangeRegistry.ContextOrder.Should().NotContain("排程");
    }

    [Fact]
    public void Registry_漏登记补齐实体_键与关键列_FK与复合键在位()
    {
        // 2026-12-18 复查补齐的 11 个实体（FixedLengthWorkOrder 属读模型，不注册）
        var newKeys = new[]
        {
            "EntrustedProcessingOrder", "EntrustedInventoryBatch", "EntrustedOutboundRecord",
            "WorkOrderPlan", "BatchPlanSchedule", "ColdRollSpecSchedule",
            "NdtInspectionParamConfig",
            "ProcessCardColumnDefinition", "ProcessCardStyleDefinition",
            "CertificatePrintColumnDefinition", "CertificatePrintSetting",
        };
        DataExchangeRegistry.Registry.Keys.Should().Contain(newKeys);

        // 对外加工列表：复合键 OrderNo+Sequence，委托客户走双列 FK（CustomerShortName → CustomerId）
        var entrustedOrder = DataExchangeRegistry.Registry["EntrustedProcessingOrder"];
        entrustedOrder.CompositeKeyColumns.Should().Equal("OrderNo", "Sequence");
        var entrustedCustomer = entrustedOrder.Columns.First(c => c.Property == "CustomerName");
        entrustedCustomer.IsFkColumn.Should().BeTrue();
        entrustedCustomer.FkEntityKey.Should().Be("CustomerProfile");
        entrustedCustomer.FkLookupProperty.Should().Be("CustomerShortName");
        entrustedCustomer.FkTargetProperty.Should().Be("CustomerId");

        // 对外加工库台账：唯一业务键 EntrustedBatchNo
        DataExchangeRegistry.Registry["EntrustedInventoryBatch"].KeyColumn.Should().Be("EntrustedBatchNo");

        // 对外加工出库记录：单列 FK 指向台账（EntrustedBatchNo → EntrustedInventoryBatchId）
        var outboundDef = DataExchangeRegistry.Registry["EntrustedOutboundRecord"];
        var outboundFk = outboundDef.Columns.First(c => c.FkTargetProperty == "EntrustedInventoryBatchId");
        outboundFk.IsFkColumn.Should().BeTrue();
        outboundFk.FkEntityKey.Should().Be("EntrustedInventoryBatch");
        outboundFk.FkLookupProperty.Should().Be("EntrustedBatchNo");

        // 批次计划：单列 FK 生产批号 → ProductionBatchNo / BatchId（属性名是 BatchId 非 ProductionBatchId）
        var batchPlanFk = DataExchangeRegistry.Registry["BatchPlanSchedule"]
            .Columns.First(c => c.FkTargetProperty == "BatchId");
        batchPlanFk.FkEntityKey.Should().Be("ProductionBatch");
        batchPlanFk.FkLookupProperty.Should().Be("ProductionBatchNo");

        // 冷轧规格排程：四维复合键与冷轧产能档案同口径
        DataExchangeRegistry.Registry["ColdRollSpecSchedule"].CompositeKeyColumns
            .Should().Equal("ProcessType", "BilletSpec", "RollingSpec", "ProductStatus");

        // 打印列配置：BlockKey+FieldKey 复合键
        DataExchangeRegistry.Registry["ProcessCardColumnDefinition"].CompositeKeyColumns
            .Should().Equal("BlockKey", "FieldKey");
        DataExchangeRegistry.Registry["CertificatePrintColumnDefinition"].CompositeKeyColumns
            .Should().Equal("BlockKey", "FieldKey");

        // 设置表：Key 作唯一业务键
        DataExchangeRegistry.Registry["NdtInspectionParamConfig"].KeyColumn.Should().Be("InspectionType");
        DataExchangeRegistry.Registry["ProcessCardStyleDefinition"].KeyColumn.Should().Be("Key");
        DataExchangeRegistry.Registry["CertificatePrintSetting"].KeyColumn.Should().Be("Key");
    }

    [Fact]
    public void Registry_基础资料与全局参数_显示名与菜单正名同步()
    {
        // 2026-09-16 批四十：① 工位/员工档案自「扫码管理」迁入新增一级菜单「基础资料」→ 显示名前缀改「基础资料」；
        // ② 一级菜单「参数表」更名「系统参数」后，组内同名叶子去重名改「全局参数」→ ConfigParameter 显示名同步去重名。
        // ⚠️ 仅 DisplayName：实体 Key / 表名 / EntityOrder 位置 / 端点 / 权限一律不变（导入识别按 Key + 列头名）。
        DataExchangeRegistry.Registry["Workstation"].DisplayName.Should().Be("基础资料-工位管理");
        DataExchangeRegistry.Registry["Employee"].DisplayName.Should().Be("基础资料-员工管理");
        DataExchangeRegistry.Registry["ConfigParameter"].DisplayName.Should().Be("系统参数-全局参数");
        // ContextOrder 同步：新增「基础资料」组；「扫码」组已无任何注册实体 → 死前缀一并移除
        DataExchangeRegistry.ContextOrder.Should().Contain("基础资料");
        DataExchangeRegistry.ContextOrder.Should().NotContain("扫码");
    }

    [Fact]
    public void Registry_对外加工库_独立上下文_显示名与分组同步()
    {
        // 2026-12-19：对外加工库自仓库管理独立为一级菜单 → 两实体前缀由「仓库-」改「对外加工库-」，
        // ContextOrder 新增「对外加工库」并排在「仓库」之后；实体 Key / 列 / FK / EntityOrder 内容不变。
        var ledger = DataExchangeRegistry.Registry["EntrustedInventoryBatch"];
        var outbound = DataExchangeRegistry.Registry["EntrustedOutboundRecord"];
        ledger.DisplayName.Should().Be("对外加工库-台账");
        outbound.DisplayName.Should().Be("对外加工库-出库记录");
        DataExchangeRegistry.GetContext(ledger.DisplayName).Should().Be("对外加工库");
        DataExchangeRegistry.GetContext(outbound.DisplayName).Should().Be("对外加工库");

        var warehouseIdx = DataExchangeRegistry.ContextOrder.IndexOf("仓库");
        var entrustedIdx = DataExchangeRegistry.ContextOrder.IndexOf("对外加工库");
        entrustedIdx.Should().Be(warehouseIdx + 1);

        var entities = DataExchangeRegistry.GetEntities();
        entities.Where(e => e.Key == "EntrustedInventoryBatch" || e.Key == "EntrustedOutboundRecord")
            .Select(e => e.Context).Should().OnlyContain(c => c == "对外加工库");

        // 下拉分组顺序：对外加工库组紧跟在仓库组之后出现
        var contexts = entities.Select(e => e.Context).Distinct().ToList();
        contexts.IndexOf("对外加工库").Should().Be(contexts.IndexOf("仓库") + 1);
    }

    [Fact]
    public void Registry_用户管理日志_显示名与分组同步()
    {
        // 2026-12-25：原「其它-操作日志」更名并归入「用户管理」上下文；新增「用户管理-登录日志」；
        // ContextOrder 新增「用户管理」（排最后）、移除已无实体使用的死前缀「其它」。
        var opLog = DataExchangeRegistry.Registry["OperationLog"];
        var loginLog = DataExchangeRegistry.Registry["LoginLog"];
        opLog.DisplayName.Should().Be("用户管理-操作日志");
        loginLog.DisplayName.Should().Be("用户管理-登录日志");
        DataExchangeRegistry.GetContext(opLog.DisplayName).Should().Be("用户管理");
        DataExchangeRegistry.GetContext(loginLog.DisplayName).Should().Be("用户管理");

        DataExchangeRegistry.ContextOrder.Should().Contain("用户管理");
        DataExchangeRegistry.ContextOrder.Should().NotContain("其它");
        DataExchangeRegistry.ContextOrder.Last().Should().Be("用户管理");

        // 两日志均为无业务键实体（导入按 ID 覆盖 / 无 ID 新增）
        opLog.KeyColumn.Should().BeNull();
        loginLog.KeyColumn.Should().BeNull();

        // 列定义：时间列 CreatedTime 为 DateTimeOffset，登录日志 Success 为 bool
        opLog.Columns.Should().Contain(c => c.Header == "时间" && c.Property == "CreatedTime" && c.PropertyType == typeof(DateTimeOffset));
        loginLog.Columns.Should().Contain(c => c.Header == "时间" && c.Property == "CreatedTime" && c.PropertyType == typeof(DateTimeOffset));
        loginLog.Columns.Should().Contain(c => c.Header == "是否成功" && c.Property == "Success" && c.PropertyType == typeof(bool));

        var entities = DataExchangeRegistry.GetEntities();
        entities.Where(e => e.Key == "OperationLog" || e.Key == "LoginLog")
            .Select(e => e.Context).Should().OnlyContain(c => c == "用户管理");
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
    public void Registry_Ncr_含来源自检反馈单外键列()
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
    public void Registry_自检反馈_2026_12重构后不再含产类列_且含现场处理()
    {
        // 自检反馈已删除来源类型/产类，字段 = 反馈信息 + 位置信息 + 问题描述 + 现场处理
        var def = DataExchangeRegistry.Registry["NonconformingFeedback"];
        def.Columns.Select(c => c.Property).Should().NotContain("ProductStatus");
        def.Columns.First(c => c.Property == "OnSiteAction").IsSystem.Should().BeFalse();
        def.Columns.First(c => c.Property == "ProblemDescription").IsRequired.Should().BeTrue();
    }

    [Fact]
    public void Registry_巡检_2026_12重构后不再含产类列()
    {
        // 巡检主表已删除产类/整改/闭环字段，改为 巡检内容描述 + 结果判定 + 现场处理 + 上报
        var def = DataExchangeRegistry.Registry["InspectionPatrol"];
        def.Columns.Select(c => c.Property).Should().NotContain("ProductStatus");
        def.Columns.Select(c => c.Property).Should().Contain(new[]
        {
            "InspectionContent", "ResultJudgment", "OnSiteAction", "NeedReportToNcr"
        });
    }

    [Fact]
    public void Registry_轧拉首检_含全部业务列()
    {
        var def = DataExchangeRegistry.Registry["ColdRollDrawFirstInspection"];
        def.DisplayName.Should().Be("质量-轧拉首检");
        def.Columns.Select(c => c.Property).Should().Contain(new[]
        {
            "InspectionTime", "Operator", "EquipmentNo", "ProductionBatchNo", "WorkOrderNo",
            "ProcessName", "ManufacturingSpec", "SectionName", "SequenceNumber", "PlantGrade",
            "InspectionQuantity", "AppearanceResult", "InnerHoleResult", "OuterDiameterRange",
            "WallThicknessRange", "LengthRange", "AdditionalProblemDescription",
            "MeetsRequirement", "OnSiteAction", "DataSource"
        });
        def.Columns.First(c => c.Property == "ProductionBatchNo").FkEntityKey.Should().Be("ProductionBatch");
        def.Columns.First(c => c.Property == "MeetsRequirement").ValueConverter!("是").Should().Be(true);
        def.Columns.First(c => c.Property == "MeetsRequirement").ValueConverter!("否").Should().Be(false);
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
        // 模板含 ID 系统列（第1列，与"下载数据"列完全一致）；客户编码为系统生成列，不出现在模板中
        sheet.Cells[1, 1].Value.Should().Be("ID");
        sheet.Cells[1, 2].Value.Should().Be("客户单位");
        sheet.Cells[1, 3].Value.Should().Be("业务员");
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

    // ========== 导入测试 ==========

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
    public async Task ImportAsync_日志类实体_保留Excel时间且模块中文翻译为Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 操作日志：Module 中文 → 英文 Key；「时间」列（CreatedTime）导入后不被 SaveChangesAsync 覆写为当前时间
        var opBytes = CreateTestExcel("用户管理-操作日志",
            new() { "时间", "模块", "操作类型", "业务编号", "操作人", "业务主键", "操作详情" },
            new() { new() { "2026-03-15 08:30:45", "销售订单", "变更", "SO-001", "张三", "12", "修改备注" } });
        var opResult = await svc.ImportAsync("OperationLog", opBytes, "test");
        opResult.SuccessCount.Should().Be(1);

        var op = await ctx.Set<OperationLog>().FirstAsync();
        op.CreatedTime.DateTime.Should().Be(new DateTime(2026, 3, 15, 8, 30, 45));
        op.Module.Should().Be("Order");
        op.OperationType.Should().Be("变更");
        op.EntityNo.Should().Be("SO-001");
        op.OperatorName.Should().Be("张三");

        // 登录日志：是否成功「是」→ true
        var loginBytes = CreateTestExcel("用户管理-登录日志",
            new() { "时间", "登录用户名", "姓名", "是否成功", "失败原因", "客户端IP" },
            new() { new() { "2026-03-15 09:00:00", "zhou", "周某", "是", "", "127.0.0.1" } });
        var loginResult = await svc.ImportAsync("LoginLog", loginBytes, "test");
        loginResult.SuccessCount.Should().Be(1);

        var login = await ctx.Set<MES.Data.Entities.Auth.LoginLog>().FirstAsync();
        login.CreatedTime.DateTime.Should().Be(new DateTime(2026, 3, 15, 9, 0, 0));
        login.UserName.Should().Be("zhou");
        login.Success.Should().BeTrue();
        login.Ip.Should().Be("127.0.0.1");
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

        // 客户编码为系统生成列，导入文件中不含该列，新增行由系统自动发号 KH0001…
        var bytes = CreateTestExcel("客户档案", new() { "客户单位", "业务员", "客户简称", "业务类型", "状态", "备注" },
            new() { new() { "测试客户", "张三", "测试客户简称", "销售", "启用", "" } });

        var result = await svc.ImportAsync("CustomerProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.CustomerProfiles.FirstAsync(c => c.CustomerShortName == "测试客户简称");
        saved.Status.Should().Be(CustomerStatus.Active);
        saved.CustomerCode.Should().StartWith("KH");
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
        var bytes = CreateTestExcel("供应商档案", new() { "供应商全称", "供应商简称", "外购物料", "是否启用" },
            new() { new() { "测试供应商有限公司", "测试供应商", "成品管", "是" } });

        var result = await svc.ImportAsync("SupplierProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.SupplierProfiles.FirstAsync(s => s.SupplierFullName == "测试供应商有限公司");
        saved.SupplierName.Should().Be("测试供应商");
        saved.SupplierCode.Should().Be("SU0001");
        saved.MaterialCategory.Should().Be(MaterialForm.Finished, "物料分类中文应落库为 MaterialForm 枚举");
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
            MaterialCategory = MaterialForm.Finished,
            IsActive = true
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("供应商档案", new() { "供应商全称", "供应商简称", "外购物料", "是否启用" },
            new() { new() { "新供应商有限公司", "新供应商", "成品管", "是" } });

        var result = await svc.ImportAsync("SupplierProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.SupplierProfiles.FirstAsync(s => s.SupplierFullName == "新供应商有限公司");
        saved.SupplierCode.Should().Be("SU0002");
    }

    [Fact]
    public async Task ImportAsync_客户档案_非数字客户编码不影响自动发号()
    {
        var ctx = CreateDbContext();
        ctx.CustomerProfiles.Add(new CustomerProfile
        {
            CustomerCode = "KHABCD",
            CustomerUnit = "历史手填编码客户",
            Salesman = "张三",
            EndCustomer = "历史手填编码客户",
            CustomerShortName = "历史手填",
            BusinessType = CustomerBusinessType.Sales,
            Status = CustomerStatus.Active
        });
        ctx.CustomerProfiles.Add(new CustomerProfile
        {
            CustomerCode = "KH0003",
            CustomerUnit = "已有客户",
            Salesman = "张三",
            EndCustomer = "已有客户",
            CustomerShortName = "已有客户",
            BusinessType = CustomerBusinessType.Sales,
            Status = CustomerStatus.Active
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("客户档案", new() { "客户单位", "业务员", "客户简称", "业务类型", "状态", "备注" },
            new() { new() { "新客户", "李四", "新客户简称", "销售", "启用", "" } });

        var result = await svc.ImportAsync("CustomerProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.CustomerProfiles.FirstAsync(c => c.CustomerShortName == "新客户简称");
        saved.CustomerCode.Should().Be("KH0004", "非数字后缀 KHABCD 应被安全跳过，按最大纯数字流水 +1");
    }

    [Fact]
    public async Task ImportAsync_客户档案_流水位数按配置生效()
    {
        var ctx = CreateDbContext();
        ctx.NumberingRuleConfigs.Add(new MES.Data.Entities.Configuration.NumberingRuleConfig
        {
            RuleKey = NumberingRuleKeys.Customer,
            DisplayName = "客户编码",
            Prefix = "KH",
            DateFormat = "",
            PrefixDateSeparator = "",
            SeqSeparator = "",
            SeqDigits = 3,
            DisplayOrder = 14,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("客户档案", new() { "客户单位", "业务员", "客户简称", "业务类型", "状态", "备注" },
            new() { new() { "新客户", "李四", "新客户简称", "销售", "启用", "" } });

        var result = await svc.ImportAsync("CustomerProfile", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.CustomerProfiles.FirstAsync(c => c.CustomerShortName == "新客户简称");
        saved.CustomerCode.Should().Be("KH001", "流水位数应与 NumberingRuleConfigs 中客户编码配置一致");
    }

    [Fact]
    public async Task ImportAsync_设备_FK引用和复合字段()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        // 设备编号已改为系统列：Excel 内该列被忽略，新增行按编号规则自动发号（默认 EQ + 3 位流水 → EQ-001）
        var bytes = CreateTestExcel("设备", new() { "设备编号", "设备全称", "型号规格", "是否需点检", "是否需保养", "生命周期", "作用类型" },
            new() { new() { "EQ001", "冷拔机", "LB-100", "是", "是", "在用", "主生产设备" } });

        var result = await svc.ImportAsync("Equipment", bytes, "test");

        result.SuccessCount.Should().Be(1);
        var saved = await ctx.Equipment.FirstAsync(e => e.EquipmentName == "冷拔机");
        saved.EquipmentCode.Should().Be("EQ-001", "设备编号为系统列，新增行由编号规则自动发号");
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
            "长度状态", "总支数", "总米数(m)", "总重量(kg)", "总项次数", "技术要求",
            "仓库编码", "延期罚款",
        }, new()
        {
            new()
            {
                "B2026001",
                EnumHelper.GetDisplayName(typeof(BatchStatus), BatchStatus.InProgress),       // 状态
                EnumHelper.GetDisplayName(typeof(OrderMatch), OrderMatch.Order),               // 制造物品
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
        saved.Status.Should().Be(BatchStatus.None,
            "状态列为系统列不参与导入（导入后由提交后钩子 BatchUpdateBatchTrackingAsync 重算；本测试无 scopeFactory 不触发）");
        saved.ManufacturingItem.Should().Be(OrderMatch.Order);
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
            new() { "工单号", "计划日期", "工厂牌号", "规格", "外径负公差(mm)", "外径正公差(mm)", "壁厚负公差(mm)", "壁厚正公差(mm)", "长度状态", "交货状态", "采购重量(kg)" },
            new() { new() { "WO-NOT-EXIST", "2026-08-26", "304", "48*4", "0.5", "0.5", "0.5", "0.5", "Fixed", "SolutionAnnealedAndPickled", "100" } });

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
            SectionName = SectionKeys.OuterPolish, // 存储为英文 Key
            ReportType = "ProductionRecord",
            IsActive = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("Workstation");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        // 表头：ID/工位编码/工位名称/工段·检验项/报工模板类型/是否启用 → 第 4 列（ID 为系统列前置）
        sheet.Cells[1, 4].Value.Should().Be("工段/检验项");
        sheet.Cells[2, 4].Value.Should().Be("外抛", "SectionName 存储 Key，导出应转显示中文");
        sheet.Cells[2, 2].Value.Should().Be("W001");
    }

    [Fact]
    public async Task ImportAsync_工位_工段中文落库为Key()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("配置-工位管理", new() { "工位编码", "工位名称", "工段/检验项", "报工模板类型", "是否启用" },
            new() { new() { "W001", "1号抛光", "外抛光", "ProductionRecord", "是" } });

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

    // ========== 生产侧导入归一为配置显示名（2026-12-28，防 Key/显示名混存复发） ==========

    [Fact]
    public async Task ImportAsync_生产记录_生产模式Key与显示名均归一为配置表显示名()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        var batch = await SeedProductionBatchAsync(ctx, "B-DN");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-DN",
            SequenceNumber = 1, ProcessName = "LG60", ManufacturingSpec = "48*4", ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var headers = new List<string> { "生产批号", "组内序号", "生产模式名称", "制造规格", "工段名称", "执行日期" };
        var bytes = CreateTestExcel("生产执行-生产记录", headers, new()
        {
            new() { "B-DN", "1", ProcessKeys.ColdRoll60, "48*4", SectionDefs.ColdRolling, "2026-12-28" }, // 英文 Key 输入
            new() { "B-DN", "1", "LG60", "48*4", SectionDefs.ColdRolling, "2026-12-27" },                 // 配置显示名输入
            new() { "B-DN", "1", ProcessNames.ColdRoll60, "48*4", SectionDefs.ColdRolling, "2026-12-26" } // 旧静态中文输入
        });

        var result = await svc.ImportAsync("ProductionRecord", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(3, detail);
        result.FailedCount.Should().Be(0, detail);
        var records = await ctx.Set<ProductionRecord>().AsNoTracking().ToListAsync();
        records.Should().HaveCount(3);
        records.Should().OnlyContain(r => r.ProcessName == "LG60",
            "生产侧导入应统一归一为配置表显示名，不得再写入英文 Key 造成混存");
        records.Should().OnlyContain(r => r.ProcessGroupId == pg.Id,
            "复合键应能与库内显示名生产模式按工段匹配命中");
        records.Should().OnlyContain(r => r.DataSource == DataSourceKeys.Manual,
            "数据来源为系统列，Excel 未提供时归一为手工登记");
    }

    [Fact]
    public async Task ImportAsync_生产模式_Excel给Key或显示名均归一为配置显示名()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        await SeedProductionBatchAsync(ctx, "B-PG2");

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-生产模式",
            new() { "所属生产批号", "组内序号", "生产模式名称", "制造规格" },
            new()
            {
                new() { "B-PG2", "2", ProcessKeys.ColdRoll60, "48*4" },
                new() { "B-PG2", "3", "LG60", "48*4" }
            });

        var result = await svc.ImportAsync("ProcessGroup", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(2, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.ProcessGroups.AsNoTracking().Where(p => p.ProductionBatchNo == "B-PG2").ToListAsync();
        saved.Should().HaveCount(2);
        saved.Should().OnlyContain(p => p.ProcessName == "LG60");
    }

    [Fact]
    public async Task ImportAsync_生产模式_已有记录原地更新_生产模式Key归一为配置显示名()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        var batch = await SeedProductionBatchAsync(ctx, "B-PG3");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-PG3",
            SequenceNumber = 1, ProcessName = "LG60", ManufacturingSpec = "48*4"
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-生产模式",
            new() { "所属生产批号", "组内序号", "生产模式名称", "制造规格" },
            new()
            {
                new() { "B-PG3", "1", ProcessKeys.ColdRoll60, "48*4" }
            });

        var result = await svc.ImportAsync("ProcessGroup", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.ProcessGroups.AsNoTracking().SingleAsync(p => p.Id == pg.Id);
        saved.ProcessName.Should().Be("LG60", "已有生产模式走原地更新分支同样须归一为配置显示名（与新增行同口径）");
    }

    [Fact]
    public async Task ImportAsync_工段委外_同批次多个同名生产模式_截止同起始工段按起始生产模式落定()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        var batch = await SeedProductionBatchAsync(ctx, "B-SO2");
        ctx.ProcessGroups.AddRange(
            new ProcessGroup
            {
                ProductionBatchId = batch.Id, ProductionBatchNo = "B-SO2",
                SequenceNumber = 2, ProcessName = "LG60", ManufacturingSpec = "33.4*2.3", Degrease = 3
            },
            new ProcessGroup
            {
                ProductionBatchId = batch.Id, ProductionBatchNo = "B-SO2",
                SequenceNumber = 3, ProcessName = "LG60", ManufacturingSpec = "33.4*2.3", Degrease = 3
            });
        await ctx.SaveChangesAsync();
        var seq3Pg = await ctx.ProcessGroups.AsNoTracking()
            .SingleAsync(p => p.ProductionBatchNo == "B-SO2" && p.SequenceNumber == 3);

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-工段委外",
            new()
            {
                "生产批号", "组内序号", "起始生产模式名称", "委外规格", "制造规格",
                "起始工段", "起始执行序号", "截止生产模式名称", "截止工段", "截止执行序号",
                "委外单位", "发出日期", "发出重量(kg)", "状态", "是否紧急", "是否厂内", "产类"
            },
            new()
            {
                new()
                {
                    "B-SO2", "3", "LG60", "33.4*2.3", "33.4*2.3",
                    "去油", "3", "LG60", "去油", "3",
                    "武进", "2026-12-18", "697", "已回收", "否", "否", "在制"
                }
            });

        var result = await svc.ImportAsync("SectionOutsource", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.Set<SectionOutsource>().AsNoTracking().SingleAsync();
        saved.ProcessGroupId.Should().Be(seq3Pg.Id);
        saved.EndProcessGroupId.Should().Be(seq3Pg.Id, "截止与起始同工段同生产模式时按单工段语义落定为起始生产模式");
        saved.EndProcessName.Should().Be("LG60");
        saved.EndSectionName.Should().Be(SectionKeys.Degrease);
        saved.EndSequenceNumber.Should().Be(3);
    }

    /// <summary>
    /// 2027-01-01：同批次存在多条「同起始/截止工段 + 同委外单位」但生产模式（组内序号）不同的委外记录时，
    /// 委外回收导入必须按「组内序号/截止组内序号」精确命中各自委外记录（修复复合键缺组内序号导致静默错挂）。
    /// </summary>
    [Fact]
    public async Task ImportAsync_委外回收_按组内序号消歧_同区间同单位两条委外分别命中()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-RC");
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC",
            SequenceNumber = 2, ProcessName = "LG60", ManufacturingSpec = "38*3.5", ColdRolling = 1
        };
        var pg3 = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC",
            SequenceNumber = 3, ProcessName = "LG30", ManufacturingSpec = "25*2.5", ColdRolling = 1
        };
        ctx.ProcessGroups.AddRange(pg2, pg3);
        await ctx.SaveChangesAsync();

        var so1 = new SectionOutsource
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC",
            ProcessGroupId = pg2.Id, EndProcessGroupId = pg2.Id,
            ProcessName = "LG60", EndProcessName = "LG60", ManufacturingSpec = "38*3.5",
            SectionName = SectionKeys.ColdRolling, EndSectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1, EndSequenceNumber = 1,
            OutsourceVendor = "厂部", SendOutDate = new DateTime(2026, 12, 8),
            SendQuantity = 25, SendWeight = 855m, Status = SectionOutsourceStatus.PendingRecovery
        };
        var so2 = new SectionOutsource
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC",
            ProcessGroupId = pg3.Id, EndProcessGroupId = pg3.Id,
            ProcessName = "LG30", EndProcessName = "LG30", ManufacturingSpec = "25*2.5",
            SectionName = SectionKeys.ColdRolling, EndSectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1, EndSequenceNumber = 1,
            OutsourceVendor = "厂部", SendOutDate = new DateTime(2026, 12, 26),
            SendQuantity = 24, SendWeight = 836m, Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.Set<SectionOutsource>().AddRange(so1, so2);
        await ctx.SaveChangesAsync();

        var sectionZh = SectionKeys.ToChinese(SectionKeys.ColdRolling);
        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-委外回收",
            new() { "生产批号", "组内序号", "起始工段", "截止组内序号", "截止工段", "委外单位", "回收日期", "回收支数", "回收重量(kg)", "回收人" },
            new()
            {
                new() { "B-RC", "2", sectionZh, "2", sectionZh, "厂部", "2026-12-11", "25", "855", "张三" },
                new() { "B-RC", "3", sectionZh, "3", sectionZh, "厂部", "2026-12-28", "24", "836", "张三" }
            });

        var result = await svc.ImportAsync("OutsourceRecovery", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(2, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.Set<OutsourceRecovery>().AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        saved.Should().HaveCount(2);
        saved[0].SectionOutsourceId.Should().Be(so1.Id, "组内序号 2 → 起始生产模式 seq=2 的委外记录");
        saved[1].SectionOutsourceId.Should().Be(so2.Id, "组内序号 3 → 起始生产模式 seq=3 的委外记录");
    }

    /// <summary>
    /// 2027-01-01：旧模板（无「组内序号/截止组内序号」列）回退 4 段键 —— 唯一命中仍可导入，
    /// 多命中（同区间同单位多条委外）必须报行错误而不是静默错挂到其中一条。
    /// </summary>
    [Fact]
    public async Task PreviewAsync_委外回收_旧模板_唯一命中通过_多命中报行错误()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-RC2");
        var pg2 = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC2",
            SequenceNumber = 2, ProcessName = "LG60", ManufacturingSpec = "38*3.5", ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg2);
        await ctx.SaveChangesAsync();

        SectionOutsource MakeSo() => new()
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RC2",
            ProcessGroupId = pg2.Id, EndProcessGroupId = pg2.Id,
            ProcessName = "LG60", EndProcessName = "LG60",
            SectionName = SectionKeys.ColdRolling, EndSectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1, EndSequenceNumber = 1,
            OutsourceVendor = "厂部", SendOutDate = new DateTime(2026, 12, 8),
            SendQuantity = 25, SendWeight = 855m, Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.Set<SectionOutsource>().Add(MakeSo());
        await ctx.SaveChangesAsync();

        var sectionZh = SectionKeys.ToChinese(SectionKeys.ColdRolling);
        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-委外回收",
            new() { "生产批号", "起始工段", "截止工段", "委外单位", "回收日期", "回收重量(kg)" },
            new() { new() { "B-RC2", sectionZh, sectionZh, "厂部", "2026-12-11", "855" } });

        var previewUnique = await svc.PreviewAsync("OutsourceRecovery", bytes, "test");
        previewUnique.ErrorCount.Should().Be(0, "唯一命中时旧模板仍可解析");
        previewUnique.ValidCount.Should().Be(1);

        // 再加一条同区间同单位的委外（不同组内序号）→ 旧模板 4 段键歧义 → 必须报错不静默错挂
        ctx.Set<SectionOutsource>().Add(MakeSo());
        await ctx.SaveChangesAsync();

        var previewAmbiguous = await svc.PreviewAsync("OutsourceRecovery", bytes, "test");
        previewAmbiguous.ErrorCount.Should().Be(1, "4 段键多命中应转行错误，不得静默取一条");
        previewAmbiguous.ValidCount.Should().Be(0);
    }

    /// <summary>2027-01-01：委外回收导出带出所属委外记录的组内序号/截止组内序号（导出-导入闭环）。</summary>
    [Fact]
    public async Task ExportAsync_委外回收_带出组内序号与截止组内序号()
    {
        var ctx = CreateDbContext();
        var batch = await SeedProductionBatchAsync(ctx, "B-RE");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RE",
            SequenceNumber = 2, ProcessName = "LG60", ManufacturingSpec = "38*3.5", ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var so = new SectionOutsource
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-RE",
            ProcessGroupId = pg.Id, EndProcessGroupId = pg.Id,
            ProcessName = "LG60", EndProcessName = "LG60",
            SectionName = SectionKeys.ColdRolling, EndSectionName = SectionKeys.ColdRolling,
            SequenceNumber = 1, EndSequenceNumber = 1,
            OutsourceVendor = "厂部", SendOutDate = new DateTime(2026, 12, 8),
            SendQuantity = 25, SendWeight = 855m, Status = SectionOutsourceStatus.PendingRecovery
        };
        ctx.Set<SectionOutsource>().Add(so);
        await ctx.SaveChangesAsync();
        ctx.Set<OutsourceRecovery>().Add(new OutsourceRecovery
        {
            SectionOutsourceId = so.Id, RecoveryDate = new DateTime(2026, 12, 11),
            RecoveryQuantity = 25, RecoveryWeight = 855m, OperatorName = "张三"
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("OutsourceRecovery");
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var headerCols = Enumerable.Range(1, sheet.Dimension.Columns)
            .ToDictionary(c => sheet.Cells[1, c].Text, c => c);
        headerCols.Should().ContainKey("组内序号");
        headerCols.Should().ContainKey("截止组内序号");
        sheet.Cells[2, headerCols["生产批号"]].Text.Should().Be("B-RE");
        sheet.Cells[2, headerCols["组内序号"]].Text.Should().Be("2");
        sheet.Cells[2, headerCols["截止组内序号"]].Text.Should().Be("2");
        sheet.Cells[2, headerCols["委外单位"]].Text.Should().Be("厂部");
    }

    [Fact]
    public async Task ImportAsync_称重_称重生产模式归一为配置显示名()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        var batch = await SeedProductionBatchAsync(ctx, "B-WG");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-WG",
            SequenceNumber = 1, ProcessName = "LG60", ManufacturingSpec = "48*4"
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("生产执行-轧拉坯称重",
            new() { "生产批号", "组内序号", "生产模式名称", "制造规格", "称重生产模式", "坯料支数", "坯料重量(kg)", "称重日期" },
            new()
            {
                new() { "B-WG", "1", "LG60", "48*4", ProcessKeys.ColdRoll60, "10", "100", "2026-12-28" }
            });

        var result = await svc.ImportAsync("BatchWeighing", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.Set<BatchWeighing>().AsNoTracking().FirstAsync();
        saved.ProcessName.Should().Be("LG60");
        saved.WeighProcessName.Should().Be("LG60", "称重生产模式同样属显示名口径，导入应归一为配置显示名");
    }

    [Fact]
    public async Task ImportAsync_检验记录_生产模式归一为配置显示名()
    {
        var ctx = CreateDbContext();
        ctx.ProcessDefinitions.Add(new ProcessDefinition
        {
            ProcessKey = ProcessKeys.ColdRoll60, ProcessName = "LG60",
            DisplayOrder = 1, IsEnabled = true, MainSection = SectionKeys.ColdRolling
        });
        var batch = await SeedProductionBatchAsync(ctx, "B-KEY");
        var pg = new ProcessGroup
        {
            ProductionBatchId = batch.Id, ProductionBatchNo = "B-KEY",
            SequenceNumber = 1, ProcessName = "LG60", ManufacturingSpec = "48*4", ColdRolling = 1
        };
        ctx.ProcessGroups.Add(pg);
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var bytes = CreateTestExcel("质量-检验记录",
            new() { "生产批号", "组内序号", "生产模式名称", "制造规格", "工段名称", "检验日期", "检验员" },
            new()
            {
                new() { "B-KEY", "1", "LG60", "48*4", SectionDefs.ColdRolling, "2026-12-28", "张三" }
            });

        var result = await svc.ImportAsync("QualityInspectionRecord", bytes, "test");
        var detail = string.Join(" | ", result.Errors.Select(e => e.Message));

        result.SuccessCount.Should().Be(1, detail);
        result.FailedCount.Should().Be(0, detail);
        var saved = await ctx.Set<QualityInspectionRecord>().AsNoTracking().FirstAsync();
        saved.ProcessName.Should().Be("LG60", "检验记录 ProcessName 与库内同口径归一为配置显示名（2026-12-29 起，原英文 Key 口径已废弃）");
        saved.ProcessGroupId.Should().Be(pg.Id, "复合键按显示名匹配应能命中库内显示名生产模式");
    }

    // ========== 枚举/字典列英文修复（V2.17） ==========

    [Fact]
    public void Registry_字典枚举列_已标isEnum并映射正确()
    {
        // 第一类：存英文枚举名的 string 属性列 → 标 isEnum，EnumHelper 已注册中文
        (string entity, string prop, Type enumType)[] cases =
        {
            ("SupplierProfile", "MaterialCategory", typeof(MaterialForm)),
            ("PurchaseOrder", "MaterialCategory", typeof(MaterialForm)),
            ("SubcontractReturnItem", "MaterialCategory", typeof(MaterialForm)),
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

        // 2026-12-25：Module 映射补全为 13 个模块（与操作日志弹窗 ModuleOptions 文案一致）
        DataExchangeValueHelper.ToDisplay("Module", "Order").Should().Be("销售订单");
        DataExchangeValueHelper.ToDisplay("Module", "Batch").Should().Be("生产批次");
        DataExchangeValueHelper.ToDisplay("Module", "WorkOrder").Should().Be("工单");
        DataExchangeValueHelper.ToDisplay("Module", "FinishedPackaging").Should().Be("成品包装");
        DataExchangeValueHelper.ToKey("Module", "销售订单").Should().Be("Order");
        DataExchangeValueHelper.ToKey("Module", "生产批次").Should().Be("Batch");
        // 兼容旧导出文案「订单」「批次」
        DataExchangeValueHelper.ToKey("Module", "订单").Should().Be("Order");
        DataExchangeValueHelper.ToKey("Module", "批次").Should().Be("Batch");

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
            MaterialCategory = MaterialForm.Finished, // MaterialForm 枚举
            IsActive = true,
        });
        await ctx.SaveChangesAsync();

        var svc = CreateService(ctx);
        var bytes = await svc.ExportAsync("SupplierProfile");

        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colIdx = Enumerable.Range(1, sheet.Dimension.Columns).First(c => sheet.Cells[1, c].Value?.ToString() == "外购物料");
        sheet.Cells[2, colIdx].Value.Should().Be("成品管", "MaterialCategory 为 MaterialForm 枚举，导出应转中文");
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
    public async Task ExportAsync_库存批次_定尺切割匹配为系统列不进入导出()
    {
        var ctx = CreateDbContext();
        ctx.InventoryBatches.Add(new InventoryBatch
        {
            InventoryBatchNo = "IB-CUT",
            CutLengthMatchType = "FullMatch", // 存 CutLengthMatchType 枚举名英文
            // InventoryBatch 模型有非空必填列（InMemory 会校验 required）
            InboundSource = "Purchase",
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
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

    // ========== 系统计算/派生列标记 isSystem 护栏（导出剔除 + 导入回填） ==========

    [Fact]
    public void Registry_系统计算派生列_均标记为系统列()
    {
        var expected = new (string EntityKey, string Header)[]
        {
            ("Equipment", "设备编号"),
            ("ProductionBatch", "状态"),
            ("ProductionBatch", "截止执行日"),
            ("ProductionBatch", "当前生产模式"),
            ("ProductionBatch", "当前工段"),
            ("ProductionBatch", "当前设备"),
            ("ProductionBatch", "当前委外"),
            ("ProductionBatch", "当前规格"),
            ("ProductionBatch", "下一工段"),
            ("ProductionBatch", "对应规格"),
            ("ProductionBatch", "下一生产模式"),
            ("PurchaseOrder", "采购单号"),
            ("PurchaseOrder", "状态"),
            ("PurchaseOrder", "总金额"),
            ("SubcontractOrder", "委外单号"),
            ("SubcontractOrder", "状态"),
            ("SubcontractFinishedOrder", "委外单号"),
            ("SubcontractFinishedOrder", "状态"),
            ("SubcontractReturnItem", "估算总价"),
            ("SubcontractReturnItem", "回收支数"),
            ("SubcontractReturnItem", "回收重量(kg)"),
            ("SubcontractReturnItem", "加工状态"),
            ("ProductionRecord", "数据来源"),
            ("ProductionRecord", "完工来源"),
            ("SectionOutsource", "状态"),
            ("SectionOutsource", "总金额"),
            ("SectionOutsource", "数据来源"),
            ("FinishedPackagingRecord", "包装编号"),
            ("FinishedPackagingRecord", "数据来源"),
            ("InventoryBatch", "当前剩余支数"),
            ("InventoryBatch", "当前剩余重量(kg)"),
            ("InventoryBatch", "当前剩余米数(m)"),
            ("Ncr", "工单号"),
            ("Ncr", "工厂牌号"),
            ("Ncr", "规格"),
            ("OutsourceVendorProfile", "委外单位编码"),
            ("OutsourceVendorProfile", "委外单位全称"),
            ("Certificate", "证明书编号"),
            ("Certificate", "产品名称"),
            ("EntrustedInventoryBatch", "台账编号"),
            ("EntrustedInventoryBatch", "剩余支数"),
            ("EntrustedInventoryBatch", "剩余重量(kg)"),
        };

        foreach (var (entityKey, header) in expected)
        {
            DataExchangeRegistry.Registry.ContainsKey(entityKey).Should().BeTrue($"{entityKey} 应在注册表内");
            var def = DataExchangeRegistry.Registry[entityKey];
            var col = def.Columns.Should().ContainSingle(c => c.Header == header,
                $"{entityKey}.{header} 应已注册").Which;
            col.IsSystem.Should().BeTrue(
                $"{entityKey}.{header} 是系统计算/派生列，应标记 isSystem（导出剔除 + 导入回填）");
            col.Property.Should().NotBe("Id");
            def.ExportColumns.Select(c => c.Header).Should().NotContain(header,
                $"{entityKey}.{header} 为系统列，不应出现在下载 Excel 中");
        }
    }

    [Fact]
    public void Registry_实体作用域编号规则映射_均指向注册表内系统列且规则存在()
    {
        DataExchangeRegistry.EntityScopedCodeRuleMap.Should().NotBeEmpty();

        foreach (var (mapKey, ruleKey) in DataExchangeRegistry.EntityScopedCodeRuleMap)
        {
            var parts = mapKey.Split('.');
            parts.Should().HaveCount(2, $"{mapKey} 应为「实体Key.属性名」格式");
            var (entityKey, property) = (parts[0], parts[1]);

            DataExchangeRegistry.Registry.ContainsKey(entityKey)
                .Should().BeTrue($"{mapKey} 的实体 {entityKey} 应在注册表内");
            var def = DataExchangeRegistry.Registry[entityKey];
            var col = def.Columns.Should().ContainSingle(c => c.Property == property,
                $"{mapKey} 的列 {property} 应在 {entityKey} 注册表中").Which;
            col.IsSystem.Should().BeTrue($"{mapKey} 是自动发号的系统编码列，应标记 isSystem");
            NumberingRuleKeys.Find(ruleKey).Should().NotBeNull(
                $"{mapKey} 的编号规则 {ruleKey} 应在默认规则表内");
        }
    }

    [Fact]
    public async Task ImportAsync_采购订单_自动发号并回填总金额与默认状态()
    {
        var ctx = CreateDbContext();
        ctx.SupplierProfiles.Add(new SupplierProfile
        {
            SupplierCode = "SU0001",
            SupplierFullName = "已有供应商有限公司",
            SupplierName = "已有供应商",
            MaterialCategory = MaterialForm.Finished,
            IsActive = true,
        });
        await ctx.SaveChangesAsync();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("采购订单",
            new() { "采购单号", "供应商", "下单日期", "状态", "强制完成", "物料分类", "工厂牌号", "名义规格",
                    "单支重量(kg)", "采购支数", "采购重量(kg)", "要求到货日期", "计价单位", "单价", "总金额", "备注" },
            new() { new() { "手工乱填单号", "已有供应商", "2026-12-28", "乱填状态", "否", "成品管", "304", "48*4",
                            "50", "10", "500", "2027-01-10", "元/Kg", "10", "9999", "测试采购" } });

        var result = await svc.ImportAsync("PurchaseOrder", bytes, "test");
        var detail = $"{string.Join(" | ", result.Errors.Select(e => e.Message))} | rolledBack={result.HasRolledBack} | reason={result.RollbackReason}";
        result.SuccessCount.Should().Be(1, detail);
        result.FailedCount.Should().Be(0, detail);

        var saved = await ctx.PurchaseOrders.AsNoTracking().SingleAsync();
        saved.OrderNo.Should().Be($"CG{DateTime.Now:yyMMdd}001", "采购单号为系统列，导入时按编号规则自动发号，忽略 Excel 值");
        saved.Status.Should().Be(PurchaseOrderStatus.Open, "状态为系统列，新增默认待收货");
        saved.TotalAmount.Should().Be(5000m, "总金额为系统列，按单价 × 计价取量回填");
        saved.UnitPrice.Should().Be(10m);
        saved.Weight.Should().Be(500m);
        saved.MaterialCategory.Should().Be(MaterialForm.Finished);
    }

    [Fact]
    public async Task ImportAsync_库存批次_当前剩余列按入库量回填且覆盖时扣减已出库()
    {
        var ctx = CreateDbContext();
        await SeedWarehouseAndOrderItemsAsync(ctx);
        var svc = CreateTestableService(ctx);

        byte[] BuildExcel(string qty, string weight, string meters) => CreateTestExcel("库存记录",
            new() { "入库号", "仓库编码", "物料形态", "质量等级", "工厂牌号", "名义规格", "入库来源", "来料单位", "入库日期",
                    "入库支数", "入库重量(kg)", "米数(m)", "当前剩余支数", "当前剩余重量(kg)", "当前剩余米数(m)" },
            new() { new() { "IB-REM1", "WH001", "RoundBar", "Qualified", "45#", "89x5", "Purchase", "来料单位A", "2026-01-05",
                            qty, weight, meters, "1", "1", "1" } });

        // 1. 新增：当前剩余 = 入库量（忽略 Excel 中系统列乱填的 1）
        var r1 = await svc.ImportAsync("InventoryBatch", BuildExcel("1000", "1000", "600"), "test");
        r1.SuccessCount.Should().Be(1, $"{string.Join(" | ", r1.Errors.Select(e => e.Message))} | rolledBack={r1.HasRolledBack} | reason={r1.RollbackReason}");
        var added = await ctx.InventoryBatches.AsNoTracking().SingleAsync(b => b.InventoryBatchNo == "IB-REM1");
        added.RemainingQuantity.Should().Be(1000);
        added.RemainingWeight.Should().Be(1000m);
        added.RemainingMeters.Should().Be(600m);

        // 2. 模拟已出库 300 支/300kg/200m 后覆盖导入新入库量 900/900/500
        var tracked = await ctx.InventoryBatches.FirstAsync(b => b.InventoryBatchNo == "IB-REM1");
        tracked.InitialQuantity = 1000;
        tracked.RemainingQuantity = 700;
        tracked.InitialWeight = 1000m;
        tracked.RemainingWeight = 700m;
        tracked.Meters = 600m;
        tracked.RemainingMeters = 400m;
        await ctx.SaveChangesAsync();

        var r2 = await svc.ImportAsync("InventoryBatch", BuildExcel("900", "900", "500"), "test");
        r2.SuccessCount.Should().Be(1, $"{string.Join(" | ", r2.Errors.Select(e => e.Message))} | rolledBack={r2.HasRolledBack} | reason={r2.RollbackReason}");
        var overwritten = await ctx.InventoryBatches.AsNoTracking().SingleAsync(b => b.InventoryBatchNo == "IB-REM1");
        overwritten.InitialQuantity.Should().Be(900);
        overwritten.RemainingQuantity.Should().Be(600, "剩余 = 新入库量 900 − 已出库差额 300");
        overwritten.RemainingWeight.Should().Be(600m);
        overwritten.RemainingMeters.Should().Be(300m, "剩余米数 = 新米数 500 − 已出库差额 200");

        // 3. 新入库量不足以覆盖已出库量 → 整行报错回滚
        var r3 = await svc.ImportAsync("InventoryBatch", BuildExcel("100", "100", "100"), "test");
        r3.SuccessCount.Should().Be(0);
        r3.FailedCount.Should().Be(1);
        r3.Errors.Should().Contain(e => e.Message.Contains("不足覆盖"),
            "覆盖导入的新入库量小于已出库量时必须报错阻断");
        (await ctx.InventoryBatches.AsNoTracking().CountAsync(b => b.InventoryBatchNo == "IB-REM1")).Should().Be(1);
    }

    [Fact]
    public async Task ImportAsync_质量证明书_自动发号并按产品标准回填产品名称()
    {
        var ctx = CreateDbContext();
        ctx.StandardRegisters.Add(new StandardRegister
        {
            StandardNo = "GB/T 14976",
            StandardName = "流体输送用不锈钢无缝钢管",
        });
        await ctx.SaveChangesAsync();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("质量证明书",
            new() { "证明书编号", "签发日期", "客户名称", "产品标准", "产品名称" },
            new() { new() { "手工乱填号", "2026-12-28", "测试客户", "GB/T 14976-2012", "乱填产品名称" } });

        var result = await svc.ImportAsync("Certificate", bytes, "test");
        var detail = $"{string.Join(" | ", result.Errors.Select(e => e.Message))} | rolledBack={result.HasRolledBack} | reason={result.RollbackReason}";
        result.SuccessCount.Should().Be(1, detail);

        var saved = await ctx.Certificates.AsNoTracking().SingleAsync();
        saved.CertificateNo.Should().Be($"ZBS-{DateTime.Now:yyMM}-01", "证明书编号为系统列，按编号规则自动发号");
        saved.ProductName.Should().Be("流体输送用不锈钢无缝钢管",
            "产品名称为系统列，按产品标准（去掉 -年份 后缀后匹配标准号）回填标准名称");
    }

    [Fact]
    public async Task ImportAsync_委外单位档案_自动发号并按规则补齐全称()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("委外单位档案",
            new() { "委外单位", "委外单位全称", "委外工段", "是否本厂车间", "是否启用" },
            new()
            {
                new() { "测试委外厂", "", "冷轧拔", "否", "是" },
                new() { "无锡精工", "", "冷轧拔", "否", "是" },
                new() { "一车间", "", "冷拔", "是", "是" },
            });

        var result = await svc.ImportAsync("OutsourceVendorProfile", bytes, "test");
        var detail = $"{string.Join(" | ", result.Errors.Select(e => e.Message))} | rolledBack={result.HasRolledBack} | reason={result.RollbackReason}";
        result.SuccessCount.Should().Be(3, detail);
        result.FailedCount.Should().Be(0, detail);

        var saved = await ctx.OutsourceVendorProfiles.AsNoTracking().OrderBy(v => v.Id).ToListAsync();
        saved.Select(v => v.VendorCode).Should().Equal("WV0001", "WV0002", "WV0003");
        saved.Select(v => v.VendorFullName).Should().Equal(
            "无锡测试委外厂有限公司", "无锡精工有限公司", "本厂-一车间");
    }

    [Fact]
    public async Task ImportAsync_不合格报告_建单快照列按生产批号回填()
    {
        var ctx = CreateDbContext();
        await SeedProductionBatchAsync(ctx, "B-NCR");
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("不合格报告",
            new() { "反馈日期", "工段", "生产批号", "工单号", "工厂牌号", "规格", "问题描述", "状态" },
            new() { new() { "2026-12-28", "去油", "B-NCR", "手工乱填", "乱填牌号", "乱填规格", "测试问题", "处理中" } });

        var result = await svc.ImportAsync("Ncr", bytes, "test");
        var detail = $"{string.Join(" | ", result.Errors.Select(e => e.Message))} | rolledBack={result.HasRolledBack} | reason={result.RollbackReason}";
        result.SuccessCount.Should().Be(1, detail);

        var saved = await ctx.Ncrs.AsNoTracking().SingleAsync();
        saved.WorkOrderNo.Should().Be("WO-001", "建单快照列（系统列）按生产批号从批次回填");
        saved.PlantGrade.Should().Be("304");
        saved.Specification.Should().Be("48*4");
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
            ManufacturingItem = OrderMatch.Order,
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
                    "最大长度(mm)", "支数", "合同重量(kg)", "理算重量(kg)" },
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
    public async Task ImportAsync_来料炉号登记_系统计算列不入表_关联工厂牌号与PREN按同口径补算()
    {
        var ctx = CreateDbContext();
        await SeedGradeMappingAsync(ctx, standardGrade: "2205", plantGrade: "2205-厂", density: 7.80m);
        var svc = CreateService(ctx);

        // 导出/模板均不含「关联工厂牌号」「PREN腐蚀当量」系统计算列
        var outputs = new[]
        {
            await svc.ExportAsync("FurnaceRegistration"),
            await svc.GenerateTemplateAsync("FurnaceRegistration"),
        };
        foreach (var bytes in outputs)
        {
            using var package = new ExcelPackage(new MemoryStream(bytes));
            var sheet = package.Workbook.Worksheets[0];
            var headers = Enumerable.Range(1, sheet.Dimension!.Columns)
                .Select(c => sheet.Cells[1, c].Value?.ToString() ?? string.Empty)
                .ToList();
            headers.Should().NotContain(new[] { "关联工厂牌号", "PREN腐蚀当量" },
                "系统计算列不得出现在导出/模板中");
        }

        var importSvc = CreateTestableService(ctx);
        var excel = CreateTestExcel("质量-来料炉号登记",
            new() { "来料日期", "原料单位", "原料类型", "登记牌号", "炉号", "Cr", "Mo", "N" },
            new() { new() { "2026-03-01", "某钢厂", "RoughTube", "2205", "F-001", "21", "3", "0.18" } });

        var result = await importSvc.ImportAsync("FurnaceRegistration", excel, "test");

        result.HasRolledBack.Should().BeFalse();
        result.SuccessCount.Should().Be(1);
        var row = await ctx.FurnaceRegistrations.SingleAsync(r => r.FurnaceNumber == "F-001");
        row.RelatedPlantGrade.Should().Be("2205-厂", "关联工厂牌号按登记牌号查标准牌号映射自动带出");
        // PREN = Cr + 3.3*Mo + 16*N = 21 + 9.9 + 2.88 = 33.78
        row.PREN.Should().Be(33.78m, "PREN 按与 FurnaceRegistrationService 同口径重算");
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

    /// <summary>工单实体的「关联项次(项次号)」表头。</summary>
    private const string OrderItemIdsHeader = "关联项次(项次号)";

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
    public void Registry_工单关联项次列头为项次号()
    {
        DataExchangeRegistry.Registry["WorkOrder"].Columns
            .Should().ContainSingle(c => c.Property == "OrderItemIds")
            .Which.Header.Should().Be(OrderItemIdsHeader, "2026-10-15 起由「关联项次(订单号|项次号)」改名为纯项次号");
    }

    // ========== 附加生产批号（多生产批号合并入库） ==========

    /// <summary>构造含「生产批号 / 附加生产批号」两列的最小可导入库存批次 Excel。</summary>
    private static byte[] CreateInventoryBatchWithAdditionalExcel(
        string? productionBatchNo, string? additionalBatchEntries, int initialQuantity = 1000)
    {
        return CreateTestExcel("库存记录",
            new() { "入库号", "仓库编码", "物料形态", "质量等级", "工厂牌号", "名义规格", "入库来源", "来料单位", "入库日期",
                    "生产批号", "附加生产批号", "入库支数", "入库重量(kg)", "当前剩余支数", "当前剩余重量(kg)" },
            new() { new() { "IB001", "WH001", "RoundBar", "Qualified", "45#", "89x5", "Purchase", "来料单位A", "2026-01-05",
                            productionBatchNo, additionalBatchEntries,
                            initialQuantity.ToString(), "1000", initialQuantity.ToString(), "1000" } });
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
            MaterialForm = MaterialForm.RoundBar,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "45#",
            Specification = "89x5",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "来料单位A",
            InboundDate = new DateTime(2026, 1, 5),
            InitialQuantity = 1000,
            InitialWeight = 1000m,
            RemainingQuantity = 1000,
            RemainingWeight = 1000m,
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
            MaterialForm = MaterialForm.RoundBar,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "45#",
            Specification = "89x5",
            InboundSource = InboundSourceKeys.Purchase,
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

    // ========== 单位授权：数据工具实体白名单过滤（2026-12-28） ==========

    private static DataExchangeService CreateUnitRestrictedService(
        string userName, bool isAdmin = false, IEnumerable<string>? allowedEntityKeys = null)
    {
        var unitAccessMock = new Mock<IUnitAccessConfigService>();
        unitAccessMock.Setup(x => x.GetSnapshotAsync()).ReturnsAsync(new UnitAccessConfigSnapshot
        {
            UnitAdminUserName = "SN",
            AllowedDataEntities = (allowedEntityKeys ?? Array.Empty<string>()).ToList(),
        });
        var currentUserMock = new Mock<ICurrentUser>();
        currentUserMock.Setup(x => x.IsAdmin()).Returns(isAdmin);
        currentUserMock.Setup(x => x.GetUserName()).Returns(userName);
        return new DataExchangeService(
            new Mock<IDataImportService>().Object,
            new Mock<IDataExportService>().Object,
            new Mock<IDataFixService>().Object,
            unitAccessMock.Object,
            currentUserMock.Object);
    }

    [Fact]
    public async Task GetEntitiesAsync_非管理员_按单位授权实体清单过滤()
    {
        var svc = CreateUnitRestrictedService("SN", allowedEntityKeys: new[] { "CustomerProfile", "ProductionBatch" });

        var entities = await svc.GetEntitiesAsync();

        entities.Select(e => e.Key).Should().BeEquivalentTo(new[] { "CustomerProfile", "ProductionBatch" });
    }

    [Fact]
    public async Task ExportAsync_实体未向单位开放_抛BusinessException()
    {
        var svc = CreateUnitRestrictedService("SN", allowedEntityKeys: new[] { "CustomerProfile" });

        Func<Task> act = () => svc.ExportAsync("ProductionBatch");

        await act.Should().ThrowAsync<BusinessException>().WithMessage("*该数据类型未向使用单位开放*");
    }

    [Fact]
    public async Task GetEntitiesAsync_超级管理员_不受单位授权限制()
    {
        var svc = CreateUnitRestrictedService("admin@mes.com", isAdmin: true, allowedEntityKeys: new[] { "CustomerProfile" });

        var entities = await svc.GetEntitiesAsync();

        entities.Should().HaveCount(92);
    }

    [Fact]
    public async Task GetEntitiesAsync_系统内部调用_用户名system_不受限制()
    {
        var svc = CreateUnitRestrictedService("system", allowedEntityKeys: new[] { "CustomerProfile" });

        var entities = await svc.GetEntitiesAsync();

        entities.Should().HaveCount(92);
    }

    [Fact]
    public async Task GetEntitiesAsync_已登录用户但用户名解析为空_仍按白名单过滤_不fail_open()
    {
        var svc = CreateUnitRestrictedService("", allowedEntityKeys: new[] { "CustomerProfile" });

        var entities = await svc.GetEntitiesAsync();

        entities.Select(e => e.Key).Should().BeEquivalentTo(new[] { "CustomerProfile" });
    }

    // ========== 投料来源明细 四元组重复消歧 / 登录日志空用户名 ==========

    /// <summary>
    /// 出库记录四元组（入库号+出库日期+支数+重量）在库内本身可能重复（同一入库号同日同支数同重量多次出库），
    /// 带 ID 覆盖/回导行应沿用库内原 OutboundRecordId 精确定位（预览与导入同口径），不得判为歧义。
    /// </summary>
    [Fact]
    public async Task ImportAsync_投料来源明细_四元组重复_带ID回导沿用原出库记录()
    {
        var ctx = CreateDbContext();
        var wh = new Warehouse { Code = "WH001", Name = "原料仓", SortOrder = 1, IsActive = true };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();

        var ib = new InventoryBatch
        {
            InventoryBatchNo = "CK001",
            WarehouseId = wh.Id,
            MaterialForm = MaterialForm.Finished,
            QualityStatus = QualityStatus.Qualified,
            PlantGrade = "304",
            Specification = "48*4",
            InboundSource = InboundSourceKeys.Purchase,
            SourceName = "供应商A",
            HeatNo = "HN-001",
            InboundDate = DateTime.Today,
            InitialQuantity = 30,
            InitialWeight = 300m,
            RemainingQuantity = 30,
            RemainingWeight = 300m
        };
        ctx.InventoryBatches.Add(ib);

        ProductionBatch SeedBatch(string batchNo) => new()
        {
            ProductionBatchNo = batchNo,
            WorkOrderNo = "WO-001",
            SalesOrderNo = "SO-001",
            ManufacturingItem = OrderMatch.Order,
            MaterialName = "不锈钢管",
            SettlementMethod = "Weighing",
            StandardCode = "GB/T 8163",
            DeliveryState = "SolutionAnnealedAndPickled",
            PlantGrade = "304",
            Specification = "48*4",
            LengthStatus = "Fixed",
            TechnicalRequirements = "标准",
            Status = BatchStatus.None,
            Salesman = "测试业务员",
            CreatedBy = "admin",
            SignDate = new DateTime(2025, 1, 1),
            DeliveryDate = new DateTime(2025, 6, 1),
            ProductionRatio = 1
        };
        var batch1 = SeedBatch("B001");
        var batch2 = SeedBatch("B002");
        ctx.ProductionBatches.AddRange(batch1, batch2);
        await ctx.SaveChangesAsync();

        // 两条出库记录四元组完全相同（入库号/日期/支数/重量一致）
        OutboundRecord SeedOutbound() => new()
        {
            InventoryBatchId = ib.Id,
            InventoryBatchNo = ib.InventoryBatchNo,
            OutboundType = OutboundType.ProductionPick,
            OutboundQuantity = 10,
            OutboundWeight = 100m,
            OutboundDate = new DateTime(2026, 12, 24)
        };
        var o1 = SeedOutbound();
        var o2 = SeedOutbound();
        ctx.OutboundRecords.AddRange(o1, o2);
        await ctx.SaveChangesAsync();

        var pbi1 = new ProductionBatchInventory
        {
            ProductionBatchId = batch1.Id, SourceType = BatchInputType.Warehouse,
            InventoryBatchId = ib.Id, OutboundRecordId = o1.Id, InputQuantity = 10, InputWeight = 100m
        };
        var pbi2 = new ProductionBatchInventory
        {
            ProductionBatchId = batch2.Id, SourceType = BatchInputType.Warehouse,
            InventoryBatchId = ib.Id, OutboundRecordId = o2.Id, InputQuantity = 10, InputWeight = 100m
        };
        ctx.ProductionBatchInventories.AddRange(pbi1, pbi2);
        await ctx.SaveChangesAsync();

        var svc = CreateTestableService(ctx);
        var headers = new List<string> { "ID", "生产批号", "投料类型", "入库号", "出库日期", "领料支数", "领料重量(kg)" };
        var warehouse = EnumHelper.GetDisplayName(typeof(BatchInputType), BatchInputType.Warehouse);
        var bytes = CreateTestExcel("生产执行-投料来源明细", headers, new()
        {
            new() { pbi1.Id.ToString(), "B001", warehouse, "CK001", "2026-12-24", "10", "100" },
            new() { pbi2.Id.ToString(), "B002", warehouse, "CK001", "2026-12-24", "10", "100" },
        });

        var preview = await svc.PreviewAsync("ProductionBatchInventory", bytes, "test");
        preview.ErrorCount.Should().Be(0, "带 ID 回导行应沿用库内原 OutboundRecordId，不因四元组重复判歧义");
        preview.ValidCount.Should().Be(2);

        var result = await svc.ImportAsync("ProductionBatchInventory", bytes, "test");
        result.SuccessCount.Should().Be(2);
        result.FailedCount.Should().Be(0);
        result.HasRolledBack.Should().BeFalse();

        var saved1 = await ctx.ProductionBatchInventories.FirstAsync(p => p.ProductionBatchId == batch1.Id);
        var saved2 = await ctx.ProductionBatchInventories.FirstAsync(p => p.ProductionBatchId == batch2.Id);
        saved1.OutboundRecordId.Should().Be(o1.Id, "回导后应保留原出库记录映射");
        saved2.OutboundRecordId.Should().Be(o2.Id, "回导后应保留原出库记录映射");
    }

    /// <summary>登录时用户名/邮箱未填的失败日志 UserName 为空串（库内合法），预览不应报必填错误。</summary>
    [Fact]
    public async Task PreviewAsync_登录日志_登录用户名为空_不报必填错误()
    {
        var ctx = CreateDbContext();
        var svc = CreateTestableService(ctx);

        var bytes = CreateTestExcel("用户管理-登录日志",
            new() { "时间", "登录用户名", "姓名", "是否成功", "失败原因", "客户端IP" },
            new() { new() { "2026-12-25 08:00:00", "", "", "否", "用户名/邮箱不能为空", "127.0.0.1" } });

        var preview = await svc.PreviewAsync("LoginLog", bytes, "test");

        preview.ErrorCount.Should().Be(0);
        preview.ValidCount.Should().Be(1);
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
