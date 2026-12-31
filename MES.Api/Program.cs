// 文件路径: MES.Api/Program.cs

using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using MES.Api.Health;
using MES.Api.Middlewares;
using MES.Api.Services;
using MES.Api.Utils;
using MES.Auth.Services;
using MES.Core.Interfaces.Auth;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Data.Seed;
using MES.Services.Batch;
using MES.Services.Quality;
using MES.Services.WorkOrder;
using MES.Services.Infrastructure;
using MES.Services.Warehouse;
using MES.Services.Materials;
using MES.Services.Equipment;
using MES.Services.DataExchange;
using MES.Services.DataFix;
using MES.Services.Order;
using MES.Services.Configuration;
using MES.Services.Printing;
using MES.Services.StandardRegister;
using MES.Services.Scheduling;
using MES.Shared.Settings;
using MES.Core.Helpers;
using MES.Core.Constants;
using MES.Services.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;

var builder = WebApplication.CreateBuilder(args);

// ========== 数据库连接字符串（优先环境变量，回退配置文件） ==========
var connectionString = Environment.GetEnvironmentVariable("MES_CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "未配置数据库连接字符串。请通过环境变量 MES_CONNECTION_STRING 或在 appsettings.json 的 ConnectionStrings:Default 中配置。");

// ========== Hangfire 配置 ==========
builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(connectionString, new SqlServerStorageOptions
    {
        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
        SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
        QueuePollInterval = TimeSpan.Zero,
        UseRecommendedIsolationLevel = true,
        DisableGlobalLocks = true
    }));

builder.Services.AddHangfireServer(options =>
{
    options.ServerName = $"MES.Server.{Environment.MachineName}";
    options.WorkerCount = 1; // 定时任务专用，减少并发
});

// 注册 Hangfire 定时任务服务
builder.Services.AddScoped<HangfireJobService>();

// 内存缓存（用于 GetFilterContexts 等高频查询）
builder.Services.AddMemoryCache();

// 健康检查（供部署脚本/运维探活 GET /api/health；放在 /api/ 下以便走 nginx 既有反向代理）
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database");

builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("JwtSettings"));
var jwtSettings = builder.Configuration.GetSection("JwtSettings").Get<JwtSettings>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, o => o.CommandTimeout(120)));

// 密码策略：仅要求 6 位以上，无需大小写/数字/特殊字符（现场录入员使用简单密码）
builder.Services.AddIdentity<AppUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 6;
        options.Password.RequiredUniqueChars = 0;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireDigit = false;

        // 登录失败锁定：连续 5 次密码错误锁定 15 分钟（LoginAsync 使用 lockoutOnFailure: true 触发）
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings?.Issuer,
        ValidAudience = jwtSettings?.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings?.Secret ?? ""))
    };
    // 凭证实时校验：停用/删除账号的已签发 JWT 立即失效；安全戳变化（重置密码）后旧令牌失效
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var userId = principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                         ?? principal?.FindFirst("sub")?.Value;
            if (string.IsNullOrEmpty(userId))
            {
                context.Fail("登录凭证无效");
                return;
            }
            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var userInfo = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.IsActive, u.SecurityStamp })
                .FirstOrDefaultAsync();
            if (userInfo == null || !userInfo.IsActive)
            {
                context.Fail("账号已被停用或不存在");
                return;
            }
            // 旧版本签发的令牌无 sstamp 声明：兼容放行（仅校验 IsActive）
            var stamp = principal?.FindFirst("sstamp")?.Value;
            if (stamp != null && !string.Equals(stamp, userInfo.SecurityStamp, StringComparison.Ordinal))
            {
                context.Fail("登录凭证已失效，请重新登录");
            }
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        // [ApiController] 自动模型校验失败时默认返回 ProblemDetails（无 success/message，前端解析不出原因即"无提示"）。
        // 统一改为 ApiResponse.success=false + 中文 message（优先取首个字段校验错误），保证全站前端能展示具体原因。
        options.InvalidModelStateResponseFactory = context =>
        {
            var firstError = context.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .Select(kv => kv.Value!.Errors[0].ErrorMessage)
                .FirstOrDefault();
            var message = string.IsNullOrWhiteSpace(firstError) ? "请求参数无效" : firstError;
            return new BadRequestObjectResult(MES.Core.Models.ApiResponse<object>.Fail(message));
        };
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddEndpointsApiExplorer();

