using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MES.Data;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;

namespace MES.Tests.Tests;

/// <summary>
/// 测试专用的 AppDbContext：移除 SQL Server 特有的 IsRowVersion 配置
/// </summary>
public class TestAppDbContext : AppDbContext
{
    private static readonly byte[] DefaultRowVersion = new byte[8];

    public TestAppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // InMemory 不支持 IsRowVersion()：
        // 1. 为新实体手动设置 RowVersion
        // 2. 修改实体时强制 OriginalValue 为 DefaultRowVersion 引用（InMemory 用引用相等比较 byte[]）
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is SalesOrder so)
            {
                if (entry.State == EntityState.Added)
                    so.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(SalesOrder.RowVersion)).OriginalValue = DefaultRowVersion;
            }
            if (entry.Entity is WorkOrder wo)
            {
                if (entry.State == EntityState.Added)
                    wo.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(WorkOrder.RowVersion)).OriginalValue = DefaultRowVersion;
            }
            if (entry.Entity is ProductionBatch pb)
            {
                if (entry.State == EntityState.Added)
                    pb.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(ProductionBatch.RowVersion)).OriginalValue = DefaultRowVersion;
            }
            if (entry.Entity is InventoryBatch ib)
            {
                if (entry.State == EntityState.Added)
                    ib.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(InventoryBatch.RowVersion)).OriginalValue = DefaultRowVersion;
            }
            if (entry.Entity is OrderListSummary ols)
            {
                if (entry.State == EntityState.Added)
                    ols.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(OrderListSummary.RowVersion)).OriginalValue = DefaultRowVersion;
            }
            if (entry.Entity is WorkOrderListSummary wols)
            {
                if (entry.State == EntityState.Added)
                    wols.RowVersion = DefaultRowVersion;
                else if (entry.State == EntityState.Modified)
                    entry.Property(nameof(WorkOrderListSummary.RowVersion)).OriginalValue = DefaultRowVersion;
            }

            // 工段委外（2026-11-20 多工段）：截止三列为必填，测试种子未指定时按「单工段」语义回填
            //（截止 = 起始，与生产侧迁移回填、服务层 CreateAsync、数据工具导入同一口径）
            if (entry.Entity is SectionOutsource sos && entry.State == EntityState.Added
                && string.IsNullOrEmpty(sos.EndSectionName))
            {
                sos.EndProcessGroupId = sos.ProcessGroupId;
                sos.EndProcessName = sos.ProcessName;
                sos.EndSectionName = sos.SectionName;
                sos.EndSequenceNumber = sos.SequenceNumber;
            }
        }
        return await base.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// 可模拟落库失败的测试上下文：<see cref="FailOnSave"/> 置 true 后 <c>SaveChangesAsync</c> 抛异常。
/// 用于验证「先写盘、后落库」链路的失败补偿（如附件孤儿文件回收）。
/// </summary>
public class FailingSaveDbContext : TestAppDbContext
{
    public FailingSaveDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    /// <summary>是否让后续 SaveChangesAsync 抛异常</summary>
    public bool FailOnSave { get; set; }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => FailOnSave
            ? throw new InvalidOperationException("模拟落库失败")
            : base.SaveChangesAsync(cancellationToken);
}

