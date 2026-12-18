using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Order;
using MES.Data.Entities.Warehouse;
using MES.Shared.Constants;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Helpers;

namespace MES.Data.Seed;

public static class DbInitializer
{
    /// <summary>DictValueDefinition 种子字典：除专门配置表（工段/生产模式/区域车间）外的 11 个（与 DictValueDefaults.DictKeys 一致）</summary>
    private static readonly string[] DictValueSeedKeys =
    [
        DictValueDefaults.UrgencyLevelKey,
        DictValueDefaults.ProductStatus,
        DictValueDefaults.ProductionFlowKey,
        DictValueDefaults.FlowTargetKey,
        DictValueDefaults.ProductionOverviewRowKey,
        DictValueDefaults.NcrResponsibilityKey,
        DictValueDefaults.RawMaterialLockRemarkKey,
        DictValueDefaults.NcrDisposalKey,
        DictValueDefaults.DeliveryStateAppendixKey,
        DictValueDefaults.InboundSourceKey,
        DictValueDefaults.ReportDutyKey,
    ];

    public static async Task InitializeAsync(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        // 默认管理员密码：优先读配置 Seed:AdminPassword（部署时应通过环境变量/占位符注入），缺失回退内置默认并告警
        var adminPassword = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            adminPassword = "Admin@123";
            Console.WriteLine("[DbInitializer] 未配置 Seed:AdminPassword，使用默认管理员密码 Admin@123，生产环境请务必通过配置注入！");
        }

        // ========== 1. Initialize Roles ==========
        foreach (var role in Roles.GetAllRoles())
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        // ========== 2. Initialize Admin Account ==========
        // 用户名用 Roles.Admin（"Admin"），不与邮箱混淆；邮箱 admin@mes.com 仅作为登录兜底
        // 兼容存量库：旧种子曾用 UserName="admin@mes.com"，故按邮箱二次查找避免重复创建
        var adminUser = await userManager.FindByNameAsync(Roles.Admin)
            ?? await userManager.FindByEmailAsync("admin@mes.com");
        if (adminUser == null)
        {
            adminUser = new AppUser
            {
                UserName = Roles.Admin,
                Email = "admin@mes.com",
                FullName = "System Administrator",
                EmailConfirmed = true,
                IsActive = true
            };
            var result = await userManager.CreateAsync(adminUser, adminPassword);
            if (result.Succeeded)
            {
                await userManager.AddToRoleAsync(adminUser, Roles.Admin);
            }
        }

        // ========== 3. Grade Mappings ==========
        // 牌号对照表数据由用户通过数据工具导入，此处不生成种子数据

        // ========== 5. Initialize Test Customers（开发期演示数据，默认不种）==========
        // 演示客户会出现在客户管理列表/下拉/报表中，生产库与骨架库必须保持关闭；
        // 需要时在 appsettings.Development.json 设 "Seed:EnableTestData": "true"。
        _ = bool.TryParse(configuration["Seed:EnableTestData"], out var enableTestData);
        if (enableTestData && !context.CustomerProfiles.Any())
        {
            var customers = new List<CustomerProfile>
            {
                new CustomerProfile
                {
                    CustomerCode = "C001",
                    Salesman = "Zhang San",
                    CustomerUnit = "XX Petrochemical Engineering Co., Ltd.",
                    EndCustomer = "XX Refinery",
                    ContactPerson = "Manager Li",
                    ContactPhone = "13800000001",
                    Address = "No. 88, Petrochemical Avenue, Ningbo, Zhejiang",
                    Status = CustomerStatus.Active,
                    Remark = "Long-term cooperation customer, mainly purchasing 316L/304 seamless pipes"
                },
                new CustomerProfile
                {
                    CustomerCode = "C002",
                    Salesman = "Li Si",
                    CustomerUnit = "XX Boiler Manufacturing Co., Ltd.",
                    EndCustomer = "XX Boiler Manufacturing Co., Ltd.",
                    ContactPerson = "Engineer Wang",
                    ContactPhone = "13800000002",
                    Address = "No. 18, Industrial Park, Wuxi, Jiangsu",
                    Status = CustomerStatus.Active,
                    Remark = "Boiler tube customer, need to provide quality certificate"
                },
                new CustomerProfile
                {
                    CustomerCode = "C003",
                    Salesman = "Wang Wu",
                    CustomerUnit = "XX Ocean Engineering Co., Ltd.",
                    EndCustomer = "XX Offshore Platform Project",
                    ContactPerson = "Manager Zhao",
                    ContactPhone = "13800000003",
                    Address = "No. 1, Marine Industry Road, Qingdao, Shandong",
                    Status = CustomerStatus.Active,
                    Remark = "Marine engineering tubes, requires duplex stainless steel"
                },
                new CustomerProfile
                {
                    CustomerCode = "C004",
                    Salesman = "Zhao Liu",
                    CustomerUnit = "XX Heat Exchanger Co., Ltd.",
                    EndCustomer = "XX Heat Exchanger Co., Ltd.",
                    ContactPerson = "Manager Sun",
                    ContactPhone = "13800000004",
                    Address = "No. 66, Industrial Avenue, Foshan, Guangdong",
                    Status = CustomerStatus.Active,
                    Remark = "Heat exchanger tubes, requires high precision"
                },
                new CustomerProfile
                {
                    CustomerCode = "C005",
                    Salesman = "Qian Qi",
                    CustomerUnit = "XX Food Machinery Co., Ltd.",
                    EndCustomer = "XX Food Machinery Co., Ltd.",
                    ContactPerson = "Engineer Zhou",
                    ContactPhone = "13800000005",
                    Address = "No. 2, Food Industrial Park, Shanghai",
                    Status = CustomerStatus.Active,
                    Remark = "Food grade stainless steel tubes, requires internal polishing"
                },
                new CustomerProfile
                {
                    CustomerCode = "C006",
                    Salesman = "Zhang San",
                    CustomerUnit = "XX Chemical Equipment Co., Ltd.",
                    EndCustomer = "XX Chemical Plant",
                    ContactPerson = "Engineer Chen",
                    ContactPhone = "13800000006",
                    Address = "No. 5, Chemical Park, Nanjing, Jiangsu",
                    Status = CustomerStatus.Active,
                    Remark = "Chemical equipment tubes"
                },
                new CustomerProfile
                {
                    CustomerCode = "C007",
                    Salesman = "Li Si",
                    CustomerUnit = "XX Pharmaceutical Machinery Co., Ltd.",
                    EndCustomer = "XX Pharmaceutical Machinery Co., Ltd.",
                    ContactPerson = "Manager Liu",
                    ContactPhone = "13800000007",
                    Address = "No. 10, Biomedical Park, Shanghai",
                    Status = CustomerStatus.Active,
                    Remark = "Pharmaceutical machinery tubes"
                },
                new CustomerProfile
                {
                    CustomerCode = "C008",
                    Salesman = "Wang Wu",
                    CustomerUnit = "XX Shipyard",
                    EndCustomer = "XX Vessel Project",
                    ContactPerson = "Manager Xu",
                    ContactPhone = "13800000008",
                    Address = "No. 1, Shipbuilding Road, Dalian, Liaoning",
                    Status = CustomerStatus.Active,
                    Remark = "Shipbuilding tubes"
                },
                new CustomerProfile
                {
                    CustomerCode = "C009",
                    Salesman = "Zhao Liu",
                    CustomerUnit = "XX Nuclear Equipment Co., Ltd.",
                    EndCustomer = "XX Nuclear Power Plant",
                    ContactPerson = "Engineer Huang",
                    ContactPhone = "13800000009",
                    Address = "No. 88, Nuclear Power Avenue, Shenzhen, Guangdong",
                    Status = CustomerStatus.Active,
                    Remark = "Nuclear power tubes, requires strict standards"
                },
                new CustomerProfile
                {
                    CustomerCode = "C010",
                    Salesman = "Qian Qi",
                    CustomerUnit = "XX Medical Device Co., Ltd.",
                    EndCustomer = "XX Medical Device Co., Ltd.",
                    ContactPerson = "Manager Zhu",
                    ContactPhone = "13800000010",
                    Address = "No. 20, Medical Device Park, Suzhou, Jiangsu",
                    Status = CustomerStatus.Active,
                    Remark = "Medical device tubes"
                }
            };

            await context.CustomerProfiles.AddRangeAsync(customers);
            await context.SaveChangesAsync();
        }