// Swagger configuration (supports JWT authentication)
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MES API",
        Version = "v1",
        Description = "MES Manufacturing Execution System API"
    });

    // Add JWT authentication configuration
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Please enter JWT Token, format: Bearer {your token}"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
    });
});

// Register authentication services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddScoped<IUserManagementService, UserManagementService>();

// Register order service
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IOrderProgressQueryService, OrderProgressQueryService>();
builder.Services.AddScoped<IOrderThroughputQueryService, OrderThroughputQueryService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
// Register auxiliary services
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IGradeMappingService, GradeMappingService>();
builder.Services.AddScoped<IGradeChemicalCompositionService, GradeChemicalCompositionService>();
builder.Services.AddScoped<IGradePhysicalPropertyService, GradePhysicalPropertyService>();
builder.Services.AddScoped<ISubStandardQuickViewService, SubStandardQuickViewService>();
builder.Services.AddScoped<IStandardInspectionRequirementService, StandardInspectionRequirementService>();
builder.Services.AddScoped<IFactoryInspectionRequirementService, FactoryInspectionRequirementService>();
builder.Services.AddScoped<IStandardWorkDayService, StandardWorkDayService>();
// 「周期类」配置（2026-11-04 自「系统参数」拆出，归属「生产参数」菜单）
builder.Services.AddScoped<ISectionStandardDayService, SectionStandardDayService>();
builder.Services.AddScoped<IProcessCycleDefaultService, ProcessCycleDefaultService>();
builder.Services.AddScoped<IWorkCalendarService, WorkCalendarService>();
builder.Services.AddScoped<IAttachmentRetentionConfigService, AttachmentRetentionConfigService>();
builder.Services.AddScoped<IUnitAccessConfigService, UnitAccessConfigService>();
builder.Services.AddScoped<ISystemProfileService, SystemProfileService>();
builder.Services.AddScoped<IPrintTitleConfigService, PrintTitleConfigService>();
builder.Services.AddScoped<INumberingRuleConfigService, NumberingRuleConfigService>();
builder.Services.AddScoped<ISectionNameDisplayService, SectionNameDisplayService>();
builder.Services.AddScoped<IProcessDefinitionService, ProcessDefinitionService>();
builder.Services.AddScoped<IEnumDisplayDefinitionService, EnumDisplayDefinitionService>();
builder.Services.AddScoped<IDictValueDefinitionService, DictValueDefinitionService>();
builder.Services.AddScoped<IConfigParameterService, ConfigParameterService>();
builder.Services.AddScoped<IProcessCardColumnDefinitionService, ProcessCardColumnDefinitionService>();
builder.Services.AddScoped<IProcessCardStyleDefinitionService, ProcessCardStyleDefinitionService>();
builder.Services.AddScoped<ICertificatePrintSettingService, CertificatePrintSettingService>();
builder.Services.AddScoped<ICertificatePrintColumnDefinitionService, CertificatePrintColumnDefinitionService>();
builder.Services.AddScoped<IDailyOutputEstimateService, DailyOutputEstimateService>();
builder.Services.AddScoped<IMaterialPlanProcessGroupService, MaterialPlanProcessGroupService>();
builder.Services.AddScoped<IProductRequirementService, ProductRequirementService>();

builder.Services.AddScoped<IWorkOrderService, WorkOrderService>();
builder.Services.AddScoped<IWorkOrderListSummaryRefreshService, WorkOrderListSummaryRefreshService>();

