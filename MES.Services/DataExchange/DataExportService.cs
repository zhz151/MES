using System.Collections;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.Batch;
using MES.Core.Helpers;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据导出服务
/// </summary>
public class DataExportService : IDataExportService
{
    protected readonly AppDbContext _context;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;

    public DataExportService(AppDbContext context,
        ISectionNameDisplayService sectionNameDisplay,
        IProcessDefinitionService processDefService)
    {
        _context = context;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefService = processDefService;
        ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
    }

    #region 导出

    /// <summary>
    /// 导出指定实体的全部数据为 Excel
    /// </summary>
    public async Task<byte[]> ExportAsync(string entityKey)
    {
        if (!DataExchangeRegistry.Registry.TryGetValue(entityKey, out var def))
            throw new BusinessException($"不支持的实体类型: {entityKey}");

        var data = await QueryAllAsync(def.Type);
        var propertyCache = BuildPropertyCache(def);

        // 构建FK反向缓存（用于导出时解析外键列的显示值）
        var fkReverseCache = await BuildFkReverseCacheForExportAsync(def);
        // 特殊缓存：OrderItem 复合键（用于 ProductRequirement 导出）
        var orderItemExportCache = await BuildOrderItemExportCacheAsync(def);
        // 特殊缓存：出库记录 Id(long) → 出库日期（用于 ProductionBatchInventory 导出）
        var outboundExportCache = await BuildOutboundRecordExportCacheAsync(def);

        using var package = new ExcelPackage();
        var sheet = package.Workbook.Worksheets.Add(def.DisplayName);

        // 表头（导出只呈现基础字段：系统列一律不带出，仅保留主键 ID）
        var exportColumns = def.ExportColumns;
        for (int i = 0; i < exportColumns.Count; i++)
            sheet.Cells[1, i + 1].Value = exportColumns[i].Header;
        sheet.Cells[1, 1, 1, exportColumns.Count].Style.Font.Bold = true;

        // 数据行
        var row = 2;
        foreach (var item in data)
        {
            for (int col = 0; col < exportColumns.Count; col++)
            {
                var colDef = exportColumns[col];

                // FK列：解析引用实体的业务主键值
                if (colDef.IsFkColumn)
                {
                    var fkValue = await ResolveFkExportValue(colDef, item, propertyCache, fkReverseCache, orderItemExportCache, outboundExportCache);
                    if (fkValue != null)
                        sheet.Cells[row, col + 1].Value = fkValue;
                    continue;
                }

                if (colDef.Property == null || !propertyCache.TryGetValue(colDef.Property, out var prop))
                    continue;

                var value = prop.GetValue(item);
                if (value == null)
                    continue;

                // 特殊处理：WorkOrder / InventoryBatch 的 OrderItemIds → 归一为「项次号」逗号串
                if (colDef.Property == "OrderItemIds" && value is string idsStr)
                {
                    // ⚠️ OrderItem.Sequence 是「项次号（订单内唯一）」，跨订单会重复，
                    // 必须带上本行的订单号才能精确定位，否则会把其它订单的同序号项次一并带出。
                    var orderNo = propertyCache.TryGetValue("SalesOrderNo", out var soProp)
                        ? soProp.GetValue(item) as string
                        : null;
                    sheet.Cells[row, col + 1].Value = await ResolveOrderItemIdsForExportAsync(idsStr, orderNo);
                    continue;
                }

                if (colDef.IsEnum && colDef.EnumType != null)
                {
                    // value 可能是 string（字符串存储的枚举）或实际枚举值
                    if (value is string strValue)
                    {
                        try
                        {
                            var parsedEnum = EnumHelper.Parse(strValue, colDef.EnumType);
                            sheet.Cells[row, col + 1].Value = EnumHelper.GetDisplayName(colDef.EnumType, parsedEnum);
                        }
                        catch
                        {
                            sheet.Cells[row, col + 1].Value = strValue;
                        }
                    }
                    else
                    {
                        sheet.Cells[row, col + 1].Value = EnumHelper.GetDisplayName(colDef.EnumType, value);
                    }
                }
                else if (value is DateTime dt)
                {
                    sheet.Cells[row, col + 1].Value = dt.ToString("yyyy-MM-dd");
                }
                else if (value is DateTimeOffset dto)
                {
                    // 日志类实体「时间」列（CreatedTime）：导出精确到秒（yyyy-MM-dd HH:mm:ss）
                    sheet.Cells[row, col + 1].Value = dto.ToString("yyyy-MM-dd HH:mm:ss");
                }
                else if (value is bool b)
                {
                    sheet.Cells[row, col + 1].Value = b ? "是" : "否";
                }
                else if (value is decimal dec)
                {
                    // 重量列统一四舍五入到 1 位小数（与写入侧 AppDbContext、前端 FormatWeight1 同一个出口）
                    var weighted = WeightRoundingHelper.IsWeightProperty(colDef.Property)
                        ? WeightRoundingHelper.Round(dec)
                        : dec;
                    sheet.Cells[row, col + 1].Value = weighted.ToString("G29");
                }
                else if ((colDef.Property == "SectionName"
                        || colDef.Property == "EndSectionName"
                        || colDef.Property == "CurrentSectionName"
                        || colDef.Property == "NextSectionName") && value is string sectionKeys)
                {
                    // 工段类 Key：可能是单个英文 Key，也可能是员工多工段的逗号分隔列表（如 "CutToLength,OilPipeCut"）。
                    // 逐项转中文后按 "、" 连接（与员工管理页显示口径一致）；单值行行为不变。
                    sheet.Cells[row, col + 1].Value = await TranslateKeyListAsync(sectionKeys, ToSectionDisplayAsync);
                }
                else if (def.Type != typeof(MES.Data.Entities.Configuration.ProcessDefinition)
                        && (colDef.Property == "ProcessName"
                        || colDef.Property == "EndProcessName"
                        || colDef.Property == "ProcessGroupName"
                        || colDef.Property == "CurrentGroupName"
                        || colDef.Property == "NextProcess"
                        || colDef.Property == "WeighProcessName"
                        || colDef.Property == "GroupName") && value is string processKeys)
                {
                    // 生产模式/生产模式类 Key：GroupName=员工生产模式逗号列表，同样逐项转中文（配置表 ProcessDefinitions 优先）
                    // ⚠️ 例外：ProcessDefinition.ProcessName 存的是「中文显示名」而非稳定 Key（Key 在 ProcessKey 列）
                    // → 该实体原样输出，避免显示名恰为某个生产模式 Key 时被反向映射成别的生产模式名
                    sheet.Cells[row, col + 1].Value = await TranslateKeyListAsync(processKeys, ToProcessDisplayAsync);
                }
                else if (colDef.Property == "ProductStatus" && value is string productStatus)
                {
                    // ProductStatus 存储为英文 Key，导出显示中文
                    sheet.Cells[row, col + 1].Value = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, productStatus);
                }
                else if (colDef.Property == "ResponsibilityCategory" && value is string responsibilityCategory)
                {
                    // ResponsibilityCategory 存储为英文 Key（NCR 责任类别字典），导出显示中文（配置表优先，兜底 NcrResponsibilityKeys）
                    sheet.Cells[row, col + 1].Value = DictValueDisplayHelper.GetText(DictValueDefaults.NcrResponsibilityKey, responsibilityCategory) ?? responsibilityCategory;
                }
                else if (colDef.Property == "DisposalMethod" && value is string disposalMethod)
                {
                    // DisposalMethod 存储为英文 Key（NCR 处置方式字典），导出显示中文（配置表优先，兜底 NcrDisposalKeys）
                    sheet.Cells[row, col + 1].Value = DictValueDisplayHelper.GetText(DictValueDefaults.NcrDisposalKey, disposalMethod) ?? disposalMethod;
                }
                else if (colDef.Property == "ReportDuties" && value is string reportDuties)
                {
                    // 报工职责：逗号分隔英文 Key → 逐项中文后按「、」连接（配置表优先，兜底 ReportDutyKeys）
                    sheet.Cells[row, col + 1].Value = await TranslateKeyListAsync(reportDuties, token =>
                        Task.FromResult<string?>(
                            DictValueDisplayHelper.GetText(DictValueDefaults.ReportDutyKey, token)
                            ?? ReportDutyKeys.ToChinese(token)));
                }
                else if (def.Type == typeof(MES.Data.Entities.Warehouse.InventoryBatch)
                        && colDef.Property == "AdditionalBatchEntries" && value is string additionalEntries)
                {
                    // 附加生产批号：持久化串 ,批号:支数, → 展示文本「批号:支数，批号:支数」
                    // （与库存页展示口径一致；再次导入时按宽松文本重新解析归一，往返无损）
                    sheet.Cells[row, col + 1].Value = FormatAdditionalBatchEntriesForExport(additionalEntries);
                }
                else if (colDef.Property != null && value is string dictKeyValue)
                {
                    // 字典/Key 字段（string 属性但存英文 Key/枚举名）：DataSource/ProcessType/Module → 中文；未识别的原样
                    sheet.Cells[row, col + 1].Value = DataExchangeValueHelper.ToDisplay(colDef.Property, dictKeyValue) ?? value;
                }
                else
                {
                    sheet.Cells[row, col + 1].Value = value.ToString();
                }
            }
            row++;
        }

