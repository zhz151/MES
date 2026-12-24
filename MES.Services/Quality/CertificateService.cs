using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Warehouse;
using MES.Services.Helpers;
using System.Reflection;
using System.Text.RegularExpressions;

namespace MES.Services.Quality;

/// <summary>
/// 质量证明书服务实现
/// </summary>
public class CertificateService : ICertificateService
{
    private readonly AppDbContext _context;
    private readonly ILogger<CertificateService> _logger;
    private readonly ICertificatePrintSettingService _printSettingService;
    private readonly ICertificatePrintColumnDefinitionService _printColumnService;
    private readonly IWebHostEnvironment _env;
    private readonly INumberingRuleConfigService? _numberingRuleService;

    public CertificateService(AppDbContext context, ILogger<CertificateService> logger,
        ICertificatePrintSettingService printSettingService,
        ICertificatePrintColumnDefinitionService printColumnService,
        IWebHostEnvironment env,
        INumberingRuleConfigService? numberingRuleService = null)
    {
        _context = context;
        _logger = logger;
        _printSettingService = printSettingService;
        _printColumnService = printColumnService;
        _env = env;
        _numberingRuleService = numberingRuleService;
    }

    public async Task<PagedResult<CertificateDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.Certificates
            .AsNoTracking()
            .AsQueryable();