builder.Services.AddScoped<IMaterialPlanService, MaterialPlanService>();
builder.Services.AddScoped<IWarehouseService, WarehouseService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IInventoryBatchWriteService, InventoryBatchWriteService>();
builder.Services.AddScoped<IPackagingFillQueryService, PackagingFillQueryService>();
builder.Services.AddScoped<IWarehousePendingInboundService, WarehousePendingInboundService>();
builder.Services.AddScoped<IOutboundWriteService, OutboundWriteService>();
builder.Services.AddScoped<IInventorySyncService, InventorySyncService>();
builder.Services.AddScoped<ICertificateService, CertificateService>();

// Register batch context services
builder.Services.AddScoped<IBatchService, BatchService>();
builder.Services.AddScoped<IProductionRecordService, ProductionRecordService>();
// 成检看板查询（核心域）：订单进度树 / 工单执行 / 报表总览共用，数据源全部核心表
builder.Services.AddScoped<IInspectionBoardQueryService, InspectionBoardQueryService>();
// 生产量汇总（核心域）：批次页 / 报表总览 / 计划排程批次计划页共用，数据源仅核心表
builder.Services.AddScoped<IProductionSummaryQueryService, ProductionSummaryQueryService>();
builder.Services.AddScoped<IQualityInspectionRecordService, QualityInspectionRecordService>();
// 理化检验 / 炉号登记通用照片附件（一张通用表覆盖 10 类记录）
builder.Services.AddScoped<IQualityTestAttachmentService, QualityTestAttachmentService>();
builder.Services.AddScoped<IFurnaceRegistrationService, FurnaceRegistrationService>();
builder.Services.AddScoped<IChemicalAnalysisService, ChemicalAnalysisService>();
builder.Services.AddScoped<IHardnessTestService, HardnessTestService>();
builder.Services.AddScoped<IFinishedPackagingService, FinishedPackagingService>();
builder.Services.AddScoped<IGrainSizeTestService, GrainSizeTestService>();
builder.Services.AddScoped<IPittingCorrosionTestService, PittingCorrosionTestService>();
builder.Services.AddScoped<IIntergranularCorrosionTestService, IntergranularCorrosionTestService>();
builder.Services.AddScoped<ITensileTestService, TensileTestService>();
builder.Services.AddScoped<IMetallographicTestService, MetallographicTestService>();
builder.Services.AddScoped<IFlatteningTestService, FlatteningTestService>();
builder.Services.AddScoped<IFlaringTestService, FlaringTestService>();
builder.Services.AddScoped<INdtInspectionReportService, NdtInspectionReportService>();
builder.Services.AddScoped<INdtInspectionParamConfigService, NdtInspectionParamConfigService>();
builder.Services.AddScoped<INcrService, NcrService>();
builder.Services.AddScoped<INonconformingFeedbackService, NonconformingFeedbackService>();
builder.Services.AddScoped<IColdRollDrawFirstInspectionService, ColdRollDrawFirstInspectionService>();
builder.Services.AddScoped<IInspectionPatrolService, InspectionPatrolService>();
// 扫码链质量包装（仅登录端点用；内部转发到上面两个质量服务）
builder.Services.AddScoped<IScanQualityService, ScanQualityService>();
builder.Services.AddSingleton<IAttachmentStorage, AttachmentStorage>();
builder.Services.AddScoped<IAttachmentRetentionService, AttachmentRetentionService>();
builder.Services.AddScoped<ISectionOutsourceService, SectionOutsourceService>();
builder.Services.AddScoped<IBatchWeighingService, BatchWeighingService>();
// 实时委外在产汇总（核心域）：批次页 / 报表总览共用，数据源仅生产批次表
builder.Services.AddScoped<ISectionOutsourcePendingQueryService, SectionOutsourcePendingQueryService>();
builder.Services.AddScoped<IOutsourceVendorProfileService, OutsourceVendorProfileService>();
builder.Services.AddScoped<IPicklingService, PicklingService>();