        sheet.Cells[1, 1, row - 1, exportColumns.Count].AutoFitColumns();
        return await package.GetAsByteArrayAsync();
    }

    /// <summary>
    /// 附加生产批号：持久化串 <c>,批号:支数,</c> → 展示文本「批号:支数，批号:支数」（支数为空时只显示批号）。
    /// </summary>
    private static string FormatAdditionalBatchEntriesForExport(string? raw)
    {
        var entries = BatchEntryHelper.Parse(raw);
        if (entries.Count == 0) return string.Empty;
        return string.Join("，", entries.Select(e =>
            e.Quantity.HasValue ? $"{e.ProductionBatchNo}:{e.Quantity.Value}" : e.ProductionBatchNo));
    }

    /// <summary>列表分隔符：存储层英文逗号串，兼容中文顿号/全角逗号输入（导出仅为逗号分隔存量）</summary>
    private static readonly char[] ListTokenSeparators = { ',', '、', '，' };

    /// <summary>按分隔符拆分并 trim 列表 token（去空项）</summary>
    private static List<string> SplitKeyList(string value) =>
        value.Split(ListTokenSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

    /// <summary>
    /// 逗号/顿号分隔的英文 Key 列表 → 逐项经 translate 转中文后按 "、" 连接。
    /// 单个英文 Key 行为与整串单译一致（单值行不受影响）。
    /// </summary>
    private static async Task<string> TranslateKeyListAsync(string? value, Func<string, Task<string?>> translate)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var parts = SplitKeyList(value);
        if (parts.Count == 0) return "";
        var texts = new List<string>(parts.Count);
        foreach (var token in parts)
        {
            var cn = await translate(token);
            texts.Add(string.IsNullOrEmpty(cn) ? token : cn);
        }
        return string.Join("、", texts);
    }

    /// <summary>工段 Key → 中文（配置表 StandardWorkDays 优先 → SectionDefs 规范兜底；未知/已中文原样）</summary>
    private async Task<string?> ToSectionDisplayAsync(string token)
    {
        var map = await _sectionNameDisplay.GetSectionNameMapAsync();
        return map.TryGetValue(token, out var cn) ? cn : SectionKeys.ToChinese(token) ?? token;
    }

    /// <summary>生产模式/生产模式 Key → 中文（配置表 ProcessDefinitions 优先 → ProcessKeys 规范兜底；未知/已中文原样）</summary>
    private async Task<string?> ToProcessDisplayAsync(string token)
    {
        var map = await _processDefService.GetProcessNameMapAsync();
        return map.TryGetValue(token, out var cn) ? cn : ProcessKeys.ToChinese(token) ?? token;
    }

    #endregion

    #region 模板

    /// <summary>
    /// 生成导入模板（含1行示例数据）
    /// </summary>
    public async Task<byte[]> GenerateTemplateAsync(string entityKey)
    {
        if (!DataExchangeRegistry.Registry.TryGetValue(entityKey, out var def))
            throw new BusinessException($"不支持的实体类型: {entityKey}");

        // 模板列与「下载数据」完全一致（同一出口 def.ExportColumns，只含基础字段 + 主键 ID）：
        // ID 留空即新增，填写 ID 则按 ID 覆盖；系统列一律不出现在模板中。
        var importColumns = def.ExportColumns;

        using var package = new ExcelPackage();
        var sheet = package.Workbook.Worksheets.Add(def.DisplayName);

        // 表头
        for (int i = 0; i < importColumns.Count; i++)
            sheet.Cells[1, i + 1].Value = importColumns[i].Header;
        sheet.Cells[1, 1, 1, importColumns.Count].Style.Font.Bold = true;

        // 示例数据行（尽量提供示例值）
        var sampleRow = 2;
        var fkReverseCache = await BuildFkReverseCacheForExportAsync(def);
        var orderItemExportCache = await BuildOrderItemExportCacheAsync(def);
        foreach (var colDef in importColumns)
        {
            // 主键 ID 列不给示例值（空 = 新增；填了会按 ID 覆盖既有记录，示例值易被误用）
            if (colDef.Property == "Id") continue;
            if (colDef.EnumType != null)
            {
                if (!colDef.EnumType.IsEnum)
                    throw new BusinessException($"列 '{colDef.Header}' 的枚举类型 '{colDef.EnumType.FullName}' 无效");
                var values = Enum.GetValues(colDef.EnumType);
                if (values.Length > 0)
                    sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = EnumHelper.GetDisplayName(colDef.EnumType, values.GetValue(0)!);
            }
            else if (colDef.IsFkColumn)
            {
                // FK列：从缓存中取第一个示例值
                var fkSample = GetFkSampleValue(colDef, fkReverseCache);
                if (fkSample != null)
                    sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = fkSample;
            }
            else if (colDef.PropertyType == typeof(DateTime) || colDef.PropertyType == typeof(DateTime?))
            {
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = DateTime.Today.ToString("yyyy-MM-dd");
            }
            else if (colDef.PropertyType == typeof(DateTimeOffset) || colDef.PropertyType == typeof(DateTimeOffset?))
            {
                // 日志实体「时间」列（DateTimeOffset）：导出/导入均为 yyyy-MM-dd HH:mm:ss
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = DateTime.Today.ToString("yyyy-MM-dd") + " 00:00:00";
            }
            else if (colDef.PropertyType == typeof(bool) || colDef.PropertyType == typeof(bool?))
            {
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = "是";
            }
            else if (colDef.PropertyType == typeof(int) || colDef.PropertyType == typeof(int?))
            {
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = 1;
            }
            else if (colDef.PropertyType == typeof(decimal) || colDef.PropertyType == typeof(decimal?))
            {
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = "0.00";
            }
            else if (colDef.Property is "ProcessType" or "Module")
            {
                // 字典/Key 字段模板示例给中文，与导出显示一致
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = colDef.Property switch
                {
                    "ProcessType" => "穿孔",
                    "Module" => "销售订单",
                    _ => colDef.Header
                };
            }
            else if (!colDef.IsFkColumn)
            {
                sheet.Cells[sampleRow, importColumns.IndexOf(colDef) + 1].Value = colDef.Header;
            }
        }

        // 含复合引用（FkRequiresJoin）的实体：复合键各列必须彼此吻合，
        // 独立占位示例值必然通不过预览校验 → 从首条实际导出数据回填相关列（其余列保持占位示例）
        await FillCompositeFkSampleFromExistingAsync(entityKey, def, sheet, sampleRow, importColumns);

        sheet.Cells[1, 1, 2, importColumns.Count].AutoFitColumns();
        return await package.GetAsByteArrayAsync();
    }

    /// <summary>
    /// 复合引用（FkRequiresJoin）示例列回填：按 FkEntityKey 映射复合键涉及的列头，
    /// 用导出数据首条实际行的对应单元格覆盖模板示例行。无数据或导出失败时保留占位示例。
    /// </summary>
    private static readonly Dictionary<string, string[]> CompositeFkSampleHeaders = new(StringComparer.Ordinal)
    {
        ["ProcessGroup"] = new[] { "生产批号", "组内序号", "生产模式名称", "起始生产模式名称", "制造规格", "工段名称", "起始工段" },
        ["SectionOutsource"] = new[] { "生产批号", "组内序号", "起始工段", "截止组内序号", "截止工段", "委外单位" },
        ["OutboundRecord"] = new[] { "生产批号", "源生产批号", "入库号", "出库日期", "投料类型", "领料支数", "领料重量(kg)" },
        ["OrderItem"] = new[] { "订单号", "项次号" },
    };

    private async Task FillCompositeFkSampleFromExistingAsync(string entityKey, EntityDef def, ExcelWorksheet sheet, int sampleRow, List<ColumnDef> importColumns)
    {
        var joinFkEntityKeys = def.Columns
            .Where(c => c.FkRequiresJoin && c.FkEntityKey != null)
            .Select(c => c.FkEntityKey!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (joinFkEntityKeys.Count == 0) return;

        var targetHeaders = joinFkEntityKeys
            .SelectMany(k => CompositeFkSampleHeaders.TryGetValue(k, out var hs) ? hs : Array.Empty<string>())
            .Where(h => importColumns.Any(c => c.Header == h))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (targetHeaders.Count == 0) return;

        try
        {
            var dataBytes = await ExportAsync(entityKey);
            using var dataPackage = new ExcelPackage(new MemoryStream(dataBytes));
            var dataSheet = dataPackage.Workbook.Worksheets[0];
            var lastRow = dataSheet.Dimension?.End.Row ?? 0;
            for (var r = 2; r <= lastRow; r++)
            {
                var hasValue = false;
                for (var c = 1; c <= importColumns.Count; c++)
                {
                    if (!string.IsNullOrWhiteSpace(dataSheet.Cells[r, c].Text)) { hasValue = true; break; }
                }
                if (!hasValue) continue;

                foreach (var header in targetHeaders)
                {
                    var colIdx = importColumns.FindIndex(c => c.Header == header);
                    if (colIdx < 0) continue;
                    var text = dataSheet.Cells[r, colIdx + 1].Text;
                    sheet.Cells[sampleRow, colIdx + 1].Value = string.IsNullOrEmpty(text) ? null : text;
                }
                break;
            }
        }
        catch
        {
            // 导出失败或无数据时保留占位示例（空库模板仍需可解析）
        }
    }

    #endregion

    #region 私有方法

    private async Task<List<object>> QueryAllAsync(Type entityType)
    {
        var dbSet = _context.GetType().GetMethod("Set", Type.EmptyTypes)!
            .MakeGenericMethod(entityType)
            .Invoke(_context, null)!;

        var query = (IQueryable)dbSet;
        var result = await Task.Run(() =>
        {
            var list = new List<object>();
            foreach (var item in (IEnumerable)query)
                list.Add(item);
            return list;
        });

        return result;
    }

    private Dictionary<string, PropertyInfo> BuildPropertyCache(EntityDef def)
    {
        var cache = new Dictionary<string, PropertyInfo>();
        foreach (var prop in def.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.CanRead && prop.CanWrite)
                cache[prop.Name] = prop;
        }
        return cache;
    }

    /// <summary>
    /// 构建FK反向缓存（用于导出时解析外键列的显示值）
    /// 映射：FkEntityKey → { fkId → 业务主键值 }
    /// </summary>
    private async Task<Dictionary<string, Dictionary<int, string>>> BuildFkReverseCacheForExportAsync(EntityDef def)
    {
        var cache = new Dictionary<string, Dictionary<int, string>>();

        foreach (var colDef in def.Columns.Where(c => c.IsFkColumn && !c.FkRequiresJoin))
        {
            if (colDef.FkEntityKey == null || !DataExchangeRegistry.Registry.TryGetValue(colDef.FkEntityKey, out var fkDef))
                continue;
            if (cache.ContainsKey(colDef.FkEntityKey)) continue;

            var fkData = await QueryAllAsync(fkDef.Type);
            var lookup = new Dictionary<int, string>();
            var idProp = fkDef.Type.GetProperty("Id");
            var targetProp = fkDef.Type.GetProperty(colDef.FkLookupProperty!);

            if (idProp != null && targetProp != null)
            {
                foreach (var item in fkData)
                {
                    var id = (int)idProp.GetValue(item)!;
                    var val = targetProp.GetValue(item)?.ToString();
                    if (val != null && !lookup.ContainsKey(id))
                        lookup[id] = val;
                }
            }

            cache[colDef.FkEntityKey] = lookup;
        }

        // 特殊处理：ProcessGroup 反向缓存（用于导出时解析 ProcessGroupId → SequenceNumber）
        if (def.Columns.Any(c => c.FkEntityKey == "ProcessGroup"))
        {
            var processGroups = await _context.Set<ProcessGroup>()
                .Include(pg => pg.ProductionBatch)
                .ToListAsync();

            var pgReverseLookup = new Dictionary<int, string>();
            foreach (var pg in processGroups)
            {
                var key = $"{pg.ProductionBatch.ProductionBatchNo}|{pg.SequenceNumber}";
                if (!pgReverseLookup.ContainsKey(pg.Id))
                    pgReverseLookup[pg.Id] = key;
            }

            cache["ProcessGroup"] = pgReverseLookup;
        }

        // 特殊处理：SectionOutsource 反向缓存（用于导出时解析 SectionOutsourceId → 生产批号/组内序号/起止工段/委外单位）
        if (def.Columns.Any(c => c.FkEntityKey == "SectionOutsource"))
        {
            var sectionOutsources = await _context.Set<SectionOutsource>()
                .Include(so => so.ProductionBatch)
                .ToListAsync();
            var pgSeqById = (await _context.Set<ProcessGroup>()
                    .AsNoTracking()
                    .Select(pg => new { pg.Id, pg.SequenceNumber })
                    .ToListAsync())
                .ToDictionary(x => x.Id, x => x.SequenceNumber);

            var soReverseLookup = new Dictionary<int, string>();
            foreach (var so in sectionOutsources)
            {
                // 2027-01-01 复合键消歧：含起止生产模式组内序号（与 DB 唯一索引 UK_SectionOutsource_Range_Vendor 同口径）
                var startSeq = pgSeqById.TryGetValue(so.ProcessGroupId, out var ss) ? ss.ToString() : "";
                var endSeq = pgSeqById.TryGetValue(so.EndProcessGroupId, out var es) ? es.ToString() : startSeq;
                var key = $"{so.ProductionBatch.ProductionBatchNo}|{startSeq}|{so.SectionName}|{endSeq}|{so.EndSectionName}|{so.OutsourceVendor}";
                if (!soReverseLookup.ContainsKey(so.Id))
                    soReverseLookup[so.Id] = key;
            }

            cache["SectionOutsource"] = soReverseLookup;
        }

        return cache;
    }

    /// <summary>
    /// 构建 OrderItem 复合键缓存（用于 ProductRequirement 导出时的 FK 解析）
    /// 映射：OrderItem.Id → { OrderNumber, Sequence }
    /// </summary>
    private async Task<Dictionary<int, (string orderNo, int sequence)>> BuildOrderItemExportCacheAsync(EntityDef def)
    {
        var cache = new Dictionary<int, (string, int)>();

        if (def.Columns.Any(c => c.FkRequiresJoin && c.FkEntityKey == "OrderItem"))
        {
            var orderItems = await _context.Set<OrderItem>()
                .Include(oi => oi.SalesOrder)
                .ToListAsync();

            foreach (var oi in orderItems)
            {
                var orderNo = oi.SalesOrder?.OrderNumber ?? "";
                cache[oi.Id] = (orderNo, oi.Sequence);
            }
        }

        return cache;
    }

    /// <summary>
    /// 构建出库记录反向缓存（用于 ProductionBatchInventory 导出）
    /// 映射：OutboundRecord.Id(long) → 出库日期（yyyy-MM-dd）
    /// ⚠️ OutboundRecord.Id 是 bigint，无法复用 <see cref="BuildFkReverseCacheForExportAsync"/>
    /// 的 int 键缓存（内部按 int 强转），故单独建一套 long 键缓存。
    /// </summary>
    private async Task<Dictionary<long, string>> BuildOutboundRecordExportCacheAsync(EntityDef def)
    {
        var cache = new Dictionary<long, string>();

        if (!def.Columns.Any(c => c.FkRequiresJoin && c.FkEntityKey == "OutboundRecord"))
            return cache;

        var outbounds = await _context.Set<MES.Data.Entities.Warehouse.OutboundRecord>()
            .Select(o => new { o.Id, o.OutboundDate })
            .ToListAsync();

        foreach (var o in outbounds)
            cache[o.Id] = o.OutboundDate.ToString("yyyy-MM-dd");

        return cache;
    }

    /// <summary>
    /// 解析导出时 FK 列的显示值
    /// </summary>
    private async Task<string?> ResolveFkExportValue(ColumnDef colDef, object entity,
        Dictionary<string, PropertyInfo> propertyCache,
        Dictionary<string, Dictionary<int, string>> fkReverseCache,
        Dictionary<int, (string orderNo, int sequence)> orderItemExportCache,
        Dictionary<long, string> outboundExportCache)
    {
        // 特殊处理：ProductRequirement → OrderItem 复合键
        if (colDef.FkRequiresJoin && colDef.FkEntityKey == "OrderItem")
        {
            if (colDef.FkTargetProperty != null &&
                propertyCache.TryGetValue(colDef.FkTargetProperty, out var oiIdProp))
            {
                var oiIdVal = oiIdProp.GetValue(entity);
                if (oiIdVal is int oiId && orderItemExportCache.TryGetValue(oiId, out var oiInfo))
                {
                    // "订单号"列 → 返回 SalesOrder.OrderNumber
                    if (colDef.FkLookupProperty == "Id")
                        return oiInfo.orderNo;
                    // "项次号"列 → 返回 Sequence
                    if (colDef.FkLookupProperty == "Sequence")
                        return oiInfo.sequence.ToString();
                }
            }
            return null;
        }

        // 特殊处理：ProcessGroup 复合键（ProductionBatchNo|SequenceNumber → ProcessGroupId）
        if (colDef.FkRequiresJoin && colDef.FkEntityKey == "ProcessGroup")
        {
            if (colDef.FkTargetProperty != null &&
                propertyCache.TryGetValue(colDef.FkTargetProperty, out var pgIdProp))
            {
                var pgIdVal = pgIdProp.GetValue(entity);
                if (pgIdVal is int pgId &&
                    fkReverseCache.TryGetValue("ProcessGroup", out var pgCache) &&
                    pgCache.TryGetValue(pgId, out var pgCompositeKey))
                {
                    var parts = pgCompositeKey.Split('|', 2);
                    if (colDef.FkLookupProperty == "SequenceNumber" && parts.Length > 1)
                        return parts[1]; // 返回 SequenceNumber
                }
            }
            return null;
        }

        // 特殊处理：SectionOutsource 复合键
        // 键 = 生产批号|起始组内序号|起始工段|截止组内序号|截止工段|委外单位
        if (colDef.FkRequiresJoin && colDef.FkEntityKey == "SectionOutsource")
        {
            if (colDef.FkTargetProperty != null &&
                propertyCache.TryGetValue(colDef.FkTargetProperty, out var soIdProp))
            {
                var soIdVal = soIdProp.GetValue(entity);
                if (soIdVal is int soId &&
                    fkReverseCache.TryGetValue("SectionOutsource", out var soCache) &&
                    soCache.TryGetValue(soId, out var soCompositeKey))
                {
                    var parts = soCompositeKey.Split('|');
                    if (colDef.FkLookupProperty == "ProductionBatchNo" && parts.Length > 0)
                        return parts[0];
                    if (colDef.FkLookupProperty == "StartGroupSequence" && parts.Length > 1)
                        return parts[1];
                    if (colDef.FkLookupProperty == "SectionName" && parts.Length > 2)
                        return await _sectionNameDisplay.ToDisplayAsync(parts[2]);
                    if (colDef.FkLookupProperty == "EndGroupSequence" && parts.Length > 3)
                        return parts[3];
                    if (colDef.FkLookupProperty == "EndSectionName" && parts.Length > 4)
                        return await _sectionNameDisplay.ToDisplayAsync(parts[4]);
                    if (colDef.FkLookupProperty == "OutsourceVendor" && parts.Length > 5)
                        return parts[5];
                }
            }
            return null;
        }

        // 特殊处理：出库记录（OutboundRecordId(long) → 出库日期 yyyy-MM-dd）
        // 同一入库号可分批多次出库，导出只带日期；导入侧再按「入库号 + 日期 + 支数 + 重量」四元组反查
        if (colDef.FkRequiresJoin && colDef.FkEntityKey == "OutboundRecord")
        {
            if (colDef.FkTargetProperty != null &&
                propertyCache.TryGetValue(colDef.FkTargetProperty, out var orIdProp) &&
                orIdProp.GetValue(entity) is long orId &&
                outboundExportCache.TryGetValue(orId, out var outboundDate))
            {
                return outboundDate;
            }
            return null;
        }

        // 常规FK解析
        if (colDef.FkEntityKey == null || colDef.FkTargetProperty == null)
            return null;

        if (!propertyCache.TryGetValue(colDef.FkTargetProperty, out var fkIdProp))
            return null;

        var fkIdValue = fkIdProp.GetValue(entity);
        if (fkIdValue == null)
            return null;

        if (fkReverseCache.TryGetValue(colDef.FkEntityKey, out var fkLookup) &&
            fkLookup.TryGetValue((int)fkIdValue, out var displayVal))
        {
            return displayVal;
        }

        return null;
    }

    /// <summary>
    /// 获取 FK 列的示例值（模板用）
    /// </summary>
    private string? GetFkSampleValue(ColumnDef colDef,
        Dictionary<string, Dictionary<int, string>> fkReverseCache)
    {
        if (colDef.FkEntityKey == null) return null;

        if (fkReverseCache.TryGetValue(colDef.FkEntityKey, out var lookup) && lookup.Count > 0)
        {
            return lookup.First().Value;
        }

        return null;
    }

    /// <summary>
    /// 导出时归一 WorkOrder / InventoryBatch 的 OrderItemIds（"1,2,3" → "1,2,3"）。
    /// <para>列值只输出「项次号」，订单域由同行的「订单号」列承担，列内不再重复订单号
    /// （2026-10-15 起；此前输出 <c>订单号|项次号;订单号|项次号</c>，因订单号在同一行已出现多次而纯冗余）。</para>
    /// <para>⚠️ 仍必须查库：<see cref="OrderItem.Sequence"/> 是「项次号（订单内唯一）」，跨订单必然重复，
    /// 只有叠加本行订单号过滤才能确认项次归属；顺带剔除已被删除的项次、并按项次号升序归一。</para>
    /// </summary>
    private async Task<string?> ResolveOrderItemIdsForExportAsync(string orderItemIds, string? salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(orderItemIds))
            return null;

        var ids = orderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (ids.Length == 0)
            return null;

        var idList = new List<int>();
        foreach (var id in ids)
        {
            if (int.TryParse(id.Trim(), out var parsed))
                idList.Add(parsed);
        }

        if (idList.Count == 0)
            return null;

        // 无订单域可校验时按存储值原样输出，绝不跨订单匹配（否则会串出其它订单的同序号项次）
        if (string.IsNullOrWhiteSpace(salesOrderNo))
            return string.Join(",", idList);

        // 订单号过滤（SQL Server 大小写不敏感）
        var sequences = await _context.Set<OrderItem>()
            .Where(oi => idList.Contains(oi.Sequence) && oi.SalesOrder.OrderNumber == salesOrderNo)
            .OrderBy(oi => oi.Sequence)
            .Select(oi => oi.Sequence)
            .ToListAsync();

        return sequences.Count == 0 ? null : string.Join(",", sequences);
    }

    #endregion
}
