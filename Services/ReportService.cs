using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.Services.Reports;
using Microsoft.EntityFrameworkCore;

namespace MdmBilling.Services;

public record ReportDownload(
    Stream Content,
    string ContentType,
    string FileName
);

public class ReportService
{
    private readonly AppDbContext _db;
    private readonly FileStorage _storage;
    private readonly ExcelReportWriter _excel;
    private readonly PdfReportWriter _pdf;
    private readonly GroupExcelWriter _groupExcel;
    private readonly AbstractExcelWriter _abstractExcel;
    private readonly ConsolidatedRunExcelWriter _consolidatedRunExcel;
    private readonly AuditService _audit;

    public ReportService(
        AppDbContext db,
        FileStorage storage,
        ExcelReportWriter excel,
        PdfReportWriter pdf,
        GroupExcelWriter groupExcel,
        AbstractExcelWriter abstractExcel,
        ConsolidatedRunExcelWriter consolidatedRunExcel,
        AuditService audit)
    {
        _db = db;
        _storage = storage;
        _excel = excel;
        _pdf = pdf;
        _groupExcel = groupExcel;
        _abstractExcel = abstractExcel;
        _consolidatedRunExcel = consolidatedRunExcel;
        _audit = audit;
    }

    public async Task<ReportDownload> GetAsync(
        int runId,
        ReportFormat format,
        string userId)
    {
        var run = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Where(r => r.Id == runId)
            .Select(r => new
            {
                r.Status,
                BatchNumber = r.Batch!.BatchNumber
            })
            .FirstOrDefaultAsync();

        if (run is null)
        {
            throw new InvalidOperationException("Run not found.");
        }

        if (run.Status is not (
            RunStatus.Completed or RunStatus.CompletedWithErrors))
        {
            throw new InvalidOperationException(
                "Reports are available only for completed runs."
            );
        }

        var ext = format == ReportFormat.Excel ? ".xlsx" : ".pdf";

        var type = format == ReportFormat.Excel
            ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            : "application/pdf";

        var safe = new string(
            run.BatchNumber
                .Where(char.IsLetterOrDigit)
                .ToArray()
        );

        var fileName =
            $"Batch_{(safe == "" ? "report" : safe)}_Run{runId}{ext}";

        var existing = await _db.GeneratedReports
            .AsNoTracking()
            .Where(r => r.RunId == runId && r.Format == format)
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync();

        if (existing is not null &&
            _storage.Exists(existing.StoredPath))
        {
            await _audit.LogAsync(
                "ReportDownloaded",
                "BatchProcessingRun",
                runId.ToString(),
                userId
            );

            return new ReportDownload(
                _storage.Open(existing.StoredPath),
                type,
                fileName
            );
        }

        var data = await BuildDataAsync(runId);

        var bytes = format == ReportFormat.Excel
            ? _excel.Write(data)
            : _pdf.Write(data);

        using (var ms = new MemoryStream(bytes))
        {
            var path = await _storage.SaveAsync(
                ms,
                ext,
                "reports"
            );

            _db.GeneratedReports.Add(new GeneratedReport
            {
                RunId = runId,
                Format = format,
                StoredPath = path,
                GeneratedById = userId
            });

            await _db.SaveChangesAsync();
        }

        await _audit.LogAsync(
            "ReportGenerated",
            "BatchProcessingRun",
            runId.ToString(),
            userId
        );

        return new ReportDownload(
            new MemoryStream(bytes),
            type,
            fileName
        );
    }

    public async Task<ReportDownload> GetGroupExcelAsync(
        int runId,
        string userId)
    {
        var run = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Where(r => r.Id == runId)
            .Select(r => new
            {
                r.Status,
                BatchNumber = r.Batch!.BatchNumber
            })
            .FirstOrDefaultAsync();

        if (run is null)
        {
            throw new InvalidOperationException("Run not found.");
        }

        if (run.Status is not (
            RunStatus.Completed or RunStatus.CompletedWithErrors))
        {
            throw new InvalidOperationException(
                "Group Excel is available only for completed runs."
            );
        }

        var meters = await _db.MeterRows(runId)
            .Where(r =>
                r.Online == OnlineStatus.Online &&
                r.Data == DataStatus.Missing &&
                !string.IsNullOrWhiteSpace(r.MeterNumber))
            .Select(r => r.MeterNumber.Trim())
            .Distinct()
            .OrderBy(m => m)
            .ToListAsync();

        if (meters.Count == 0)
        {
            throw new InvalidOperationException(
                "No Online meters with Missing daily billing data were found in this run."
            );
        }

        var bytes = _groupExcel.Write(meters);

        var safe = new string(
            run.BatchNumber
                .Where(char.IsLetterOrDigit)
                .ToArray()
        );

        var fileName =
            $"GroupMeter_Batch_{(safe == "" ? "report" : safe)}_Run{runId}.xlsx";

        await _audit.LogAsync(
            "GroupExcelDownloaded",
            "BatchProcessingRun",
            runId.ToString(),
            userId
        );

        return new ReportDownload(
            new MemoryStream(bytes),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName
        );
    }

