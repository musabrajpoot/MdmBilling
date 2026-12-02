using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using MdmBilling.ViewModels;

namespace MdmBilling.Services;

// Reads the MDM file (.xlsx or .csv). The file can contain many batches.
// Only two columns are used: the batch column and the meter column.
// All other columns (name, address, last communication ...) are ignored.
public class ExcelBatchReader
{
    // Accepted column names (spaces, dots and capital letters are ignored).
    private static readonly HashSet<string> BatchNames = new(StringComparer.OrdinalIgnoreCase)
        { "batchnumber", "batchno", "batch" };

    // "MSN" is the meter serial number column in the MDM download.
    private static readonly HashSet<string> MeterNames = new(StringComparer.OrdinalIgnoreCase)
        { "msn", "meternumber", "meterno", "meter", "meterid" };

    private const string MissingColumns =
        "Row 1 must have a batch column (Batch No.) and a meter column (MSN or Meter No).";

    // 2.99702E+09  (what Excel does to long numbers saved as CSV)
    private static readonly Regex Scientific = new(@"^\d+(\.\d+)?[eE][+-]?\d+$");

    // 2.0 -> 2
    private static readonly Regex WholeDecimal = new(@"^(\d+)\.0+$");

    private readonly record struct RawRow(int Row, string Batch, string Meter, bool OtherData);

    // A batch number is whole digits, without a leading zero.
    public static bool IsBatchNumber(string value) =>
        value.Length is > 0 and <= 20 && value[0] != '0' && value.All(c => c >= '0' && c <= '9');

