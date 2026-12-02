using ClosedXML.Excel;

namespace MdmBilling.Services.Reports;

public class BatchAbstractRow
{
    public string BatchNumber { get; set; } = "";
    public DateTime? BillingDate { get; set; }
    public int? RunId { get; set; }
    public string RunStatusText { get; set; } = "";
    public bool IsIncludedInTotals { get; set; }
    public int TotalMeters { get; set; }
    public int OnlineMeters { get; set; }
    public int OfflineMeters { get; set; }
    public int OnlineDataAvailable { get; set; }
    public int OnlineDataMissing { get; set; }
    public int OfflineDataAvailable { get; set; }
    public int NotFoundOrNotChecked { get; set; }
}

public class CompletedRunAbstractItem
{
    public int RunId { get; set; }
    public string StatusText { get; set; } = "";
    public bool HasWarnings { get; set; }
    public DateTime QueuedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string ServersCheckedText { get; set; } = "-";
    public int TotalMeters { get; set; }
    public int OnlineMeters { get; set; }
    public int OfflineMeters { get; set; }
    public int OnlineDataAvailable { get; set; }
    public int OnlineDataMissing { get; set; }
    public int OfflineDataAvailable { get; set; }
    public int NotFoundOrNotChecked { get; set; }
}

public class BatchSectionAbstract
{
    public string BatchNumber { get; set; } = "";
    public DateTime? BillingDate { get; set; }
    public string? SourceFileName { get; set; }
    public string SelectedServersText { get; set; } = "-";
    public List<CompletedRunAbstractItem> Runs { get; set; } = new();
}

