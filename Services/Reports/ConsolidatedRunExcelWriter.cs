using ClosedXML.Excel;
using MdmBilling.ViewModels;

namespace MdmBilling.Services.Reports;

public class ConsolidatedRunBatchSection
{
    public string BatchNumber { get; set; } = "";
    public DateTime? BillingDate { get; set; }
    public int TotalMeters { get; set; }
    public int OnlineMeters { get; set; }
    public int OfflineMeters { get; set; }
    public int OnlineDataAvailable { get; set; }
    public int OnlineDataMissing { get; set; }
    public int OfflineDataAvailable { get; set; }
    public int NotFoundOrNotChecked { get; set; }
    public List<MeterResultRow> Meters { get; set; } = new();
}

public class ConsolidatedRunExcelData
{
    public int RunId { get; set; }
    public string StatusText { get; set; } = "";
    public string ServersText { get; set; } = "-";
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public List<ConsolidatedRunBatchSection> Batches { get; set; } = new();
}

public class ConsolidatedRunExcelWriter
{
    public byte[] Write(ConsolidatedRunExcelData data)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add($"Run {data.RunId} Consolidated");
        ws.ShowGridLines = true;

        const int totalCols = 9;
        var batchListStr = string.Join(", ", data.Batches.Select(b => b.BatchNumber));

        // 1. Report Title Banner
        ws.Range(1, 1, 1, totalCols).Merge();
        var title = ws.Cell(1, 1);
        title.Value = $"MDM BILLING — CONSOLIDATED PROCESSING RUN REPORT (RUN #{data.RunId})";
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 14;
        title.Style.Font.FontColor = XLColor.White;
        title.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
        title.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        // 2. Run Metadata Row
        ws.Range(2, 1, 2, totalCols).Merge();
        var meta1 = ws.Cell(2, 1);
        meta1.Value =
            $"Run ID: #{data.RunId}   |   Status: {data.StatusText}   |   Batches Included ({data.Batches.Count}): {batchListStr}   |   Generated: {DateTime.Now:yyyy-MM-dd HH:mm}";
        meta1.Style.Font.Bold = true;
        meta1.Style.Font.FontSize = 10;
        meta1.Style.Font.FontColor = XLColor.FromHtml("#1E293B");
        meta1.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
        meta1.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(2).Height = 22;

        ws.Range(3, 1, 3, totalCols).Merge();
        var meta2 = ws.Cell(3, 1);
        var startStr = data.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-";
        var endStr = data.EndedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-";
        meta2.Value =
            $"Selected Servers / Groups: {data.ServersText}   |   Started: {startStr}   |   Completed: {endStr}";
        meta2.Style.Font.FontSize = 9.5;
        meta2.Style.Font.FontColor = XLColor.FromHtml("#334155");
        meta2.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        meta2.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(3).Height = 20;

        // 3. Overall Batch Summary Section
        var row = 5;
        ws.Range(row, 1, row, totalCols).Merge();
        var sumBanner = ws.Cell(row, 1);
        sumBanner.Value = "OVERALL CONSOLIDATED SUMMARY BY BATCH";
        sumBanner.Style.Font.Bold = true;
        sumBanner.Style.Font.FontSize = 11;
        sumBanner.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
        sumBanner.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
        sumBanner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(row).Height = 24;

        row++;
        var sumHeaders = new[]
        {
            "Batch No.",
            "Billing Date",
            "Total Meters",
            "Online Meters",
            "Offline Meters",
            "Online + Data Available",
            "Online + Missing Daily Data",
            "Offline + Data Available",
            "Not Found / Not Checked"
        };

        ws.Row(row).Height = 26;
        for (var c = 1; c <= totalCols; c++)
        {
            var cell = ws.Cell(row, c);
            cell.Value = sumHeaders[c - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
            cell.Style.Alignment.WrapText = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = c >= 3
                ? XLAlignmentHorizontalValues.Right
                : XLAlignmentHorizontalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
        }

        var sumStartRow = row + 1;
        for (var i = 0; i < data.Batches.Count; i++)
        {
            row++;
            var b = data.Batches[i];
            ws.Row(row).Height = 20;
            var bg = i % 2 == 1 ? XLColor.FromHtml("#F8FAFC") : XLColor.White;

            var bCell = ws.Cell(row, 1);
            bCell.SetValue(b.BatchNumber);
            bCell.Style.NumberFormat.Format = "@";
            bCell.Style.Font.Bold = true;
            bCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 2).SetValue(b.BillingDate?.ToString("yyyy-MM-dd") ?? "-");
            ws.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 3).SetValue(b.TotalMeters);
            ws.Cell(row, 4).SetValue(b.OnlineMeters);
            ws.Cell(row, 5).SetValue(b.OfflineMeters);
            ws.Cell(row, 6).SetValue(b.OnlineDataAvailable);
            ws.Cell(row, 7).SetValue(b.OnlineDataMissing);
            ws.Cell(row, 8).SetValue(b.OfflineDataAvailable);
            ws.Cell(row, 9).SetValue(b.NotFoundOrNotChecked);