        // ========== 6. Initialize Warehouses ==========
        if (!context.Warehouses.Any())
        {
            var warehouses = new List<Warehouse>
            {
                new Warehouse
                {
                    Code = WarehouseCodes.RoundBar,
                    Name = "圆棒库",
                    SortOrder = 1,
                    IsActive = true,
                    Remark = "来料圆棒 + 生产发现的次品圆棒"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.Raw,
                    Name = "荒管库",
                    SortOrder = 2,
                    IsActive = true,
                    Remark = "来料荒管（含次品与中途入库的荒管）"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.SemiFinished,
                    Name = "半成品库",
                    SortOrder = 3,
                    IsActive = true,
                    Remark = "半成品（含次品与报废；2026-11-23 由荒管库按物料层拆出）"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.WorkInProgress,
                    Name = "余料库",
                    SortOrder = 4,
                    IsActive = true,
                    Remark = "切割余料 + 中途矫直入库待重新开卡继续加工的料"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.ExternalFinished,
                    Name = "外来成品待检区",
                    SortOrder = 5,
                    IsActive = true,
                    Remark = "外购 / 委外成品（性质类似原料库，经检验合格后再转入成品库）"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.FinishedGoods,
                    Name = "订单成品区",
                    SortOrder = 6,
                    IsActive = true,
                    Remark = "内部周转的订单成品（已绑定工单，合格）"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.FinishedStock,
                    Name = "备料成品区",
                    SortOrder = 7,
                    IsActive = true,
                    Remark = "经检验合格、未绑定工单的备料成品"
                },
                new Warehouse
                {
                    Code = WarehouseCodes.Defect,
                    Name = "成品不合格区",
                    SortOrder = 8,
                    IsActive = true,
                    Remark = "成品次品/报废（荒管、半成品、圆棒的次品留在原形态库）"
                }
            };

            await context.Warehouses.AddRangeAsync(warehouses);
            await context.SaveChangesAsync();
        }

        // ========== 8. Initialize Standard Work Days（工段定义 / 工段标准天数） ==========
        // 2026-11-04 拆表：「结构-工段」= StandardWorkDays（名称/顺序/启用），
        //                「周期-工段天数」= SectionStandardDays（SectionKey 一对一，现场可配）
        // 单一数据源（Tuple）同时生成两表，避免新库两处初值漂移。
        var sectionSeeds = new (string Name, string Key, int Order, bool Enabled, double Days, string? Remark)[]
        {
            // 工段定义（1 工段 1 行，UNIQUE(SectionKey)；2026-10-14 删除牌号前缀维度）
            (SectionDefs.ColdRolling,        nameof(SectionDefs.ColdRolling),        1,  true,  2,    "冷轧/冷拔"),
            (SectionDefs.OilPipeCut,         nameof(SectionDefs.OilPipeCut),         2,  true,  1,    null),
            (SectionDefs.Degrease,           nameof(SectionDefs.Degrease),           3,  true,  1,    null),
            (SectionDefs.EmulsionWash,       nameof(SectionDefs.EmulsionWash),       4,  true,  0.5,  null),
            (SectionDefs.UltrasonicWash,     nameof(SectionDefs.UltrasonicWash),     5,  true,  0.5,  null),
            (SectionDefs.ClothPolish,        nameof(SectionDefs.ClothPolish),        6,  true,  1,    null),
            // 2026-12-11：原「备用2」槽位转用为「烘烤」，顺序紧随「清洁」、默认隐藏
            (SectionDefs.Extra2,             nameof(SectionDefs.Extra2),             7,  false, 0.5,  "1生产"),
            (SectionDefs.BrightAnnealing,    nameof(SectionDefs.BrightAnnealing),    8,  true,  0.5,  null),
            (SectionDefs.Solution,           nameof(SectionDefs.Solution),           9,  true,  1,    null),
            (SectionDefs.Straighten,         nameof(SectionDefs.Straighten),         10, true,  0.5,  null),
            (SectionDefs.CutToLength,        nameof(SectionDefs.CutToLength),        11, true,  0.5,  null),
            (SectionDefs.ThicknessMeasure,   nameof(SectionDefs.ThicknessMeasure),   12, true,  1,    null),
            (SectionDefs.Pickle,             nameof(SectionDefs.Pickle),             13, true,  1,    null),
            (SectionDefs.OuterPolish,        nameof(SectionDefs.OuterPolish),        14, true,  0.5,  null),
            (SectionDefs.InnerPolish,        nameof(SectionDefs.InnerPolish),        15, true,  1,    null),
            (SectionDefs.InnerGrinding,      nameof(SectionDefs.InnerGrinding),      16, true,  0.5,  null),
            (SectionDefs.OuterSpotGrinding,  nameof(SectionDefs.OuterSpotGrinding),  17, true,  0.5,  null),
            (SectionDefs.SandBlasting,       nameof(SectionDefs.SandBlasting),       18, true,  1,    null),
            (SectionDefs.ShotBlasting,       nameof(SectionDefs.ShotBlasting),       19, true,  0.5,  null),
            (SectionDefs.Inspection,         nameof(SectionDefs.Inspection),         20, true,  0.5,  "表检"),
            (SectionDefs.WeldingHead,        nameof(SectionDefs.WeldingHead),        21, true,  0.5,  null),
            (SectionDefs.Welding,            nameof(SectionDefs.Welding),            22, true,  0.5,  null),
            (SectionDefs.Lubrication,        nameof(SectionDefs.Lubrication),        23, true,  1,    null),
            (SectionDefs.Packing,            nameof(SectionDefs.Packing),            24, true,  0.5,  null),
            (SectionDefs.Warehouse,          nameof(SectionDefs.Warehouse),          25, true,  2,    null),
            (SectionDefs.Extra1,             nameof(SectionDefs.Extra1),             26, false, 0.5,  null),
            // 6 个库内自定义工段（2026-09-27 提升为一等工段；天数/备注取自真库现存行）
            // ⚠️ 2026-10-14：原「弯管/打波/打翅」三工段已转为生产模式，此处由「其它变形」占位
            (SectionDefs.ColdDraw,           nameof(SectionDefs.ColdDraw),            27, true,  1,    "1生产常规"),
            (SectionDefs.EndCutting,         nameof(SectionDefs.EndCutting),          28, true,  0.5,  "1生产常规"),
            (SectionDefs.InspectionSpare1,   nameof(SectionDefs.InspectionSpare1),    29, true,  0.25, "4检验项"),
            (SectionDefs.InspectionSpare2,   nameof(SectionDefs.InspectionSpare2),    30, true,  0.5,  "4检验项"),
            (SectionDefs.Chamfering,         nameof(SectionDefs.Chamfering),          31, true,  0.5,  "3附加工段"),
            (SectionDefs.OtherDeformation,   nameof(SectionDefs.OtherDeformation),    32, true,  1,    "3附加工段"),
            // 检验项（与生产工段共用同一键空间；「表检」即上方 Order=19 行）
            (SectionDefs.PMIInspection,      nameof(SectionDefs.PMIInspection),       35, true,  0.5,  "检验项"),
            (SectionDefs.Endoscopy,          nameof(SectionDefs.Endoscopy),           37, true,  0.5,  "检验项"),
            (SectionDefs.HydrostaticPressure, nameof(SectionDefs.HydrostaticPressure), 38, true,  0.5,  "检验项"),
            (SectionDefs.UnderwaterPneumatic, nameof(SectionDefs.UnderwaterPneumatic), 39, true,  0.5,  "检验项"),
            (SectionDefs.EddyCurrent,        nameof(SectionDefs.EddyCurrent),         40, true,  0.5,  "检验项"),
            (SectionDefs.Ultrasonic,         nameof(SectionDefs.Ultrasonic),          41, true,  0.5,  "检验项"),
            (SectionDefs.PortColoring,       nameof(SectionDefs.PortColoring),        42, true,  0.5,  "检验项"),
        };

