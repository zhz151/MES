using Microsoft.AspNetCore.Components;
using MudBlazor;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 系统-单位授权（2026-12-28，仅超级管理员可见）：单行配置 —— 单位管理员用户名 / 页面白名单 / 数据工具可见实体清单。
/// 页面白名单树由 AppMenu.Root 渲染（仅取 UnitAccessCatalog 登记的可配置叶子），菜单定义来自 UnitAccessCatalog。
/// </summary>
public partial class UnitAccess
{
    private UnitAccessConfigDto? _formData;
    private bool _loading = true;
    private bool _saving;

    private HashSet<string> _selectedRoutes = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _selectedEntities = new(StringComparer.OrdinalIgnoreCase);

    private List<EntityInfo> _entities = new();
    private List<EntityGroup> _entityGroups = new();
    private readonly List<MenuSection> _sections = BuildSections();

    private sealed record LeafItem(string Label, string Route, int Depth);
    private sealed record MenuSection(string Label, bool IsSingleLeaf, List<LeafItem> Leaves);
    private sealed record EntityGroup(string Context, List<EntityInfo> Entities);

    private static List<MenuSection> BuildSections()
    {
        var sections = new List<MenuSection>();
        foreach (var node in AppMenu.Root)
        {
            var leaves = new List<LeafItem>();
            if (node.IsLeaf)
            {
                AddLeaf(node, 0, leaves);
            }
            else
            {
                foreach (var child in node.Children)
                    CollectLeaves(child, 0, leaves);
            }
            if (leaves.Count == 0) continue;
            sections.Add(new MenuSection(node.Label, node.IsLeaf, leaves));
        }
        return sections;
    }

    private static void CollectLeaves(AppMenuNode node, int depth, List<LeafItem> leaves)
    {
        if (node.IsLeaf)
        {
            AddLeaf(node, depth, leaves);
            return;
        }
        foreach (var child in node.Children)
            CollectLeaves(child, depth + 1, leaves);
    }

    private static void AddLeaf(AppMenuNode node, int depth, List<LeafItem> leaves)
    {
        if (string.IsNullOrWhiteSpace(node.Href)) return;
        var route = UnitAccessCatalog.NormalizePath(node.Href);
        if (!UnitAccessCatalog.IsUnitConfigurableLeaf(route)) return;
        leaves.Add(new LeafItem(node.Label, route, depth));
    }

    protected override async Task OnInitializedAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var entitiesResult = await DataExchangeService.GetEntitiesAsync();
            _entities = entitiesResult.Success && entitiesResult.Data != null
                ? entitiesResult.Data
                : new List<EntityInfo>();
            _entityGroups = _entities
                .GroupBy(e => string.IsNullOrWhiteSpace(e.Context) ? "其它" : e.Context)
                .Select(g => new EntityGroup(g.Key, g.ToList()))
                .ToList();

            var result = await UnitAccessConfigService.GetAsync();
            if (!result.Success || result.Data == null)
            {
                Snackbar.Add(result.Message ?? "加载配置失败", Severity.Error);
                return;
            }

            _formData = result.Data;
            if (result.Data.Configured)
            {
                _selectedRoutes = new HashSet<string>(
                    (result.Data.AllowedRoutes ?? new List<string>())
                        .Select(UnitAccessCatalog.NormalizePath)
                        .Where(UnitAccessCatalog.IsUnitConfigurableLeaf),
                    StringComparer.OrdinalIgnoreCase);
                _selectedEntities = new HashSet<string>(
                    result.Data.AllowedDataEntities ?? new List<string>(),
                    StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                // 无配置行 = 不限制 → 默认全选
                _selectedRoutes = new HashSet<string>(
                    UnitAccessCatalog.GetAllLeafRoutes(), StringComparer.OrdinalIgnoreCase);
                _selectedEntities = new HashSet<string>(
                    _entities.Select(e => e.Key), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _loading = false;
        }
    }

    private bool IsRouteSelected(string route) => _selectedRoutes.Contains(route);

    private void SetRouteSelected(string route, bool selected)
    {
        if (selected) _selectedRoutes.Add(route);
        else _selectedRoutes.Remove(route);
        StateHasChanged();
    }

    private int CountSectionSelected(MenuSection section)
        => section.Leaves.Count(l => _selectedRoutes.Contains(l.Route));

    // 一级分组复选框：只要有任一子项勾选就显示为勾选（原“全部勾选才显示勾”会让部分勾选的一级菜单
    // 看起来像没勾，易误导）；点击后仍按全选/全不选处理。
    private bool IsSectionSelected(MenuSection section)
        => section.Leaves.Any(l => _selectedRoutes.Contains(l.Route));

    private void SetSectionSelected(MenuSection section, bool selected)
    {
        foreach (var leaf in section.Leaves)
        {
            if (selected) _selectedRoutes.Add(leaf.Route);
            else _selectedRoutes.Remove(leaf.Route);
        }
        StateHasChanged();
    }

    private bool IsEntitySelected(string key) => _selectedEntities.Contains(key);

    private void SetEntitySelected(string key, bool selected)
    {
        if (selected) _selectedEntities.Add(key);
        else _selectedEntities.Remove(key);
        StateHasChanged();
    }

    private int CountGroupSelected(EntityGroup group)
        => group.Entities.Count(e => _selectedEntities.Contains(e.Key));

    // 数据类型分组复选框：口径同页面白名单一级分组 —— 任一实体勾选即显示勾选；点击仍按全选/全不选处理。
    private bool IsGroupSelected(EntityGroup group)
        => group.Entities.Any(e => _selectedEntities.Contains(e.Key));

    private void SetGroupSelected(EntityGroup group, bool selected)
    {
        foreach (var entity in group.Entities)
        {
            if (selected) _selectedEntities.Add(entity.Key);
            else _selectedEntities.Remove(entity.Key);
        }
        StateHasChanged();
    }

    private async Task SaveAsync()
    {
        if (_formData == null) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(_formData.UnitAdminUserName))
            errors.Add("单位管理员用户名不能为空");
        if (_selectedRoutes.Count == 0)
            errors.Add("至少需要勾选一个允许访问的页面");
        if (errors.Any())
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _saving = true;
        StateHasChanged();
        try
        {
            var dto = new UnitAccessConfigDto
            {
                Id = _formData.Id,
                UnitAdminUserName = _formData.UnitAdminUserName?.Trim() ?? string.Empty,
                AllowedRoutes = UnitAccessCatalog.GetAllLeafRoutes()
                    .Where(_selectedRoutes.Contains)
                    .ToList(),
                AllowedDataEntities = _entities
                    .Where(e => _selectedEntities.Contains(e.Key))
                    .Select(e => e.Key)
                    .ToList(),
                Remark = string.IsNullOrWhiteSpace(_formData.Remark) ? null : _formData.Remark.Trim(),
            };

            var result = await UnitAccessConfigService.SaveAsync(dto);
            if (result.Success)
            {
                Snackbar.Add("保存成功，相关用户需重新登录（或刷新令牌）生效", Severity.Success);
                await LoadAsync();
            }
            else
            {
                Snackbar.Add(result.Message ?? "保存失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"保存失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _saving = false;
            StateHasChanged();
        }
    }
}