            for (var c = 1; c <= totalCols; c++)
            {
                var cell = ws.Cell(row, c);
                cell.Style.Fill.BackgroundColor = bg;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#E2E8F0");

                if (c >= 3)
                {
                    cell.Style.NumberFormat.Format = "#,##0";
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
            }
        }

        var sumEndRow = row;
        row++;
        var grandRow = row;
        ws.Row(grandRow).Height = 24;

        ws.Range(grandRow, 1, grandRow, 2).Merge();
        var gLabel = ws.Cell(grandRow, 1);
        gLabel.Value = $"GRAND TOTAL (Run #{data.RunId})";
        gLabel.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

        for (var c = 3; c <= totalCols; c++)
        {
            var colLetter = XLHelper.GetColumnLetterFromNumber(c);
            var sumCell = ws.Cell(grandRow, c);
            sumCell.FormulaA1 = $"SUM({colLetter}{sumStartRow}:{colLetter}{sumEndRow})";
            sumCell.Style.NumberFormat.Format = "#,##0";
            sumCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        for (var c = 1; c <= totalCols; c++)
        {
            var cell = ws.Cell(grandRow, c);
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#DBEAFE");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.TopBorderColor = XLColor.FromHtml("#1E3A8A");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Double;
            cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#0F172A");
            cell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.LeftBorderColor = XLColor.FromHtml("#CBD5E1");
            cell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.RightBorderColor = XLColor.FromHtml("#CBD5E1");
        }

        ws.SheetView.FreezeRows(3);

        // 4. Individual Batch Sections with Complete Meter-Level Details
        var meterHeaders = new[]
        {
            "#",
            "Batch No.",
            "Meter Number (MSN)",
            "Server Group",
            "Server Name",
            "Online Status",
            "Daily Data Status",
            "Missing Details",
            "Remarks"
        };

        foreach (var batch in data.Batches)
        {
            row += 2;

            // Batch Header Banner
            ws.Range(row, 1, row, totalCols).Merge();
            var secHeader = ws.Cell(row, 1);
            var bDateStr = batch.BillingDate?.ToString("yyyy-MM-dd") ?? "-";
            secHeader.Value =
                $"BATCH #{batch.BatchNumber}   |   Billing Date: {bDateStr}   |   Total: {batch.TotalMeters:N0}   |   Online: {batch.OnlineMeters:N0}   |   Offline: {batch.OfflineMeters:N0}   |   Online Data Available: {batch.OnlineDataAvailable:N0}   |   Online Missing Data: {batch.OnlineDataMissing:N0}";
            secHeader.Style.Font.Bold = true;
            secHeader.Style.Font.FontSize = 10.5;
            secHeader.Style.Font.FontColor = XLColor.White;
            secHeader.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
            secHeader.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Row(row).Height = 24;

            // Meter Table Headers
            row++;
            ws.Row(row).Height = 24;
            for (var c = 1; c <= totalCols; c++)
            {
                var cell = ws.Cell(row, c);
                cell.Value = meterHeaders[c - 1];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 9.5;
                cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#CBD5E1");
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.Horizontal = c == 1
                    ? XLAlignmentHorizontalValues.Center
                    : XLAlignmentHorizontalValues.Left;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#94A3B8");
            }

            // Meter Rows for this Batch
            for (var mIdx = 0; mIdx < batch.Meters.Count; mIdx++)
            {
                row++;
                var m = batch.Meters[mIdx];
                ws.Row(row).Height = 19;
                var bg = mIdx % 2 == 1 ? XLColor.FromHtml("#F8FAFC") : XLColor.White;

                ws.Cell(row, 1).SetValue(mIdx + 1);
                ws.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                var bNumCell = ws.Cell(row, 2);
                bNumCell.SetValue(batch.BatchNumber);
                bNumCell.Style.NumberFormat.Format = "@";
                bNumCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                var msnCell = ws.Cell(row, 3);
                msnCell.SetValue(m.MeterNumber);
                msnCell.Style.NumberFormat.Format = "@";
                msnCell.Style.Font.Bold = true;

                ws.Cell(row, 4).SetValue(m.GroupName ?? "-");
                ws.Cell(row, 5).SetValue(m.ServerName ?? "-");
                ws.Cell(row, 6).SetValue(m.OnlineText);
                ws.Cell(row, 7).SetValue(m.DataText);
                ws.Cell(row, 8).SetValue(m.MissingDetails ?? "-");
                ws.Cell(row, 9).SetValue(m.Remarks ?? "-");

                for (var c = 1; c <= totalCols; c++)
                {
                    var cell = ws.Cell(row, c);
                    cell.Style.Fill.BackgroundColor = bg;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#E2E8F0");
                }
            }
        }

        // Column Widths & Landscape Print Setup
        ws.Column(1).Width = 10;
        ws.Column(2).Width = 14;
        ws.Column(3).Width = 22;
        ws.Column(4).Width = 20;
        ws.Column(5).Width = 22;
        ws.Column(6).Width = 22;
        ws.Column(7).Width = 25;
        ws.Column(8).Width = 28;
        ws.Column(9).Width = 36;

        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}