        if (!context.StandardWorkDays.Any())
        {
            var workDays = sectionSeeds
                .Select(s => new StandardWorkDay
                {
                    SectionName = s.Name,
                    SectionKey = s.Key,
                    DisplayOrder = s.Order,
                    IsEnabled = s.Enabled,
                    Remark = s.Remark,
                })
                .ToList();

            await context.StandardWorkDays.AddRangeAsync(workDays);
            await context.SaveChangesAsync();
        }

        if (!context.SectionStandardDays.Any())
        {
            var sectionDays = sectionSeeds
                .Select(s => new SectionStandardDay
                {
                    SectionKey = s.Key,
                    StandardDays = s.Days,
                })
                .ToList();

            await context.SectionStandardDays.AddRangeAsync(sectionDays);
            await context.SaveChangesAsync();
        }

        // ========== 8b. 回填工段字典字段（SectionKey/DisplayOrder/IsEnabled）——幂等 ==========
        // 存量数据迁移加列后 SectionKey 为 null，此处按 SectionName 反查补全；仅执行一次
        var swdMissingKey = await context.StandardWorkDays
            .Where(w => w.SectionKey == null)
            .ToListAsync();
        if (swdMissingKey.Count > 0)
        {
            foreach (var w in swdMissingKey)
            {
                // 走统一归一出口：兼容英文 Key / 规范中文 / 别名（含「检验」→「表检」旧名）
                var key = SectionKeys.ToKey(w.SectionName);
                if (string.IsNullOrEmpty(key)) continue;

                w.SectionKey = key;
                w.SectionName = SectionDefs.PropertyToName.TryGetValue(key, out var canonical) ? canonical : w.SectionName;
                var idx = Array.IndexOf(SectionDefs.All, w.SectionName);
                w.DisplayOrder = idx >= 0 ? idx + 1 : 999;
                w.IsEnabled = !string.Equals(w.SectionName, SectionDefs.Extra1, StringComparison.OrdinalIgnoreCase)
                           && !string.Equals(w.SectionName, SectionDefs.Extra2, StringComparison.OrdinalIgnoreCase);
            }
            await context.SaveChangesAsync();
        }