// Register material context services
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
builder.Services.AddScoped<ISubcontractOrderService, SubcontractOrderService>();
builder.Services.AddScoped<ISubcontractFinishedOrderService, SubcontractFinishedOrderService>();
builder.Services.AddScoped<IEntrustedProcessingService, EntrustedProcessingService>();
builder.Services.AddScoped<IEntrustedInventoryService, EntrustedInventoryService>();

// Register equipment context services
builder.Services.AddScoped<IEquipmentService, EquipmentService>();
builder.Services.AddScoped<IRepairOrderService, RepairOrderService>();
builder.Services.AddScoped<IMaintenanceOrderService, MaintenanceOrderService>();
builder.Services.AddScoped<IInspectionRecordService, InspectionRecordService>();

// 数据导入导出服务
builder.Services.AddScoped<IDataImportService, DataImportService>();
builder.Services.AddScoped<IDataExportService, DataExportService>();
builder.Services.AddScoped<IDataExchangeService, DataExchangeService>();

// 数据修复服务
builder.Services.AddScoped<IDataFixService, DataFixService>();

// 数据清空服务
builder.Services.AddScoped<IDataClearService, DataClearService>();

// 扫码执行服务
builder.Services.AddScoped<IScanService, ScanService>();
builder.Services.AddScoped<IQrCodeService, QrCodeService>();
builder.Services.AddScoped<IWorkstationService, WorkstationService>();
builder.Services.AddScoped<IWorkshopAreaService, WorkshopAreaService>();
builder.Services.AddScoped<IEmployeeService, MES.Services.Configuration.EmployeeService>();
builder.Services.AddScoped<IStandardRegisterService, StandardRegisterService>();

// 冷轧产能/机台/机台组配置（基础资料上下文：2026-11-04 由计划排程迁入，本上下文不反向依赖计划排程）
builder.Services.AddScoped<IColdRollCapacityService, ColdRollCapacityService>();
builder.Services.AddScoped<IColdRollMachineConfigService, ColdRollMachineConfigService>();

// ========== 读模型上下文 ==========
builder.Services.AddScoped<IWorkOrderExecutionService, WorkOrderExecutionService>();
builder.Services.AddScoped<IFixedLengthWorkOrderService, FixedLengthWorkOrderService>();

// ========== Scheduling 上下文 ==========
builder.Services.AddScoped<IOrderDemandAdjustmentService, OrderDemandAdjustmentService>();
builder.Services.AddScoped<IRawMaterialLockPlanAndExecutionService, RawMaterialLockPlanAndExecutionService>();
builder.Services.AddScoped<IProductionOverviewService, ProductionOverviewService>();
builder.Services.AddScoped<ISectionProductionStatusService, SectionProductionStatusService>();
builder.Services.AddScoped<ISectionParagraphFlowAnalysisService, SectionParagraphFlowAnalysisService>();
builder.Services.AddScoped<ISectionParagraphConfigService, MES.Services.Configuration.SectionParagraphConfigService>();
builder.Services.AddScoped<IWorkOrderScheduleService, WorkOrderScheduleService>();
builder.Services.AddScoped<IBatchPlanService, BatchPlanService>();
builder.Services.AddScoped<IColdRollPlanService, ColdRollPlanService>();
builder.Services.AddScoped<IColdRollSpecScheduleService, ColdRollSpecScheduleService>();
builder.Services.AddScoped<IBatchPlanScheduleService, BatchPlanScheduleService>();

// 操作日志服务
builder.Services.AddScoped<IOperationLogService, OperationLogService>();

// 登录审计日志查询服务
builder.Services.AddScoped<ILoginLogService, LoginLogService>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUserService>();

var corsOrigins = builder.Configuration.GetValue<string>("CorsOrigins")?
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    ?? new[] { "https://localhost:5001", "http://localhost:5000" };
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowBlazor", policy =>
    {
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// 统一页脚（「系统-打印配置」）静态注入 HttpContextAccessor 以解析当前登录打印人（不改动各打印调用链签名）
PrintFooterHelper.HttpContextAccessor = app.Services.GetRequiredService<IHttpContextAccessor>();

// 全部 API 响应统一禁止缓存（Cache-Control: no-store）：业务数据新鲜度由写路径主动失效（读模型/缓存 Invalidate）保证，
// 防止浏览器/中间层把 API GET 缓存起来，造成「改完数据回页仍见旧值、必须强制刷新才变新」的假象（2026-09-08）
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    });
    await next();
});

