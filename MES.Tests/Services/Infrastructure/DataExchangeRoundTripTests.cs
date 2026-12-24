using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Services.DataExchange;
using MES.Tests.Services;
using MES.Tests.Tests;
using OfficeOpenXml;

namespace MES.Tests;

/// <summary>
/// 数据工具（DataExchange）全注册实体「下载模板 / 导出 / 上传导入」参数化往返测试。
/// 三组用例，逐实体（全部注册实体，当前 93 个）执行：
///  A. 模板表头与导出列完全一致，且含恰好 1 行示例；
///  B. 空库模板可被预览解析（不抛异常、识别 1 行）；
///  C. 往返：造 1 条样例（含 FK 依赖闭包）→ 导出 → 预览 0 错误 → 导入成功 → 再导出逐格一致（忽略自增 ID 列）。
/// </summary>
public class DataExchangeRoundTripTests : TestBase
{
    public static IEnumerable<object[]> AllEntityKeys =>
        DataExchangeRegistry.Registry.Keys
            .OrderBy(k => k, StringComparer.Ordinal)
            .Select(k => new object[] { k });

    private (DataExportService export, TestableDataImportService import) CreatePair(AppDbContext ctx)
    {
        var sectionMock = new Mock<ISectionNameDisplayService>();
        sectionMock.Setup(x => x.ToDisplayAsync(It.IsAny<string?>()))
            .ReturnsAsync((string? v) => SectionKeys.ToChinese(v));
        sectionMock.Setup(x => x.GetSectionNameMapAsync())
            .ReturnsAsync(SectionKeys.KeyToChinese);
        var export = new DataExportService(ctx, sectionMock.Object, CreateProcessDefinitionServiceMock());
        var import = new TestableDataImportService(ctx, new Mock<ILogger<DataImportService>>().Object);
        return (export, import);
    }

    [Theory]
    [MemberData(nameof(AllEntityKeys))]
    public async Task 模板_表头与导出列一致且恰有一行示例(string entityKey)
    {
        var def = DataExchangeRegistry.Registry[entityKey];
        using var ctx = CreateDbContext();
        var (export, _) = CreatePair(ctx);

        var template = await export.GenerateTemplateAsync(entityKey);
        var (headers, rows) = ReadSheet(template);

        headers.Should().Equal(def.ExportColumns.Select(c => c.Header),
            $"{entityKey} 模板表头应与 ExportColumns 一致");
        rows.Should().HaveCount(1, $"{entityKey} 模板应有且仅有 1 行示例");
        rows[0].Should().HaveCount(def.ExportColumns.Count,
            $"{entityKey} 模板示例行列数应与表头一致");
    }

    [Theory]
    [MemberData(nameof(AllEntityKeys))]
    public async Task 空库模板_预览可解析且识别一行(string entityKey)
    {
        using var ctx = CreateDbContext();
        var (export, import) = CreatePair(ctx);

        var template = await export.GenerateTemplateAsync(entityKey);
        var preview = await import.PreviewAsync(entityKey, template, "test");

        preview.TotalRows.Should().Be(1, $"{entityKey} 模板示例行应被解析为 1 行");
        preview.RowResults.Should().HaveCount(1, $"{entityKey} 应产出 1 条行结果");
    }

