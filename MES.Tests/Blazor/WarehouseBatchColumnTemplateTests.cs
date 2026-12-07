using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Core.Constants;
using FluentAssertions;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 仓库入库统一列模板（新建入库页 / 入库历史页共用）回归测试。
/// 锁：列总数、7 分组顺序、包装编号位置与适用仓库、创建页列数、已移除的列。
/// </summary>
public class WarehouseBatchColumnTemplateTests
{
    [Fact]
    public void Build_列表页_共42列且按7分组顺序声明()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);

        cols.Should().HaveCount(42);

        // 分组号必须单调不减（声明顺序即显示顺序）
        var groupKeys = cols.Select(c => c.GroupKey ?? 0).ToList();
        groupKeys.Should().BeInAscendingOrder();

        cols.Select(c => c.GroupKey).Distinct().Should()
            .BeEquivalentTo(new int?[] { 1, 2, 3, 4, 5, 6, 7 });
    }

    [Fact]
    public void Build_新建页_共29列且无列表专有列()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: true);

        cols.Should().HaveCount(29);
        cols.Select(c => c.Key).Should().NotContain(new[]
        {
            "InventoryBatchNo", "StandardGrade", "OrderMatch",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime"
        });
    }

    [Fact]
    public void Build_包装编号紧随附加生产批号且在来源信息组()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);

        var addIdx = cols.FindIndex(c => c.Key == "AdditionalBatchEntries");
        var pkgIdx = cols.FindIndex(c => c.Key == "PackagingNo");

        addIdx.Should().BeGreaterThanOrEqualTo(0);
        pkgIdx.Should().Be(addIdx + 1);
        cols[pkgIdx].GroupKey.Should().Be(WarehouseBatchColumnTemplate.GroupSource);
        cols[pkgIdx].GroupName.Should().Be("来源信息");
    }

    [Fact]
    public void Apply_包装编号仅成品两库默认显示_其余仓库可选但默认关闭()
    {
        foreach (var wh in new[]
                 {
                     WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.ExternalFinished,
                     WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(cols, wh, isCreatePage: false);
            var col = cols.First(c => c.Key == "PackagingNo");
            col.IsApplicable.Should().BeTrue($"{wh} 应可在「字段」面板中选择包装编号");
            col.Visible.Should().BeFalse($"{wh} 包装编号默认关闭");
        }

        foreach (var wh in new[] { WarehouseCodes.FinishedGoods, WarehouseCodes.FinishedStock })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(cols, wh, isCreatePage: false);
            var col = cols.First(c => c.Key == "PackagingNo");
            col.IsApplicable.Should().BeTrue();
            col.Visible.Should().BeTrue($"{wh} 包装编号默认显示");
        }
    }

    [Fact]
    public void Build_成品归属在工单信息组末尾()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);

        var matchIdx = cols.FindIndex(c => c.Key == "OrderMatch");
        var lastWorkOrderIdx = cols.FindLastIndex(c => c.GroupKey == WarehouseBatchColumnTemplate.GroupWorkOrder);

        matchIdx.Should().Be(lastWorkOrderIdx);
        cols[matchIdx].GroupKey.Should().Be(WarehouseBatchColumnTemplate.GroupWorkOrder);
        cols[matchIdx].GroupName.Should().Be("工单信息");
    }

    [Fact]
    public void Build_列表页_列声明顺序符合约定()
    {
        WarehouseBatchColumnTemplate.Build(isCreatePage: false).Select(c => c.Key).Should().Equal(
            "InventoryBatchNo", "InboundDate", "InboundSource", "SourceOrderNo", "SourceOrderSequence",
            "ProductionBatchNo", "AdditionalBatchEntries", "PackagingNo", "SourceRemark",
            "WorkOrderNo", "SourceWorkOrderNo", "SalesOrderNo", "OrderItemIds", "OrderMatch",
            "MaterialForm", "QualityStatus", "PlantGrade", "StandardGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark",
            "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime");
    }

    [Fact]
    public void Build_新建页_列声明顺序符合约定()
    {
        WarehouseBatchColumnTemplate.Build(isCreatePage: true).Select(c => c.Key).Should().Equal(
            "InboundDateStr", "InboundSource", "SourceOrderNo", "SourceOrderSequence",
            "ProductionBatchNo", "AdditionalBatchEntries", "PackagingNo", "SourceRemark",
            "WorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark");
    }

    [Fact]
    public void Build_成品归属不出现在新建页()
    {
        WarehouseBatchColumnTemplate.Build(isCreatePage: true)
            .Select(c => c.Key).Should().NotContain("OrderMatch");
    }

    [Fact]
    public void ApplyInventory_成品归属按各库默认口径显隐()
    {
        // 订单成品 / 外来成品 / 备料成品 / 余料：成品归属默认显示
        foreach (var wh in new[]
                 {
                     WarehouseCodes.FinishedGoods, WarehouseCodes.ExternalFinished,
                     WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, wh);
            cols.First(c => c.Key == "OrderMatch").Visible.Should().BeTrue($"{wh} 成品归属默认显示");
        }

        // 圆棒 / 荒管 / 成次品：默认隐藏
        foreach (var wh in new[]
                 {
                     WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.Defect
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, wh);
            var col = cols.First(c => c.Key == "OrderMatch");
            col.IsApplicable.Should().BeTrue($"{wh} 成品归属可手动开启");
            col.Visible.Should().BeFalse($"{wh} 成品归属默认隐藏");
        }
    }

    [Fact]
    public void Build_标准牌号在物料信息组且紧跟工厂牌号()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);

        var plantIdx = cols.FindIndex(c => c.Key == "PlantGrade");
        var gradeIdx = cols.FindIndex(c => c.Key == "StandardGrade");

        plantIdx.Should().BeGreaterThanOrEqualTo(0);
        gradeIdx.Should().Be(plantIdx + 1);
        cols[gradeIdx].GroupKey.Should().Be(WarehouseBatchColumnTemplate.GroupMaterial);
        cols[gradeIdx].GroupName.Should().Be("物料信息");
    }

    [Fact]
    public void Build_标准牌号不出现在新建页()
    {
        WarehouseBatchColumnTemplate.Build(isCreatePage: true)
            .Select(c => c.Key).Should().NotContain("StandardGrade");
    }

    [Fact]
    public void ApplyInventory_剩余支数与重量默认显示_审计四列默认隐藏()
    {
        var warehouses = new[]
        {
            WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.FinishedGoods,
            WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
        };

        foreach (var wh in warehouses)
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, wh);

            cols.Should().OnlyContain(c => c.IsApplicable, $"{wh} 所有列都应可选");

            // 库存查询页核心信息：剩余支数/剩余重量默认显示
            cols.First(c => c.Key == "RemainingQuantity").Visible.Should().BeTrue($"{wh} 剩余支数默认显示");
            cols.First(c => c.Key == "RemainingWeight").Visible.Should().BeTrue($"{wh} 剩余重量默认显示");

            // 审计四列为新增列，默认隐藏
            foreach (var key in new[] { "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime" })
                cols.First(c => c.Key == key).Visible.Should().BeFalse($"{wh} {key} 默认隐藏");
        }
    }

    [Fact]
    public void ApplyInventory_米数与剩余米数仅成品不合格区与余料库默认隐藏()
    {
        foreach (var wh in new[]
                 {
                     WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.ExternalFinished,
                     WarehouseCodes.FinishedGoods, WarehouseCodes.FinishedStock
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, wh);

            foreach (var key in new[] { "Meters", "RemainingMeters" })
                cols.First(c => c.Key == key).Visible.Should().BeTrue($"{wh} {key} 默认显示");
        }

        foreach (var wh in new[] { WarehouseCodes.WorkInProgress, WarehouseCodes.Defect })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, wh);

            foreach (var key in new[] { "Meters", "RemainingMeters" })
            {
                var col = cols.First(c => c.Key == key);
                col.IsApplicable.Should().BeTrue($"{wh} {key} 可在「字段」面板打开");
                col.Visible.Should().BeFalse($"{wh} {key} 默认隐藏");
            }
        }
    }

    [Fact]
    public void ApplyInventory_八库默认显示列与约定一致()
    {
        // 圆棒库
        var roundBar = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "SourceOrderNo", "SourceRemark",
            "WorkOrderNo", "SalesOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ManufacturingStatus",
            "HeatNo", "SourceName", "LengthStatus",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark"
        };
        // 荒管库
        var raw = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "SourceOrderNo",
            "ProductionBatchNo", "SourceRemark", "WorkOrderNo", "SalesOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ManufacturingStatus",
            "HeatNo", "SourceName", "LengthStatus",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark"
        };
        // 外来成品待检区
        var externalFinished = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "SourceOrderNo",
            "SourceRemark", "WorkOrderNo", "SalesOrderNo", "OrderMatch",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "LengthStatus",
            "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark"
        };
        // 订单成品区
        var finishedGoods = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "ProductionBatchNo",
            "AdditionalBatchEntries", "PackagingNo", "SourceRemark",
            "WorkOrderNo", "SalesOrderNo", "OrderMatch",
            "MaterialForm", "QualityStatus", "PlantGrade", "StandardGrade", "Specification",
            "ActualSpecification", "ManufacturingStatus", "ManufacturingStatusAppendix",
            "HeatNo", "SourceName", "ProductionType", "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark"
        };
        // 备料成品区
        var finishedStock = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "ProductionBatchNo",
            "AdditionalBatchEntries", "PackagingNo", "SourceRemark", "SourceWorkOrderNo", "OrderMatch",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification",
            "ActualSpecification", "ManufacturingStatus", "ManufacturingStatusAppendix",
            "HeatNo", "SourceName", "ProductionType", "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "RemainingQuantity", "RemainingWeight", "RemainingMeters",
            "LocationArea", "LocationRack", "Remark"
        };
        // 成品不合格区
        var defect = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "ProductionBatchNo",
            "SourceRemark", "SourceWorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight",
            "RemainingQuantity", "RemainingWeight",
            "LocationArea", "LocationRack", "Remark"
        };
        // 余料库
        var workInProgress = new[]
        {
            "InventoryBatchNo", "InboundDate", "InboundSource", "ProductionBatchNo",
            "SourceRemark", "SourceWorkOrderNo", "OrderMatch",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight",
            "RemainingQuantity", "RemainingWeight",
            "LocationArea", "LocationRack", "Remark"
        };

        VisibleKeys(WarehouseCodes.RoundBar).Should().Equal(roundBar);
        VisibleKeys(WarehouseCodes.Raw).Should().Equal(raw);
        // 半成品库逻辑与荒管库一致（同隐藏列口径）
        VisibleKeys(WarehouseCodes.SemiFinished).Should().Equal(raw);
        VisibleKeys(WarehouseCodes.ExternalFinished).Should().Equal(externalFinished);
        VisibleKeys(WarehouseCodes.FinishedGoods).Should().Equal(finishedGoods);
        VisibleKeys(WarehouseCodes.FinishedStock).Should().Equal(finishedStock);
        VisibleKeys(WarehouseCodes.Defect).Should().Equal(defect);
        VisibleKeys(WarehouseCodes.WorkInProgress).Should().Equal(workInProgress);

        static List<string> VisibleKeys(string warehouseCode)
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(cols, warehouseCode);
            return cols.Where(c => c.Visible).Select(c => c.Key).ToList();
        }
    }

    [Fact]
    public void Apply_项次在所有仓库列表页均默认隐藏()
    {
        // 2026-12-08 用户要求：仓库各列表的「项次」字段默认均隐藏（含入库历史页与库存查询页）。
        foreach (var wh in new[]
                 {
                     WarehouseCodes.RoundBar, WarehouseCodes.Raw, WarehouseCodes.SemiFinished,
                     WarehouseCodes.ExternalFinished, WarehouseCodes.FinishedGoods,
                     WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var history = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(history, wh, isCreatePage: false);
            var historyCol = history.First(c => c.Key == "OrderItemIds");
            historyCol.Visible.Should().BeFalse($"{wh} 入库历史页项次默认隐藏");
            historyCol.IsApplicable.Should().BeTrue($"{wh} 项次可在「字段」面板中打开");

            var inventory = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(inventory, wh);
            var inventoryCol = inventory.First(c => c.Key == "OrderItemIds");
            inventoryCol.Visible.Should().BeFalse($"{wh} 库存查询页项次默认隐藏");
            inventoryCol.IsApplicable.Should().BeTrue($"{wh} 项次可在「字段」面板中打开");
        }
    }

    [Fact]
    public void Apply_委外序号在所有仓库列表页均默认隐藏()
    {
        // 2026-12-08 用户要求：仓库各列表的「委外序号」字段默认均隐藏（含入库历史页与库存查询页）。
        foreach (var wh in new[]
                 {
                     WarehouseCodes.RoundBar, WarehouseCodes.Raw, WarehouseCodes.SemiFinished,
                     WarehouseCodes.ExternalFinished, WarehouseCodes.FinishedGoods,
                     WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var history = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(history, wh, isCreatePage: false);
            var historyCol = history.First(c => c.Key == "SourceOrderSequence");
            historyCol.Visible.Should().BeFalse($"{wh} 入库历史页委外序号默认隐藏");
            historyCol.IsApplicable.Should().BeTrue($"{wh} 委外序号可在「字段」面板中打开");

            var inventory = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(inventory, wh);
            var inventoryCol = inventory.First(c => c.Key == "SourceOrderSequence");
            inventoryCol.Visible.Should().BeFalse($"{wh} 库存查询页委外序号默认隐藏");
            inventoryCol.IsApplicable.Should().BeTrue($"{wh} 委外序号可在「字段」面板中打开");
        }
    }

    [Fact]
    public void Apply_新建页_八库默认显示列与入库历史口径一致()
    {
        var roundBar = new[]
        {
            "InboundDateStr", "InboundSource", "SourceOrderNo", "SourceRemark", "WorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ManufacturingStatus",
            "HeatNo", "SourceName", "LengthStatus",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark"
        };
        var raw = new[]
        {
            "InboundDateStr", "InboundSource", "SourceOrderNo", "ProductionBatchNo",
            "SourceRemark", "WorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ManufacturingStatus",
            "HeatNo", "SourceName", "LengthStatus",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark"
        };
        var externalFinished = new[]
        {
            "InboundDateStr", "InboundSource", "SourceOrderNo", "SourceOrderSequence",
            "SourceRemark", "WorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark"
        };
        var finishedGoods = new[]
        {
            "InboundDateStr", "InboundSource", "ProductionBatchNo",
            "AdditionalBatchEntries", "PackagingNo", "SourceRemark", "WorkOrderNo",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark"
        };
        var finishedStock = new[]
        {
            "InboundDateStr", "InboundSource", "ProductionBatchNo",
            "AdditionalBatchEntries", "PackagingNo", "SourceRemark",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
            "LocationArea", "LocationRack", "Remark"
        };
        var wipAndDefect = new[]
        {
            "InboundDateStr", "InboundSource", "ProductionBatchNo", "SourceRemark",
            "MaterialForm", "QualityStatus", "PlantGrade", "Specification", "ActualSpecification",
            "ManufacturingStatus", "ManufacturingStatusAppendix", "HeatNo", "SourceName", "ProductionType",
            "LengthStatus", "MinLength", "MaxLength",
            "InitialQuantity", "InitialWeight", "UnitWeight",
            "LocationArea", "LocationRack", "Remark"
        };

        VisibleKeys(WarehouseCodes.RoundBar).Should().Equal(roundBar);
        VisibleKeys(WarehouseCodes.Raw).Should().Equal(raw);
        // 半成品库逻辑与荒管库一致
        VisibleKeys(WarehouseCodes.SemiFinished).Should().Equal(raw);
        VisibleKeys(WarehouseCodes.ExternalFinished).Should().Equal(externalFinished);
        VisibleKeys(WarehouseCodes.FinishedGoods).Should().Equal(finishedGoods);
        VisibleKeys(WarehouseCodes.FinishedStock).Should().Equal(finishedStock);
        VisibleKeys(WarehouseCodes.WorkInProgress).Should().Equal(wipAndDefect);
        VisibleKeys(WarehouseCodes.Defect).Should().Equal(wipAndDefect);

        static List<string> VisibleKeys(string warehouseCode)
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: true);
            WarehouseBatchColumnTemplate.Apply(cols, warehouseCode, isCreatePage: true);
            return cols.Where(c => c.Visible).Select(c => c.Key).ToList();
        }
    }

    [Fact]
    public void Apply_新建页_默认显示口径与入库历史一致_且必填列不被隐藏()
    {
        foreach (var wh in new[]
                 {
                     WarehouseCodes.RoundBar, WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.ExternalFinished,
                     WarehouseCodes.FinishedGoods, WarehouseCodes.FinishedStock,
                     WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var create = WarehouseBatchColumnTemplate.Build(isCreatePage: true);
            WarehouseBatchColumnTemplate.Apply(create, wh, isCreatePage: true);

            var history = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(history, wh, isCreatePage: false);
            var historyVisible = history.Where(c => c.Visible).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);

            // 例外：委外序号自 2026-12-08 起列表页全库默认隐藏；但外来成品待检区新建页仍需录入
            // 委外序号（该库无「来源单号-序号」合并输入），故允许仅新建页默认显示。
            var createOnlyAllowed = new HashSet<string>(StringComparer.Ordinal) { "SourceOrderSequence" };

            foreach (var c in create.Where(c => c.Visible))
            {
                if (createOnlyAllowed.Contains(c.Key)) continue;

                // 新建页「入库日期」键为 InboundDateStr，列表页为 InboundDate
                var historyKey = c.Key == "InboundDateStr" ? "InboundDate" : c.Key;
                historyVisible.Should().Contain(historyKey, $"{wh} 新建页可见列 {c.Key} 在入库历史页也应默认显示");
            }

            foreach (var c in create.Where(c => c.IsRequired))
                c.Visible.Should().BeTrue($"{wh} 必填列 {c.Key} 不可默认隐藏");
        }
    }

    [Fact]
    public void Apply_新建页_必填列始终显示()
    {
        var requiredKeys = WarehouseBatchColumnTemplate.Build(isCreatePage: true)
            .Where(c => c.IsRequired).Select(c => c.Key).ToList();

        requiredKeys.Should().NotBeEmpty();

        foreach (var wh in new[]
                 {
                     WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.FinishedGoods,
                     WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: true);
            WarehouseBatchColumnTemplate.Apply(cols, wh, isCreatePage: true);

            foreach (var key in requiredKeys)
                cols.First(c => c.Key == key).Visible.Should().BeTrue($"{wh} 必填列 {key} 不可默认隐藏");
        }
    }

    [Fact]
    public void Apply_新建页_必填列与用户约定一致()
    {
        // 用户 2026-11-17 确认的 10 个必填项（前端新建页表头全部打红标）
        var expected = new[]
        {
            "InboundDateStr", "InboundSource", "MaterialForm", "QualityStatus", "PlantGrade",
            "Specification", "ManufacturingStatus", "LengthStatus", "InitialQuantity", "InitialWeight"
        };

        var requiredKeys = WarehouseBatchColumnTemplate.Build(isCreatePage: true)
            .Where(c => c.IsRequired).Select(c => c.Key).ToList();

        requiredKeys.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Apply_新建页_生产批号在所有仓库均非静态必填()
    {
        // 成品不合格区「生产批号」为条件必填（来源＝检验/生产时才必填），模板层不打静态红标
        foreach (var wh in new[]
                 {
                     WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.FinishedGoods,
                     WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: true);
            WarehouseBatchColumnTemplate.Apply(cols, wh, isCreatePage: true);
            cols.First(c => c.Key == "ProductionBatchNo").IsRequired.Should().BeFalse($"{wh} 生产批号不必填");
        }
    }

    [Fact]
    public void Build_已移除符合工单长度列()
    {
        WarehouseBatchColumnTemplate.Build(isCreatePage: false)
            .Select(c => c.Key).Should().NotContain("CutLengthMatchType");
        WarehouseBatchColumnTemplate.Build(isCreatePage: true)
            .Select(c => c.Key).Should().NotContain("CutLengthMatchType");
    }

    [Fact]
    public void Apply_列表页_默认显示口径等于库存页_仅额外隐藏剩余三列()
    {
        var remaining = new[] { "RemainingQuantity", "RemainingWeight", "RemainingMeters" };

        foreach (var wh in new[]
                 {
                     WarehouseCodes.RoundBar, WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.ExternalFinished,
                     WarehouseCodes.FinishedGoods, WarehouseCodes.FinishedStock,
                     WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                 })
        {
            var inventory = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.ApplyInventory(inventory, wh);
            var inventoryVisible = inventory.Where(c => c.Visible).Select(c => c.Key).ToList();
            var expected = inventoryVisible.Where(k => !remaining.Contains(k)).ToList();

            var history = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
            WarehouseBatchColumnTemplate.Apply(history, wh, isCreatePage: false);

            history.Where(c => c.Visible).Select(c => c.Key)
                .Should().Equal(expected, $"{wh} 入库历史默认显示 = 库存页口径 − 剩余三列");

            foreach (var key in remaining)
                history.First(c => c.Key == key).Visible.Should().BeFalse($"{wh} {key} 入库历史默认隐藏");
        }
    }

    [Fact]
    public void Apply_所有仓库所有列均可选_不适用概念已取消()
    {
        foreach (var isCreatePage in new[] { false, true })
        {
            foreach (var wh in new[]
                     {
                         WarehouseCodes.Raw, WarehouseCodes.SemiFinished, WarehouseCodes.RoundBar, WarehouseCodes.ExternalFinished,
                         WarehouseCodes.FinishedGoods,
                         WarehouseCodes.FinishedStock, WarehouseCodes.WorkInProgress, WarehouseCodes.Defect
                     })
            {
                var cols = WarehouseBatchColumnTemplate.Build(isCreatePage);
                WarehouseBatchColumnTemplate.Apply(cols, wh, isCreatePage);
                cols.Should().OnlyContain(c => c.IsApplicable,
                    $"{(isCreatePage ? "新建页" : "列表页")} {wh} 所有列都应可在「字段」面板中选择");
            }
        }
    }

    [Fact]
    public void Apply_审计四列列表页默认隐藏()
    {
        var cols = WarehouseBatchColumnTemplate.Build(isCreatePage: false);
        WarehouseBatchColumnTemplate.Apply(cols, WarehouseCodes.FinishedGoods, isCreatePage: false);

        foreach (var key in new[] { "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime" })
        {
            var c = cols.First(x => x.Key == key);
            c.Visible.Should().BeFalse();
            c.GroupKey.Should().Be(WarehouseBatchColumnTemplate.GroupAudit);
        }
    }

    [Fact]
    public void Width_所有列宽为正数()
    {
        foreach (var c in WarehouseBatchColumnTemplate.Build(isCreatePage: false))
            WarehouseBatchColumnTemplate.Width(c.Key).Should().BeGreaterThan(0);
    }
}
