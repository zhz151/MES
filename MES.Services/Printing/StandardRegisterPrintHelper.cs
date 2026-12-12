namespace MES.Services.Printing;

public static class StandardRegisterPrintHelper
{
    public static byte[] GenerateBatchPdf(List<StandardRegisterDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("标准号列表", items, columns);
    }
}
