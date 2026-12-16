using FluentAssertions;
using MES.Core.DTOs.Quality;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Quality;
using MES.Tests.Tests;

namespace MES.Tests;

/// <summary>
/// 无损检验报告参数默认值配置服务测试（按检验项目一行：涡流 / 超声波）。
/// 覆盖：缺行内置默认、有行读库值、保存新建/更新、不适用项强制清空、类型大小写归一、
/// 空白清理、空/重复/非法类型抛业务异常。
/// </summary>
public class NdtInspectionParamConfigServiceTests : TestBase
{
    private static NdtInspectionParamConfigService CreateService(AppDbContext ctx) => new(ctx);

    [Fact]
    public async Task GetAllAsync_缺行_返回涡流与超声波两行内置默认()
    {
        var ctx = CreateDbContext();
        var service = CreateService(ctx);

        var list = await service.GetAllAsync();

        list.Should().HaveCount(2);
        var eddy = list.Single(c => c.InspectionType == "EddyCurrent");
        eddy.InstrumentModel.Should().Be("钢研-7型");
        eddy.NdtMethod.Should().Be("穿过式线圈-全周向");
        eddy.StandardSampleDefect.Should().Be("径向3通孔圆周120°分布");
        eddy.ProbeType.Should().BeNull();
        eddy.Couplant.Should().BeNull();
        eddy.CalibrationFrequency.Should().Be("4h/次");
        eddy.DetectionFrequency.Should().Be("9KHZ");
        eddy.DetectionSensitivity.Should().Be("21dB");
        eddy.DetectionPhase.Should().Be("85°");
        eddy.DetectionSpeed.Should().Be("0.43m/s");

        var ultra = list.Single(c => c.InspectionType == "Ultrasonic");
        ultra.InstrumentModel.Should().Be("CTB-106");
        ultra.NdtMethod.Should().Be("6通道探头旋转-钢管穿过式");
        ultra.StandardSampleDefect.Should().Be("纵向/横向刻槽");
        ultra.ProbeType.Should().Be("水浸式聚焦探头");
        ultra.Couplant.Should().Be("水");
        ultra.CalibrationFrequency.Should().Be("4h/次");
        ultra.DetectionFrequency.Should().Be("5MHZ");
        ultra.DetectionSensitivity.Should().BeNull();
        ultra.DetectionPhase.Should().BeNull();
        ultra.DetectionSpeed.Should().Be("0.29m/s");
    }

    [Fact]
    public async Task GetAllAsync_有库行_返回库值()
    {
        var ctx = CreateDbContext();
        ctx.NdtInspectionParamConfigs.Add(new NdtInspectionParamConfig
        {
            InspectionType = "EddyCurrent",
            InstrumentModel = "改过的型号",
            DetectionSpeed = "0.5m/s"
        });
        await ctx.SaveChangesAsync();

        var list = await CreateService(ctx).GetAllAsync();

        var eddy = list.Single(c => c.InspectionType == "EddyCurrent");
        eddy.InstrumentModel.Should().Be("改过的型号");
        eddy.DetectionSpeed.Should().Be("0.5m/s");
        eddy.NdtMethod.Should().BeNull();
        // 未落库的超声波仍走内置默认
        list.Single(c => c.InspectionType == "Ultrasonic").InstrumentModel.Should().Be("CTB-106");
    }