public class AbstractExcelWriter
{
    public byte[] Write(
        string reportTitle,
        string? sourceFileName,
        IReadOnlyList<BatchAbstractRow> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Batch Abstract");
        ws.ShowGridLines = true;

        const int totalCols = 11;

        ws.Range(1, 1, 1, totalCols).Merge();
        var titleCell = ws.Cell(1, 1);
        titleCell.Value = reportTitle;
        titleCell.Style.Font.Bold = true;
        titleCell.Style.Font.FontSize = 14;
        titleCell.Style.Font.FontColor = XLColor.White;
        titleCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
        titleCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        titleCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        ws.Row(1).Height = 28;

        ws.Range(2, 1, 2, totalCols).Merge();
        var metaCell = ws.Cell(2, 1);
        var sourcePart = string.IsNullOrWhiteSpace(sourceFileName)
            ? ""
            : $"Source File: {sourceFileName}   |   ";
        metaCell.Value =
            $"{sourcePart}Generated: {DateTime.Now:yyyy-MM-dd HH:mm}   |   Batches Included: {rows.Count(r => r.IsIncludedInTotals)} of {rows.Count}";
        metaCell.Style.Font.Italic = true;
        metaCell.Style.Font.FontSize = 10;
        metaCell.Style.Font.FontColor = XLColor.FromHtml("#334155");
        metaCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
        metaCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(2).Height = 20;

        const int headerRow = 4;
        var headers = new[]
        {
            "Batch No.",
            "Billing Date",
            "Run #",
            "Run Status",
            "Total Meters",
            "Online Meters",
            "Offline Meters",
            "Online + Data Available",
            "Online + Missing Daily Data",
            "Offline + Data Available",
            "Not Found / Not Checked"
        };

        ws.Row(headerRow).Height = 26;
        for (var c = 1; c <= totalCols; c++)
        {
            var cell = ws.Cell(headerRow, c);
            cell.Value = headers[c - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
            cell.Style.Alignment.WrapText = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = c <= 4
                ? XLAlignmentHorizontalValues.Center
                : XLAlignmentHorizontalValues.Right;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
        }

        var startDataRow = headerRow + 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowIdx = startDataRow + i;
            ws.Row(rowIdx).Height = 20;

            var batchCell = ws.Cell(rowIdx, 1);
            batchCell.SetValue(r.BatchNumber);
            batchCell.Style.NumberFormat.Format = "@";
            batchCell.Style.Font.Bold = true;
            batchCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(rowIdx, 2).SetValue(r.BillingDate?.ToString("yyyy-MM-dd") ?? "-");
            ws.Cell(rowIdx, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(rowIdx, 3).SetValue(r.RunId.HasValue ? $"#{r.RunId.Value}" : "-");
            ws.Cell(rowIdx, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var statusCell = ws.Cell(rowIdx, 4);
            statusCell.SetValue(r.RunStatusText);
            statusCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var rowBg = !r.IsIncludedInTotals
                ? XLColor.FromHtml("#FEF2F2")
                : (i % 2 == 1 ? XLColor.FromHtml("#F8FAFC") : XLColor.White);

            if (!r.IsIncludedInTotals)
            {
                statusCell.Style.Font.FontColor = XLColor.FromHtml("#B91C1C");
                statusCell.Style.Font.Bold = true;
            }

            if (r.IsIncludedInTotals)
            {
                ws.Cell(rowIdx, 5).SetValue(r.TotalMeters);
                ws.Cell(rowIdx, 6).SetValue(r.OnlineMeters);
                ws.Cell(rowIdx, 7).SetValue(r.OfflineMeters);
                ws.Cell(rowIdx, 8).SetValue(r.OnlineDataAvailable);
                ws.Cell(rowIdx, 9).SetValue(r.OnlineDataMissing);
                ws.Cell(rowIdx, 10).SetValue(r.OfflineDataAvailable);
                ws.Cell(rowIdx, 11).SetValue(r.NotFoundOrNotChecked);
            }
            else
            {
                for (var c = 5; c <= totalCols; c++)
                {
                    ws.Cell(rowIdx, c).SetValue(0);
                }
            }

            for (var c = 1; c <= totalCols; c++)
            {
                var cell = ws.Cell(rowIdx, c);
                cell.Style.Fill.BackgroundColor = rowBg;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#E2E8F0");

                if (c >= 5)
                {
                    cell.Style.NumberFormat.Format = "#,##0";
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
            }
        }

        var endDataRow = startDataRow + rows.Count - 1;
        var totalRow = endDataRow + 1;
        ws.Row(totalRow).Height = 24;

        ws.Range(totalRow, 1, totalRow, 4).Merge();
        var totalLabel = ws.Cell(totalRow, 1);
        totalLabel.Value = "GRAND TOTAL (Completed Runs)";
        totalLabel.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

        for (var c = 5; c <= totalCols; c++)
        {
            var colLetter = XLHelper.GetColumnLetterFromNumber(c);
            var sumCell = ws.Cell(totalRow, c);
            sumCell.FormulaA1 = $"SUM({colLetter}{startDataRow}:{colLetter}{endDataRow})";
            sumCell.Style.NumberFormat.Format = "#,##0";
            sumCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        for (var c = 1; c <= totalCols; c++)
        {
            var cell = ws.Cell(totalRow, c);
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.TopBorderColor = XLColor.FromHtml("#475569");
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Double;
            cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#0F172A");
            cell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.LeftBorderColor = XLColor.FromHtml("#CBD5E1");
            cell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.RightBorderColor = XLColor.FromHtml("#CBD5E1");
        }

        ws.SheetView.FreezeRows(headerRow);
        ws.Range(headerRow, 1, endDataRow, totalCols).SetAutoFilter();

        ws.Column(1).Width = 14;
        ws.Column(2).Width = 14;
        ws.Column(3).Width = 10;
        ws.Column(4).Width = 22;
        ws.Column(5).Width = 15;
        ws.Column(6).Width = 15;
        ws.Column(7).Width = 15;
        ws.Column(8).Width = 23;
        ws.Column(9).Width = 26;
        ws.Column(10).Width = 23;
        ws.Column(11).Width = 23;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] WriteAllCompletedBatches(IReadOnlyList<BatchSectionAbstract> batches)
    {
        // Keep the exact WriteAllCompletedBatches implementation from the previous step here
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("All Batches Abstract");
        ws.ShowGridLines = true;

        const int totalCols = 14;

        ws.Range(1, 1, 1, totalCols).Merge();
        var titleCell = ws.Cell(1, 1);
        titleCell.Value = "MDM BILLING — CONSOLIDATED ABSTRACT OF ALL COMPLETED BATCHES";
        titleCell.Style.Font.Bold = true;
        titleCell.Style.Font.FontSize = 14;
        titleCell.Style.Font.FontColor = XLColor.White;
        titleCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
        titleCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        titleCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        ws.Row(1).Height = 30;

        var totalCompletedRuns = batches.Sum(b => b.Runs.Count);
        ws.Range(2, 1, 2, totalCols).Merge();
        var metaCell = ws.Cell(2, 1);
        metaCell.Value =
            $"Generated: {DateTime.Now:yyyy-MM-dd HH:mm}   |   Completed Batches: {batches.Count:N0}   |   Total Completed Processing Runs: {totalCompletedRuns:N0}";
        metaCell.Style.Font.Italic = true;
        metaCell.Style.Font.FontSize = 10;
        metaCell.Style.Font.FontColor = XLColor.FromHtml("#334155");
        metaCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F1F5F9");
        metaCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(2).Height = 22;

        var row = 4;
        ws.Range(row, 1, row, totalCols).Merge();
        var execHeader = ws.Cell(row, 1);
        execHeader.Value = "EXECUTIVE SUMMARY — LATEST COMPLETED RUN PER BATCH";
        execHeader.Style.Font.Bold = true;
        execHeader.Style.Font.FontSize = 11;
        execHeader.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
        execHeader.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
        execHeader.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(row).Height = 24;

        row++;
        var summaryHeaders = new[]
        {
            "Batch No.",
            "Billing Date",
            "Latest Run ID",
            "Status",
            "Started",
            "Completed",
            "Selected Server / Group",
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
            cell.Value = summaryHeaders[c - 1];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B");
            cell.Style.Alignment.WrapText = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = c >= 8
                ? XLAlignmentHorizontalValues.Right
                : XLAlignmentHorizontalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
        }

        var summaryHeaderRow = row;
        var summaryStartRow = row + 1;

        for (var i = 0; i < batches.Count; i++)
        {
            row++;
            var b = batches[i];
            var latest = b.Runs[0];
            ws.Row(row).Height = 20;

            var rowBg = i % 2 == 1 ? XLColor.FromHtml("#F8FAFC") : XLColor.White;

            var batchCell = ws.Cell(row, 1);
            batchCell.SetValue(b.BatchNumber);
            batchCell.Style.NumberFormat.Format = "@";
            batchCell.Style.Font.Bold = true;
            batchCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 2).SetValue(b.BillingDate?.ToString("yyyy-MM-dd") ?? "-");
            ws.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 3).SetValue($"#{latest.RunId}");
            ws.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 4).SetValue(latest.StatusText);
            ws.Cell(row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 5).SetValue(latest.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "-");
            ws.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 6).SetValue(latest.EndedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "-");
            ws.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 7).SetValue(latest.ServersCheckedText);
            ws.Cell(row, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

            ws.Cell(row, 8).SetValue(latest.TotalMeters);
            ws.Cell(row, 9).SetValue(latest.OnlineMeters);
            ws.Cell(row, 10).SetValue(latest.OfflineMeters);
            ws.Cell(row, 11).SetValue(latest.OnlineDataAvailable);
            ws.Cell(row, 12).SetValue(latest.OnlineDataMissing);
            ws.Cell(row, 13).SetValue(latest.OfflineDataAvailable);
            ws.Cell(row, 14).SetValue(latest.NotFoundOrNotChecked);

            for (var c = 1; c <= totalCols; c++)
            {
                var cell = ws.Cell(row, c);
                cell.Style.Fill.BackgroundColor = rowBg;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#E2E8F0");

                if (c >= 8)
                {
                    cell.Style.NumberFormat.Format = "#,##0";
                    cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
            }
        }

        var summaryEndRow = row;
        row++;
        var grandTotalRow = row;
        ws.Row(grandTotalRow).Height = 24;

        ws.Range(grandTotalRow, 1, grandTotalRow, 7).Merge();
        var grandLabel = ws.Cell(grandTotalRow, 1);
        grandLabel.Value = "GRAND TOTAL (Latest Completed Run Across All Processed Batches)";
        grandLabel.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

        for (var c = 8; c <= totalCols; c++)
        {
            var colLetter = XLHelper.GetColumnLetterFromNumber(c);
            var sumCell = ws.Cell(grandTotalRow, c);
            sumCell.FormulaA1 = $"SUM({colLetter}{summaryStartRow}:{colLetter}{summaryEndRow})";
            sumCell.Style.NumberFormat.Format = "#,##0";
            sumCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        for (var c = 1; c <= totalCols; c++)
        {
            var cell = ws.Cell(grandTotalRow, c);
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

        ws.Range(summaryHeaderRow, 1, summaryEndRow, totalCols).SetAutoFilter();
        ws.SheetView.FreezeRows(2);

        row += 2;
        ws.Range(row, 1, row, totalCols).Merge();
        var detailBanner = ws.Cell(row, 1);
        detailBanner.Value = "DETAILED BATCH SECTIONS — ALL COMPLETED PROCESSING RUNS BY BATCH";
        detailBanner.Style.Font.Bold = true;
        detailBanner.Style.Font.FontSize = 11;
        detailBanner.Style.Font.FontColor = XLColor.White;
        detailBanner.Style.Fill.BackgroundColor = XLColor.FromHtml("#334155");
        detailBanner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(row).Height = 24;

        var runHeaders = new[]
        {
            "Run ID",
            "Processing Status",
            "Queued Time",
            "Start Time",
            "Completion Time",
            "Duration",
            "Selected Server / Server Group",
            "Total Meters",
            "Online Meters",
            "Offline Meters",
            "Online + Data Available",
            "Online + Missing Daily Data",
            "Offline + Data Available",
            "Not Found / Not Checked"
        };

        foreach (var batch in batches)
        {
            row += 2;

            ws.Range(row, 1, row, totalCols).Merge();
            var secTitle = ws.Cell(row, 1);
            var billingText = batch.BillingDate.HasValue
                ? $"Billing Date: {batch.BillingDate.Value:yyyy-MM-dd}"
                : "Billing Date: -";
            var fileText = string.IsNullOrWhiteSpace(batch.SourceFileName)
                ? ""
                : $"   |   Source File: {batch.SourceFileName}";

            secTitle.Value =
                $"BATCH #{batch.BatchNumber}   |   {billingText}{fileText}   |   Completed Runs: {batch.Runs.Count}";
            secTitle.Style.Font.Bold = true;
            secTitle.Style.Font.FontSize = 11;
            secTitle.Style.Font.FontColor = XLColor.White;
            secTitle.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F172A");
            secTitle.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Row(row).Height = 24;

            row++;
            ws.Range(row, 1, row, totalCols).Merge();
            var srvMeta = ws.Cell(row, 1);
            srvMeta.Value = $"Configured Servers / Groups: {batch.SelectedServersText}";
            srvMeta.Style.Font.FontSize = 9.5;
            srvMeta.Style.Font.FontColor = XLColor.FromHtml("#1E293B");
            srvMeta.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
            srvMeta.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            srvMeta.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            srvMeta.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
            ws.Row(row).Height = 19;

            row++;
            ws.Row(row).Height = 24;
            for (var c = 1; c <= totalCols; c++)
            {
                var cell = ws.Cell(row, c);
                cell.Value = runHeaders[c - 1];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontSize = 9.5;
                cell.Style.Font.FontColor = XLColor.FromHtml("#0F172A");
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#CBD5E1");
                cell.Style.Alignment.WrapText = true;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Alignment.Horizontal = c >= 8
                    ? XLAlignmentHorizontalValues.Right
                    : XLAlignmentHorizontalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#94A3B8");
            }

            for (var rIdx = 0; rIdx < batch.Runs.Count; rIdx++)
            {
                row++;
                var run = batch.Runs[rIdx];
                ws.Row(row).Height = 20;

                var bg = rIdx % 2 == 1 ? XLColor.FromHtml("#F8FAFC") : XLColor.White;
                var durationText = "-";
                if (run.StartedAt.HasValue && run.EndedAt.HasValue && run.EndedAt >= run.StartedAt)
                {
                    var span = run.EndedAt.Value - run.StartedAt.Value;
                    durationText = span.TotalHours >= 1
                        ? $"{(int)span.TotalHours}h {span.Minutes}m {span.Seconds}s"
                        : $"{span.Minutes}m {span.Seconds}s";
                }

                ws.Cell(row, 1).SetValue($"#{run.RunId}");
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                var stCell = ws.Cell(row, 2);
                stCell.SetValue(run.StatusText);
                stCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                stCell.Style.Font.FontColor = run.HasWarnings
                    ? XLColor.FromHtml("#B45309")
                    : XLColor.FromHtml("#15803D");
                stCell.Style.Font.Bold = true;

                ws.Cell(row, 3).SetValue(run.QueuedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                ws.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                ws.Cell(row, 4).SetValue(run.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-");
                ws.Cell(row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                ws.Cell(row, 5).SetValue(run.EndedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-");
                ws.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                ws.Cell(row, 6).SetValue(durationText);
                ws.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                ws.Cell(row, 7).SetValue(run.ServersCheckedText);
                ws.Cell(row, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

                ws.Cell(row, 8).SetValue(run.TotalMeters);
                ws.Cell(row, 9).SetValue(run.OnlineMeters);
                ws.Cell(row, 10).SetValue(run.OfflineMeters);
                ws.Cell(row, 11).SetValue(run.OnlineDataAvailable);
                ws.Cell(row, 12).SetValue(run.OnlineDataMissing);
                ws.Cell(row, 13).SetValue(run.OfflineDataAvailable);
                ws.Cell(row, 14).SetValue(run.NotFoundOrNotChecked);

                for (var c = 1; c <= totalCols; c++)
                {
                    var cell = ws.Cell(row, c);
                    cell.Style.Fill.BackgroundColor = bg;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");

                    if (c >= 8)
                    {
                        cell.Style.NumberFormat.Format = "#,##0";
                        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                    }
                }
            }
        }

        ws.Column(1).Width = 13;
        ws.Column(2).Width = 22;
        ws.Column(3).Width = 18;
        ws.Column(4).Width = 20;
        ws.Column(5).Width = 20;
        ws.Column(6).Width = 14;
        ws.Column(7).Width = 34;
        ws.Column(8).Width = 14;
        ws.Column(9).Width = 14;
        ws.Column(10).Width = 14;
        ws.Column(11).Width = 22;
        ws.Column(12).Width = 25;
        ws.Column(13).Width = 22;
        ws.Column(14).Width = 22;

        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.FitToPages(1, 0);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}