using GradePhysicalPropertyDto = MES.Core.DTOs.StandardRegister.GradePhysicalPropertyDto;
namespace MES.Services.Printing;

public static class GradePhysicalPropertyPrintHelper
{
    public static byte[] GenerateBatchPdf(List<GradePhysicalPropertyDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("牌号物理性能列表", items, columns);
    }
}
