namespace MES.Services.Quality;

/// <summary>
/// 扫码链质量服务 — 「巡检」「自检反馈」的扫码入口包装。
///
/// 只做三件事：补全巡检人/反馈人（客户端所选优先，未提供时按登录账号解析）、固化数据来源为 SCAN、
/// 转发到质量模块既有服务，避免扫码链污染质量模块的业务逻辑与角色档（质量服务仍受 QualityView/Edit 保护）。
/// </summary>
public class ScanQualityService : IScanQualityService
{
    /// <summary>扫码报工数据来源标记（与质量模块 MANUAL 区分）</summary>
    private const string ScanDataSource = "SCAN";

    private readonly IInspectionPatrolService _patrolService;
    private readonly INonconformingFeedbackService _feedbackService;
    private readonly IColdRollDrawFirstInspectionService _firstInspectionService;
    private readonly IEmployeeService _employeeService;
    private readonly ICurrentUser _currentUser;

    public ScanQualityService(
        IInspectionPatrolService patrolService,
        INonconformingFeedbackService feedbackService,
        IColdRollDrawFirstInspectionService firstInspectionService,
        IEmployeeService employeeService,
        ICurrentUser currentUser)
    {
        _patrolService = patrolService;
        _feedbackService = feedbackService;
        _firstInspectionService = firstInspectionService;
        _employeeService = employeeService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// 登录名 → 员工真实姓名。扫码员工账号的用户名即员工工号（见 EmployeeService.SyncAccountsAsync），
    /// 查不到档案（如管理员代录）时回退登录名，保证「巡检人」永不为空。
    /// </summary>
    public async Task<string> GetCurrentOperatorNameAsync()
    {
        var loginName = _currentUser.GetUserName();
        var employee = await _employeeService.GetByCodeAsync(loginName);
        return string.IsNullOrWhiteSpace(employee?.Name) ? loginName : employee!.Name;
    }

    // ========== 巡检 ==========

    public Task<List<InspectionPatrolDto>> GetPatrolsByKeyAsync(string batchNo, int processGroupId, string sectionName)
        => _patrolService.GetByKeyAsync(batchNo, processGroupId, sectionName);

    public Task<InspectionPatrolDto?> GetPatrolAsync(int id) => _patrolService.GetByIdAsync(id);

    public async Task<InspectionPatrolDto> CreatePatrolAsync(CreateInspectionPatrolRequest request)
    {
        // 巡检人必填且可更换（扫码人员步骤所选）：优先采用客户端所选巡检人，
        // 仅未提供时回退登录账号对应员工，避免把登录邮箱等非员工值写进巡检人（2026-12-12 修复）。
        if (string.IsNullOrWhiteSpace(request.Inspector))
            request.Inspector = await GetCurrentOperatorNameAsync();
        request.DataSource = ScanDataSource;
        return await _patrolService.CreateAsync(request);
    }

    public Task<InspectionPatrolAttachmentDto> AddPatrolAttachmentAsync(
        int patrolId, string photoType, Stream content, string fileName, string contentType)
        => _patrolService.AddAttachmentAsync(patrolId, photoType, content, fileName, contentType);

    public Task<AttachmentContent?> GetPatrolAttachmentContentAsync(int patrolId, int attachmentId)
        => _patrolService.GetAttachmentContentAsync(patrolId, attachmentId);

    public Task DeletePatrolAttachmentAsync(int patrolId, int attachmentId)
        => _patrolService.DeleteAttachmentAsync(patrolId, attachmentId);

    public Task<InspectionPatrolLookupResultDto?> LookupPatrolBatchAsync(string batchNo)
        => _patrolService.LookupBatchAsync(batchNo);

    public Task<InspectionPatrolPositionOptionsDto> GetPatrolPositionOptionsAsync()
        => _patrolService.GetPositionOptionsAsync();

    // ========== 自检反馈 ==========

    public async Task<NonconformingFeedbackDto> CreateFeedbackAsync(CreateNonconformingFeedbackRequest request)
    {
        // 自检无「操作人/设备」步骤：反馈人取客户端传入的登录显示名（员工账号即员工姓名），
        // 仅未提供时回退服务端解析结果，避免无员工档案账号把登录邮箱写成反馈人。
        if (string.IsNullOrWhiteSpace(request.Reporter))
            request.Reporter = await GetCurrentOperatorNameAsync();
        request.DataSource = ScanDataSource;
        return await _feedbackService.CreateAsync(request);
    }

    public Task<NonconformingFeedbackAttachmentDto> AddFeedbackAttachmentAsync(
        int feedbackId, Stream content, string fileName, string contentType)
        => _feedbackService.AddAttachmentAsync(feedbackId, content, fileName, contentType);

    public Task<AttachmentContent?> GetFeedbackAttachmentContentAsync(int feedbackId, int attachmentId)
        => _feedbackService.GetAttachmentContentAsync(feedbackId, attachmentId);

    public Task DeleteFeedbackAttachmentAsync(int feedbackId, int attachmentId)
        => _feedbackService.DeleteAttachmentAsync(feedbackId, attachmentId);

    public Task<NonconformingFeedbackLookupResultDto?> LookupFeedbackBatchAsync(string batchNo)
        => _feedbackService.LookupBatchAsync(batchNo);

    // ========== 轧拉首检 ==========

    public Task<ColdRollDrawFirstInspectionLookupResultDto?> LookupFirstInspectionBatchAsync(string batchNo)
        => _firstInspectionService.LookupBatchAsync(batchNo);

    public async Task<ColdRollDrawFirstInspectionDto> CreateFirstInspectionAsync(CreateColdRollDrawFirstInspectionRequest request)
    {
        // 操作人取客户端所选员工（扫码员工步骤）；仅未提供时回退服务端解析结果
        if (string.IsNullOrWhiteSpace(request.Operator))
            request.Operator = await GetCurrentOperatorNameAsync();
        request.DataSource = ScanDataSource;
        return await _firstInspectionService.CreateAsync(request);
    }

    public Task<ColdRollDrawFirstInspectionAttachmentDto> AddFirstInspectionAttachmentAsync(
        int firstInspectionId, Stream content, string fileName, string contentType)
        => _firstInspectionService.AddAttachmentAsync(firstInspectionId, content, fileName, contentType);

    public Task<AttachmentContent?> GetFirstInspectionAttachmentContentAsync(int firstInspectionId, int attachmentId)
        => _firstInspectionService.GetAttachmentContentAsync(firstInspectionId, attachmentId);

    public Task DeleteFirstInspectionAttachmentAsync(int firstInspectionId, int attachmentId)
        => _firstInspectionService.DeleteAttachmentAsync(firstInspectionId, attachmentId);
}