// 反向代理（nginx）转发头识别：使生产环境 UseHttpsRedirection 能识别 X-Forwarded-Proto=https，
// 避免请求经反代后后端看到 scheme 恒为 http 造成 307 重定向循环。仅信任本机回环代理。
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    KnownProxies = { IPAddress.Loopback }
});

// QuestPDF 许可设置（社区版免费）
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// ========== 初始化数据库 ==========
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DatabaseMigrator.ApplyMigrationsAsync(db);
    await DbInitializer.InitializeAsync(scope.ServiceProvider);

    // 枚举显示配置注入 EnumHelper（配置表优先，兜底静态字典），
    // 服务端打印/DataExchange 导入导出/反向解析走配置表新中文
    var enumDisplayService = scope.ServiceProvider.GetRequiredService<IEnumDisplayDefinitionService>();
    var enumDisplayMap = await enumDisplayService.GetDisplayMapAsync();
    foreach (var kvp in enumDisplayMap)
        EnumHelper.ApplyEnumOverrides(kvp.Key, kvp.Value);

    // 字典显示配置注入 DictValueDisplayHelper（配置表优先，兜底 Keys 常量类），服务端打印/DataExchange 走新中文
    var dictDisplayService = scope.ServiceProvider.GetRequiredService<IDictValueDefinitionService>();
    var dictDisplayMap = await dictDisplayService.GetDisplayMapAsync();
    DictValueDisplayHelper.OverrideMap = dictDisplayMap;

    // 用料计划执行容差静态快照注入 MaterialPlanToleranceProvider（读 MaterialPlanTolerance 类目 InputConsistencyTolerance + GapMinWeight 键），
    // 三处消费（排序/筛选表达式 + DTO 计算属性）口径一致；改配置表由 ConfigParameterService 写操作即时刷新，无需重启
    var configParamService = scope.ServiceProvider.GetRequiredService<IConfigParameterService>();
    var configMap = await configParamService.GetConfigMapAsync("MaterialPlanTolerance");
    MaterialPlanToleranceProvider.Apply(configMap.GetValueOrDefault("InputConsistencyTolerance"),
        configMap.GetValueOrDefault("GapMinWeight"));

    // 2026-12-16 新增静态快照配置（保存配置表时由 ConfigParameterService 即时刷新）
    ProductionRecordPhotoLimits.ApplyConfig(await configParamService.GetConfigMapAsync(ProductionRecordPhotoLimits.ConfigCategory));
    RepairOrderPhotoLimits.ApplyConfig(await configParamService.GetConfigMapAsync(EquipmentThresholdKeys.Category));
    EquipmentDefaults.ApplyConfig(await configParamService.GetConfigMapAsync(EquipmentThresholdKeys.Category));
    WarehouseCompletionHelper.ApplyConfig(await configParamService.GetConfigMapAsync(WarehouseThresholdKeys.Category));
    ShiftHelper.ApplyConfig(await configParamService.GetConfigMapAsync(ShiftThresholdKeys.Category));
    ContractWeightLimits.ApplyConfig(await configParamService.GetConfigMapAsync(ContractWeightLimits.Category));

    // 打印标题静态快照（「系统-打印配置」：统一前缀 + 细类覆盖），保存配置时由 PrintTitleConfigService 即时刷新
    var printTitleConfigService = scope.ServiceProvider.GetRequiredService<IPrintTitleConfigService>();
    await printTitleConfigService.RefreshSnapshotAsync();

    // 生产模式显示名注册表注入 ProcessKeys（配置表优先、规范中文兜底），
    // 让存储层直接存配置显示名（如「荒抛检」「LG60」「拉机」）的比较/归一失效问题不再出现；
    // 配置保存/删除/数据工具导入后由 ProcessDefinitionService / DataImportService 即时重建
    var processDefService = scope.ServiceProvider.GetRequiredService<IProcessDefinitionService>();
    await processDefService.GetProcessNameMapAsync();

    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    logger.LogInformation("读模型刷新已移除，使用实时查询模式");
}