        // 关键词搜索
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(c =>
                c.CertificateNo.Contains(kw) ||
                (c.OrderNo != null && c.OrderNo.Contains(kw)) ||
                (c.WorkOrderNo != null && c.WorkOrderNo.Contains(kw)) ||
                (c.CustomerName != null && c.CustomerName.Contains(kw)) ||
                (c.ProductStandard != null && c.ProductStandard.Contains(kw)) ||
                (c.ProductName != null && c.ProductName.Contains(kw)) ||
                (c.DeliveryStatus != null && c.DeliveryStatus.Contains(kw)) ||
                (c.DeliveryStateAppendix != null && c.DeliveryStateAppendix.Contains(kw)));
        }

        // ExcelFilter 筛选
        if (query.Filters?.Count > 0)
        {
            foreach (var filter in query.Filters)
            {
                if (string.IsNullOrWhiteSpace(filter.Value)) continue;
                switch (filter.Field.ToLower())
                {
                    case "certificateno":
                        queryable = queryable.Where(c => c.CertificateNo.Contains(filter.Value));
                        break;
                    case "orderno":
                        queryable = queryable.Where(c => c.OrderNo != null && c.OrderNo.Contains(filter.Value));
                        break;
                    case "workorderno":
                        queryable = queryable.Where(c => c.WorkOrderNo != null && c.WorkOrderNo.Contains(filter.Value));
                        break;
                    case "customername":
                        queryable = queryable.Where(c => c.CustomerName != null && c.CustomerName.Contains(filter.Value));
                        break;
                    case "productstandard":
                        queryable = queryable.Where(c => c.ProductStandard != null && c.ProductStandard.Contains(filter.Value));
                        break;
                    case "productname":
                        queryable = queryable.Where(c => c.ProductName != null && c.ProductName.Contains(filter.Value));
                        break;
                    case "deliverystatus":
                        queryable = queryable.Where(c => c.DeliveryStatus != null && c.DeliveryStatus.Contains(filter.Value));
                        break;
                    case "deliverystateappendix":
                        queryable = queryable.Where(c => c.DeliveryStateAppendix != null && c.DeliveryStateAppendix.Contains(filter.Value));
                        break;
                }
            }
        }

        // 排序
        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "issuedate" : query.SortBy.ToLower();
        queryable = (sortBy, query.IsDescending) switch
        {
            ("certificateno", false) => queryable.OrderBy(c => c.CertificateNo),
            ("certificateno", true) => queryable.OrderByDescending(c => c.CertificateNo),
            ("orderno", false) => queryable.OrderBy(c => c.OrderNo ?? ""),
            ("orderno", true) => queryable.OrderByDescending(c => c.OrderNo ?? ""),
            ("workorderno", false) => queryable.OrderBy(c => c.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(c => c.WorkOrderNo ?? ""),
            ("customername", false) => queryable.OrderBy(c => c.CustomerName ?? ""),
            ("customername", true) => queryable.OrderByDescending(c => c.CustomerName ?? ""),
            ("productstandard", false) => queryable.OrderBy(c => c.ProductStandard ?? ""),
            ("productstandard", true) => queryable.OrderByDescending(c => c.ProductStandard ?? ""),
            ("productname", false) => queryable.OrderBy(c => c.ProductName ?? ""),
            ("productname", true) => queryable.OrderByDescending(c => c.ProductName ?? ""),
            ("deliverystatus", false) => queryable.OrderBy(c => c.DeliveryStatus ?? ""),
            ("deliverystatus", true) => queryable.OrderByDescending(c => c.DeliveryStatus ?? ""),
            ("deliverystateappendix", false) => queryable.OrderBy(c => c.DeliveryStateAppendix ?? ""),
            ("deliverystateappendix", true) => queryable.OrderByDescending(c => c.DeliveryStateAppendix ?? ""),
            ("issuedate", false) => queryable.OrderBy(c => c.IssueDate),
            ("issuedate", true) => queryable.OrderByDescending(c => c.IssueDate),
            _ => queryable.OrderByDescending(c => c.IssueDate)
        };

        var totalCount = await queryable.CountAsync();
        var projectedItems = await queryable
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(c => new
            {
                c.Id,
                c.CertificateNo,
                c.IssueDate,
                c.OrderNo,
                c.WorkOrderNo,
                c.CustomerName,
                c.ProductStandard,
                c.ProductName,
                DeliveryStatus = c.DeliveryStatus,
                c.DeliveryStateAppendix,
                c.Remark,
                c.CreatedTime,
                c.UpdatedTime,
                c.CreatedBy,
                c.UpdatedBy
            })
            .ToListAsync();

        var items = projectedItems.Select(c => new CertificateDto
        {
            Id = c.Id,
            CertificateNo = c.CertificateNo,
            IssueDate = c.IssueDate,
            OrderNo = c.OrderNo,
            WorkOrderNo = c.WorkOrderNo,
            CustomerName = c.CustomerName,
            ProductStandard = c.ProductStandard,
            ProductName = c.ProductName,
            DeliveryStatus = Enum.TryParse<DeliveryState>(c.DeliveryStatus, out var ds) ? ds : null,
            DeliveryStateAppendix = c.DeliveryStateAppendix,
            Remark = c.Remark,
            CreatedTime = c.CreatedTime.DateTime,
            CreatedBy = c.CreatedBy,
            UpdatedTime = c.UpdatedTime.DateTime,
            UpdatedBy = c.UpdatedBy
        }).ToList();

        return new PagedResult<CertificateDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<CertificateDetailDto?> GetByIdAsync(int id)
    {
        var projected = await _context.Certificates
            .AsNoTracking()
            .Include(c => c.Items.OrderBy(i => i.SeqNo))
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.Id,
                c.CertificateNo,
                c.IssueDate,
                c.OrderNo,
                c.WorkOrderNo,
                c.CustomerName,
                c.ProductStandard,
                c.ProductName,
                DeliveryStatus = c.DeliveryStatus,
                c.DeliveryStateAppendix,
                c.Remark,
                Items = c.Items.Select(i => new CertificateItemDto
                {
                    Id = i.Id,
                    SeqNo = i.SeqNo,
                    InventoryBatchNo = i.InventoryBatchNo,
                    ProductionBatchNo = i.ProductionBatchNo,
                    HeatNo = i.HeatNo,
                    SteelGrade = i.SteelGrade,
                    Specification = i.Specification,
                    LengthDesc = i.LengthDesc,
                    Quantity = i.Quantity,
                    Meters = i.Meters,
                    Weight = i.Weight,
                    ChemC = i.ChemC,
                    ChemSi = i.ChemSi,
                    ChemMn = i.ChemMn,
                    ChemP = i.ChemP,
                    ChemS = i.ChemS,
                    ChemNi = i.ChemNi,
                    ChemCr = i.ChemCr,
                    ChemMo = i.ChemMo,
                    ChemCu = i.ChemCu,
                    ChemN = i.ChemN,
                    ChemNb = i.ChemNb,
                    ChemTi = i.ChemTi,
                    ChemFe = i.ChemFe,
                    ChemAl = i.ChemAl,
                    ChemW = i.ChemW,
                    ChemV = i.ChemV,
                    ChemPREN = i.ChemPREN,
                    InspPMI = i.InspPMI,
                    InspVisual = i.InspVisual,
                    InspDimension = i.InspDimension,
                    InspEndoscopy = i.InspEndoscopy,
                    InspHydro = i.InspHydro,
                    InspUnderwaterPneumatic = i.InspUnderwaterPneumatic,
                    InspEddyCurrent = i.InspEddyCurrent,
                    InspUltrasonic = i.InspUltrasonic,
                    InspPortDye = i.InspPortDye,
                    TensileStrength_1 = i.TensileStrength_1,
                    TensileStrength_2 = i.TensileStrength_2,
                    YieldRp02_1 = i.YieldRp02_1,
                    YieldRp02_2 = i.YieldRp02_2,
                    YieldRp10_1 = i.YieldRp10_1,
                    YieldRp10_2 = i.YieldRp10_2,
                    Elongation_1 = i.Elongation_1,
                    Elongation_2 = i.Elongation_2,
                    Hardness_1 = i.Hardness_1,
                    Hardness_2 = i.Hardness_2,
                    GrainSize_1 = i.GrainSize_1,
                    GrainSize_2 = i.GrainSize_2,
                    FerriteContent_1 = i.FerriteContent_1,
                    FerriteContent_2 = i.FerriteContent_2,
                    FlaringResult = i.FlaringResult,
                    FlatteningResult = i.FlatteningResult,
                    IntergranularResult = i.IntergranularResult,
                    PittingResult = i.PittingResult
                }).ToList()
            })
            .FirstOrDefaultAsync();

        if (projected == null) return null;

        return new CertificateDetailDto
        {
            Id = projected.Id,
            CertificateNo = projected.CertificateNo,
            IssueDate = projected.IssueDate,
            OrderNo = projected.OrderNo,
            WorkOrderNo = projected.WorkOrderNo,
            CustomerName = projected.CustomerName,
            ProductStandard = projected.ProductStandard,
            ProductName = projected.ProductName,
            DeliveryStatus = Enum.TryParse<DeliveryState>(projected.DeliveryStatus, out var ds) ? ds : null,
            DeliveryStateAppendix = projected.DeliveryStateAppendix,
            Remark = projected.Remark,
            Items = projected.Items
        };
    }

    public async Task<CertificateDetailDto> CreateAsync(CertificateCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.OrderNo))
            throw new BusinessException("订单号不能为空");

        if (request.Items.Count == 0)
            throw new BusinessException("请至少提供一个证书子项");

        // 生成质保书编号（ZBS-yyMM-流水）
        var certificateNo = await GetNextCertificateNoAsync();

        var entity = new Certificate
        {
            CertificateNo = certificateNo,
            IssueDate = request.IssueDate?.Date ?? DateTime.UtcNow,
            OrderNo = request.OrderNo.Trim(),
            WorkOrderNo = CleanText(request.WorkOrderNo),
            CustomerName = request.CustomerName,
            ProductStandard = request.ProductStandard,
            ProductName = request.ProductName,
            DeliveryStatus = request.DeliveryStatus?.ToString(),
            DeliveryStateAppendix = request.DeliveryStateAppendix,
            Remark = request.Remark,
        };

        // 如果 ProductName 未设置，通过 ProductStandard 从 StandardRegister 自动填充
        if (string.IsNullOrWhiteSpace(request.ProductName)
            && !string.IsNullOrWhiteSpace(request.ProductStandard))
        {
            entity.ProductName = await ResolveProductNameAsync(request.ProductStandard);
        }

        // 直接使用前端传入的子项完整数据（含检查数据），保持 SeqNo 与前端一致
        entity.Items = request.Items.Select(dto => new CertificateItem
        {
            SeqNo = dto.SeqNo,
            InventoryBatchNo = dto.InventoryBatchNo,
            ProductionBatchNo = dto.ProductionBatchNo,
            HeatNo = dto.HeatNo,
            SteelGrade = dto.SteelGrade,
            Specification = dto.Specification,
            LengthDesc = dto.LengthDesc,
            Quantity = dto.Quantity,
            Meters = dto.Meters,
            Weight = dto.Weight,
            ChemC = dto.ChemC,
            ChemSi = dto.ChemSi,
            ChemMn = dto.ChemMn,
            ChemP = dto.ChemP,
            ChemS = dto.ChemS,
            ChemNi = dto.ChemNi,
            ChemCr = dto.ChemCr,
            ChemMo = dto.ChemMo,
            ChemCu = dto.ChemCu,
            ChemN = dto.ChemN,
            ChemNb = dto.ChemNb,
            ChemTi = dto.ChemTi,
            ChemFe = dto.ChemFe,
            ChemAl = dto.ChemAl,
            ChemW = dto.ChemW,
            ChemV = dto.ChemV,
            ChemPREN = dto.ChemPREN,
            InspPMI = dto.InspPMI,
            InspVisual = dto.InspVisual,
            InspDimension = dto.InspDimension,
            InspEndoscopy = dto.InspEndoscopy,
            InspHydro = dto.InspHydro,
            InspUnderwaterPneumatic = dto.InspUnderwaterPneumatic,
            InspEddyCurrent = dto.InspEddyCurrent,
            InspUltrasonic = dto.InspUltrasonic,
            InspPortDye = dto.InspPortDye,
            TensileStrength_1 = dto.TensileStrength_1,
            TensileStrength_2 = dto.TensileStrength_2,
            YieldRp02_1 = dto.YieldRp02_1,
            YieldRp02_2 = dto.YieldRp02_2,
            YieldRp10_1 = dto.YieldRp10_1,
            YieldRp10_2 = dto.YieldRp10_2,
            Elongation_1 = dto.Elongation_1,
            Elongation_2 = dto.Elongation_2,
            Hardness_1 = dto.Hardness_1,
            Hardness_2 = dto.Hardness_2,
            GrainSize_1 = dto.GrainSize_1,
            GrainSize_2 = dto.GrainSize_2,
            FerriteContent_1 = dto.FerriteContent_1,
            FerriteContent_2 = dto.FerriteContent_2,
            FlaringResult = dto.FlaringResult,
            FlatteningResult = dto.FlatteningResult,
            IntergranularResult = dto.IntergranularResult,
            PittingResult = dto.PittingResult
        }).ToList();

        _context.Certificates.Add(entity);
        await _context.SaveChangesAsync();

        _logger.LogInformation("创建质保书成功: {CertificateNo}", certificateNo);

        // 重新查询返回完整 DTO
        return (await GetByIdAsync(entity.Id))!;
    }

    public async Task<CertificateDetailDto> UpdateAsync(int id, CertificateUpdateRequest request)
    {
        var entity = await _context.Certificates
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new BusinessException("质保书不存在");

        // 更新头字段
        if (request.IssueDate.HasValue)
            entity.IssueDate = request.IssueDate.Value.Date;
        entity.CustomerName = request.CustomerName;
        entity.ProductStandard = request.ProductStandard;
        entity.ProductName = request.ProductName;
        entity.DeliveryStatus = request.DeliveryStatus?.ToString();
        entity.DeliveryStateAppendix = request.DeliveryStateAppendix;
        entity.Remark = request.Remark;

        // 更新子项（增/删/改）
        if (request.Items != null)
        {
            var incomingIds = request.Items.Where(i => i.Id.HasValue).Select(i => i.Id!.Value).ToHashSet();
            var toRemove = entity.Items.Where(i => !incomingIds.Contains(i.Id)).ToList();

            _context.CertificateItems.RemoveRange(toRemove);

            foreach (var itemDto in request.Items)
            {
                if (itemDto.Id.HasValue)
                {
                    var existing = entity.Items.FirstOrDefault(i => i.Id == itemDto.Id.Value);
                    if (existing != null)
                    {
                        MapItemUpdate(existing, itemDto);
                    }
                }
                else
                {
                    var newItem = new CertificateItem { CertificateId = id };
                    MapItemUpdate(newItem, itemDto);
                    entity.Items.Add(newItem);
                }
            }
        }

        await _context.SaveChangesAsync();

        return (await GetByIdAsync(id))!;
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.Certificates
            .FirstOrDefaultAsync(c => c.Id == id)
            ?? throw new BusinessException("质保书不存在");

        _context.Certificates.Remove(entity);
        await _context.SaveChangesAsync();
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var certs = await _context.Certificates
            .AsNoTracking()
            .Select(c => new
            {
                c.CertificateNo,
                c.OrderNo,
                c.WorkOrderNo,
                c.CustomerName,
                c.ProductStandard,
                c.ProductName,
                c.DeliveryStatus,
                c.DeliveryStateAppendix,
                c.IssueDate,
                c.CreatedBy,
                c.CreatedTime,
                c.UpdatedBy,
                c.UpdatedTime
            })
            .Distinct()
            .ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["certificateNo"] = certs.Select(c => c.CertificateNo).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["orderNo"] = certs.Select(c => c.OrderNo).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["workOrderNo"] = certs.Select(c => c.WorkOrderNo).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["customerName"] = certs.Select(c => c.CustomerName).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["productStandard"] = certs.Select(c => c.ProductStandard).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["productName"] = certs.Select(c => c.ProductName).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["deliveryStatus"] = certs.Select(c => c.DeliveryStatus).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["deliveryStateAppendix"] = certs.Select(c => c.DeliveryStateAppendix).Where(v => !string.IsNullOrEmpty(v)).Distinct().Take(200).Cast<string>().ToList(),
            ["issueDate"] = certs.Select(c => c.IssueDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList(),
            ["createdBy"] = certs.Select(c => c.CreatedBy).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).Cast<string>().ToList(),
            ["createdTime"] = certs.Select(c => c.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(v => v).ToList(),
            ["updatedBy"] = certs.Select(c => c.UpdatedBy).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).Cast<string>().ToList(),
            ["updatedTime"] = certs.Select(c => c.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(v => v).ToList()
        };
    }

    public async Task<string> GetNextCertificateNoAsync()
    {
        // 编号格式由「系统-单据编号规则」决定（默认 ZBS-{yyMM}-{流水}，按月全局流水）
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.Certificate);
        var prefix = rule.BuildPrefix(DateTime.Now);
        var existingNos = await _context.Certificates
            .AsNoTracking()
            .Where(c => c.CertificateNo.StartsWith(prefix))
            .Select(c => c.CertificateNo)
            .ToListAsync();

        var seqDigits = rule.SeqDigits;
        var maxSeq = DocumentNumberHelper.ComputeMaxSequence(existingNos, prefix, seqDigits);
        return DocumentNumberHelper.FormatSequence(prefix, maxSeq + 1, seqDigits);
    }

    public async Task<byte[]> PrintFileAsync(CertificatePrintRequest request)
    {
        if (request.Ids == null || request.Ids.Length == 0)
            throw new BusinessException("请选择要打印的质量证明书");

        // 按 Id 集合查质保书（含子项，按 SeqNo 排序）
        var certificates = await _context.Certificates
            .AsNoTracking()
            .Include(c => c.Items.OrderBy(i => i.SeqNo))
            .Where(c => request.Ids.Contains(c.Id))
            .ToListAsync();

        if (certificates.Count == 0)
            throw new BusinessException("未找到选中的质量证明书");

        // 读取打印配置（页眉/页脚/字体，配置表优先，缺失回退默认）
        var settings = await _printSettingService.GetSettingMapAsync();

        // 读取 Logo 图片（相对后端 wwwroot），文件不存在或读取异常时优雅降级（不显示 Logo）
        byte[]? logoBytes = null;
        var logoPath = settings.TryGetValue(CertificatePrintKeys.CompanyLogoPath, out var lp) && !string.IsNullOrWhiteSpace(lp)
            ? lp
            : "images/certificate-logo.png";
        try
        {
            var webRoot = _env.WebRootPath;
            if (!string.IsNullOrEmpty(webRoot))
            {
                var fullPath = Path.Combine(webRoot, logoPath.TrimStart('/'));
                if (File.Exists(fullPath))
                    logoBytes = await File.ReadAllBytesAsync(fullPath);
            }
        }
        catch (Exception ex)
        {
            // Logo 缺失/读取失败不阻断打印，仅记日志
            _logger.LogWarning(ex, "质量证明书 Logo 读取失败，已降级：{Path}", logoPath);
        }

        // 加载标准上下文小表（全量），用于各表「标准值」行：牌号映射+化学成分（化学成分表）、牌号物理性能+子标准速览（检验检测表）；无数据时对应单元格为空
        var gradeMappings = await _context.StandardGradeMappings.AsNoTracking().ToListAsync();
        var chemicalCompositions = await _context.GradeChemicalCompositions.AsNoTracking().ToListAsync();
        var gradePhysicalProperties = await _context.GradePhysicalProperties.AsNoTracking().ToListAsync();
        var subStandardQuickViews = await _context.SubStandardQuickViews.AsNoTracking().ToListAsync();

        // 解析明细表列定义：内置默认列 + 数据库配置覆盖（显隐/顺序/权重/显示名），配置表空时全用默认
        var columnDefs = await ResolvePrintColumnDefsAsync();

        return CertificatePrintHelper.GeneratePdf(certificates, settings, logoBytes,
            gradeMappings, chemicalCompositions, gradePhysicalProperties, subStandardQuickViews, columnDefs);
    }

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    public Task<byte[]> PrintCertificateListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        // 打印选中列表：列表显示模式（内容自适应列宽 + 整页宽度铺满 + 数据居中 + 表头行数不限）
        // 质量证明书列表打印已纳入「系统-打印配置」列表打印类（list.certificate），走细类配置标题
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns,
            autoWidth: true, alignCenter: true, headerMaxLines: 0);
        return Task.FromResult(pdfBytes);
    }

    /// <summary>
    /// 解析打印明细表列定义：内置默认列 + 数据库配置覆盖（锚点 BlockKey+FieldKey，配置表优先）。
    /// 配置表为空（尚未种子/无配置）时全用默认列，打印不受影响。
    /// </summary>
    private async Task<List<CertificatePrintColumnDef>> ResolvePrintColumnDefsAsync()
    {
        var defaults = CertificatePrintHelper.GetDefaultColumnDefs();
        var configMap = await _printColumnService.GetConfigMapAsync();
        if (configMap.Count == 0) return defaults;

        return defaults.Select(d =>
        {
            if (configMap.TryGetValue($"{d.BlockKey}|{d.Key}", out var cfg))
            {
                return new CertificatePrintColumnDef
                {
                    BlockKey = d.BlockKey,
                    Key = d.Key,
                    Label = cfg.Label,
                    LabelEn = cfg.LabelEn,
                    ShowLabelZh = cfg.ShowLabelZh,
                    ShowLabelEn = cfg.ShowLabelEn,
                    ColumnIndex = cfg.ColumnIndex,
                    ColumnWeight = cfg.ColumnWeight
                };
            }
            return d;
        }).ToList();
    }

    public async Task<List<CertificateItemDto>> AutoFillInspectionDataAsync(List<AutoFillInspectionItem> items)
    {
        if (items.Count == 0) return new List<CertificateItemDto>();

        // 收集去重的查询 Key
        var heatNos = items.Where(i => !string.IsNullOrEmpty(i.HeatNo))
                           .Select(i => i.HeatNo!)
                           .Distinct()
                           .ToList();
        var batchNos = items.Where(i => !string.IsNullOrEmpty(i.ProductionBatchNo))
                            .Select(i => i.ProductionBatchNo!)
                            .Distinct()
                            .ToList();

        // 1. 查炉号登记中的化学成分（按炉号取最新登记记录）
        Dictionary<string, FurnaceRegistration>? furnMap = null;
        if (heatNos.Count > 0)
        {
            var furnRegs = await _context.Set<FurnaceRegistration>()
                .AsNoTracking()
                .Where(fr => heatNos.Contains(fr.FurnaceNumber))
                .GroupBy(fr => fr.FurnaceNumber)
                .Select(g => g.OrderByDescending(fr => fr.IncomingDate).First())
                .ToListAsync();
            furnMap = furnRegs.ToDictionary(f => f.FurnaceNumber, f => f, StringComparer.OrdinalIgnoreCase);
        }

        // 2. 查检验记录（按生产批号取每个工段的最新一条；不区分预/终检）
        Dictionary<string, List<QualityInspectionRecord>>? inspMap = null;
        if (batchNos.Count > 0)
        {
            var inspections = await _context.QualityInspectionRecords
                .AsNoTracking()
                .Where(fi => fi.ProductionBatchNo != null
                    && batchNos.Contains(fi.ProductionBatchNo))
                .GroupBy(fi => new { fi.ProductionBatchNo, fi.SectionName })
                .Select(g => g.OrderByDescending(fi => fi.InspectionDate).First())
                .ToListAsync();

            inspMap = inspections
                .GroupBy(fi => fi.ProductionBatchNo!)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        // 3. 查拉伸检验（按生产批号+试样号取最新）
        Dictionary<string, List<TensileTest>>? tensileMap = null;
        if (batchNos.Count > 0)
        {
            var tensileTests = await _context.Set<TensileTest>()
                .AsNoTracking()
                .Where(tt => batchNos.Contains(tt.ProductionBatchNo))
                .GroupBy(tt => new { tt.ProductionBatchNo, tt.SampleNo })
                .Select(g => g.OrderByDescending(tt => tt.InspectionDate).First())
                .ToListAsync();
            tensileMap = tensileTests
                .GroupBy(t => t.ProductionBatchNo)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        // 3b. 查硬度检验（按生产批号+试样号取最新）
        Dictionary<string, List<HardnessTest>>? hardnessMap = null;
        if (batchNos.Count > 0)
        {
            var hardnessTests = await _context.Set<HardnessTest>()
                .AsNoTracking()
                .Where(ht => batchNos.Contains(ht.ProductionBatchNo))
                .GroupBy(ht => new { ht.ProductionBatchNo, ht.SampleNo })
                .Select(g => g.OrderByDescending(ht => ht.InspectionDate).First())
                .ToListAsync();
            hardnessMap = hardnessTests
                .GroupBy(t => t.ProductionBatchNo)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        // 3c. 查晶粒度检验（按生产批号+试样号取最新）
        Dictionary<string, List<GrainSizeTest>>? grainSizeMap = null;
        if (batchNos.Count > 0)
        {
            var grainSizeTests = await _context.Set<GrainSizeTest>()
                .AsNoTracking()
                .Where(gt => batchNos.Contains(gt.ProductionBatchNo))
                .GroupBy(gt => new { gt.ProductionBatchNo, gt.SampleNo })
                .Select(g => g.OrderByDescending(gt => gt.InspectionDate).First())
                .ToListAsync();
            grainSizeMap = grainSizeTests
                .GroupBy(t => t.ProductionBatchNo)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        // 3d. 查扩口试验（按生产批号取最新）
        Dictionary<string, FlaringTest>? flaringMap = null;
        if (batchNos.Count > 0)
        {
            var flaringTests = await _context.Set<FlaringTest>()
                .AsNoTracking()
                .Where(ft => batchNos.Contains(ft.ProductionBatchNo))
                .GroupBy(ft => ft.ProductionBatchNo)
                .Select(g => g.OrderByDescending(ft => ft.InspectionDate).First())
                .ToListAsync();
            flaringMap = flaringTests.ToDictionary(t => t.ProductionBatchNo, t => t, StringComparer.OrdinalIgnoreCase);
        }

        // 3e. 查压扁试验（按生产批号取最新）
        Dictionary<string, FlatteningTest>? flatteningMap = null;
        if (batchNos.Count > 0)
        {
            var flatteningTests = await _context.Set<FlatteningTest>()
                .AsNoTracking()
                .Where(ft => batchNos.Contains(ft.ProductionBatchNo))
                .GroupBy(ft => ft.ProductionBatchNo)
                .Select(g => g.OrderByDescending(ft => ft.InspectionDate).First())
                .ToListAsync();
            flatteningMap = flatteningTests.ToDictionary(t => t.ProductionBatchNo, t => t, StringComparer.OrdinalIgnoreCase);
        }

        // 3f. 查晶间腐蚀试验（按生产批号取最新）
        Dictionary<string, IntergranularCorrosionTest>? intergranularMap = null;
        if (batchNos.Count > 0)
        {
            var intergranularTests = await _context.Set<IntergranularCorrosionTest>()
                .AsNoTracking()
                .Where(it => batchNos.Contains(it.ProductionBatchNo))
                .GroupBy(it => it.ProductionBatchNo)
                .Select(g => g.OrderByDescending(it => it.InspectionDate).First())
                .ToListAsync();
            intergranularMap = intergranularTests.ToDictionary(t => t.ProductionBatchNo, t => t, StringComparer.OrdinalIgnoreCase);
        }

        // 3g. 查金相检验（按生产批号+试样号取最新）
        Dictionary<string, List<MetallographicTest>>? metallographicMap = null;
        if (batchNos.Count > 0)
        {
            var metallographicTests = await _context.Set<MetallographicTest>()
                .AsNoTracking()
                .Where(mt => batchNos.Contains(mt.ProductionBatchNo))
                .GroupBy(mt => new { mt.ProductionBatchNo, mt.SampleNo })
                .Select(g => g.OrderByDescending(mt => mt.InspectionDate).First())
                .ToListAsync();
            metallographicMap = metallographicTests
                .GroupBy(t => t.ProductionBatchNo)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        // 3h. 查点腐蚀试验（按生产批号取最新）
        Dictionary<string, PittingCorrosionTest>? pittingMap = null;
        if (batchNos.Count > 0)
        {
            var pittingTests = await _context.Set<PittingCorrosionTest>()
                .AsNoTracking()
                .Where(pt => batchNos.Contains(pt.ProductionBatchNo))
                .GroupBy(pt => pt.ProductionBatchNo)
                .Select(g => g.OrderByDescending(pt => pt.InspectionDate).First())
                .ToListAsync();
            pittingMap = pittingTests.ToDictionary(t => t.ProductionBatchNo, t => t, StringComparer.OrdinalIgnoreCase);
        }

        // 4. 组装结果
        var result = new List<CertificateItemDto>();
        foreach (var item in items)
        {
            var dto = new CertificateItemDto
            {
                SeqNo = item.SeqNo,
                HeatNo = item.HeatNo,
                ProductionBatchNo = item.ProductionBatchNo
            };

            // 4a. 填充化学成分（按炉号匹配 FurnaceRegistration）
            if (!string.IsNullOrEmpty(item.HeatNo) && furnMap != null
                && furnMap.TryGetValue(item.HeatNo, out var furn))
            {
                dto.ChemC = furn.Carbon;
                dto.ChemSi = furn.Silicon;
                dto.ChemMn = furn.Manganese;
                dto.ChemP = furn.Phosphorus;
                dto.ChemS = furn.Sulfur;
                dto.ChemNi = furn.Nickel;
                dto.ChemCr = furn.Chromium;
                dto.ChemMo = furn.Molybdenum;
                dto.ChemCu = furn.Copper;
                dto.ChemN = furn.Nitrogen;
                dto.ChemNb = furn.Niobium;
                dto.ChemTi = furn.Titanium;
                dto.ChemFe = furn.Iron;
                dto.ChemAl = furn.Aluminum;
                dto.ChemW = furn.Tungsten;
                dto.ChemV = furn.Vanadium;
                dto.ChemPREN = furn.PREN;
            }

            // 4b. 填充成品检验（按生产批号匹配）
            // 表检+尺寸：忽略检验记录，固定「合格」
            dto.InspVisual = "合格";
            dto.InspDimension = "合格";
            // 其余 7 项：该批次存在该工段的关联检验记录即「合格」（不看检验结果）
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && inspMap != null
                && inspMap.TryGetValue(item.ProductionBatchNo, out var inspList))
            {
                foreach (var fi in inspList)
                {
                    var inspectionItem = InspectionItemDefs.ToSectionKey(fi.SectionName);
                    if (inspectionItem == null) continue;
                    switch (inspectionItem)
                    {
                        case SectionKeys.PMIInspection: dto.InspPMI = "合格"; break;
                        // 表检已在上面固定「合格」，记录不参与
                        case SectionKeys.Endoscopy: dto.InspEndoscopy = "合格"; break;
                        case SectionKeys.HydrostaticPressure: dto.InspHydro = "合格"; break;
                        case SectionKeys.UnderwaterPneumatic: dto.InspUnderwaterPneumatic = "合格"; break;
                        case SectionKeys.EddyCurrent: dto.InspEddyCurrent = "合格"; break;
                        case SectionKeys.Ultrasonic: dto.InspUltrasonic = "合格"; break;
                        case SectionKeys.PortColoring: dto.InspPortDye = "合格"; break;
                    }
                }
            }

            // 4c. 填充拉伸检验（按生产批号+试样号分别匹配 _1/_2）
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && tensileMap != null
                && tensileMap.TryGetValue(item.ProductionBatchNo, out var tensileList))
            {
                var sample1 = tensileList.FirstOrDefault(t => t.SampleNo == 1);
                var sample2 = tensileList.FirstOrDefault(t => t.SampleNo == 2);
                if (sample1 != null)
                {
                    dto.TensileStrength_1 = sample1.TensileStrength;
                    dto.YieldRp02_1 = sample1.YieldStrengthRp02;
                    dto.YieldRp10_1 = sample1.YieldStrengthRp1;
                    dto.Elongation_1 = sample1.Elongation;
                }
                if (sample2 != null)
                {
                    dto.TensileStrength_2 = sample2.TensileStrength;
                    dto.YieldRp02_2 = sample2.YieldStrengthRp02;
                    dto.YieldRp10_2 = sample2.YieldStrengthRp1;
                    dto.Elongation_2 = sample2.Elongation;
                }
            }

            // 4d. 填充硬度检验值（按生产批号+试样号分别匹配 _1/_2 取 HardnessValue）
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && hardnessMap != null
                && hardnessMap.TryGetValue(item.ProductionBatchNo, out var hardnessList))
            {
                var hSample1 = hardnessList.FirstOrDefault(h => h.SampleNo == 1);
                var hSample2 = hardnessList.FirstOrDefault(h => h.SampleNo == 2);
                if (hSample1 != null)
                    dto.Hardness_1 = hSample1.HardnessValue;
                if (hSample2 != null)
                    dto.Hardness_2 = hSample2.HardnessValue;
            }

            // 4e. 填充晶粒度检验值（按生产批号+试样号分别匹配 _1/_2 取 GrainSizeGrade）
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && grainSizeMap != null
                && grainSizeMap.TryGetValue(item.ProductionBatchNo, out var grainSizeList))
            {
                var gsSample1 = grainSizeList.FirstOrDefault(g => g.SampleNo == 1);
                var gsSample2 = grainSizeList.FirstOrDefault(g => g.SampleNo == 2);
                if (gsSample1 != null)
                    dto.GrainSize_1 = gsSample1.GrainSizeGrade;
                if (gsSample2 != null)
                    dto.GrainSize_2 = gsSample2.GrainSizeGrade;
            }

            // 4f. 填充扩口试验判定
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && flaringMap != null
                && flaringMap.TryGetValue(item.ProductionBatchNo, out var flaring))
            {
                dto.FlaringResult = flaring.Judgment;
            }

            // 4g. 填充压扁试验判定
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && flatteningMap != null
                && flatteningMap.TryGetValue(item.ProductionBatchNo, out var flattening))
            {
                dto.FlatteningResult = flattening.Judgment;
            }

            // 4h. 填充晶间腐蚀试验判定
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && intergranularMap != null
                && intergranularMap.TryGetValue(item.ProductionBatchNo, out var intergranular))
            {
                dto.IntergranularResult = intergranular.Judgment;
            }

            // 4i. 填充金相检验铁素体含量（按生产批号+试样号分别匹配 _1/_2）
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && metallographicMap != null
                && metallographicMap.TryGetValue(item.ProductionBatchNo, out var metallographicList))
            {
                var mSample1 = metallographicList.FirstOrDefault(m => m.SampleNo == 1);
                var mSample2 = metallographicList.FirstOrDefault(m => m.SampleNo == 2);
                // 若按 SampleNo 匹配不到，降级取列表中的记录（兼容 SampleNo 为 NULL 的情况）
                mSample1 ??= metallographicList.FirstOrDefault();
                dto.FerriteContent_1 = mSample1?.FerriteContent;
                if (mSample2 != null)
                    dto.FerriteContent_2 = mSample2.FerriteContent;
                else if (metallographicList.Count > 1)
                    dto.FerriteContent_2 = metallographicList.Last().FerriteContent;
            }

            // 4j. 填充点腐蚀试验判定
            if (!string.IsNullOrEmpty(item.ProductionBatchNo) && pittingMap != null
                && pittingMap.TryGetValue(item.ProductionBatchNo, out var pitting))
            {
                dto.PittingResult = pitting.Judgment;
            }

            result.Add(dto);
        }

        return result;
    }

    public async Task<PagedResult<CertificateInventoryCandidateDto>> GetInventoryCandidatesAsync(
        CertificateCandidateQueryParams query)
    {
        var rows = await LoadInventoryCandidateRowsAsync(query.InboundDateFrom, query.InboundDateTo);
        if (rows.Count == 0)
            return EmptyPaged<CertificateInventoryCandidateDto>(query);

        return FilterAndPage(rows, query, nameof(CertificateInventoryCandidateDto.InventoryBatchNo));
    }

    public async Task<PagedResult<CertificateOutboundCandidateDto>> GetOutboundCandidatesAsync(
        CertificateCandidateQueryParams query)
    {
        var rows = await LoadOutboundCandidateRowsAsync(query.OutboundDateFrom, query.OutboundDateTo);
        if (rows.Count == 0)
            return EmptyPaged<CertificateOutboundCandidateDto>(query);

        return FilterAndPage(rows, query, nameof(CertificateOutboundCandidateDto.OutboundDate));
    }

    public async Task<Dictionary<string, List<string>>> GetCandidateFilterContextsAsync(string sourceType)
    {
        var result = new Dictionary<string, List<string>>();
        if (string.Equals(sourceType, "Outbound", StringComparison.OrdinalIgnoreCase))
        {
            var rows = await LoadOutboundCandidateRowsAsync(null, null);
            if (rows.Count == 0) return result;

            result["InventoryBatchNo"] = DistinctFilterValues(rows.Select(r => r.InventoryBatchNo));
            result["OutboundType"] = DistinctFilterValues(rows.Select(r => r.OutboundType.ToString()));
            result["OrderMatch"] = DistinctFilterValues(rows.Select(r => r.OrderMatch?.ToString()));
            result["SalesOrderNo"] = DistinctFilterValues(rows.Select(r => r.SalesOrderNo));
            result["WorkOrderNo"] = DistinctFilterValues(rows.Select(r => r.WorkOrderNo));
            result["CustomerShortName"] = DistinctFilterValues(rows.Select(r => r.CustomerShortName));
            result["ProductionBatchNo"] = DistinctFilterValues(rows.Select(r => r.ProductionBatchNo));
            result["HeatNo"] = DistinctFilterValues(rows.Select(r => r.HeatNo));
            result["DeliveryStatus"] = DistinctFilterValues(rows.Select(r => r.DeliveryStatus?.ToString()));
            result["DeliveryStateAppendix"] = DistinctFilterValues(rows.Select(r => r.DeliveryStateAppendix));
            result["StandardGrade"] = DistinctFilterValues(rows.Select(r => r.StandardGrade));
            result["ProductStandard"] = DistinctFilterValues(rows.Select(r => r.ProductStandard));
            result["Specification"] = DistinctFilterValues(rows.Select(r => r.Specification));
            result["LengthStatus"] = DistinctFilterValues(rows.Select(r => r.LengthStatus?.ToString()));
        }
        else
        {
            var rows = await LoadInventoryCandidateRowsAsync(null, null);
            if (rows.Count == 0) return result;

            result["InventoryBatchNo"] = DistinctFilterValues(rows.Select(r => r.InventoryBatchNo));
            result["InboundSource"] = DistinctFilterValues(rows.Select(r => r.InboundSource));
            result["OrderMatch"] = DistinctFilterValues(rows.Select(r => r.OrderMatch?.ToString()));
            result["SalesOrderNo"] = DistinctFilterValues(rows.Select(r => r.SalesOrderNo));
            result["WorkOrderNo"] = DistinctFilterValues(rows.Select(r => r.WorkOrderNo));
            result["CustomerShortName"] = DistinctFilterValues(rows.Select(r => r.CustomerShortName));
            result["ProductionBatchNo"] = DistinctFilterValues(rows.Select(r => r.ProductionBatchNo));
            result["HeatNo"] = DistinctFilterValues(rows.Select(r => r.HeatNo));
            result["DeliveryStatus"] = DistinctFilterValues(rows.Select(r => r.DeliveryStatus?.ToString()));
            result["DeliveryStateAppendix"] = DistinctFilterValues(rows.Select(r => r.DeliveryStateAppendix));
            result["StandardGrade"] = DistinctFilterValues(rows.Select(r => r.StandardGrade));
            result["ProductStandard"] = DistinctFilterValues(rows.Select(r => r.ProductStandard));
            result["Specification"] = DistinctFilterValues(rows.Select(r => r.Specification));
            result["LengthStatus"] = DistinctFilterValues(rows.Select(r => r.LengthStatus?.ToString()));
        }

        return result;
    }

    private static List<string> DistinctFilterValues(IEnumerable<string?> source)
    {
        return source
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Take(200)
            .ToList();
    }

    private async Task<List<CertificateInventoryCandidateDto>> LoadInventoryCandidateRowsAsync(
        DateTime? inboundDateFrom, DateTime? inboundDateTo)
    {
        var fgWarehouseIds = await GetFinishedGoodsWarehouseIdsAsync();
        if (fgWarehouseIds.Count == 0)
            return new List<CertificateInventoryCandidateDto>();

        var batchQuery = _context.InventoryBatches.AsNoTracking()
            .Where(ib => fgWarehouseIds.Contains(ib.WarehouseId)
                      && (ib.RemainingQuantity > 0 || ib.RemainingWeight > 0m));

        if (inboundDateFrom.HasValue)
        {
            var from = inboundDateFrom.Value.Date;
            batchQuery = batchQuery.Where(ib => ib.InboundDate >= from);
        }
        if (inboundDateTo.HasValue)
        {
            var to = inboundDateTo.Value.Date.AddDays(1);
            batchQuery = batchQuery.Where(ib => ib.InboundDate < to);
        }

        var batches = await batchQuery.ToListAsync();
        if (batches.Count == 0)
            return new List<CertificateInventoryCandidateDto>();

        return await BuildInventoryCandidateRowsAsync(batches);
    }

    private async Task<List<CertificateOutboundCandidateDto>> LoadOutboundCandidateRowsAsync(
        DateTime? outboundDateFrom, DateTime? outboundDateTo)
    {
        var fgWarehouseIds = await GetFinishedGoodsWarehouseIdsAsync();
        if (fgWarehouseIds.Count == 0)
            return new List<CertificateOutboundCandidateDto>();

        // 出库候选 = 订单成品区（FG）库存批的全部出库记录（不区分出库类型）
        var outboundQuery =
            from o in _context.OutboundRecords.AsNoTracking()
            join ib in _context.InventoryBatches.AsNoTracking() on o.InventoryBatchId equals ib.Id
            where fgWarehouseIds.Contains(ib.WarehouseId)
            select new { Outbound = o, Batch = ib };

        if (outboundDateFrom.HasValue)
        {
            var from = outboundDateFrom.Value.Date;
            outboundQuery = outboundQuery.Where(x => x.Outbound.OutboundDate >= from);
        }
        if (outboundDateTo.HasValue)
        {
            var to = outboundDateTo.Value.Date.AddDays(1);
            outboundQuery = outboundQuery.Where(x => x.Outbound.OutboundDate < to);
        }

        var pairs = await outboundQuery.ToListAsync();
        if (pairs.Count == 0)
            return new List<CertificateOutboundCandidateDto>();

        var distinctBatches = new List<InventoryBatch>();
        var seenBatchIds = new HashSet<int>();
        foreach (var p in pairs)
        {
            if (seenBatchIds.Add(p.Batch.Id)) distinctBatches.Add(p.Batch);
        }

        var prodBatchMap = await ResolveProductionBatchNosAsync(distinctBatches);

        var woNos = pairs
            .Select(p => CleanText(p.Outbound.WorkOrderNo) ?? CleanText(p.Batch.WorkOrderNo))
            .Where(s => s != null)
            .Select(s => s!)
            .ToList();
        var refData = await LoadCertificateRefDataAsync(woNos,
            prodBatchMap.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!));

        return pairs.Select(p =>
        {
            var o = p.Outbound;
            var ib = p.Batch;
            var woNo = CleanText(o.WorkOrderNo) ?? CleanText(ib.WorkOrderNo);
            var wo = GetByKey(refData.WorkOrders, woNo);
            var item = FindOrderItem(refData, wo?.SalesOrderNo, wo?.OrderItemIds);
            var salesOrder = GetByKey(refData.SalesOrders, wo?.SalesOrderNo);
            var prodBatchNo = prodBatchMap.GetValueOrDefault(ib.Id);
            var heatNo = CleanText(ib.HeatNo)
                ?? (prodBatchNo != null ? GetString(refData.ProductionBatchHeat, prodBatchNo) : null);

            return new CertificateOutboundCandidateDto
            {
                OutboundId = o.Id,
                InventoryBatchNo = CleanText(o.InventoryBatchNo) ?? CleanText(ib.InventoryBatchNo),
                OutboundDate = o.OutboundDate,
                OutboundType = o.OutboundType,
                OrderMatch = OrderMatchHelper.Resolve(
                    ib.MaterialForm, woNo,
                    EnumHelper.TryParse<DeliveryState>(ib.ManufacturingStatus),
                    ib.ManufacturingStatusAppendix,
                    wo?.DeliveryState, wo?.DeliveryStateAppendix),
                SalesOrderNo = CleanText(wo?.SalesOrderNo),
                WorkOrderNo = woNo,
                CustomerShortName = CleanText(salesOrder?.CustomerShortName) ?? CleanText(wo?.CustomerShortName),
                ProductionBatchNo = prodBatchNo,
                HeatNo = heatNo,
                DeliveryStatus = wo?.DeliveryState,
                DeliveryStateAppendix = CleanText(wo?.DeliveryStateAppendix),
                StandardGrade = CleanText(item?.StandardGrade) ?? CleanText(wo?.StandardGrade) ?? CleanText(ib.PlantGrade),
                ProductStandard = CleanText(item?.StandardNo) ?? CleanText(wo?.StandardCode),
                Specification = ib.Specification,
                LengthStatus = EnumHelper.TryParse<LengthStatus>(ib.LengthStatus),
                MinLength = ib.MinLength,
                MaxLength = ib.MaxLength,
                OutboundQuantity = o.OutboundQuantity,
                OutboundWeight = o.OutboundWeight,
                OutboundMeters = o.OutboundMeters
            };
        }).ToList();
    }

    public async Task<CertificateDraftDto> BuildDraftAsync(CertificateDraftRequest request)
    {
        if (request == null)
            throw new BusinessException("请求参数无效");

        var sourceType = (request.SourceType ?? string.Empty).Trim();
        bool isOutbound;
        if (string.Equals(sourceType, "Outbound", StringComparison.OrdinalIgnoreCase)) isOutbound = true;
        else if (string.Equals(sourceType, "Inventory", StringComparison.OrdinalIgnoreCase)) isOutbound = false;
        else throw new BusinessException("来源类型无效，仅支持 Inventory 或 Outbound");

        var fgWarehouseIds = await GetFinishedGoodsWarehouseIdsAsync();
        if (fgWarehouseIds.Count == 0)
            throw new BusinessException("未找到订单成品区，无法生成质量证明书");

        List<DraftSourceRow> rows;
        string workOrderNo;

        if (!isOutbound)
        {
            var ids = (request.InventoryBatchIds ?? new List<int>()).Distinct().ToList();
            if (ids.Count == 0)
                throw new BusinessException("请选择至少一条库存记录");

            var batches = new List<InventoryBatch>();
            foreach (var chunk in ids.Chunk(1000))
            {
                var chunkList = chunk.ToList();
                batches.AddRange(await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunkList.Contains(ib.Id))
                    .ToListAsync());
            }

            if (batches.Count != ids.Count || batches.Any(ib => !fgWarehouseIds.Contains(ib.WarehouseId)))
                throw new BusinessException("所选记录不存在或不属于订单成品区，请刷新后重试");

            var batchById = batches.ToDictionary(ib => ib.Id);
            rows = ids.Select(id =>
            {
                var ib = batchById[id];
                return new DraftSourceRow
                {
                    Batch = ib,
                    InventoryBatchNo = CleanText(ib.InventoryBatchNo),
                    WorkOrderNo = CleanText(ib.WorkOrderNo),
                    Quantity = ib.RemainingQuantity,
                    Weight = ib.RemainingWeight,
                    Meters = ib.RemainingMeters
                };
            }).ToList();
        }
        else
        {
            var outboundIds = (request.OutboundIds ?? new List<long>()).Distinct().ToList();
            if (outboundIds.Count == 0)
                throw new BusinessException("请选择至少一条出库记录");

            var outbounds = new List<OutboundRecord>();
            foreach (var chunk in outboundIds.Chunk(1000))
            {
                var chunkList = chunk.ToList();
                outbounds.AddRange(await _context.OutboundRecords.AsNoTracking()
                    .Where(o => chunkList.Contains(o.Id))
                    .ToListAsync());
            }

            if (outbounds.Count != outboundIds.Count)
                throw new BusinessException("所选记录不存在或不属于订单成品区，请刷新后重试");

            var outById = outbounds.ToDictionary(o => o.Id);
            var orderedOutbounds = outboundIds.Select(id => outById[id]).ToList();

            var sourceBatchIds = orderedOutbounds.Select(o => o.InventoryBatchId).Distinct().ToList();
            var sourceBatches = new List<InventoryBatch>();
            foreach (var chunk in sourceBatchIds.Chunk(1000))
            {
                var chunkList = chunk.ToList();
                sourceBatches.AddRange(await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunkList.Contains(ib.Id))
                    .ToListAsync());
            }

            var batchById = sourceBatches.ToDictionary(ib => ib.Id);
            rows = orderedOutbounds.Select(o =>
            {
                batchById.TryGetValue(o.InventoryBatchId, out var ib);
                if (ib != null && !fgWarehouseIds.Contains(ib.WarehouseId))
                    ib = null;

                return new DraftSourceRow
                {
                    Batch = ib!,
                    InventoryBatchNo = CleanText(o.InventoryBatchNo) ?? CleanText(ib?.InventoryBatchNo),
                    WorkOrderNo = CleanText(o.WorkOrderNo) ?? CleanText(ib?.WorkOrderNo),
                    Quantity = o.OutboundQuantity,
                    Weight = o.OutboundWeight,
                    Meters = o.OutboundMeters
                };
            }).ToList();

            if (rows.Any(r => r.Batch == null))
                throw new BusinessException("所选记录不存在或不属于订单成品区，请刷新后重试");
        }

        if (rows.Any(r => string.IsNullOrWhiteSpace(r.WorkOrderNo)))
            throw new BusinessException("所选记录缺少工单号，无法生成质量证明书");

        var distinctWoNos = rows.Select(r => r.WorkOrderNo!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (distinctWoNos.Count > 1)
            throw new BusinessException("一次只能选择同一个工单号下的记录");

        workOrderNo = distinctWoNos[0];
        return await BuildDraftCoreAsync(rows, workOrderNo);
    }

    #region Private Helpers

    #region 候选数据源 / 草稿辅助

    private sealed class WorkOrderInfo
    {
        public string WorkOrderNo { get; init; } = string.Empty;
        public string? SalesOrderNo { get; init; }
        public string? OrderItemIds { get; init; }
        public DeliveryState DeliveryState { get; init; }
        public string? DeliveryStateAppendix { get; init; }
        public string? StandardCode { get; init; }
        public string? StandardGrade { get; init; }
        public string? CustomerShortName { get; init; }
    }

    private sealed class SalesOrderInfo
    {
        public string OrderNumber { get; init; } = string.Empty;
        public string? Salesman { get; init; }
        public string? CustomerShortName { get; init; }
    }

    private sealed class OrderItemInfo
    {
        public string OrderNumber { get; init; } = string.Empty;
        public int Sequence { get; init; }
        public string? StandardNo { get; init; }
        public string? StandardGrade { get; init; }
    }

    private sealed class CertificateRefData
    {
        public Dictionary<string, WorkOrderInfo> WorkOrders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SalesOrderInfo> SalesOrders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, OrderItemInfo> OrderItems { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ProductionBatchHeat { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>客户单位全称（键 = 业务员|客户简称，匹配不到时调用方回退简称）</summary>
        public Dictionary<string, string> CustomerUnits { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class DraftSourceRow
    {
        public InventoryBatch Batch { get; init; } = null!;
        public string? InventoryBatchNo { get; init; }
        public string? WorkOrderNo { get; init; }
        public int Quantity { get; init; }
        public decimal Weight { get; init; }
        public decimal? Meters { get; init; }
    }

    private async Task<List<int>> GetFinishedGoodsWarehouseIdsAsync()
    {
        return await _context.Warehouses.AsNoTracking()
            .Where(w => w.Code == WarehouseCodes.FinishedGoods)
            .Select(w => w.Id)
            .ToListAsync();
    }

    private async Task<List<CertificateInventoryCandidateDto>> BuildInventoryCandidateRowsAsync(
        List<InventoryBatch> batches)
    {
        if (batches.Count == 0) return new List<CertificateInventoryCandidateDto>();

        var prodBatchMap = await ResolveProductionBatchNosAsync(batches);
        var woNos = batches
            .Select(b => CleanText(b.WorkOrderNo))
            .Where(s => s != null)
            .Select(s => s!)
            .ToList();
        var refData = await LoadCertificateRefDataAsync(woNos,
            prodBatchMap.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!));

        return batches.Select(ib =>
        {
            var woNo = CleanText(ib.WorkOrderNo);
            var wo = GetByKey(refData.WorkOrders, woNo);
            var item = FindOrderItem(refData, wo?.SalesOrderNo, wo?.OrderItemIds);
            var salesOrder = GetByKey(refData.SalesOrders, wo?.SalesOrderNo);
            var prodBatchNo = prodBatchMap.GetValueOrDefault(ib.Id);
            var heatNo = CleanText(ib.HeatNo)
                ?? (prodBatchNo != null ? GetString(refData.ProductionBatchHeat, prodBatchNo) : null);

            return new CertificateInventoryCandidateDto
            {
                Id = ib.Id,
                InventoryBatchNo = ib.InventoryBatchNo,
                InboundDate = ib.InboundDate,
                InboundSource = CleanText(ib.InboundSource),
                OrderMatch = OrderMatchHelper.Resolve(
                    ib.MaterialForm, woNo,
                    EnumHelper.TryParse<DeliveryState>(ib.ManufacturingStatus),
                    ib.ManufacturingStatusAppendix,
                    wo?.DeliveryState, wo?.DeliveryStateAppendix),
                SalesOrderNo = CleanText(wo?.SalesOrderNo),
                WorkOrderNo = woNo,
                CustomerShortName = CleanText(salesOrder?.CustomerShortName) ?? CleanText(wo?.CustomerShortName),
                ProductionBatchNo = prodBatchNo,
                HeatNo = heatNo,
                DeliveryStatus = wo?.DeliveryState,
                DeliveryStateAppendix = CleanText(wo?.DeliveryStateAppendix),
                StandardGrade = CleanText(item?.StandardGrade) ?? CleanText(wo?.StandardGrade) ?? CleanText(ib.PlantGrade),
                ProductStandard = CleanText(item?.StandardNo) ?? CleanText(wo?.StandardCode),
                Specification = ib.Specification,
                LengthStatus = EnumHelper.TryParse<LengthStatus>(ib.LengthStatus),
                MinLength = ib.MinLength,
                MaxLength = ib.MaxLength,
                RemainingQuantity = ib.RemainingQuantity,
                RemainingWeight = ib.RemainingWeight,
                RemainingMeters = ib.RemainingMeters
            };
        }).ToList();
    }

    private async Task<CertificateDraftDto> BuildDraftCoreAsync(List<DraftSourceRow> rows, string workOrderNo)
    {
        var distinctBatches = new List<InventoryBatch>();
        var seenBatchIds = new HashSet<int>();
        foreach (var r in rows)
        {
            if (seenBatchIds.Add(r.Batch.Id)) distinctBatches.Add(r.Batch);
        }

        var prodBatchMap = await ResolveProductionBatchNosAsync(distinctBatches);
        var refData = await LoadCertificateRefDataAsync(
            new[] { workOrderNo },
            prodBatchMap.Values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!));

        var wo = GetByKey(refData.WorkOrders, workOrderNo)
            ?? throw new BusinessException($"未找到工单：{workOrderNo}");

        var item = FindOrderItem(refData, wo.SalesOrderNo, wo.OrderItemIds);
        var salesOrder = GetByKey(refData.SalesOrders, wo.SalesOrderNo);
        var customerShortName = CleanText(salesOrder?.CustomerShortName) ?? CleanText(wo.CustomerShortName);
        var salesman = CleanText(salesOrder?.Salesman);
        var customerName = customerShortName;
        if (customerShortName != null && salesman != null
            && refData.CustomerUnits.TryGetValue($"{salesman}|{customerShortName}", out var customerUnit))
        {
            customerName = customerUnit;
        }
        var productStandard = CleanText(item?.StandardNo) ?? CleanText(wo.StandardCode);
        var productName = await ResolveProductNameAsync(productStandard);

        var draft = new CertificateDraftDto
        {
            OrderNo = wo.SalesOrderNo ?? string.Empty,
            WorkOrderNo = workOrderNo,
            CustomerName = customerName,
            ProductStandard = productStandard,
            ProductName = productName,
            DeliveryStatus = wo.DeliveryState,
            DeliveryStateAppendix = CleanText(wo.DeliveryStateAppendix),
            Remark = null
        };

        var seq = 1;
        foreach (var row in rows)
        {
            var ib = row.Batch;
            var prodBatchNo = prodBatchMap.GetValueOrDefault(ib.Id);
            var heatNo = CleanText(ib.HeatNo)
                ?? (prodBatchNo != null ? GetString(refData.ProductionBatchHeat, prodBatchNo) : null);

            draft.Items.Add(new CertificateItemDto
            {
                SeqNo = seq++,
                InventoryBatchNo = row.InventoryBatchNo,
                ProductionBatchNo = prodBatchNo,
                HeatNo = heatNo,
                SteelGrade = CleanText(item?.StandardGrade) ?? CleanText(wo.StandardGrade) ?? CleanText(ib.PlantGrade),
                Specification = CleanText(ib.Specification),
                LengthDesc = BuildLengthDesc(ib.MinLength, ib.MaxLength),
                Quantity = row.Quantity,
                Meters = row.Meters,
                Weight = row.Weight
            });
        }

        return draft;
    }

    private async Task<CertificateRefData> LoadCertificateRefDataAsync(
        IEnumerable<string> workOrderNos, IEnumerable<string> productionBatchNos)
    {
        var data = new CertificateRefData();

        // 工单
        var woList = workOrderNos
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var chunk in woList.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.WorkOrders.AsNoTracking()
                .Where(w => chunkList.Contains(w.WorkOrderNo))
                .Select(w => new
                {
                    w.WorkOrderNo,
                    w.SalesOrderNo,
                    w.OrderItemIds,
                    w.DeliveryState,
                    w.DeliveryStateAppendix,
                    w.StandardCode,
                    w.StandardGrade,
                    w.CustomerShortName
                })
                .ToListAsync();
            foreach (var r in rows)
            {
                var key = CleanText(r.WorkOrderNo);
                if (key == null) continue;
                data.WorkOrders.TryAdd(key, new WorkOrderInfo
                {
                    WorkOrderNo = key,
                    SalesOrderNo = CleanText(r.SalesOrderNo),
                    OrderItemIds = CleanText(r.OrderItemIds),
                    DeliveryState = r.DeliveryState,
                    DeliveryStateAppendix = CleanText(r.DeliveryStateAppendix),
                    StandardCode = CleanText(r.StandardCode),
                    StandardGrade = CleanText(r.StandardGrade),
                    CustomerShortName = CleanText(r.CustomerShortName)
                });
            }
        }

        // 销售订单（取客户简称）
        var orderNos = data.WorkOrders.Values
            .Select(w => w.SalesOrderNo)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var chunk in orderNos.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.SalesOrders.AsNoTracking()
                .Where(s => chunkList.Contains(s.OrderNumber))
                .Select(s => new { s.OrderNumber, s.CustomerShortName, s.Salesman })
                .ToListAsync();
            foreach (var r in rows)
            {
                var key = CleanText(r.OrderNumber);
                if (key == null) continue;
                data.SalesOrders.TryAdd(key, new SalesOrderInfo
                {
                    OrderNumber = key,
                    Salesman = CleanText(r.Salesman),
                    CustomerShortName = CleanText(r.CustomerShortName)
                });
            }
        }

        // 客户档案：按「业务员|客户简称」全称（匹配不到时调用方回退简称）
        var pairKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var so in data.SalesOrders.Values)
        {
            if (so.Salesman != null && so.CustomerShortName != null)
                pairKeys.Add($"{so.Salesman}|{so.CustomerShortName}");
        }
        if (pairKeys.Count > 0)
        {
            var salesmen = data.SalesOrders.Values
                .Select(s => s.Salesman)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var chunk in salesmen.Chunk(1000))
            {
                var chunkList = chunk.ToList();
                var rows = await _context.CustomerProfiles.AsNoTracking()
                    .Where(p => chunkList.Contains(p.Salesman))
                    .Select(p => new { p.Salesman, p.CustomerShortName, p.CustomerUnit })
                    .ToListAsync();
                foreach (var r in rows)
                {
                    var sm = CleanText(r.Salesman);
                    var sn = CleanText(r.CustomerShortName);
                    var unit = CleanText(r.CustomerUnit);
                    if (sm == null || sn == null || unit == null) continue;
                    var pairKey = $"{sm}|{sn}";
                    if (pairKeys.Contains(pairKey))
                        data.CustomerUnits.TryAdd(pairKey, unit);
                }
            }
        }

        // 订单项次（按订单号批量加载，内存按「订单号|项次序号」建键）
        foreach (var chunk in orderNos.Chunk(500))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.OrderItems.AsNoTracking()
                .Where(oi => chunkList.Contains(oi.SalesOrder.OrderNumber))
                .Select(oi => new
                {
                    OrderNumber = oi.SalesOrder.OrderNumber,
                    oi.Sequence,
                    oi.StandardNo,
                    oi.StandardGrade
                })
                .ToListAsync();
            foreach (var r in rows)
            {
                var orderNo = CleanText(r.OrderNumber);
                if (orderNo == null) continue;
                data.OrderItems.TryAdd($"{orderNo}|{r.Sequence}", new OrderItemInfo
                {
                    OrderNumber = orderNo,
                    Sequence = r.Sequence,
                    StandardNo = CleanText(r.StandardNo),
                    StandardGrade = CleanText(r.StandardGrade)
                });
            }
        }

        // 生产批号 → 源炉号（库存批无炉号时的回退）
        var batchNoList = productionBatchNos
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var chunk in batchNoList.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.ProductionBatches.AsNoTracking()
                .Where(pb => chunkList.Contains(pb.ProductionBatchNo))
                .Select(pb => new { pb.ProductionBatchNo, pb.SourceHeatNo })
                .ToListAsync();
            foreach (var r in rows)
            {
                var key = CleanText(r.ProductionBatchNo);
                var heat = CleanText(r.SourceHeatNo);
                if (key != null && heat != null) data.ProductionBatchHeat.TryAdd(key, heat);
            }
        }

        return data;
    }

    /// <summary>
    /// 解析库存批的生产批号（含回退链）：
    /// ① 库存批自身 ProductionBatchNo → ② 附加生产批号明细首条 → ③ 包装记录主生产批号
    /// → ④ 免检转入链（回溯源库存批，深度上限 5 防环）→ ⑤ 留空。
    /// </summary>
    private async Task<Dictionary<int, string?>> ResolveProductionBatchNosAsync(List<InventoryBatch> batches)
    {
        var result = new Dictionary<int, string?>();
        if (batches.Count == 0) return result;

        var batchById = new Dictionary<int, InventoryBatch>();
        foreach (var b in batches) batchById.TryAdd(b.Id, b);

        // 包装号 → 包装记录主生产批号
        var packagingMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var pkgNos = batches
            .Select(b => CleanText(b.PackagingNo))
            .Where(s => s != null)
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var chunk in pkgNos.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.FinishedPackagingRecords.AsNoTracking()
                .Where(p => chunkList.Contains(p.PackagingNo))
                .Select(p => new { p.PackagingNo, p.ProductionBatchNo })
                .ToListAsync();
            foreach (var r in rows)
            {
                var key = CleanText(r.PackagingNo);
                if (key == null) continue;
                packagingMap.TryAdd(key, CleanText(r.ProductionBatchNo));
            }
        }

        async Task<string?> GetDirectAsync(InventoryBatch ib)
        {
            var direct = CleanText(ib.ProductionBatchNo);
            if (direct != null) return direct;

            var entries = BatchEntryHelper.Parse(ib.AdditionalBatchEntries);
            if (entries.Count > 0)
            {
                var first = CleanText(entries[0].ProductionBatchNo);
                if (first != null) return first;
            }

            var pkgNo = CleanText(ib.PackagingNo);
            if (pkgNo == null) return null;

            if (!packagingMap.TryGetValue(pkgNo, out var mainBatchNo))
            {
                var p = await _context.FinishedPackagingRecords.AsNoTracking()
                    .Where(x => x.PackagingNo == pkgNo)
                    .Select(x => new { x.ProductionBatchNo })
                    .FirstOrDefaultAsync();
                mainBatchNo = CleanText(p?.ProductionBatchNo);
                packagingMap[pkgNo] = mainBatchNo;
            }
            return mainBatchNo;
        }

        async Task<string?> ResolveAsync(InventoryBatch ib, int depth, HashSet<int> visited)
        {
            if (depth > 5 || !visited.Add(ib.Id)) return null;

            var direct = await GetDirectAsync(ib);
            if (direct != null) return direct;

            // 免检转入链：本源批由某条「免检转出」出库记录转入 → 回溯源库存批
            var exempt = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ExemptTransferOut
                         && o.TargetInboundBatchId == ib.Id)
                .Select(o => new { o.InventoryBatchId })
                .FirstOrDefaultAsync();
            if (exempt == null) return null;

            if (!batchById.TryGetValue(exempt.InventoryBatchId, out var src))
            {
                src = await _context.InventoryBatches.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == exempt.InventoryBatchId);
                if (src == null) return null;
                batchById[src.Id] = src;
            }

            return await ResolveAsync(src, depth + 1, visited);
        }

        foreach (var ib in batches)
        {
            result[ib.Id] = await ResolveAsync(ib, 0, new HashSet<int>());
        }

        return result;
    }

    private static OrderItemInfo? FindOrderItem(CertificateRefData refData, string? salesOrderNo, string? orderItemIds)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo) || string.IsNullOrWhiteSpace(orderItemIds))
            return null;

        var orderNo = salesOrderNo.Trim();
        foreach (var seq in ParseSequences(orderItemIds))
        {
            if (refData.OrderItems.TryGetValue($"{orderNo}|{seq}", out var item))
                return item;
        }
        return null;
    }

    private static IEnumerable<int> ParseSequences(string? idsStr)
    {
        if (string.IsNullOrWhiteSpace(idsStr)) yield break;
        foreach (var part in idsStr.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var seq) && seq > 0)
                yield return seq;
        }
    }

    private static string? CleanText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? BuildLengthDesc(decimal? min, decimal? max)
    {
        if (min.HasValue && max.HasValue)
        {
            return min.Value == max.Value
                ? $"{min.Value:G29}"
                : $"{min.Value:G29}-{max.Value:G29}";
        }
        if (min.HasValue) return $"{min.Value:G29}";
        if (max.HasValue) return $"{max.Value:G29}";
        return null;
    }

    private static TValue? GetByKey<TValue>(Dictionary<string, TValue> dict, string? key) where TValue : class
        => string.IsNullOrWhiteSpace(key) ? null : dict.GetValueOrDefault(key);

    private static string? GetString(Dictionary<string, string> dict, string? key)
        => string.IsNullOrWhiteSpace(key) ? null : dict.GetValueOrDefault(key);

    private async Task<string?> ResolveProductNameAsync(string? productStandard)
    {
        if (string.IsNullOrWhiteSpace(productStandard)) return null;

        var ps = productStandard;
        var stdReg = await _context.StandardRegisters
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.StandardNo == ps);
        if (stdReg == null)
        {
            // 容错1：去掉年份后缀再试
            var withoutYear = Regex.Replace(ps, @"-\d{4}$", "");
            if (withoutYear != ps)
                stdReg = await _context.StandardRegisters
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.StandardNo == withoutYear);
        }
        if (stdReg == null)
        {
            // 容错2：去除所有空白比较
            var noSpace = ps.Replace(" ", "").Replace("\t", "");
            stdReg = await _context.StandardRegisters
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.StandardNo!.Replace(" ", "").Replace("\t", "") == noSpace);
        }
        return stdReg?.StandardName;
    }

    private static PagedResult<T> EmptyPaged<T>(CertificateCandidateQueryParams query)
    {
        return new PagedResult<T>
        {
            Items = new List<T>(),
            TotalCount = 0,
            PageIndex = query.PageIndex < 1 ? 1 : query.PageIndex,
            PageSize = query.PageSize < 1 ? 20 : query.PageSize
        };
    }

    private static PagedResult<T> FilterAndPage<T>(List<T> rows, CertificateCandidateQueryParams query, string defaultSort)
    {
        IEnumerable<T> filtered = rows;

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            filtered = filtered.Where(row => props.Any(p =>
            {
                var val = p.GetValue(row);
                if (val == null) return false;
                string text;
                switch (val)
                {
                    case string s: text = s; break;
                    case DateTime dt: text = dt.ToString("yyyy-MM-dd HH:mm:ss"); break;
                    case decimal dec: text = dec.ToString("G29"); break;
                    default: text = val.ToString() ?? string.Empty; break;
                }
                return text.Contains(kw, StringComparison.OrdinalIgnoreCase);
            }));
        }

        var list = filtered.ToList();
        if (query.Filters?.Count > 0)
            list = list.AsQueryable().ApplyFilters(query.Filters).ToList();

        var sortBy = query.SortBy;
        if (string.IsNullOrWhiteSpace(sortBy)
            || typeof(T).GetProperty(sortBy, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance) == null)
        {
            sortBy = defaultSort;
        }

        var sorted = list.AsQueryable().ApplySort(sortBy, query.IsDescending).ToList();

        var pageIndex = query.PageIndex < 1 ? 1 : query.PageIndex;
        var pageSize = query.PageSize < 1 ? 20 : query.PageSize;

        return new PagedResult<T>
        {
            Items = sorted.Skip((pageIndex - 1) * pageSize).Take(pageSize).ToList(),
            TotalCount = sorted.Count,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    #endregion

    private static void MapItemUpdate(CertificateItem item, CertificateItemUpdateDto dto)
    {
        item.SeqNo = dto.SeqNo;

        // 第1类：仓库信息
        item.InventoryBatchNo = dto.InventoryBatchNo;
        item.ProductionBatchNo = dto.ProductionBatchNo;
        item.HeatNo = dto.HeatNo;
        item.SteelGrade = dto.SteelGrade;
        item.Specification = dto.Specification;
        item.LengthDesc = dto.LengthDesc;
        item.Quantity = dto.Quantity;
        item.Meters = dto.Meters;
        item.Weight = dto.Weight;

        // 第2类：化学成分
        item.ChemC = dto.ChemC;
        item.ChemSi = dto.ChemSi;
        item.ChemMn = dto.ChemMn;
        item.ChemP = dto.ChemP;
        item.ChemS = dto.ChemS;
        item.ChemNi = dto.ChemNi;
        item.ChemCr = dto.ChemCr;
        item.ChemMo = dto.ChemMo;
        item.ChemCu = dto.ChemCu;
        item.ChemN = dto.ChemN;
        item.ChemNb = dto.ChemNb;
        item.ChemTi = dto.ChemTi;
        item.ChemFe = dto.ChemFe;
        item.ChemAl = dto.ChemAl;
        item.ChemW = dto.ChemW;
        item.ChemV = dto.ChemV;
        item.ChemPREN = dto.ChemPREN;

        // 第3类：成品检验
        item.InspPMI = dto.InspPMI;
        item.InspVisual = dto.InspVisual;
        item.InspDimension = dto.InspDimension;
        item.InspEndoscopy = dto.InspEndoscopy;
        item.InspHydro = dto.InspHydro;
        item.InspUnderwaterPneumatic = dto.InspUnderwaterPneumatic;
        item.InspEddyCurrent = dto.InspEddyCurrent;
        item.InspUltrasonic = dto.InspUltrasonic;
        item.InspPortDye = dto.InspPortDye;

        // 第4类：理化性能
        item.TensileStrength_1 = dto.TensileStrength_1;
        item.TensileStrength_2 = dto.TensileStrength_2;
        item.YieldRp02_1 = dto.YieldRp02_1;
        item.YieldRp02_2 = dto.YieldRp02_2;
        item.YieldRp10_1 = dto.YieldRp10_1;
        item.YieldRp10_2 = dto.YieldRp10_2;
        item.Elongation_1 = dto.Elongation_1;
        item.Elongation_2 = dto.Elongation_2;
        item.Hardness_1 = dto.Hardness_1;
        item.Hardness_2 = dto.Hardness_2;
        item.GrainSize_1 = dto.GrainSize_1;
        item.GrainSize_2 = dto.GrainSize_2;
        item.FerriteContent_1 = dto.FerriteContent_1;
        item.FerriteContent_2 = dto.FerriteContent_2;
        item.FlaringResult = dto.FlaringResult;
        item.FlatteningResult = dto.FlatteningResult;
        item.IntergranularResult = dto.IntergranularResult;
        item.PittingResult = dto.PittingResult;
    }

    #endregion
}
