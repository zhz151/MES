using GradeChemicalCompositionDto = MES.Core.DTOs.StandardRegister.GradeChemicalCompositionDto;
namespace MES.Services.Printing;

public static class GradeChemicalCompositionPrintHelper
{
    public static byte[] GenerateBatchPdf(List<GradeChemicalCompositionDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("标准牌号化学成分列表", items, columns);
    }
}