// ========== 中间件配置 ==========
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// 启用 Hangfire 面板（必须在 UseHangfireServer 之后）
app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = new[] { new HangfireCustomBasicAuthorizationFilter() }
});

// ========== 注册定时任务（必须在 UseHangfireDashboard 之后） ==========
// 使用 IApplicationBuilder 的扩展方法注册定时任务
var jobOptions = new RecurringJobOptions
{
    TimeZone = TimeZoneInfo.Local
};

// 使用 BackgroundJob 的静态方法需要先确保 JobStorage 已初始化
// 通过 IApplicationBuilder 的 ApplicationServices 获取服务
var recurringJobManager = app.Services.GetRequiredService<IRecurringJobManager>();

recurringJobManager.AddOrUpdate<HangfireJobService>(
    "cleanup-old-notifications",
    service => service.CleanupOldNotificationsJob(),
    "0 2 * * *");  // 每天凌晨2点执行

// 附件过期清理：每天凌晨 3:10 执行（避开 2:00 的通知清理）
// 保留年限见「系统参数」分类 AttachmentRetention（生产记录/检验记录/巡检默认 1 年，自检反馈默认 5 年）
recurringJobManager.AddOrUpdate<HangfireJobService>(
    "cleanup-expired-attachments",
    service => service.CleanupExpiredAttachmentsJob(),
    "10 3 * * *");

// 登录日志过期清理：每天 03:40 执行，保留最近 365 天
recurringJobManager.AddOrUpdate<HangfireJobService>(
    "cleanup-old-login-logs",
    service => service.CleanupOldLoginLogsJob(),
    "40 3 * * *");

// 操作日志过期清理：每天 03:50 执行，保留最近 365 天
recurringJobManager.AddOrUpdate<HangfireJobService>(
    "cleanup-old-operation-logs",
    service => service.CleanupOldOperationLogsJob(),
    "50 3 * * *");

// 全项目数据更新兜底任务：中午 11:55 + 晚上 23:55 各一次
// 重建所有物化读模型（工单执行/订单列表/用料计划总览）+ 失效派生缓存，
// 修复增量刷新漏网（如 DataExchange Excel 导入直写 DbContext 无刷新）导致的读模型过期。
recurringJobManager.AddOrUpdate<HangfireJobService>(
    "full-project-data-refresh-noon",
    service => service.FullProjectDataRefreshJob(),
    "55 11 * * *");

recurringJobManager.AddOrUpdate<HangfireJobService>(
    "full-project-data-refresh-midnight",
    service => service.FullProjectDataRefreshJob(),
    "55 23 * * *");

// 工作日历窗口续期：每月 1 日 04:20 补齐「今日 +12 个月」内的自然日（默认周日休息），
// 保证工期按工作日折算的前瞻窗口始终完整；表内已有记录不覆盖用户调整。
recurringJobManager.AddOrUpdate<HangfireJobService>(
    "work-calendar-topup",
    service => service.TopUpWorkCalendarJob(),
    "20 4 1 * *");

// 开发环境不启用 HTTPS 重定向（API 仅 HTTP 端口时避免预检请求重定向导致 CORS 失败）
if (app.Environment.IsProduction())
{
    app.UseHttpsRedirection();
}
app.UseCors("AllowBlazor");

// Use custom middleware
app.UseMiddleware<ExceptionMiddleware>();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// 健康检查端点：匿名可访问（部署脚本在服务刚起来、尚无 token 时就要能探活）。
// 只回报状态与各项耗时，不暴露连接串等敏感信息。
app.MapHealthChecks("/api/health", new HealthCheckOptions
{
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = e.Value.Duration.TotalMilliseconds,
                description = e.Value.Description
            })
        });
    }
});

app.Run();