/// <summary>
/// 测试基类：提供 InMemory DbContext 工厂方法、种子数据初始化
/// </summary>
public abstract class TestBase
{
    /// <summary>创建「可模拟落库失败」的上下文（默认不失败，由用例置 <c>FailOnSave</c>）</summary>
    protected FailingSaveDbContext CreateFailingDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MES_Test_{Guid.NewGuid()}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new FailingSaveDbContext(options);
    }

    protected AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MES_Test_{Guid.NewGuid()}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TestAppDbContext(options);
    }

    /// <summary>
    /// 种子一个测试仓库（code 默认 WH001；需要「订单成品区」等特定仓库时显式传入 WarehouseCodes.*）
    /// </summary>
    protected async Task<Warehouse> SeedWarehouseAsync(AppDbContext ctx, string name = "测试仓库", string code = "WH001")
    {
        var wh = new Warehouse { Name = name, Code = code };
        ctx.Warehouses.Add(wh);
        await ctx.SaveChangesAsync();
        return wh;
    }

    /// <summary>
    /// 种子一个测试客户
    /// </summary>
    protected async Task<CustomerProfile> SeedCustomerAsync(AppDbContext ctx, string unit = "测试客户")
    {
        var c = new CustomerProfile
        {
            CustomerCode = $"C{DateTime.Now:yyyyMMddHHmmss}",
            CustomerUnit = unit,
            CustomerShortName = unit,
            Salesman = "测试业务员",
            Status = Core.Enums.CustomerStatus.Active
        };
        ctx.CustomerProfiles.Add(c);
        await ctx.SaveChangesAsync();
        return c;
    }

    /// <summary>
    /// 种子一个测试牌号映射
    /// </summary>
    protected async Task<StandardGradeMapping> SeedGradeMappingAsync(AppDbContext ctx,
        string standardGrade = "Q345B", string plantGrade = "Q345B", decimal density = 7.85m)
    {
        var gm = new StandardGradeMapping
        {
            StandardGrade = standardGrade,
            PlantGrade = plantGrade,
            Density = density
        };
        ctx.StandardGradeMappings.Add(gm);
        await ctx.SaveChangesAsync();
        return gm;
    }

    /// <summary>
    /// 种子一个测试标准号
    /// </summary>
    protected async Task<StandardRegister> SeedRegisterAsync(AppDbContext ctx,
        string standardNo = "GB/T 8163", string standardName = "流体管标准")
    {
        // 检查是否已存在相同标准号的记录，避免 ToDictionaryAsync 键冲突
        var existing = await ctx.StandardRegisters
            .FirstOrDefaultAsync(sr => sr.StandardNo == standardNo);
        if (existing != null)
            return existing;

        var sr = new StandardRegister
        {
            StandardNo = standardNo,
            StandardName = standardName
        };
        ctx.StandardRegisters.Add(sr);
        await ctx.SaveChangesAsync();
        return sr;
    }

    /// <summary>
    /// 创建 IProcessDefinitionService 统一 Mock：冷轧 Key 集合（预置 9 生产模式中 5 冷轧 + 冷拔）与 Key↔中文映射。
    /// </summary>
    protected static IProcessDefinitionService CreateProcessDefinitionServiceMock()
        => CreateProcessDefinitionServiceMock(Array.Empty<string>());

    /// <summary>
    /// 同上，附加额外冷轧/冷拔 Key（集成测试模拟配置表新增生产模式用，如 ColdRoll75/ColdRoll55）。
    /// </summary>
    protected static IProcessDefinitionService CreateProcessDefinitionServiceMock(params string[] extraKeys)
        => CreateProcessDefinitionServiceMock(extraKeys, Array.Empty<string>());

    /// <summary>
    /// 同上，可额外指定禁用生产模式 Key（disabledKeys 中的冷轧/冷拔生产模式 IsEnabled=false，
    /// 用于「禁用生产模式无法归组」场景；GetColdRollOrDrawOptionsAsync 仅返回启用生产模式）。
    /// </summary>
    protected static IProcessDefinitionService CreateProcessDefinitionServiceMock(string[] extraKeys, string[] disabledKeys)
    {
        var mock = new Mock<IProcessDefinitionService>();
        var coldRollKeys = new HashSet<string>(
            new[]
            {
                ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50, ProcessKeys.ColdRoll30,
                ProcessKeys.ColdRoll20, ProcessKeys.ThreeRollColdRoll
            },
            StringComparer.Ordinal);
        var coldRollOrDrawKeys = new HashSet<string>(coldRollKeys, StringComparer.Ordinal)
        {
            ProcessKeys.ColdDraw
        };
        foreach (var key in extraKeys)
            coldRollOrDrawKeys.Add(key);

        // 生产模式选项（仅启用的冷轧/冷拔生产模式）：禁用生产模式 IsEnabled=false 但保留在集合内，Options 过滤掉
        var disabled = new HashSet<string>(disabledKeys, StringComparer.OrdinalIgnoreCase);
        var options = coldRollOrDrawKeys
            .Select((key, i) => new ProcessInfoDto
            {
                ProcessKey = key,
                ProcessName = ProcessKeys.ToChinese(key) ?? key,
                DisplayOrder = i,
                IsEnabled = !disabled.Contains(key),
                IsColdRoll = coldRollKeys.Contains(key),
                IsColdDraw = key == ProcessKeys.ColdDraw,
                DefaultSections = null,
            })
            .Where(o => o.IsEnabled)
            .ToList();

        // 前置工段映射：冷轧类 →「冷轧」、冷拔类 →「冷拔」（与生产配置一致）
        var sectionPrereqMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in coldRollKeys)
            sectionPrereqMap[key] = SectionKeys.ColdRolling;
        foreach (var key in extraKeys)
            sectionPrereqMap[key] = SectionKeys.ColdRolling;
        sectionPrereqMap[ProcessKeys.ColdDraw] = SectionKeys.ColdDraw;

        // 主工段映射（与真库「生产模式定义」一致）：冷轧 → 冷轧 / 冷拔 → 冷拔；
        // 荒管处理 → 外抛、在制检 → 表检（真库 2026-12 已由「修磨」调整为此两项）
        var mainSectionMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in coldRollOrDrawKeys)
            mainSectionMap[key] = key == ProcessKeys.ColdDraw ? SectionKeys.ColdDraw : SectionKeys.ColdRolling;
        mainSectionMap[ProcessKeys.RoughTubeProcessing] = SectionKeys.OuterPolish;
        mainSectionMap[ProcessKeys.InProcessRepair] = SectionKeys.Inspection;
        mainSectionMap[ProcessKeys.AdditionalFinalInspection] = SectionKeys.Packing;
        foreach (var key in new[] { ProcessKeys.ColdRoll110, ProcessKeys.ColdRoll90, ProcessKeys.LD50, ProcessKeys.LD15 })
            mainSectionMap[key] = SectionKeys.ColdRolling;
        foreach (var key in new[] { ProcessKeys.PipeBending, ProcessKeys.PipeCorrugating, ProcessKeys.PipeFinning })
            mainSectionMap[key] = SectionKeys.OtherDeformation;

        // 别名 → 稳定 Key 归一映射（模拟配置表全量 ProcessKey + ProcessName 登记，外加 ProcessKeys 兜底）
        var aliasMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in coldRollOrDrawKeys)
        {
            aliasMap[key] = key;
            var name = ProcessKeys.ToChinese(key);
            if (!string.IsNullOrEmpty(name)) aliasMap.TryAdd(name, key);
        }
        foreach (var key in ProcessKeys.All)
        {
            aliasMap.TryAdd(key, key);
            var name = ProcessKeys.ToChinese(key);
            if (!string.IsNullOrEmpty(name)) aliasMap.TryAdd(name, key);
        }
        foreach (var key in new[]
        {
            ProcessKeys.ColdRoll110, ProcessKeys.ColdRoll90, ProcessKeys.LD50, ProcessKeys.LD15,
            ProcessKeys.PipeBending, ProcessKeys.PipeCorrugating, ProcessKeys.PipeFinning
        })
        {
            aliasMap.TryAdd(key, key);
        }
        foreach (var kvp in ProcessKeys.ChineseToKey)
            aliasMap.TryAdd(kvp.Key, kvp.Value);
        // 测试约定：options 中显示名统一为 `ProcessKeys.ToChinese(key) ?? key`，此处同样登记
        foreach (var option in options)
        {
            if (!string.IsNullOrEmpty(option.ProcessName))
                aliasMap[option.ProcessName] = option.ProcessKey;
        }

        mock.Setup(x => x.GetColdRollOrDrawKeysAsync()).ReturnsAsync(coldRollOrDrawKeys);
        mock.Setup(x => x.GetColdRollOrDrawOptionsAsync()).ReturnsAsync(options);
        mock.Setup(x => x.GetSectionPrerequisiteMapAsync()).ReturnsAsync(sectionPrereqMap);
        mock.Setup(x => x.GetMainSectionMapAsync()).ReturnsAsync(mainSectionMap);
        mock.Setup(x => x.GetProcessNameMapAsync()).ReturnsAsync(ProcessKeys.KeyToChinese);
        mock.Setup(x => x.GetProcessKeyAliasMapAsync()).ReturnsAsync(aliasMap);
        mock.Setup(x => x.ToDisplayAsync(It.IsAny<string?>()))
            .ReturnsAsync((string? v) => ProcessKeys.ToChinese(v));
        return mock.Object;
    }

    /// <summary>
    /// 创建 IStandardWorkDayService 统一 Mock：默认返回空启用工段列表（消费方回退 SectionDefs 规范中文）。
    /// 传入工段列表可模拟「工段工量天数」启用工段（普通工段 Tab/委外在产列配置驱动测试用）。
    /// </summary>
    protected static IStandardWorkDayService CreateStandardWorkDayServiceMock()
        => CreateStandardWorkDayServiceMock(Array.Empty<SectionInfoDto>());

    protected static IStandardWorkDayService CreateStandardWorkDayServiceMock(params SectionInfoDto[] sections)
    {
        var mock = new Mock<IStandardWorkDayService>();
        mock.Setup(x => x.GetEnabledSectionsAsync()).ReturnsAsync(sections.ToList());
        return mock.Object;
    }

    /// <summary>
    /// 「在产节点待量」配置驱动测试夹具：16 个启用生产模式（15 旧节点 + 成检）。
    /// 主工段按真库「生产模式定义」映射（2026-12-03 对齐）：荒管处理→外抛 / 在制检→表检 /
    /// 冷轧族→冷轧 / 冷拔→冷拔 / 变形三模式→其它变形 / 成检→包装。
    /// 供 WorkOrderExecutionService / OrderProgressQueryService 的 <c>GetEnabledProcessesAsync</c>
    /// Mock 使用（服务端据此 <c>BuildNodeDefs</c>）。
    /// </summary>
    protected static List<ProcessInfoDto> SampleProcessDefinitions()
    {
        static ProcessInfoDto Def(int order, string key, string name, string mainSection) => new()
        {
            ProcessKey = key,
            ProcessName = name,
            DisplayOrder = order,
            IsEnabled = true,
            MainSection = mainSection,
        };

        return new List<ProcessInfoDto>
        {
            Def(1, ProcessKeys.RoughTubeProcessing, "荒管处理", SectionKeys.OuterPolish),
            Def(2, ProcessKeys.InProcessRepair, "在制检", SectionKeys.Inspection),
            Def(3, ProcessKeys.ColdRoll110, "LG110", SectionKeys.ColdRolling),
            Def(4, ProcessKeys.ColdRoll90, "LG90", SectionKeys.ColdRolling),
            Def(5, ProcessKeys.ColdRoll60, "LG60", SectionKeys.ColdRolling),
            Def(6, ProcessKeys.ColdRoll50, "LG50", SectionKeys.ColdRolling),
            Def(7, ProcessKeys.ColdRoll30, "LG30", SectionKeys.ColdRolling),
            Def(8, ProcessKeys.ColdRoll20, "LG15", SectionKeys.ColdRolling),
            Def(9, ProcessKeys.LD50, "LD50", SectionKeys.ColdRolling),
            Def(10, ProcessKeys.ThreeRollColdRoll, "LD30", SectionKeys.ColdRolling),
            Def(11, ProcessKeys.LD15, "LD15", SectionKeys.ColdRolling),
            Def(12, ProcessKeys.ColdDraw, "冷拔", SectionKeys.ColdDraw),
            Def(13, ProcessKeys.PipeBending, "弯管", SectionKeys.OtherDeformation),
            Def(14, ProcessKeys.PipeCorrugating, "打波", SectionKeys.OtherDeformation),
            Def(15, ProcessKeys.PipeFinning, "打翅", SectionKeys.OtherDeformation),
            Def(16, ProcessKeys.AdditionalFinalInspection, "成检", SectionKeys.Packing),
        };
    }

}
