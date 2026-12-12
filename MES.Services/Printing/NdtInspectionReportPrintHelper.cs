namespace MES.Services.Printing;

public static class NdtInspectionReportPrintHelper
{
    public static byte[] GenerateBatchPdf(List<NdtInspectionReportDto> items, List<PrintColumnDef> columns)
    {
        return TablePrintHelper.GeneratePdf("无损检验报告", items, columns, null);
    }
}
