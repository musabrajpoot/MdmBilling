using ClosedXML.Excel;

namespace MdmBilling.Services.Reports;

public class GroupExcelWriter
{
    public byte[] Write(IReadOnlyList<string> meterNumbers)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");

        // Match GroupMeter_en_US template formatting:
        // Column A width ~35, Text format '@', unbolded header 'Meter No.*' in A1.
        ws.Column(1).Width = 35;
        ws.Column(1).Style.NumberFormat.Format = "@";

        var headerCell = ws.Cell(1, 1);
        headerCell.SetValue("Meter No.*");
        headerCell.Style.NumberFormat.Format = "@";
        headerCell.Style.Font.Bold = false;

        for (var i = 0; i < meterNumbers.Count; i++)
        {
            var cell = ws.Cell(i + 2, 1);
            cell.SetValue(meterNumbers[i]);
            cell.Style.NumberFormat.Format = "@";
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}