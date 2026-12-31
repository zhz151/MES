using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Helpers;

namespace MES.Blazor.Helpers;

/// <summary>
/// 全站「配置表驱动的显示名」预加载（工段 / 生产模式 / 枚举显示 / 枚举排序 / 字典），
/// 把配置表映射注入各静态 Helper（SectionDisplayHelper / ProcessDisplayHelper / EnumHelper / DictValueDisplayHelper）。
/// <para>
/// ⚠️ 桌面 <c>MainLayout</c> 与手机 <c>MobileLayout</c> 必须共用本方法 —— 两壳各写一份必然漂移。
/// 2026-09-27 事故即此：<c>MobileLayout</c> 一个映射都没加载，手机端不仅配置表改过名的工段
/// （含全部自定义工段）显示英文，连被改过名的工段 / 生产模式 / 枚举 / 字典名也全部回落静态兜底常量。
/// 当前工段键空间 39 个（32 生产工段 + 7 检验项槽位；检验项共 8 项，其中「表检」<c>Inspection</c> 在 32 生产工段内），
/// 全部在 <see cref="MES.Core.Constants.SectionKeys.All"/> 内，故任何工段 Key 都能回落
/// <see cref="MES.Core.Constants.SectionKeys.ToChinese"/> 得到标准中文名。
/// </para>
/// </summary>
public static class DisplayMapPreloader
{
    /// <summary>已登录时预加载全部显示映射；未登录直接返回（不发起任何请求）。</summary>
    public static async Task InitializeAsync(IServiceProvider services)
    {
        var authState = await services.GetRequiredService<AuthenticationStateProvider>()
            .GetAuthenticationStateAsync();

        // 未登录不预加载显示映射：避免未认证 API 调用触发 AuthHttpClient
        // 401 → 刷新失败 → NavigateTo("/login", true) 强制重载 → 无限循环
        if (authState.User.Identity?.IsAuthenticated != true)
            return;

        // 预加载工段显示映射（Key→中文），供全站 SectionDisplayHelper 显示使用
        await services.GetRequiredService<StandardWorkDayService>().RefreshSectionNameMapAsync();

        // 预加载生产模式显示映射（Key→中文），供全站 ProcessDisplayHelper 显示使用
        await services.GetRequiredService<ProcessDefinitionService>().RefreshProcessNameMapAsync();

        // 预加载枚举显示配置（EnumKey→Value→DisplayName），注入 EnumHelper 覆盖
        // （配置表优先，兜底 EnumHelper 静态字典），全站 DisplayHelper/DataExchange/打印自动生效
        var enumDisplayMap = await services.GetRequiredService<EnumDisplayDefinitionService>().GetDisplayMapAsync();
        if (enumDisplayMap != null)
        {
            foreach (var kvp in enumDisplayMap)
                EnumHelper.ApplyEnumOverrides(kvp.Key, kvp.Value);
        }

        // 预加载枚举排序配置（EnumKey→有序选项），注入 EnumHelper.ApplyEnumOrder，
        // 列筛选/表单下拉按 DisplayOrder 排序
        var enumOptionsMap = await services.GetRequiredService<EnumDisplayDefinitionService>().GetOptionsMapAsync();
        if (enumOptionsMap != null)
        {
            foreach (var kvp in enumOptionsMap)
            {
                var order = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var opt in kvp.Value)
                    order[opt.Value] = opt.DisplayOrder;
                EnumHelper.ApplyEnumOrder(kvp.Key, order);
            }
        }

        // 预加载字典显示映射（DictKey→Value→DisplayName），供 DictValueDisplayHelper 显示使用
        // （setter 赋值自动触发 OverrideMapChanged 事件，页面订阅后重建选项并重渲染）
        var dictDisplayMap = await services.GetRequiredService<DictValueDefinitionService>().GetDisplayMapAsync();
        if (dictDisplayMap != null)
            DictValueDisplayHelper.OverrideMap = dictDisplayMap;

        // 预加载质量阈值配置（QualityThreshold）：注入质量照片张数上限（QualityPhotoLimits，缺项/失败回退默认值）
        var qualityThresholdResp = await services.GetRequiredService<ConfigParameterService>()
            .GetConfigMapAsync(QualityThresholdKeys.Category);
        QualityPhotoLimits.ApplyConfig(qualityThresholdResp?.Success == true ? qualityThresholdResp.Data : null);

