using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.Models;

namespace MES.Core.Interfaces.Materials;

/// <summary>
/// 受托加工库台账服务（一张台账表，Stage 区分来料区/成品区）。
/// 三类用户作业：来料进库 / 成品入库 / 成品交付出库（各自管理事务）；
/// 原料生产出库与回退由生产批次链路调用（不自行保存，事务由调用方组合）。
/// </summary>
public interface IEntrustedInventoryService
{
    /// <summary>分页查询（按库区/客户/受托加工单/入库日期筛选）。</summary>
    Task<PagedResult<EntrustedInventoryDto>> GetPagedAsync(EntrustedInventoryQueryParams query);

    /// <summary>
    /// 取可领用的「对外料投产」出库记录（尚未被任何生产批次投料明细引用的来料区 RawIssue 记录），
    /// 供生产批次开卡投料候选（两段式：先原料出库、再建批整笔引用）。可按受托加工单号/项次收窄。
    /// </summary>
    Task<List<AvailableEntrustedRawIssueDto>> GetAvailableRawIssuesAsync(string? orderNo = null, int? sequence = null);

    /// <summary>对外原料进库（Stage=Raw）；委托客户/缺省来料字段由受托加工单推导。</summary>
    Task<EntrustedInventoryDto> CreateRawInboundAsync(CreateEntrustedRawInboundRequest request);

    /// <summary>受托加工库成品入库（Stage=Finished，按生产批号）。</summary>
    Task<EntrustedInventoryDto> CreateFinishedInboundAsync(CreateEntrustedFinishedInboundRequest request);

    /// <summary>对外原料进库-批量（列表输入一次性提交，单事务原子落库）。</summary>
    Task<List<EntrustedInventoryDto>> CreateRawInboundBatchAsync(List<CreateEntrustedRawInboundRequest> requests);

    /// <summary>对外加工成品入库-批量（列表输入一次性提交，单事务原子落库）。</summary>
    Task<List<EntrustedInventoryDto>> CreateFinishedInboundBatchAsync(List<CreateEntrustedFinishedInboundRequest> requests);

    /// <summary>按「加工单号」({OrderNo}-{Sequence:D2}) 查找受托加工单行，回带来料/交付缺省值；未命中返回 null。</summary>
    Task<EntrustedOrderLineDto?> LookupOrderLineAsync(string fullOrderNo);

    /// <summary>
    /// 按「生产批号」查询对外加工成品入库所需信息（加工单号 / 普通入库日期 / 是否含普通入库工段）。
    /// 未命中返回 null。
    /// </summary>
    Task<EntrustedProductionBatchDto?> LookupProductionBatchAsync(string productionBatchNo);

    /// <summary>出库历史分页（原料生产出库 / 成品交付出库）。</summary>
    Task<PagedResult<EntrustedOutboundRecordDto>> GetOutboundPagedAsync(EntrustedOutboundQueryParams query);

    /// <summary>对外成品交付出库：扣减成品批次结余、生成 FinishedDeliver 记录并回写受托加工单状态。</summary>
    Task<EntrustedInventoryDto> CreateFinishedDeliveryAsync(CreateEntrustedDeliveryRequest request);

    /// <summary>
    /// 对外原料生产出库（库存列表批量出库，两段式第一段）：扣减原料批次结余、生成 RawIssue 记录。
    /// <para>⚠️ 自行开事务并 SaveChanges。生产批次建/编辑时反向引用该 RawIssue 记录（整笔一对一），不再二次扣减。</para>
    /// </summary>
    Task<EntrustedInventoryDto> CreateRawIssueAsync(CreateEntrustedRawIssueRequest request);

    /// <summary>
    /// 更正台账批次（入库历史内联更正）。
    /// 剩余量按「原入库量 − 已出库量」重算，入库量不得小于已出库量；成品区生产批号必填。
    /// </summary>
    Task<EntrustedInventoryDto> UpdateBatchAsync(int id, UpdateEntrustedBatchRequest request);

    /// <summary>删除台账批次（仅限尚无任何出库记录的批次；有出库记录须更正入库量而非删除）。</summary>
    Task DeleteBatchAsync(int id);

    /// <summary>
    /// 更正出库记录（出库历史内联更正）：按「新量 − 原量」反向回补台账结余，结余不得为负；
    /// 成品交付出库更正后重算受托加工单状态。已被生产批次投料引用的记录不得改动支数/重量。
    /// </summary>
    Task UpdateOutboundAsync(int id, UpdateEntrustedOutboundRequest request);

    /// <summary>
    /// 删除出库记录：将支数/重量归还台账结余并移除记录；成品交付出库删除后重算受托加工单状态。
    /// 已被生产批次投料引用的记录不得删除。
    /// </summary>
    Task DeleteOutboundAsync(int id);

    /// <summary>打印选中的库存台账（PDF，列按前端当前显隐传入）。</summary>
    Task<byte[]> PrintStockSelectedAsync(InventoryPrintSelectedRequest request);

    /// <summary>打印选中的入库历史台账（PDF，列按前端当前显隐传入）。</summary>
    Task<byte[]> PrintInboundSelectedAsync(InventoryPrintSelectedRequest request);

    /// <summary>打印选中的出库历史记录（PDF，列按前端当前显隐传入）。</summary>
    Task<byte[]> PrintOutboundSelectedAsync(OutboundPrintSelectedRequest request);
}
