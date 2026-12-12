using SubStandardQuickViewDto = MES.Core.DTOs.StandardRegister.SubStandardQuickViewDto;
namespace MES.Services.Printing;

public static class SubStandardQuickViewPrintHelper
{
    public static byte[] GenerateBatchPdf(List<SubStandardQuickViewDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("子标准速览列表", items, columns);
    }
}