    public ExcelReadResult Read(Stream stream, string fileName)
    {
        var result = new ExcelReadResult();
        try
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var rows = ext == ".csv" ? ReadCsv(stream, result) : ReadXlsx(stream, result);
            if (rows is null) return result;   // the error was already added

            GroupByBatch(rows, result);
        }
        catch (Exception)
        {
            result.Errors.Add("Could not read the file. Make sure it is a valid .xlsx or .csv file.");
        }
        return result;
    }

    // ---------------- Group the rows by batch ----------------

    private static void GroupByBatch(List<RawRow> rows, ExcelReadResult result)
    {
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var emptyRows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var batch = Clean(r.Batch);
            var meter = Clean(r.Meter);

            // A completely empty row.
            if (batch == "" && meter == "" && !r.OtherData) continue;

            if (batch == "")
            {
                result.Errors.Add($"Row {r.Row}: Batch number is empty.");
                continue;
            }
            if (!IsBatchNumber(batch))
            {
                result.Errors.Add($"Row {r.Row}: batch number \"{batch}\" must be digits only, such as 32.");
                continue;
            }

            if (meter == "")
            {
                // Rows with a batch number but nothing else mean "this batch has no meters".
                if (r.OtherData) result.Errors.Add($"Row {r.Row}: meter number (MSN) is empty.");
                else emptyRows.Add(batch);
                continue;
            }

            if (Scientific.IsMatch(meter))
            {
                result.Errors.Add($"Row {r.Row}: meter number {meter} is in scientific notation. Format the column as Text and save the file again.");
                continue;
            }

            if (!result.MetersByBatch.TryGetValue(batch, out var list))
            {
                list = new List<string>();
                result.MetersByBatch[batch] = list;
                seen[batch] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            if (!seen[batch].Add(meter))
            {
                result.Warnings.Add($"Row {r.Row}: duplicate meter {meter} in batch {batch} was skipped.");
                continue;
            }
            list.Add(meter);
        }

        // Batches that appear only in empty rows.
        foreach (var b in emptyRows.Where(b => !result.MetersByBatch.ContainsKey(b))
                                   .OrderBy(b => b.Length).ThenBy(b => b, StringComparer.Ordinal))
            result.EmptyBatches.Add(b);
    }

    // ---------------- .xlsx ----------------

    private static List<RawRow>? ReadXlsx(Stream stream, ExcelReadResult result)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.First();

        var header = ws.FirstRowUsed();
        if (header is null)
        {
            result.Errors.Add("The file is empty.");
            return null;
        }

        int batchCol = 0, meterCol = 0;
        foreach (var cell in header.CellsUsed())
        {
            var key = Normalize(cell.GetString());
            if (batchCol == 0 && BatchNames.Contains(key)) batchCol = cell.Address.ColumnNumber;
            else if (meterCol == 0 && MeterNames.Contains(key)) meterCol = cell.Address.ColumnNumber;
        }

        if (batchCol == 0 || meterCol == 0)
        {
            result.Errors.Add(MissingColumns);
            return null;
        }

        var rows = new List<RawRow>();
        foreach (var row in ws.RowsUsed().Skip(1))
        {
            // Does the row have data in any other column?
            var other = row.CellsUsed().Any(c =>
                c.Address.ColumnNumber != batchCol &&
                c.Address.ColumnNumber != meterCol &&
                !string.IsNullOrWhiteSpace(c.GetString()));

            rows.Add(new RawRow(row.RowNumber(), CellText(row.Cell(batchCol)), CellText(row.Cell(meterCol)), other));
        }
        return rows;
    }

    // Numbers such as 2998040942 are read as whole numbers, never as 2.998040942E+09.
    private static string CellText(IXLCell cell)
    {
        if (cell.DataType == XLDataType.Number)
            return Math.Round(cell.GetDouble()).ToString("0");
        return cell.GetString().Trim();
    }

    // ---------------- .csv ----------------

    private static List<RawRow>? ReadCsv(Stream stream, ExcelReadResult result)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);

        // The first line that is not empty is the header.
        var headerLine = reader.ReadLine();
        var rowNo = 1;
        while (headerLine is not null && string.IsNullOrWhiteSpace(headerLine))
        {
            headerLine = reader.ReadLine();
            rowNo++;
        }
        if (headerLine is null)
        {
            result.Errors.Add("The file is empty.");
            return null;
        }

        var delimiter = DetectDelimiter(headerLine);
        var headers = SplitLine(headerLine, delimiter);

        int batchCol = -1, meterCol = -1;
        for (var i = 0; i < headers.Count; i++)
        {
            var key = Normalize(headers[i]);
            if (batchCol < 0 && BatchNames.Contains(key)) batchCol = i;
            else if (meterCol < 0 && MeterNames.Contains(key)) meterCol = i;
        }

        if (batchCol < 0 || meterCol < 0)
        {
            result.Errors.Add(MissingColumns);
            return null;
        }

        var rows = new List<RawRow>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            rowNo++;
            if (string.IsNullOrWhiteSpace(line)) continue;

            var cells = SplitLine(line, delimiter);
            var other = cells.Where((c, i) => i != batchCol && i != meterCol).Any(c => c != "");
            rows.Add(new RawRow(rowNo, Get(cells, batchCol), Get(cells, meterCol), other));
        }
        return rows;
    }

    // Comma, semicolon, tab or pipe: the one used most in the header line.
    private static char DetectDelimiter(string headerLine)
    {
        var best = ',';
        var bestCount = -1;
        foreach (var d in new[] { ',', ';', '\t', '|' })
        {
            var count = headerLine.Count(c => c == d);
            if (count > bestCount) { best = d; bestCount = count; }
        }
        return best;
    }

    // Splits one line. Handles "quoted, values" and "" inside quotes.
    private static List<string> SplitLine(string line, char delimiter)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else quoted = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == delimiter) { cells.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(c);
        }
        cells.Add(sb.ToString().Trim());
        return cells;
    }

    private static string Get(List<string> cells, int index) => index < cells.Count ? cells[index] : "";

    // ---------------- shared ----------------

    // "Batch No." -> "batchno"
    private static string Normalize(string text) =>
        new string(text.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // Trims the value and turns 2.0 into 2.
    private static string Clean(string value)
    {
        value = value.Trim();
        var m = WholeDecimal.Match(value);
        return m.Success ? m.Groups[1].Value : value;
    }
}