    public async Task<ReportDownload> GetConsolidatedRunExcelAsync(int runId, string userId)
    {
        var run = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Include(r => r.Batch)
            .Include(r => r.RunBatches)
                .ThenInclude(rb => rb.Batch)
            .FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            throw new InvalidOperationException("Processing run not found.");

        if (run.Status is not (RunStatus.Completed or RunStatus.CompletedWithErrors))
            throw new InvalidOperationException("Consolidated Excel is only available after the processing run completes.");

        var batchesInRun = run.RunBatches
            .Where(rb => rb.Batch is not null)
            .Select(rb => rb.Batch!)
            .OrderBy(b => b.BatchNumber.Length)
            .ThenBy(b => b.BatchNumber, StringComparer.Ordinal)
            .ToList();

        if (batchesInRun.Count == 0 && run.Batch is not null)
            batchesInRun.Add(run.Batch);

        var rawServers = await _db.ServerRunStatuses
            .AsNoTracking()
            .Where(s => s.RunId == runId)
            .Select(s => new
            {
                ServerName = s.Server!.Name,
                GroupName = s.Server.Group != null ? s.Server.Group.Name : null
            })
            .ToListAsync();

        var serverNames = rawServers
            .Select(s => string.IsNullOrWhiteSpace(s.GroupName)
                ? s.ServerName
                : $"{s.ServerName} [{s.GroupName}]")
            .OrderBy(n => n)
            .ToList();

        var allMeters = await _db.MeterRows(runId)
    .OrderBy(m => m.BatchId)
    .ThenBy(m => m.MeterNumber)
    .ToListAsync();

        var sections = new List<ConsolidatedRunBatchSection>(batchesInRun.Count);

        foreach (var b in batchesInRun)
        {
            var batchMeters = allMeters
                .Where(m => m.BatchId == b.Id)
                .ToList();

            sections.Add(new ConsolidatedRunBatchSection
            {
                BatchNumber = b.BatchNumber,
                BillingDate = b.BillingDate,
                TotalMeters = batchMeters.Count,
                OnlineMeters = batchMeters.Count(m => m.Online == OnlineStatus.Online),
                OfflineMeters = batchMeters.Count(m => m.Online == OnlineStatus.Offline),
                OnlineDataAvailable = batchMeters.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Available),
                OnlineDataMissing = batchMeters.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Missing),
                OfflineDataAvailable = batchMeters.Count(m => m.Online == OnlineStatus.Offline && m.Data == DataStatus.Available),
                NotFoundOrNotChecked = batchMeters.Count(m => (!m.Found && m.Online == OnlineStatus.Unknown) || m.Online == OnlineStatus.NotChecked),
                Meters = batchMeters
            });
        }

        var excelData = new ConsolidatedRunExcelData
        {
            RunId = run.Id,
            StatusText = run.Status == RunStatus.CompletedWithErrors ? "Completed (With Errors)" : "Completed",
            ServersText = serverNames.Count > 0 ? string.Join(", ", serverNames) : "-",
            StartedAt = run.StartedAt,
            EndedAt = run.EndedAt,
            Batches = sections
        };

        var bytes = _consolidatedRunExcel.Write(excelData);
        var fileName = $"Run_{run.Id}_Consolidated_Batches_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";

        await _audit.LogAsync(
            "ConsolidatedRunExcelDownloaded",
            "BatchProcessingRun",
            run.Id.ToString(),
            userId);

        return new ReportDownload(
            new MemoryStream(bytes),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    private async Task<ReportData> BuildDataAsync(int runId)
    {
        var run = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Include(r => r.Batch)
            .FirstAsync(r => r.Id == runId);

        var rows = await _db.MeterRows(runId)
            .OrderBy(x => x.MeterNumber)
            .ToListAsync();

        var statuses = await _db.ServerRunStatuses
            .AsNoTracking()
            .Where(s => s.RunId == runId)
            .Select(s => new
            {
                ServerName = s.Server!.Name,
                GroupName = s.Server.Group != null ? s.Server.Group.Name : "",
                s.State,
                s.ErrorMessage
            })
            .ToListAsync();

        var servers = statuses
            .OrderBy(s => s.ServerName)
            .Select(s =>
            {
                var mine = rows
                    .Where(r => r.ServerName == s.ServerName)
                    .ToList();

                return new ServerSummaryRow
                {
                    Group = s.GroupName,
                    Server = s.ServerName,
                    State = s.State.ToString(),
                    Error = s.ErrorMessage,
                    Meters = mine.Count,
                    Online = mine.Count(
                        r => r.Online == OnlineStatus.Online
                    ),
                    Offline = mine.Count(
                        r => r.Online == OnlineStatus.Offline
                    ),
                    DataAvailable = mine.Count(
                        r => r.Data == DataStatus.Available
                    ),
                    DataMissing = mine.Count(
                        r => r.Data == DataStatus.Missing
                    )
                };
            })
            .ToList();

        return new ReportData
        {
            BatchNumber = run.Batch!.BatchNumber,
            BillingDate = run.Batch.BillingDate,
            RunId = run.Id,
            RunDate = (run.EndedAt ?? run.QueuedAt).ToLocalTime(),

            OverallStatus =
                run.Status == RunStatus.CompletedWithErrors
                    ? $"Completed with errors ({run.ServersFailed} server(s) failed)"
                    : run.Status.ToString(),

            TotalMeters = run.TotalMeters,
            Online = run.OnlineCount,
            Offline = run.OfflineCount,
            DataAvailable = run.DataAvailableCount,
            DataMissing = run.DataMissingCount,
            NotFound = run.NotFoundCount,
            NotChecked = run.NotCheckedCount,

            Rows = rows,
            Servers = servers
        };
    }

    public async Task<ReportDownload> GetBatchAbstractAsync(
        IReadOnlyList<int>? batchIds,
        string? fileHash,
        string userId)
    {
        IQueryable<BillingBatch> query = _db.BillingBatches.AsNoTracking();
        string? sourceFileName = null;

        if (!string.IsNullOrWhiteSpace(fileHash))
        {
            var fileBatchIds = await _db.UploadedBatchFiles
                .AsNoTracking()
                .Where(f => f.FileHash == fileHash)
                .Select(f => new { f.BatchId, f.FileName })
                .ToListAsync();

            if (fileBatchIds.Count == 0)
            {
                throw new InvalidOperationException("No batches were found for the selected uploaded file.");
            }

            sourceFileName = fileBatchIds[0].FileName;
            var ids = fileBatchIds.Select(x => x.BatchId).Distinct().ToList();
            query = query.Where(b => ids.Contains(b.Id));
        }
        else if (batchIds is { Count: > 0 })
        {
            var ids = batchIds.Distinct().ToList();
            query = query.Where(b => ids.Contains(b.Id));
        }
        else
        {
            throw new InvalidOperationException("Select at least one batch or an uploaded file to generate the abstract.");
        }

        var batches = await query
            .Select(b => new
            {
                b.Id,
                b.BatchNumber,
                b.BillingDate,
                LatestCompletedRun = _db.BatchProcessingRuns
                    .Where(r => (r.BatchId == b.Id || r.RunBatches.Any(rb => rb.BatchId == b.Id)) &&
                                (r.Status == RunStatus.Completed || r.Status == RunStatus.CompletedWithErrors))
                    .OrderByDescending(r => r.Id)
                    .Select(r => new
                    {
                        r.Id,
                        r.Status
                    })
                    .FirstOrDefault(),
                LatestAnyRunStatus = _db.BatchProcessingRuns
                    .Where(r => r.BatchId == b.Id || r.RunBatches.Any(rb => rb.BatchId == b.Id))
                    .OrderByDescending(r => r.Id)
                    .Select(r => (RunStatus?)r.Status)
                    .FirstOrDefault()
            })
            .ToListAsync();

        if (batches.Count == 0)
        {
            throw new InvalidOperationException("No matching batches found.");
        }

        var orderedBatches = batches
            .OrderBy(b => b.BatchNumber.Length)
            .ThenBy(b => b.BatchNumber, StringComparer.Ordinal)
            .ToList();

        var abstractRows = new List<BatchAbstractRow>(orderedBatches.Count);

        foreach (var b in orderedBatches)
        {
            if (b.LatestCompletedRun is null)
            {
                abstractRows.Add(new BatchAbstractRow
                {
                    BatchNumber = b.BatchNumber,
                    BillingDate = b.BillingDate,
                    RunId = null,
                    RunStatusText = b.LatestAnyRunStatus?.ToString() ?? "Not Processed",
                    IsIncludedInTotals = false
                });
                continue;
            }

            var runId = b.LatestCompletedRun.Id;

            var meterBreakdown = await _db.MeterRows(runId)
                .Where(m => m.BatchId == b.Id)
                .Select(m => new { m.MeterNumber, m.Found, m.Online, m.Data })
                .Distinct()
                .ToListAsync();

            var onlineMeters = meterBreakdown.Count(m => m.Online == OnlineStatus.Online);
            var offlineMeters = meterBreakdown.Count(m => m.Online == OnlineStatus.Offline);
            var onlineAvailable = meterBreakdown.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Available);
            var onlineMissing = meterBreakdown.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Missing);
            var offlineAvailable = meterBreakdown.Count(m => m.Online == OnlineStatus.Offline && m.Data == DataStatus.Available);
            var notFoundOrNotChecked = meterBreakdown.Count(m => (!m.Found && m.Online == OnlineStatus.Unknown) || m.Online == OnlineStatus.NotChecked);

            abstractRows.Add(new BatchAbstractRow
            {
                BatchNumber = b.BatchNumber,
                BillingDate = b.BillingDate,
                RunId = runId,
                RunStatusText = b.LatestCompletedRun.Status == RunStatus.CompletedWithErrors
                    ? "Completed (With Errors)"
                    : "Completed",
                IsIncludedInTotals = true,
                TotalMeters = meterBreakdown.Count,
                OnlineMeters = onlineMeters,
                OfflineMeters = offlineMeters,
                OnlineDataAvailable = onlineAvailable,
                OnlineDataMissing = onlineMissing,
                OfflineDataAvailable = offlineAvailable,
                NotFoundOrNotChecked = notFoundOrNotChecked
            });
        }

        if (!abstractRows.Any(r => r.IsIncludedInTotals))
        {
            throw new InvalidOperationException(
                "None of the selected batches have a completed processing run yet.");
        }

        var title = string.IsNullOrWhiteSpace(sourceFileName)
            ? "MDM Billing — Consolidated Batch Abstract Report"
            : $"MDM Billing — Consolidated Batch Abstract ({Path.GetFileNameWithoutExtension(sourceFileName)})";

        var bytes = _abstractExcel.Write(title, sourceFileName, abstractRows);

        var fileName = string.IsNullOrWhiteSpace(sourceFileName)
            ? $"Batch_Abstract_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            : $"Batch_Abstract_{Path.GetFileNameWithoutExtension(sourceFileName)}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";

        await _audit.LogAsync(
            "BatchAbstractDownloaded",
            "BillingBatch",
            string.Join(",", orderedBatches.Select(b => b.Id)),
            userId);

        return new ReportDownload(
            new MemoryStream(bytes),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    public async Task<ReportDownload> GetAllCompletedBatchesAbstractAsync(string userId)
    {
        var completedRuns = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Where(r => r.Status == RunStatus.Completed || r.Status == RunStatus.CompletedWithErrors)
            .Include(r => r.Batch)
            .Include(r => r.RunBatches)
                .ThenInclude(rb => rb.Batch)
            .ToListAsync();

        if (completedRuns.Count == 0)
        {
            throw new InvalidOperationException(
                "No completed batch processing runs were found in the system.");
        }

        var runBatchPairs = completedRuns
            .SelectMany(r =>
            {
                var batches = r.RunBatches
                    .Where(rb => rb.Batch is not null)
                    .Select(rb => rb.Batch!)
                    .ToList();

                if (batches.Count == 0 && r.Batch is not null)
                    batches.Add(r.Batch);

                return batches.Select(b => new { Run = r, Batch = b });
            })
            .ToList();

        var batchIds = runBatchPairs.Select(x => x.Batch.Id).Distinct().ToList();
        var runIds = completedRuns.Select(r => r.Id).ToList();

        var fileByBatch = await _db.UploadedBatchFiles
            .AsNoTracking()
            .Where(f => batchIds.Contains(f.BatchId))
            .GroupBy(f => f.BatchId)
            .Select(g => new
            {
                BatchId = g.Key,
                FileName = g.OrderByDescending(x => x.Id).Select(x => x.FileName).FirstOrDefault()
            })
            .ToDictionaryAsync(x => x.BatchId, x => x.FileName);

        var batchServers = await _db.BatchServers
            .AsNoTracking()
            .Where(bs => batchIds.Contains(bs.BatchId))
            .Select(bs => new
            {
                bs.BatchId,
                ServerName = bs.Server!.Name,
                GroupName = bs.Server.Group != null ? bs.Server.Group.Name : null
            })
            .ToListAsync();

        var serversTextByBatch = batchServers
            .GroupBy(x => x.BatchId)
            .ToDictionary(
                g => g.Key,
                g => string.Join(", ", g
                    .OrderBy(s => s.ServerName)
                    .Select(s => string.IsNullOrWhiteSpace(s.GroupName)
                        ? s.ServerName
                        : $"{s.ServerName} [{s.GroupName}]")));

        var runServers = await _db.ServerRunStatuses
            .AsNoTracking()
            .Where(srs => runIds.Contains(srs.RunId))
            .Select(srs => new
            {
                srs.RunId,
                ServerName = srs.Server!.Name,
                GroupName = srs.Server.Group != null ? srs.Server.Group.Name : null
            })
            .ToListAsync();

        var serversTextByRun = runServers
            .GroupBy(x => x.RunId)
            .ToDictionary(
                g => g.Key,
                g => string.Join(", ", g
                    .OrderBy(s => s.ServerName)
                    .Select(s => string.IsNullOrWhiteSpace(s.GroupName)
                        ? s.ServerName
                        : $"{s.ServerName} [{s.GroupName}]")));

        var groupedByBatch = runBatchPairs
            .GroupBy(x => new { x.Batch.Id, x.Batch.BatchNumber, x.Batch.BillingDate })
            .OrderBy(g => g.Key.BatchNumber.Length)
            .ThenBy(g => g.Key.BatchNumber, StringComparer.Ordinal)
            .ToList();

        var sections = new List<BatchSectionAbstract>(groupedByBatch.Count);

        foreach (var batchGroup in groupedByBatch)
        {
            var runItems = new List<CompletedRunAbstractItem>();

            foreach (var item in batchGroup.OrderByDescending(x => x.Run.Id))
            {
                var run = item.Run;
                var meterBreakdown = await _db.MeterRows(run.Id)
                    .Where(m => m.BatchId == batchGroup.Key.Id)
                    .Select(m => new { m.MeterNumber, m.Found, m.Online, m.Data })
                    .Distinct()
                    .ToListAsync();

                var onlineMeters = meterBreakdown.Count(m => m.Online == OnlineStatus.Online);
                var offlineMeters = meterBreakdown.Count(m => m.Online == OnlineStatus.Offline);
                var onlineAvailable = meterBreakdown.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Available);
                var onlineMissing = meterBreakdown.Count(m => m.Online == OnlineStatus.Online && m.Data == DataStatus.Missing);
                var offlineAvailable = meterBreakdown.Count(m => m.Online == OnlineStatus.Offline && m.Data == DataStatus.Available);
                var notFoundOrNotChecked = meterBreakdown.Count(m => (!m.Found && m.Online == OnlineStatus.Unknown) || m.Online == OnlineStatus.NotChecked);

                var checkedServers = serversTextByRun.TryGetValue(run.Id, out var rSrv) && !string.IsNullOrWhiteSpace(rSrv)
                    ? rSrv
                    : (serversTextByBatch.TryGetValue(batchGroup.Key.Id, out var bSrv) ? bSrv : "-");

                runItems.Add(new CompletedRunAbstractItem
                {
                    RunId = run.Id,
                    StatusText = run.Status == RunStatus.CompletedWithErrors
                        ? "Completed (With Errors)"
                        : "Completed",
                    HasWarnings = run.Status == RunStatus.CompletedWithErrors,
                    QueuedAt = run.QueuedAt,
                    StartedAt = run.StartedAt,
                    EndedAt = run.EndedAt,
                    ServersCheckedText = checkedServers,
                    TotalMeters = meterBreakdown.Count,
                    OnlineMeters = onlineMeters,
                    OfflineMeters = offlineMeters,
                    OnlineDataAvailable = onlineAvailable,
                    OnlineDataMissing = onlineMissing,
                    OfflineDataAvailable = offlineAvailable,
                    NotFoundOrNotChecked = notFoundOrNotChecked
                });
            }

            sections.Add(new BatchSectionAbstract
            {
                BatchNumber = batchGroup.Key.BatchNumber,
                BillingDate = batchGroup.Key.BillingDate,
                SourceFileName = fileByBatch.GetValueOrDefault(batchGroup.Key.Id),
                SelectedServersText = serversTextByBatch.GetValueOrDefault(batchGroup.Key.Id) ?? "-",
                Runs = runItems
            });
        }

        var bytes = _abstractExcel.WriteAllCompletedBatches(sections);
        var fileName = $"All_Batches_Abstract_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";

        await _audit.LogAsync(
            "AllBatchesAbstractDownloaded",
            "BillingBatch",
            $"Batches:{sections.Count},Runs:{completedRuns.Count}",
            userId);

        return new ReportDownload(
            new MemoryStream(bytes),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }
}