    [Theory]
    [MemberData(nameof(AllEntityKeys))]
    public async Task 往返_导出_预览_导入_再导出_一致(string entityKey)
    {
        DictValueDisplayHelper.OverrideMap = null;
        try
        {
            var def = DataExchangeRegistry.Registry[entityKey];
            using var ctx = CreateDbContext();
            var (export, import) = CreatePair(ctx);

            var graph = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            await SeedEntityAsync(ctx, entityKey, graph);

            var beforeBytes = await export.ExportAsync(entityKey);
            var preview = await import.PreviewAsync(entityKey, beforeBytes, "test");
            preview.TotalRows.Should().Be(1, $"{entityKey} 导出的 1 条数据应被解析为 1 行");
            if (preview.ErrorCount > 0)
            {
                var errs = preview.RowResults.SelectMany(r => r.Errors);
                throw new Xunit.Sdk.XunitException($"{entityKey} 预览校验失败: {string.Join("; ", errs)}");
            }

            ImportResult result;
            try
            {
                result = await import.ImportAsync(entityKey, beforeBytes, "test");
            }
            catch (BusinessException ex)
            {
                throw new Xunit.Sdk.XunitException($"{entityKey} 导入失败（BusinessException）: {ex.Message}");
            }

            result.FailedCount.Should().Be(0,
                $"{entityKey} 导入不应有失败行: {string.Join(" | ", result.Errors.Select(e => $"第{e.RowNumber}行 {e.Message}"))}");
            result.Errors.Should().BeEmpty($"{entityKey} 导入不应返回错误列表");
            result.HasRolledBack.Should().BeFalse($"{entityKey} 导入不应回滚: {result.RollbackReason}");

            var afterBytes = await export.ExportAsync(entityKey);
            var (beforeHeaders, beforeRows) = ReadSheet(beforeBytes);
            var (afterHeaders, afterRows) = ReadSheet(afterBytes);

            afterHeaders.Should().Equal(beforeHeaders, $"{entityKey} 再导出表头应一致");
            beforeRows.Should().HaveCount(1, $"{entityKey} 导出应有 1 行");
            afterRows.Should().HaveCount(1, $"{entityKey} 再导出应有 1 行");

            var ignoreCols = def.ExportColumns
                .Select((c, i) => (c, i))
                .Where(x => x.c.Property == "Id")
                .Select(x => x.i)
                .ToHashSet();

            for (var col = 0; col < beforeHeaders.Count; col++)
            {
                if (ignoreCols.Contains(col)) continue;
                afterRows[0][col].Should().Be(beforeRows[0][col],
                    $"{entityKey} 列「{beforeHeaders[col]}」往返后不一致（导出前='{beforeRows[0][col]}'，再导出='{afterRows[0][col]}'）");
            }
        }
        finally
        {
            DictValueDisplayHelper.OverrideMap = null;
        }
    }

    private static (List<string> headers, List<List<string>> rows) ReadSheet(byte[] bytes)
    {
        using var package = new ExcelPackage(new MemoryStream(bytes));
        var sheet = package.Workbook.Worksheets[0];
        var colCount = sheet.Dimension?.End.Column ?? 0;
        var lastRow = sheet.Dimension?.End.Row ?? 0;

        var headers = new List<string>();
        for (var c = 1; c <= colCount; c++)
            headers.Add(sheet.Cells[1, c].Text?.Trim() ?? "");

        var rows = new List<List<string>>();
        for (var r = 2; r <= lastRow; r++)
        {
            var row = new List<string>();
            for (var c = 1; c <= colCount; c++)
                row.Add(sheet.Cells[r, c].Text?.Trim() ?? "");
            if (row.Any(v => v.Length > 0))
                rows.Add(row);
        }
        return (headers, rows);
    }

