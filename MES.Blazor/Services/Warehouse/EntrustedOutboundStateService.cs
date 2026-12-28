using MES.Core.DTOs.Materials;
using MES.Core.Enums;

namespace MES.Blazor.Services;

/// <summary>
/// 对外加工库：库存列表（勾选）→ 出库录入页 之间共享选中台账（仿标准仓库 <see cref="OutboundStateService"/>）。
/// </summary>
public class EntrustedOutboundStateService
{
    /// <summary>选中的台账批次（来料区出库；成品区出库）</summary>
    public List<EntrustedInventoryDto> SelectedBatches { get; set; } = new();

    /// <summary>库区（来料区/成品区）</summary>
    public EntrustedInventoryStage Stage { get; set; }

    public void Clear()
    {
        SelectedBatches.Clear();
    }
}
