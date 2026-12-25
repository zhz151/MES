// 文件路径: MES.Core/DTOs/CreateGradeMappingRequest.cs

using System.ComponentModel.DataAnnotations;

namespace MES.Core.DTOs.StandardRegister;

/// <summary>
/// 创建牌号对照请求
/// </summary>
public class CreateGradeMappingRequest
{
    /// <summary>
    /// 标准牌号
    /// </summary>
    [Required(ErrorMessage = "标准牌号不能为空")]
    [StringLength(50, ErrorMessage = "标准牌号长度不能超过50")]
    public string StandardGrade { get; set; } = string.Empty;

    /// <summary>
    /// 标准牌号类别
    /// </summary>
    [StringLength(50, ErrorMessage = "标准牌号类别长度不能超过50")]
    public string? StandardGradeCategory { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    [Required(ErrorMessage = "工厂牌号不能为空")]
    [StringLength(50, ErrorMessage = "工厂牌号长度不能超过50")]
    public string PlantGrade { get; set; } = string.Empty;

    /// <summary>
    /// 密度
    /// </summary>
    [Required(ErrorMessage = "密度不能为空")]
    [Range(0.0001, 999.9999, ErrorMessage = "密度必须在0.0001到999.9999之间")]
    public decimal Density { get; set; }

    /// <summary>
    /// 热处理温度
    /// </summary>
    [StringLength(100, ErrorMessage = "热处理温度长度不能超过100")]
    public string? HeatTreatment { get; set; }

    /// <summary>
    /// 钢性（手工输入优先；留空时后端按工厂牌号首字自动推导）
    /// </summary>
    [StringLength(20, ErrorMessage = "钢性长度不能超过20")]
    public string? SteelProperty { get; set; }

    /// <summary>
    /// 建议固溶温度(℃)（手工输入优先；留空时后端按热处理温度区间中值自动推导）
    /// </summary>
    [Range(-9999, 9999, ErrorMessage = "建议固溶温度超出允许范围")]
    public decimal? SuggestedSolutionTemp { get; set; }

    /// <summary>
    /// 是否特殊材料
    /// </summary>
    public bool SpecialMaterial { get; set; }

    /// <summary>
    /// 特殊注意事项
    /// </summary>
    [StringLength(500, ErrorMessage = "特殊注意事项长度不能超过500")]
    public string? SpecialNote { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    [StringLength(500, ErrorMessage = "备注长度不能超过500")]
    public string? Remark { get; set; }
}