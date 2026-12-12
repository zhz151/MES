using StandardInspectionRequirementDto = MES.Core.DTOs.StandardRegister.StandardInspectionRequirementDto;
namespace MES.Services.Printing;

public static class StandardInspectionRequirementPrintHelper
{
    public static byte[] GenerateBatchPdf(List<StandardInspectionRequirementDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("标准号检验项要求列表", items, columns);
    }
}