        // 预加载生产阈值（ProductionThreshold）：注入生产记录照片张数上限（ProductionRecordPhotoLimits）
        var productionThresholdResp = await services.GetRequiredService<ConfigParameterService>()
            .GetConfigMapAsync(ProductionRecordPhotoLimits.ConfigCategory);
        ProductionRecordPhotoLimits.ApplyConfig(productionThresholdResp?.Success == true ? productionThresholdResp.Data : null);

        // 预加载设备阈值（EquipmentThreshold）：注入维修记录照片张数上限（RepairOrderPhotoLimits）与默认周期
        var equipmentThresholdResp = await services.GetRequiredService<ConfigParameterService>()
            .GetConfigMapAsync(EquipmentThresholdKeys.Category);
        RepairOrderPhotoLimits.ApplyConfig(equipmentThresholdResp?.Success == true ? equipmentThresholdResp.Data : null);
        EquipmentDefaults.ApplyConfig(equipmentThresholdResp?.Success == true ? equipmentThresholdResp.Data : null);

        // 预加载班次阈值（ShiftThreshold）：注入班次时间窗（ShiftHelper）
        var shiftThresholdResp = await services.GetRequiredService<ConfigParameterService>()
            .GetConfigMapAsync(ShiftThresholdKeys.Category);
        ShiftHelper.ApplyConfig(shiftThresholdResp?.Success == true ? shiftThresholdResp.Data : null);

        // 预加载合同重量校验（ContractWeight）：注入上下限（ContractWeightLimits，订单新建/详情用）
        var contractWeightResp = await services.GetRequiredService<ConfigParameterService>()
            .GetConfigMapAsync(ContractWeightLimits.Category);
        ContractWeightLimits.ApplyConfig(contractWeightResp?.Success == true ? contractWeightResp.Data : null);

        // 预加载单位信息（「系统-单位信息」）：桌面/手机顶栏标题（单位名称 · 系统标题）；失败回落默认标题
        var systemProfileResp = await services.GetRequiredService<SystemProfileService>().GetAsync();
        SystemProfileDisplay.ApplyConfig(systemProfileResp?.Success == true ? systemProfileResp.Data : null);

        // 预加载打印配置（「系统-打印配置」）：细类配置标题 + 统一页脚 + 列表打印约定，
        // 注入前端 Helper 并推给 JS（openPrintWindow 的窗口标题/h2/页脚、printRawHtmlWithStyles 的窗口标题、
        // openPdfFromApi 的列数上限校验用）；失败回落默认配置
        var printTitleResp = await services.GetRequiredService<PrintTitleConfigService>().GetAsync();
        var printTitleDto = printTitleResp?.Success == true ? printTitleResp.Data : null;
        PrintTitleDisplayHelper.ApplyConfig(printTitleDto);
        var operatorName = ResolveOperatorName(authState.User);
        PrintFooterDisplayHelper.ApplyConfig(printTitleDto, operatorName);
        try
        {
            var js = services.GetRequiredService<IJSRuntime>();
            await js.InvokeVoidAsync(
                "setPrintTitleConfig",
                PrintTitleDisplayHelper.BuildOverridesByDefaultTitle(printTitleDto));
            await js.InvokeVoidAsync(
                "setPrintFooterConfig",
                PrintFooterDisplayHelper.OperatorName,
                printTitleDto?.FooterShowOperator ?? true,
                printTitleDto?.FooterShowPrintTime ?? true);
            await js.InvokeVoidAsync(
                "setPrintListLayoutConfig",
                PrintLayoutOrientations.Normalize(printTitleDto?.ListPageOrientation),
                printTitleDto?.ListMinFontSize ?? PrintLayoutDefaults.ListMinFontSize,
                printTitleDto?.ListShowSequenceColumn ?? PrintLayoutDefaults.ListShowSequenceColumn);
        }
        catch (Exception ex) { Console.WriteLine($"打印配置推送 JS 失败：{ex.Message}"); }
    }

    /// <summary>取当前登录用户名（与 JWT 原始键一致：name → ClaimTypes.Name → name → email）</summary>
    private static string ResolveOperatorName(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return "system";
        var name = user.Identity?.Name;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst("name")?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst(ClaimTypes.Email)?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst("email")?.Value;
        return string.IsNullOrWhiteSpace(name) ? "system" : name.Trim();
    }
}