        // ========== 8c. Initialize Process Definitions（生产模式配置表）——幂等 ==========
        // 预置生产模式默认工段（SectionKey 列表，JSON 数组字符串），计划页新增该生产模式行自动填充；
        // AdditionalFinalInspection（成检）无静态默认，工段由批次长度状态动态决定（定尺含水压，非定尺不含）
        var defaultSectionsByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [ProcessKeys.RoughTubeProcessing] = "[\"Straighten\",\"CutToLength\",\"Pickle\",\"OuterPolish\",\"OuterSpotGrinding\",\"Inspection\"]",
            [ProcessKeys.InProcessRepair] = "[\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            [ProcessKeys.ColdRoll60] = "[\"ColdRolling\",\"OilPipeCut\",\"Degrease\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            [ProcessKeys.ColdRoll50] = "[\"ColdRolling\",\"OilPipeCut\",\"Degrease\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            [ProcessKeys.ColdRoll30] = "[\"ColdRolling\",\"OilPipeCut\",\"Degrease\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            [ProcessKeys.ColdRoll20] = "[\"ColdRolling\",\"OilPipeCut\",\"Degrease\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            [ProcessKeys.ThreeRollColdRoll] = "[\"ColdRolling\",\"OilPipeCut\",\"Degrease\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\",\"Inspection\"]",
            // 拉机（IsColdDraw=1）首工段是「冷拔」不是「冷轧」
            [ProcessKeys.ColdDraw] = "[\"ColdDraw\",\"Solution\",\"Straighten\",\"CutToLength\",\"Pickle\"]",
        };
        string? GetDefaultSections(string key)
            => defaultSectionsByKey.TryGetValue(key, out var ds) ? ds : null;

        if (!context.ProcessDefinitions.Any())
        {
            var processDefs = new List<ProcessDefinition>
            {
                new() { ProcessKey = ProcessKeys.RoughTubeProcessing,           ProcessName = ProcessNames.RoughTubeProcessing,           DisplayOrder = 1, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.OuterPolish,        DefaultSections = GetDefaultSections(ProcessKeys.RoughTubeProcessing),           Remark = null },
                new() { ProcessKey = ProcessKeys.InProcessRepair,               ProcessName = ProcessNames.InProcessRepair,               DisplayOrder = 2, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.Inspection,         DefaultSections = GetDefaultSections(ProcessKeys.InProcessRepair),               Remark = null },
                new() { ProcessKey = ProcessKeys.ColdRoll60,                    ProcessName = ProcessNames.ColdRoll60,                    DisplayOrder = 3, IsEnabled = true, IsColdRoll = true,  IsColdDraw = false, MainSection = SectionKeys.ColdRolling,      DefaultSections = GetDefaultSections(ProcessKeys.ColdRoll60),                    Remark = null },
                new() { ProcessKey = ProcessKeys.ColdRoll50,                    ProcessName = ProcessNames.ColdRoll50,                    DisplayOrder = 4, IsEnabled = true, IsColdRoll = true,  IsColdDraw = false, MainSection = SectionKeys.ColdRolling,      DefaultSections = GetDefaultSections(ProcessKeys.ColdRoll50),                    Remark = null },
                new() { ProcessKey = ProcessKeys.ColdRoll30,                    ProcessName = ProcessNames.ColdRoll30,                    DisplayOrder = 5, IsEnabled = true, IsColdRoll = true,  IsColdDraw = false, MainSection = SectionKeys.ColdRolling,      DefaultSections = GetDefaultSections(ProcessKeys.ColdRoll30),                    Remark = null },
                new() { ProcessKey = ProcessKeys.ColdRoll20,                    ProcessName = ProcessNames.ColdRoll20,                    DisplayOrder = 6, IsEnabled = true, IsColdRoll = true,  IsColdDraw = false, MainSection = SectionKeys.ColdRolling,      DefaultSections = GetDefaultSections(ProcessKeys.ColdRoll20),                    Remark = null },
                new() { ProcessKey = ProcessKeys.ThreeRollColdRoll,             ProcessName = ProcessNames.ThreeRollColdRoll,             DisplayOrder = 7, IsEnabled = true, IsColdRoll = true,  IsColdDraw = false, MainSection = SectionKeys.ColdRolling,      DefaultSections = GetDefaultSections(ProcessKeys.ThreeRollColdRoll),             Remark = null },
                new() { ProcessKey = ProcessKeys.ColdDraw,                      ProcessName = ProcessNames.ColdDraw,                      DisplayOrder = 8, IsEnabled = true, IsColdRoll = false, IsColdDraw = true,  MainSection = SectionKeys.ColdDraw,         DefaultSections = GetDefaultSections(ProcessKeys.ColdDraw),                      Remark = null },
                new() { ProcessKey = ProcessKeys.AdditionalFinalInspection,     ProcessName = ProcessNames.AdditionalFinalInspection,     DisplayOrder = 9, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.Packing,           DefaultSections = GetDefaultSections(ProcessKeys.AdditionalFinalInspection),     Remark = "成品检验生产模式（工段按批次长度状态自动填充）" },
                // 2026-10-14：原「弯管/打波/打翅」三个工段转为生产模式（配置驱动，无对应 ProcessKeys 常量，同 LG110/LG90/LD50/LD15）
                new() { ProcessKey = "PipeBending",                             ProcessName = "弯管",                                     DisplayOrder = 10, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.OtherDeformation, DefaultSections = null, Remark = "原工段转生产模式" },
                new() { ProcessKey = "PipeCorrugating",                         ProcessName = "打波",                                     DisplayOrder = 11, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.OtherDeformation, DefaultSections = null, Remark = "原工段转生产模式" },
                new() { ProcessKey = "PipeFinning",                             ProcessName = "打翅",                                     DisplayOrder = 12, IsEnabled = true, IsColdRoll = false, IsColdDraw = false, MainSection = SectionKeys.OtherDeformation, DefaultSections = null, Remark = "原工段转生产模式" },
            };

            await context.ProcessDefinitions.AddRangeAsync(processDefs);
            await context.SaveChangesAsync();
        }
        else
        {
            // 存量库回填：仅补 DefaultSections 为空的预置生产模式（幂等，不动已配置值）
            var defsPending = await context.ProcessDefinitions
                .Where(w => w.DefaultSections == null)
                .ToListAsync();
            if (defsPending.Count > 0)
            {
                var changed = false;
                foreach (var def in defsPending)
                {
                    var ds = GetDefaultSections(def.ProcessKey);
                    if (ds != null)
                    {
                        def.DefaultSections = ds;
                        changed = true;
                    }
                }
                if (changed)
                    await context.SaveChangesAsync();
            }
        }

        // ========== 8e. Initialize Enum Display Definitions（枚举显示配置，52 枚举）——幂等 ==========
        if (!context.EnumDisplayDefinitions.Any())
        {
            var enumRows = new List<EnumDisplayDefinition>();
            foreach (var kvp in EnumHelper.GetAllMappings())
            {
                var order = 0;
                foreach (var v in kvp.Value)
                {
                    enumRows.Add(new EnumDisplayDefinition
                    {
                        EnumKey = kvp.Key,
                        Value = v.Key,
                        DisplayName = v.Value,
                        DisplayOrder = ++order,
                        Remark = EnumDictRemarkSeed.GetEnumRemark(kvp.Key, v.Key)
                    });
                }
            }

            await context.EnumDisplayDefinitions.AddRangeAsync(enumRows);
            await context.SaveChangesAsync();
        }

        // ========== 8f. Initialize Dict Value Definitions（字典显示配置）——幂等 ==========
        // 仅含无专门配置表的 11 个字典（紧急度/产类/流转/关注目标/汇总行/NCR责任类别/原锁类型/NCR处置方式/交态附录/入库来源/报工职责）；
        // 工段/生产模式/区域车间由各自专门配置表管理（StandardWorkDays/ProcessDefinitions/字典专用页+迁移），不在此重复 seed，避免双入口。
        if (!context.DictValueDefinitions.Any())
        {
            var dictRows = new List<DictValueDefinition>();
            foreach (var dictKey in DictValueSeedKeys)
            {
                if (!DictValueDefaults.All.TryGetValue(dictKey, out var map)) continue;
                var order = 0;
                foreach (var v in map)
                {
                    dictRows.Add(new DictValueDefinition
                    {
                        DictKey = dictKey,
                        Value = v.Key,
                        DisplayName = v.Value,
                        DisplayOrder = ++order,
                        IsEnabled = true,
                        Remark = EnumDictRemarkSeed.GetDictRemark(dictKey, v.Key)
                    });
                }
            }

            await context.DictValueDefinitions.AddRangeAsync(dictRows);
            await context.SaveChangesAsync();
        }

        // ========== 10. Initialize Config Parameters ==========
        if (!context.ConfigParameters.Any())
        {
            var configParams = new List<ConfigParameter>
            {
                // ===== 阈值类目（2026-11-04 由 WarehouseThreshold 一揽子拆为三类，按消费域归属）=====
                // 工单侧：工单执行读模型的入库完结判定
                new() { Category = "WorkOrderWarehouseThreshold", CategoryDisplay = "工单-入库完结阈值", Context = "工单", ParamKey = "CompleteRatio", ParamValue = 0.95m, Remark = "非定尺工单入库完工比率阈值：入库重量≥需求重量×此比率且≥需求重量-绝对偏差判完工" },
                new() { Category = "WorkOrderWarehouseThreshold", CategoryDisplay = "工单-入库完结阈值", Context = "工单", ParamKey = "CompleteDeviation", ParamValue = 100m, Remark = "非定尺工单入库完工绝对偏差(kg)：入库重量≥需求重量×CompleteRatio 且≥需求重量-此偏差判完工" },
                new() { Category = "WorkOrderWarehouseThreshold", CategoryDisplay = "工单-入库完结阈值", Context = "工单", ParamKey = "CompleteOverRatio", ParamValue = 1.05m, Remark = "入库超额比率阈值(重量口径入库重>需求重×此比率判定入库超额)" },
                // 采购侧（含委外穿孔场景复用采购键）
                new() { Category = "PurchaseThreshold", CategoryDisplay = "物料-采购阈值", Context = "物料", ParamKey = "PurchaseCompleteRatio", ParamValue = 0.97m, Remark = "采购完工比率阈值：净到货重量(已到货-退货)≥计划重量×此比率且≥计划重量-绝对偏差判完工" },
                new() { Category = "PurchaseThreshold", CategoryDisplay = "物料-采购阈值", Context = "物料", ParamKey = "PurchaseCompleteDeviation", ParamValue = 200m, Remark = "采购完工绝对偏差(kg)：净到货重量≥计划重量-此偏差且达到完成比率判完工" },
                new() { Category = "PurchaseThreshold", CategoryDisplay = "物料-采购阈值", Context = "物料", ParamKey = "PurchaseOverRatio", ParamValue = 1.05m, Remark = "采购超额比率阈值(实际采购/委外量>计划量×此比率判定超额采购/超额穿孔)" },
                new() { Category = "PurchaseThreshold", CategoryDisplay = "物料-采购阈值", Context = "物料", ParamKey = "PurchaseOverDeviation", ParamValue = 100m, Remark = "采购超额绝对偏差(kg)：到料重量>计划×超额比率且超出量>此阈值判定超量到货" },
                new() { Category = "PurchaseThreshold", CategoryDisplay = "物料-采购阈值", Context = "物料", ParamKey = "PurchaseDefaultLeadDays", ParamValue = 30m, Remark = "采购订单默认交货日期(今天+N 天)" },
                // 委外侧（含委外回收比率；所属上下文由「批次」更正为「物料」，与实际消费点一致）
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "SubcontractOverRatio", ParamValue = 1.05m, Remark = "工段委外超额回收比率阈值(工段委外回收重量>需求重量×此比率判定超量回收；穿孔子表见 SubcontractPiercingOverRatio)" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "OutsourceRecoveryRatio", ParamValue = 0.97m, Remark = "单工段委外回收完成阈值：回收重量≥发出重量×此比率判回收完成（多工段见 MultiSectionRecoveryRatio）" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "MultiSectionRecoveryRatio", ParamValue = 0.90m, Remark = "多工段委外回收比率阈值（起止工段不同时按此比率判定完成）" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "SubcontractPiercingOverRatio", ParamValue = 1.05m, Remark = "穿孔委外超额回收比率阈值(子表净回收重量>需求重量×此比率，与工段委外分开配置)" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "SubcontractPiercingOverDeviation", ParamValue = 100m, Remark = "穿孔委外超额回收绝对偏差(kg)：子表净回收>需求×比率且超出量>此阈值才判超量到货" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "PiercingMissingMinDisplayKg", ParamValue = 0.5m, Remark = "圆钢待穿孔缺少量进表下限(kg)：缺少量小于此值不列入待穿孔表并显示" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "DefaultRecoveryRate", ParamValue = 96.5m, Remark = "工段委外新建/编辑默认要求回收率(%)" },
                new() { Category = "SubcontractThreshold", CategoryDisplay = "物料-委外阈值", Context = "物料", ParamKey = "RecoveryProgressCompleteThreshold", ParamValue = 95m, Remark = "工段委外收回进度条完成阈值(%)：已收回重量÷发出重量×100 ≥ 此值进度条显示完成" },

                // ===== 受托加工阈值（完成存疑判定）=====
                new() { Category = "EntrustedProcessingThreshold", CategoryDisplay = "订单-受托加工阈值", Context = "订单", ParamKey = "InboundOverRatePercent", ParamValue = 105m, Remark = "受托加工完成存疑阈值(%)：实时入库率(成品入库重量÷实收来料重量×100)超过此百分比判「完成存疑」" },

                // ===== ProductionThreshold 生产阈值（2026-11-04 补 3 个原仅写在代码默认值里的键，改为可配置） =====
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "ColdRollCompleteRatio", ParamValue = 0.95m, Remark = "变形工段(冷轧/冷拔/其它变形)完工判定比率：生产重量+委外合格回收重量 ≥ 支数锚点基准重量×此比率(0.95=95%)判完工" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "CutDoubtRatio", ParamValue = 0.06m, Remark = "定尺切割疑问判定偏差比率：|实切支数-投料理论成品支|/投料理论成品支 > 此比率判「疑问-支数」" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "DefectRateAlarmRatio", ParamValue = 0.03m, Remark = "次品率告警比率：次品率超过此比率(0.03=3%)触发告警" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "QuantityBalanceMinRatio", ParamValue = 0.94m, Remark = "支数均衡下限比率：比例(实时理论次成支+实时理论成品支)/投料理论成品支 低于此值判存疑" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "QuantityBalanceMaxRatio", ParamValue = 1.06m, Remark = "支数均衡上限比率：比例(实时理论次成支+实时理论成品支)/投料理论成品支 高于此值判存疑" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "InputWeightMaxRatio", ParamValue = 1.05m, Remark = "领料重量上限比率：委外发出重量与轧拉坯称重重量均不得超过批次领料重量×此比率（留磅差余量）" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "DeformationWeightMaxRatio", ParamValue = 1.1m, Remark = "变形三工段合计生产重量上限倍率（相对批次有效投料重量）" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "UnitWeightToleranceRatio", ParamValue = 0.10m, Remark = "投料单重存疑容差比率：投料推算成品单支重与工单平均单支重偏差超过此比率时弹出确认提示" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "SplitWeightMaxRatio", ParamValue = 1.1m, Remark = "批次拆分重量可疑判定上限倍率：子批次投料重量合计>源批次投料重量×此比率判可疑" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "SplitWeightMinRatio", ParamValue = 0.8m, Remark = "批次拆分重量可疑判定下限倍率：子批次投料重量合计<源批次投料重量×此比率判可疑" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "RawMaterialLockInputRatio", ParamValue = 100m, Remark = "原料锁定档门槛：有效投料比率(%)低于此值且流转状态为未投产/在产时归入原料锁定档" },
                new() { Category = "ProductionThreshold", CategoryDisplay = "批次-生产阈值", Context = "批次", ParamKey = "PhotoMaxPerRecord", ParamValue = 4m, Remark = "生产记录/轧拉坯称重记录照片张数上限（按记录计数，默认 4）" },

                // ===== BatchPreLossRatio 投料预损系数（2026-11-13；仅定尺族批次，按生产模式逐个累加） =====
                new() { Category = "BatchPreLossRatio", CategoryDisplay = "批次-投料预损系数", Context = "批次", ParamKey = "ColdRollRatio", ParamValue = 0.005m, Remark = "冷轧类生产模式投料预损系数（拉断定尺管不可交付的损耗比例，0.005=0.5%）" },
                new() { Category = "BatchPreLossRatio", CategoryDisplay = "批次-投料预损系数", Context = "批次", ParamKey = "ColdDrawRatio", ParamValue = 0.005m, Remark = "冷拔类生产模式投料预损系数（拉断定尺管不可交付的损耗比例，0.005=0.5%）" },
                new() { Category = "BatchPreLossRatio", CategoryDisplay = "批次-投料预损系数", Context = "批次", ParamKey = "FinalInspectionRatio", ParamValue = 0.005m, Remark = "成检生产模式投料预损系数（非外购批次，0.005=0.5%）" },
                new() { Category = "BatchPreLossRatio", CategoryDisplay = "批次-投料预损系数", Context = "批次", ParamKey = "FinalInspectionPurchaseRatio", ParamValue = 0m, Remark = "成检生产模式投料预损系数（外购批次，通常已检验过，0=不扣预损）" },

                // 2026-11-13：MaterialPlanRatio「物料计划系数」类目整体删除（4 键全仓零消费，属误导性死配置）

                // ===== DimensionTolerance 尺寸公差系数 =====
                new() { Category = "DimensionTolerance", CategoryDisplay = "工单-用料测算·尺寸公差", Context = "工单", ParamKey = "OdLower", ParamValue = 1.002m, Remark = "工单用料测算外径下限系数：最小外径=(订单外径-下偏差)×此系数" },
                new() { Category = "DimensionTolerance", CategoryDisplay = "工单-用料测算·尺寸公差", Context = "工单", ParamKey = "OdUpper", ParamValue = 0.998m, Remark = "工单用料测算外径上限系数：最大外径=(订单外径+上偏差)×此系数" },
                new() { Category = "DimensionTolerance", CategoryDisplay = "工单-用料测算·尺寸公差", Context = "工单", ParamKey = "WtLower", ParamValue = 1.02m, Remark = "工单用料测算壁厚下限系数：最小壁厚=(订单壁厚-下偏差)×此系数" },
                new() { Category = "DimensionTolerance", CategoryDisplay = "工单-用料测算·尺寸公差", Context = "工单", ParamKey = "WtUpper", ParamValue = 0.98m, Remark = "工单用料测算壁厚上限系数：最大壁厚=(订单壁厚+上偏差)×此系数" },

                // ===== ReworkRatio 改制系数 =====
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "EmptyDrawingOdLower", ParamValue = 1.05m, Remark = "库料改制-空拉改制外径下限系数：最小外径=计算外径×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "FewerPassOdLower", ParamValue = 1.1m, Remark = "库料改制-少道次改制外径下限系数：最小外径=计算外径×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "OdUpper", ParamValue = 2.0m, Remark = "库料改制外径上限系数：最大外径=计算外径×此系数（空拉/少道次共用）" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "EmptyDrawingWtLower", ParamValue = 0.95m, Remark = "库料改制-空拉改制壁厚下限系数：最小壁厚=计算壁厚×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "FewerPassWtLower", ParamValue = 1.05m, Remark = "库料改制-少道次改制壁厚下限系数：最小壁厚=计算壁厚×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "EmptyDrawingWtUpper", ParamValue = 1.05m, Remark = "库料改制-空拉改制壁厚上限系数：最大壁厚=计算壁厚×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "FewerPassWtUpper", ParamValue = 2.0m, Remark = "库料改制-少道次改制壁厚上限系数：最大壁厚=计算壁厚×此系数" },
                new() { Category = "ReworkRatio", CategoryDisplay = "工单-用料测算·改制系数", Context = "工单", ParamKey = "MinUnitWeightRatio", ParamValue = 1.05m, Remark = "库料改制可用库存最小单重系数：可用单重须≥需求单重×此系数" },

                // ===== LengthDefault 长度默认值 =====
                new() { Category = "LengthDefault", CategoryDisplay = "工单-用料测算·长度默认值", Context = "工单", ParamKey = "PipeLength", ParamValue = 5000m, Remark = "定尺/范围尺工单默认管长(mm)：MaxLength 为空时按此长度测算单重（非定尺见 UnitWeightLength）" },
                new() { Category = "LengthDefault", CategoryDisplay = "工单-用料测算·长度默认值", Context = "工单", ParamKey = "UnitWeightLength", ParamValue = 5000m, Remark = "非定尺工单默认长度(mm)：按此长度折算工单需求单重" },

                // ===== MaterialPlanStatus 物料计划状态阈值 =====
                // 2026-11-13：满足率改「成品侧 ÷ 工单需求」口径 → 新增计划成品率（原料折算成品的比值），
                // 删除 FixedPartial/NonFixedPartial（等价 100÷计划成品率，损耗折算已前移到满足率）、
                // FinishedPurchasePartial（成品直采无损耗，100% 已固化）、SmallBatchMaxQty/SmallBatchSatisfiedRate（随整支取整失效）
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "FixedYieldRate", ParamValue = 98m, Remark = "定尺族计划成品率(%)：原料支数×投料倍率折算成品支数的比值" },
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "NonFixedYieldRate", ParamValue = 94m, Remark = "非定尺族计划成品率(%)：原料重量折算成品重量的比值" },
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "FixedSatisfied", ParamValue = 110m, Remark = "定尺族超量阈值(%)：成品侧满足率超过此值判「超量」（≥SupplySatisfiedRate 且 ≤此值判「满足」）" },
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "NonFixedSatisfied", ParamValue = 112m, Remark = "非定尺族超量阈值(%)：成品侧满足率超过此值判「超量」（≥SupplySatisfiedRate 且 ≤此值判「满足」）" },
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "SupplySatisfiedRate", ParamValue = 100m, Remark = "生产总投料满足率(%)：成品侧满足率≥此值判「满足」，低于判「部分」" },
                new() { Category = "MaterialPlanStatus", CategoryDisplay = "工单-用料测算·状态阈值", Context = "工单", ParamKey = "DefaultDensity", ParamValue = 7.93m, Remark = "用料测算默认密度(g/cm³)，牌号密度缺失时兜底" },
                // 2026-11-13：QualifiedRate「理论成品合格率」删除（唯一消费点在已恒空的返整批次循环内，2026-11-10 生产类型「返整」删除后失效）

                // ===== ProcessingDiscount 加工折扣率 =====
                new() { Category = "ProcessingDiscount", CategoryDisplay = "批次-加工损耗率", Context = "批次", ParamKey = "GroupDiscountRate", ParamValue = 0.025m, Remark = "加工损耗率：每生产模式理论重量折扣率 r，第i道理论重量=首道原料重×(1-(i-1)×r)" },
                new() { Category = "ProcessingDiscount", CategoryDisplay = "批次-加工损耗率", Context = "批次", ParamKey = "RawMaterialRatio", ParamValue = 1.1m, Remark = "原料换算系数(投料倍率)：待投料量=(工单总重-成品在购缺口)×此系数-已投料重" },

                // ===== WorkOrderDays 工单天数 =====
                // ⚠️ 2026-11-04：BufferDays / InspectionFixedDays 两键已并入「周期-默认天数」配置表单行（ProcessCycleDefaults），此处不再保留。

                // ===== UrgencyThreshold 紧急程度阈值 =====
                new() { Category = "UrgencyThreshold", CategoryDisplay = "工单-紧急度阈值", Context = "工单", ParamKey = "APlus", ParamValue = 0m, Remark = "A+急阈值(天)：交期差(预计完工日期-交货日期)>此值判A+急" },
                new() { Category = "UrgencyThreshold", CategoryDisplay = "工单-紧急度阈值", Context = "工单", ParamKey = "A", ParamValue = -5m, Remark = "A急阈值(天)：交期差≤APlus阈值且>此值判A急" },
                new() { Category = "UrgencyThreshold", CategoryDisplay = "工单-紧急度阈值", Context = "工单", ParamKey = "B", ParamValue = -10m, Remark = "B顺阈值(天)：交期差≤A阈值且>此值判B顺" },
                new() { Category = "UrgencyThreshold", CategoryDisplay = "工单-紧急度阈值", Context = "工单", ParamKey = "C", ParamValue = -17m, Remark = "C缓阈值(天)：交期差≤B阈值且>此值判C缓，≤此值判D缓（工单暂停判E停）" },

                // ===== DateBucket 日期桶边界（5 桶：+7/+15/+22/+30/+45，与真库一致） =====
                new() { Category = "DateBucket", CategoryDisplay = "排程-订单总览页面", Context = "排程", ParamKey = "Bucket1", ParamValue = 7m, Remark = "订单交期日期桶1上界(天)：距今天 1~此天数归桶1（桶0=今天及以前）" },
                new() { Category = "DateBucket", CategoryDisplay = "排程-订单总览页面", Context = "排程", ParamKey = "Bucket2", ParamValue = 15m, Remark = "订单交期日期桶2上界(天)：距今天 Bucket1+1~此天数归桶2" },
                new() { Category = "DateBucket", CategoryDisplay = "排程-订单总览页面", Context = "排程", ParamKey = "Bucket3", ParamValue = 22m, Remark = "订单交期日期桶3上界(天)：距今天 Bucket2+1~此天数归桶3" },
                new() { Category = "DateBucket", CategoryDisplay = "排程-订单总览页面", Context = "排程", ParamKey = "Bucket4", ParamValue = 30m, Remark = "订单交期日期桶4上界(天)：距今天 Bucket3+1~此天数归桶4" },
                new() { Category = "DateBucket", CategoryDisplay = "排程-订单总览页面", Context = "排程", ParamKey = "Bucket5", ParamValue = 45m, Remark = "订单交期日期桶5上界(天)：距今天 Bucket4+1~此天数归桶5；超过归桶6" },

                // SequenceJump（批次-生产模式记录跳号）已于 2026-11-06 全线废弃，不再提供该配置项

                // ===== ContractWeight 合同重量验证 =====
                new() { Category = "ContractWeight", CategoryDisplay = "订单-合同重量校验", Context = "订单", ParamKey = "LowerBound", ParamValue = 0.94m, Remark = "订单定尺项次合同重量÷理算重量的允许下限：低于此比例（0.94=94%）保存时拦截提示可能亏损" },
                new() { Category = "ContractWeight", CategoryDisplay = "订单-合同重量校验", Context = "订单", ParamKey = "UpperBound", ParamValue = 1.06m, Remark = "订单定尺项次合同重量÷理算重量的允许上限：高于此比例（1.06=106%）保存时拦截提示" },

                // ===== NcrThreshold NCR 触发阈值（2026-09-12 统一口径：不再按流向分设）=====
                // 组内不合格合计（让步放行支 + 各流向支）需同时「> Count」且「> Percent」才列出待处理
                new() { Category = "NcrThreshold", CategoryDisplay = "质量-NCR触发阈值", Context = "质量", ParamKey = "Count", ParamValue = 5m, Remark = "组内不合格合计触发绝对支数（严格大于）" },
                new() { Category = "NcrThreshold", CategoryDisplay = "质量-NCR触发阈值", Context = "质量", ParamKey = "Percent", ParamValue = 0.10m, Remark = "组内不合格合计触发占比（严格大于，0.1=10%）" },

                // ===== QualityThreshold 质量阈值（2026-12-16）=====
                new() { Category = "QualityThreshold", CategoryDisplay = "质量-质量阈值", Context = "质量", ParamKey = "PhotoMaxPerRecord", ParamValue = 4m, Remark = "质量照片张数上限（按记录计数）：过程检验/成品检验/自检反馈/成品包装 每条记录最多照片张数（默认 4）" },
                new() { Category = "QualityThreshold", CategoryDisplay = "质量-质量阈值", Context = "质量", ParamKey = "PhotoMaxPerType", ParamValue = 4m, Remark = "质量照片张数上限（按照片类型计数）：巡检单每类照片最多张数（默认 4）" },
                new() { Category = "QualityThreshold", CategoryDisplay = "质量-质量阈值", Context = "质量", ParamKey = "PackagingSeqDigits", ParamValue = 3m, Remark = "成品包装编号流水号位数（默认 3 位，如 P261115-001）" },
                new() { Category = "QualityThreshold", CategoryDisplay = "质量-质量阈值", Context = "质量", ParamKey = "PackagingNoPrefixAscii", ParamValue = 80m, Remark = "成品包装编号前缀字符 ASCII 码（默认 80 = 字母 P）" },

                // ===== 包装入库阈值（2026-12-16）=====
                new() { Category = "PackagingThreshold", CategoryDisplay = "仓库-包装入库阈值", Context = "仓库", ParamKey = "WeightTolerance", ParamValue = 0.05m, Remark = "包装入库重量比较容差(kg)：入库容量校验与候选「已入完」判定共用" },

                // ===== 仓库阈值（2026-12-16，与工单-入库完结阈值 WorkOrderWarehouseThreshold 不同类目）=====
                new() { Category = "WarehouseThreshold", CategoryDisplay = "仓库-仓库阈值", Context = "仓库", ParamKey = "InboundCompleteProgressWindow", ParamValue = 4m, Remark = "普通入库完成判定进度窗口：批次当前进度距路线末端不超过该工位数即视为收尾阶段" },

                // ===== 设备阈值（2026-12-16）=====
                new() { Category = "EquipmentThreshold", CategoryDisplay = "设备-设备阈值", Context = "设备", ParamKey = "PhotoMaxPerRecord", ParamValue = 4m, Remark = "维修记录照片张数上限（按记录计数，默认 4）" },
                new() { Category = "EquipmentThreshold", CategoryDisplay = "设备-设备阈值", Context = "设备", ParamKey = "DefaultInspectionCycleDays", ParamValue = 7m, Remark = "新建设备默认点检周期(天)" },
                new() { Category = "EquipmentThreshold", CategoryDisplay = "设备-设备阈值", Context = "设备", ParamKey = "DefaultMaintCycleDays", ParamValue = 30m, Remark = "新建设备默认保养周期(天)" },

                // ===== 排程阈值（2026-12-16）=====
                new() { Category = "SchedulingThreshold", CategoryDisplay = "排程-排程阈值", Context = "排程", ParamKey = "ColdRollNearDays", ParamValue = 6m, Remark = "冷轧排程「近期」窗口(天)：PositionDiff ≤ 此值视为近期" },

                // ===== 通知阈值（2026-12-16）=====
                new() { Category = "NotificationThreshold", CategoryDisplay = "系统-通知阈值", Context = "系统", ParamKey = "WorkOrderChangedDedupeHours", ParamValue = 24m, Remark = "工单变更通知去重窗口(小时)" },
                new() { Category = "NotificationThreshold", CategoryDisplay = "系统-通知阈值", Context = "系统", ParamKey = "OrderChangedDedupeMinutes", ParamValue = 5m, Remark = "订单变更通知去重窗口(分钟)" },

                // ===== 订单阈值（2026-12-16）=====
                new() { Category = "OrderThreshold", CategoryDisplay = "订单-订单阈值", Context = "订单", ParamKey = "ThroughputWindowMonths", ParamValue = 12m, Remark = "投料产出总况默认统计月数（近 N 个月）" },

                // ===== 班次阈值（2026-12-16）=====
                new() { Category = "ShiftThreshold", CategoryDisplay = "系统-班次阈值", Context = "系统", ParamKey = "DayShiftStartHour", ParamValue = 6m, Remark = "白班开始时刻(0~23 时)" },
                new() { Category = "ShiftThreshold", CategoryDisplay = "系统-班次阈值", Context = "系统", ParamKey = "MiddleShiftStartHour", ParamValue = 18m, Remark = "中班开始时刻(0~23 时)" },

                // ===== 单据编号规则（2026-12-16，仅流水号位数；前缀字符/日期格式由共享 Helper 常量承载）=====
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "PurchaseOrderSeqDigits", ParamValue = 3m, Remark = "采购订单号流水号位数（CG+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "SubcontractOrderSeqDigits", ParamValue = 3m, Remark = "委外订单号流水号位数（WW+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "SubcontractFinishedSeqDigits", ParamValue = 3m, Remark = "委外制成品单号流水号位数（WZ+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "EntrustedProcessingSeqDigits", ParamValue = 2m, Remark = "受托加工单号流水号位数（JG+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "EntrustedInventorySeqDigits", ParamValue = 3m, Remark = "受托加工台账单号流水号位数（DW+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "WarehouseInboundSeqDigits", ParamValue = 3m, Remark = "仓库入库号流水号位数（CK+yyMMdd+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "EquipmentSeqDigits", ParamValue = 3m, Remark = "设备编号流水号位数（EQ-+流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "EquipmentOrderSeqDigits", ParamValue = 3m, Remark = "设备域单据编号流水号位数（点检 DJ- / 保养 BY- / 维修 WX-）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "ArchiveSeqDigits", ParamValue = 4m, Remark = "档案编码流水号位数（客户 CU / 供应商 SU / 委外单位 WV）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "BatchNoSeqDigits", ParamValue = 4m, Remark = "生产批号流水号位数（yyMM-流水）" },
                new() { Category = "NumberingRule", CategoryDisplay = "系统-单据编号规则", Context = "系统", ParamKey = "CertificateSeqDigits", ParamValue = 2m, Remark = "质量证明书编号流水号位数（订单号-流水）" },

                // ===== DefaultValue 默认值 =====
                // ⚠️ 2026-11-04：StandardCycle / DefaultProcessCycle 已拆至「周期-默认天数」配置表（ProcessCycleDefaults，
                //    现场可配）；本类目仅保留编号规则类参数（BatchMaxSequence）。
                new() { Category = "BatchSequence", CategoryDisplay = "批次-最大序号", Context = "批次", ParamKey = "BatchMaxSequence", ParamValue = 9999m, Remark = "生产批号(yyMM-流水)的最大流水序号，达到 9999 后需调大" },

                // ===== MaterialPlanTolerance 用料计划执行容差 =====
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "ExternalLower", ParamValue = 0.97m, Remark = "对外计划下限(97%)：圆棒穿孔/荒管采购/成品采购的计划量÷需求量的允许下限" },
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "ExternalUpper", ParamValue = 1.03m, Remark = "对外计划上限(103%)：圆棒穿孔/荒管采购/成品采购的计划量÷需求量的允许上限" },
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "WarehouseLower", ParamValue = 0.90m, Remark = "对内-仓库下限(90%)：库存使用/库料改制的计划量÷需求量的允许下限" },
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "WarehouseUpper", ParamValue = 1.50m, Remark = "对内-仓库上限(150%)：库存使用/库料改制的计划量÷需求量的允许上限" },
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "InputConsistencyTolerance", ParamValue = 0.03m, Remark = "缺口降噪比例容差(±3%)：缺口 ≤ 基准×本值 且 ≤ GapMinWeight 时视为噪音忽略（未购量/原料未至/理论缺失共用）" },
                new() { Category = "MaterialPlanTolerance", CategoryDisplay = "工单-用料测算·执行容差", Context = "工单", ParamKey = "GapMinWeight", ParamValue = 200m, Remark = "缺口绝对下限(kg)：缺口须同时≤比例容差且≤本值才忽略（未购量/原料未至/理论缺失共用）" },
            };

            await context.ConfigParameters.AddRangeAsync(configParams);
            await context.SaveChangesAsync();
        }

        // ========== 10a-补. 受托加工完成存疑阈值（存量库幂等补齐，缺失即补 105%） ==========
        // 放在 !Any() 种子块之外：老库已有配置行时上面整块跳过，此处单独保证该键存在，便于「系统参数」自由调节。
        if (!context.ConfigParameters.Any(p => p.Category == "EntrustedProcessingThreshold" && p.ParamKey == "InboundOverRatePercent"))
        {
            await context.ConfigParameters.AddAsync(new ConfigParameter
            {
                Category = "EntrustedProcessingThreshold",
                CategoryDisplay = "订单-受托加工阈值",
                Context = "订单",
                ParamKey = "InboundOverRatePercent",
                ParamValue = 105m,
                Remark = "受托加工完成存疑阈值(%)：实时入库率(成品入库重量÷实收来料重量×100)超过此百分比判「完成存疑」"
            });
            await context.SaveChangesAsync();
        }

        // ========== 10b. Initialize Process Cycle Default（周期-默认天数，单行配置） ==========
        // 2026-11-04 自全局参数 DefaultValue 类目拆出（现场可配）
        if (!context.ProcessCycleDefaults.Any())
        {
            await context.ProcessCycleDefaults.AddAsync(new ProcessCycleDefault
            {
                StandardCycle = 3,
                DefaultProcessCycle = 22,
                Remark = "库存使用默认 3 天；库料改制/无标准工时兜底默认 22 天",
            });
            await context.SaveChangesAsync();
        }

        // ========== 11. Initialize Section Paragraph Config ==========
        // 产能均衡配置：段落由 3 类配置自动生成（冷轧拔=生产模式逐条 / 普通工段=StandardWorkDays / 检验=固定），
        // 服务层 GetSettingsAsync 每次同步期望段落集。此处仅空表时种子预置带初始参数的段落（无参数段落由同步补齐）。
        if (!context.SectionParagraphConfigs.Any())
        {
            var paragraphs = new List<SectionParagraphConfig>
            {
                // 冷轧拔：ParagraphKey=生产模式 Key、ParagraphName=生产模式中文名；
                // SubstituteByMode 表达「本模式活可由上一位模式承担」（仅 50→60、20→30 两条有向边）
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ColdRoll60,        ParagraphName = ProcessNames.ColdRoll60,        DisplayOrder = 1, DailyFlowTarget = 7m,    LowerLimitDays = 3m, UpperLimitDays = 6m, KeySectionOrder = 2 },
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ColdRoll50,        ParagraphName = ProcessNames.ColdRoll50,        DisplayOrder = 2, DailyFlowTarget = 6m,    LowerLimitDays = 3m, UpperLimitDays = 6m, SubstituteByMode = ProcessKeys.ColdRoll60 },
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ColdRoll30,        ParagraphName = ProcessNames.ColdRoll30,        DisplayOrder = 3, DailyFlowTarget = 6m,    LowerLimitDays = 3m, UpperLimitDays = 6m, KeySectionOrder = 3 },
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ColdRoll20,        ParagraphName = ProcessNames.ColdRoll20,        DisplayOrder = 4, DailyFlowTarget = 6m,    LowerLimitDays = 3m, UpperLimitDays = 6m, SubstituteByMode = ProcessKeys.ColdRoll30 },
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ThreeRollColdRoll, ParagraphName = ProcessNames.ThreeRollColdRoll, DisplayOrder = 5, DailyFlowTarget = 0.5m,  KeySectionOrder = 4 },
                new() { CategoryType = ParagraphCategoryTypes.Cold,    ParagraphKey = ProcessKeys.ColdDraw,          ParagraphName = ProcessNames.ColdDraw,          DisplayOrder = 6, DailyFlowTarget = 1.5m,  KeySectionOrder = 5 },
                // 普通工段：ParagraphKey=SectionKey、ParagraphName=工段中文名（断切对应旧"切割"语义）
                new() { CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = nameof(SectionDefs.Solution),        ParagraphName = SectionDefs.Solution,        DisplayOrder = 7,  DailyFlowTarget = 25m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
                new() { CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = nameof(SectionDefs.Straighten),      ParagraphName = SectionDefs.Straighten,      DisplayOrder = 8,  DailyFlowTarget = 35m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
                new() { CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = nameof(SectionDefs.CutToLength),            ParagraphName = SectionDefs.CutToLength,            DisplayOrder = 9,  DailyFlowTarget = 50m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
                new() { CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = nameof(SectionDefs.Degrease),       ParagraphName = SectionDefs.Degrease,       DisplayOrder = 10, DailyFlowTarget = 30m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
                new() { CategoryType = ParagraphCategoryTypes.Section, ParagraphKey = nameof(SectionDefs.Pickle),         ParagraphName = SectionDefs.Pickle,         DisplayOrder = 11, DailyFlowTarget = 40m, LowerLimitDays = 0.5m, UpperLimitDays = 2m },
            };

            context.SectionParagraphConfigs.AddRange(paragraphs);
            await context.SaveChangesAsync();
        }

        // ========== 13. Initialize Daily Output Estimates ==========
        if (!context.DailyOutputEstimates.Any())
        {
            var estimates = new List<DailyOutputEstimate>
            {
                new() { MinOuterDiameter = 38, DailyOutputTons = 3.5m, Remark = "外径>=38mm" },
                new() { MinOuterDiameter = 18, DailyOutputTons = 3.0m, Remark = "外径>=18mm" },
                new() { MinOuterDiameter = 14, DailyOutputTons = 1.0m, Remark = "外径>=14mm" },
                new() { MinOuterDiameter = 12, DailyOutputTons = 0.5m, Remark = "外径>=12mm" },
                new() { MinOuterDiameter = 6,  DailyOutputTons = 0.1m, Remark = "外径>=6mm" },
            };
            context.DailyOutputEstimates.AddRange(estimates);
            await context.SaveChangesAsync();
        }

        // ========== 13. Initialize Workstations ==========
        // 工位/设备属于业务主数据（客户自己的机器），必须由客户通过数据工具导入或工位管理页录入，
        // 此处不生成种子数据；空表是合法的「客户尚未录入设备」空态（无任何表对 Workstation 建 FK）。
    }
}