    [Fact]
    public async Task SaveAsync_新建_写入两行并可回读()
    {
        var ctx = CreateDbContext();
        var service = CreateService(ctx);

        var ok = await service.SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new()
            {
                InspectionType = "EddyCurrent",
                InstrumentModel = "EC-1",
                DetectionSensitivity = "20dB"
            },
            new()
            {
                InspectionType = "Ultrasonic",
                InstrumentModel = "UT-1",
                ProbeType = "聚焦探头"
            }
        });

        ok.Should().BeTrue();
        ctx.NdtInspectionParamConfigs.ToList().Should().HaveCount(2);

        var list = await service.GetAllAsync();
        list.Single(c => c.InspectionType == "EddyCurrent").InstrumentModel.Should().Be("EC-1");
        list.Single(c => c.InspectionType == "EddyCurrent").DetectionSensitivity.Should().Be("20dB");
        list.Single(c => c.InspectionType == "Ultrasonic").InstrumentModel.Should().Be("UT-1");
        list.Single(c => c.InspectionType == "Ultrasonic").ProbeType.Should().Be("聚焦探头");
    }

    [Fact]
    public async Task SaveAsync_更新已存在行_不新增行()
    {
        var ctx = CreateDbContext();
        ctx.NdtInspectionParamConfigs.Add(new NdtInspectionParamConfig
        {
            InspectionType = "EddyCurrent",
            InstrumentModel = "旧型号",
            DetectionSpeed = "0.1m/s"
        });
        await ctx.SaveChangesAsync();

        var ok = await CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new()
            {
                InspectionType = "EddyCurrent",
                InstrumentModel = "新型号",
                DetectionSpeed = "0.43m/s"
            }
        });

        ok.Should().BeTrue();
        var rows = ctx.NdtInspectionParamConfigs.ToList();
        rows.Should().HaveCount(1);
        rows[0].InstrumentModel.Should().Be("新型号");
        rows[0].DetectionSpeed.Should().Be("0.43m/s");
    }

    [Fact]
    public async Task SaveAsync_涡流_不适用项探头类型与耦合剂被强制清空()
    {
        var ctx = CreateDbContext();

        await CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new()
            {
                InspectionType = "EddyCurrent",
                InstrumentModel = "钢研-7型",
                ProbeType = "不应保存",
                Couplant = "不应保存"
            }
        });

        var row = ctx.NdtInspectionParamConfigs.Single();
        row.ProbeType.Should().BeNull();
        row.Couplant.Should().BeNull();
        row.InstrumentModel.Should().Be("钢研-7型");
    }

    [Fact]
    public async Task SaveAsync_超声波_不适用项检测灵敏度与检测相位被强制清空()
    {
        var ctx = CreateDbContext();

        await CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new()
            {
                InspectionType = "Ultrasonic",
                InstrumentModel = "CTB-106",
                DetectionSensitivity = "不应保存",
                DetectionPhase = "不应保存"
            }
        });

        var row = ctx.NdtInspectionParamConfigs.Single();
        row.DetectionSensitivity.Should().BeNull();
        row.DetectionPhase.Should().BeNull();
        row.InstrumentModel.Should().Be("CTB-106");
    }

    [Fact]
    public async Task SaveAsync_类型大小写不敏感归一为规范名()
    {
        var ctx = CreateDbContext();
        ctx.NdtInspectionParamConfigs.Add(new NdtInspectionParamConfig
        {
            InspectionType = "eddycurrent",
            InstrumentModel = "旧"
        });
        await ctx.SaveChangesAsync();

        await CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new() { InspectionType = "EDDYCURRENT", InstrumentModel = "新" }
        });

        var row = ctx.NdtInspectionParamConfigs.Single();
        row.InspectionType.Should().Be("EddyCurrent");
        row.InstrumentModel.Should().Be("新");
    }

    [Fact]
    public async Task SaveAsync_空白字符串清理为null_首尾空白去除()
    {
        var ctx = CreateDbContext();

        await CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new()
            {
                InspectionType = "Ultrasonic",
                InstrumentModel = "  CTB-106  ",
                NdtMethod = "   "
            }
        });

        var row = ctx.NdtInspectionParamConfigs.Single();
        row.InstrumentModel.Should().Be("CTB-106");
        row.NdtMethod.Should().BeNull();
    }

    [Fact]
    public async Task SaveAsync_空列表_抛业务异常()
    {
        var ctx = CreateDbContext();
        var act = () => CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>());
        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task SaveAsync_重复检验项目_抛业务异常()
    {
        var ctx = CreateDbContext();
        var act = () => CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new() { InspectionType = "EddyCurrent" },
            new() { InspectionType = "EddyCurrent" }
        });
        await act.Should().ThrowAsync<BusinessException>();
    }

    [Fact]
    public async Task SaveAsync_非法检验项目_抛业务异常()
    {
        var ctx = CreateDbContext();
        var act = () => CreateService(ctx).SaveAsync(new List<NdtInspectionParamConfigDto>
        {
            new() { InspectionType = "VisualInspection" }
        });
        await act.Should().ThrowAsync<BusinessException>();
    }
}