    /// <summary>
    /// 造 1 条样例数据（含 FK 依赖闭包的递归种子），落库后返回图。
    /// 同一实体的循环依赖以 "__seeding__" 前缀防环。
    /// </summary>
    private async Task<object> SeedEntityAsync(AppDbContext ctx, string entityKey, Dictionary<string, object> graph)
    {
        if (graph.TryGetValue(entityKey, out var existing)) return existing;
        var seedingKey = "__seeding__" + entityKey;
        if (graph.ContainsKey(seedingKey))
            throw new InvalidOperationException($"种子依赖存在环: {entityKey}");

        graph[seedingKey] = true;
        var def = DataExchangeRegistry.Registry[entityKey];

        // 先递归种子 FK 依赖（去重、忽略自引用/未注册）
        var fkKeys = def.Columns
            .Where(c => c.IsFkColumn && c.FkEntityKey != null)
            .Select(c => c.FkEntityKey!)
            .Where(k => !string.Equals(k, entityKey, StringComparison.Ordinal) && DataExchangeRegistry.Registry.ContainsKey(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var fkKey in fkKeys)
            await SeedEntityAsync(ctx, fkKey, graph);

        var entity = Activator.CreateInstance(def.Type)
            ?? throw new InvalidOperationException($"无法实例化实体: {def.Type.FullName}");
        PopulateEntity(def, entity, graph);
        ctx.Add(entity);
        await ctx.SaveChangesAsync();

        graph.Remove(seedingKey);
        graph[entityKey] = entity;
        return entity;
    }

    private static void PopulateEntity(EntityDef def, object entity, Dictionary<string, object> graph)
    {
        foreach (var colDef in def.Columns)
        {
            if (colDef.Property == "Id") continue;

            if (colDef.IsFkColumn)
            {
                if (colDef.FkEntityKey != null && graph.TryGetValue(colDef.FkEntityKey, out var target)
                    && colDef.FkTargetProperty != null)
                {
                    var targetId = target.GetType().GetProperty("Id")?.GetValue(target);
                    SetPropertyValue(entity, colDef.FkTargetProperty, targetId);
                    // 非 join 的普通 FK：同时回填源实体上的业务键属性（如 OrderNumber）
                    if (!colDef.FkRequiresJoin && colDef.Property != null && colDef.FkLookupProperty != null)
                    {
                        var lookupVal = target.GetType().GetProperty(colDef.FkLookupProperty)?.GetValue(target);
                        SetPropertyValue(entity, colDef.Property, lookupVal);
                    }
                }
                continue;
            }

            if (colDef.Property == null) continue;
            var prop = def.Type.GetProperty(colDef.Property, BindingFlags.Public | BindingFlags.Instance);
            if (prop == null || !prop.CanWrite) continue;

            var value = SampleValue(def, colDef, prop);
            if (value == null) continue;
            SetPropertyValue(entity, colDef.Property, value);
        }
    }

    private static object? SampleValue(EntityDef def, ColumnDef colDef, PropertyInfo prop)
    {
        var propType = prop.PropertyType;
        var underlying = Nullable.GetUnderlyingType(propType) ?? propType;

        if (colDef.IsEnum && colDef.EnumType != null)
            return Enum.GetValues(colDef.EnumType).GetValue(0);
        if (underlying.IsEnum)
            return Enum.GetValues(underlying).GetValue(0);
        if (underlying == typeof(bool)) return true;
        if (underlying == typeof(int)) return 1;
        if (underlying == typeof(long)) return 1L;
        if (underlying == typeof(short)) return (short)1;
        if (underlying == typeof(decimal)) return 12.5m;
        if (underlying == typeof(double)) return 1.5d;
        if (underlying == typeof(float)) return 1.5f;
        if (underlying == typeof(DateTime)) return new DateTime(2026, 3, 15);
        if (underlying == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 3, 15, 0, 0, 0, TimeSpan.Zero);
        if (underlying == typeof(string)) return SampleString(def, colDef.Property!);
        return null;
    }

    private static string? SampleString(EntityDef def, string prop)
    {
        // 特殊格式 / 自由组合列：留空（OrderItemIds 为必填系统列，给占位值）
        if (prop is "AdditionalBatchEntries" or "ReportDuties" or "DefaultSections")
            return null;
        if (prop == "OrderItemIds")
            return "1";

        // 工段定义表 SectionName 存中文显示名（非英文 Key），且导入/导出两侧均不走工段归一
        if (def.Key == "StandardWorkDay" && prop == "SectionName")
            return "冷轧";

        return prop switch
        {
            "ProductionBatchNo" => "B_REF",
            "OrderNumber" => "SO_001",
            "OrderNo" => "WW_001",
            "SalesOrderNo" => "SO_001",
            "WorkOrderNo" => "WO_001",
            "StandardNo" or "StandardCode" => "STD_001",
            "InventoryBatchNo" => "IB_001",
            "EquipmentCode" => "EQ_001",
            "SupplierName" => "SUP_001",
            "SupplierFullName" => "SUP_001全称",
            "VendorCode" or "OutsourceVendor" or "VendorName" => "V_001",
            "PackagingNo" => "PKG_001",
            "CertificateNo" => "CERT_001",
            "Code" => "WH001",
            "SectionName" or "EndSectionName" or "CurrentSectionName" or "NextSectionName" or "SectionKey" => "ColdRolling",
            "ProcessName" or "EndProcessName" or "ProcessGroupName" or "CurrentGroupName"
                or "NextProcess" or "GroupName" or "ProcessKey" => "ColdRoll60",
            "ProcessType" => "Piercing",
            "ManufacturingSpec" or "Specification" or "BilletSpec" or "RollingSpec" or "ProcessSpecification"
                or "RawMaterialSpec" or "RoundBarSpec" or "PiercingSpec" or "TargetSpecification"
                or "OutSpecification" => "SPEC",
            "DataSource" => "SCAN",
            "CompletedDataSource" => "MANUAL",
            "Module" => "Order",
            "ProductStatus" => "RoughTube",
            "InboundSource" => "Purchase",
            "SourceName" => "SRC_001",
            "FixedLength" => "6000",
            _ => "V_" + prop,
        };
    }

    private static void SetPropertyValue(object entity, string propertyName, object? value)
    {
        if (value == null) return;
        var prop = entity.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        if (prop == null || !prop.CanWrite) return;

        var targetType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        if (targetType.IsInstanceOfType(value))
        {
            prop.SetValue(entity, value);
            return;
        }
        if (targetType == typeof(string))
        {
            prop.SetValue(entity, value.ToString());
            return;
        }
        if (targetType.IsEnum && value is string s)
        {
            prop.SetValue(entity, Enum.Parse(targetType, s, ignoreCase: true));
            return;
        }
        prop.SetValue(entity, Convert.ChangeType(value, targetType));
    }
}
