using System.Security.Cryptography;
using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace MdmBilling.Services;

public class BatchService
{
    private readonly AppDbContext _db;
    private readonly ExcelBatchReader _reader;
    private readonly FileStorage _storage;
    private readonly AuditService _audit;
    private readonly ProcessingQueue _queue;

    public BatchService(
        AppDbContext db,
        ExcelBatchReader reader,
        FileStorage storage,
        AuditService audit,
        ProcessingQueue queue)
    {
        _db = db;
        _reader = reader;
        _storage = storage;
        _audit = audit;
        _queue = queue;
    }

    public async Task<UploadResult> UploadAsync(
        DateTime? billingDate,
        string fileName,
        Stream file,
        string userId,
        CancellationToken ct = default)
    {
        var result = new UploadResult();

        var fileExtension = Path.GetExtension(fileName).ToLowerInvariant();
        if (fileExtension != ".xlsx" && fileExtension != ".csv")
        {
            result.Errors.Add("Only .xlsx and .csv files are allowed.");
            return result;
        }

        using var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream, ct);
        memoryStream.Position = 0;

        var readResult = _reader.Read(memoryStream, fileName);

        result.Errors.AddRange(readResult.Errors);
        result.Warnings.AddRange(readResult.Warnings);

        foreach (var emptyBatch in readResult.EmptyBatches)
        {
            result.Warnings.Add($"Batch {emptyBatch} has no meters in the file and was skipped.");
        }

        if (result.Errors.Count > 0)
        {
            return result;
        }

        if (readResult.MetersByBatch.Count == 0)
        {
            result.Errors.Add("No valid batch rows with meters were found in the file.");
            return result;
        }

        var orderedBatches = readResult.MetersByBatch
            .OrderBy(kv => kv.Key.Length)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();

        var candidateNumbers = orderedBatches.Select(kv => kv.Key).ToList();

        var existingNumbers = await _db.BillingBatches
            .Where(b => candidateNumbers.Contains(b.BatchNumber))
            .Select(b => b.BatchNumber)
            .ToHashSetAsync(StringComparer.OrdinalIgnoreCase, ct);

        var newEntries = new List<KeyValuePair<string, List<string>>>();
        foreach (var entry in orderedBatches)
        {
            if (existingNumbers.Contains(entry.Key))
            {
                result.Skipped.Add($"Batch {entry.Key} already exists and was skipped.");
            }
            else
            {
                newEntries.Add(entry);
            }
        }

        if (newEntries.Count == 0)
        {
            return result;
        }

        memoryStream.Position = 0;
        var hashBytes = await SHA256.HashDataAsync(memoryStream, ct);
        var fileHash = Convert.ToHexString(hashBytes);

        bool fileAlreadyUploaded = await _db.UploadedBatchFiles
            .AnyAsync(f => f.FileHash == fileHash, ct);

        if (fileAlreadyUploaded)
        {
            result.Warnings.Add("This exact file was uploaded before.");
        }

        memoryStream.Position = 0;
        var storedPath = await _storage.SaveAsync(
            memoryStream,
            fileExtension,
            "uploads",
            ct);

        var safeFileName = Path.GetFileName(fileName);
        var validationStatus = result.Warnings.Count == 0 ? "Valid" : "Valid with warnings";
        var createdPairs = new List<(BillingBatch Batch, int MeterCount)>();

        foreach (var (batchNumber, meters) in newEntries)
        {
            var batch = new BillingBatch
            {
                BatchNumber = batchNumber,
                BillingDate = billingDate,
                CreatedById = userId
            };

            var upload = new UploadedBatchFile
            {
                Batch = batch,
                FileName = safeFileName,
                StoredPath = storedPath,
                FileHash = fileHash,
                UploadedById = userId,
                ValidationStatus = validationStatus
            };

            foreach (var meter in meters)
            {
                batch.Meters.Add(new BatchMeter
                {
                    Batch = batch,
                    File = upload,
                    MeterNumber = meter
                });
            }

            _db.BillingBatches.Add(batch);
            _db.UploadedBatchFiles.Add(upload);
            createdPairs.Add((batch, meters.Count));
        }

        await _db.SaveChangesAsync(ct);

        foreach (var (batch, meterCount) in createdPairs)
        {
            await _audit.LogAsync(
                "BatchUploaded",
                "BillingBatch",
                batch.Id.ToString(),
                userId);

            result.Created.Add(new CreatedBatch
            {
                Id = batch.Id,
                BatchNumber = batch.BatchNumber,
                MeterCount = meterCount
            });
        }

        return result;
    }

    public Task<List<BatchListItem>> GetBatchesAsync()
    {
        return _db.BillingBatches
            .AsNoTracking()
            .OrderByDescending(b => b.CreatedAt)
            .Take(200)
            .Select(b => new BatchListItem
            {
                Id = b.Id,
                BatchNumber = b.BatchNumber,
                BillingDate = b.BillingDate,
                CreatedAt = b.CreatedAt,
                MeterCount = b.Meters.Count,

                LatestRunId = _db.BatchProcessingRuns
                    .Where(r => r.BatchId == b.Id || r.RunBatches.Any(rb => rb.BatchId == b.Id))
                    .OrderByDescending(r => r.Id)
                    .Select(r => (int?)r.Id)
                    .FirstOrDefault(),

                LatestRunStatus = _db.BatchProcessingRuns
                    .Where(r => r.BatchId == b.Id || r.RunBatches.Any(rb => rb.BatchId == b.Id))
                    .OrderByDescending(r => r.Id)
                    .Select(r => (RunStatus?)r.Status)
                    .FirstOrDefault()
            })
            .ToListAsync();
    }

    public async Task<BatchDetails?> GetBatchAsync(
        int id,
        int? runId = null,
        string? search = null,
        int page = 1,
        int pageSize = 25)
    {
        var details = await _db.BillingBatches
            .AsNoTracking()
            .Where(b => b.Id == id)
            .Select(b => new BatchDetails
            {
                Id = b.Id,
                BatchNumber = b.BatchNumber,
                BillingDate = b.BillingDate,
                CreatedAt = b.CreatedAt,
                MeterCount = b.Meters.Count,
                ServerNames = b.BatchServers
                    .Select(x => x.Server!.Name)
                    .OrderBy(n => n)
                    .ToList()
            })
            .FirstOrDefaultAsync();

        if (details is not null)
        {
            details.Runs = await _db.BatchProcessingRuns
                .AsNoTracking()
                .Where(r => r.BatchId == id || r.RunBatches.Any(rb => rb.BatchId == id))
                .OrderByDescending(r => r.Id)
                .Select(r => new RunListItem
                {
                    Id = r.Id,
                    QueuedAt = r.QueuedAt,
                    Status = r.Status,
                    TotalMeters = r.TotalMeters,
                    OnlineCount = r.OnlineCount,
                    OfflineCount = r.OfflineCount,
                    DataAvailableCount = r.DataAvailableCount,
                    DataMissingCount = r.DataMissingCount
                })
                .ToListAsync();

            details.FileName = await _db.UploadedBatchFiles
                .Where(f => f.BatchId == id)
                .Select(f => f.FileName)
                .FirstOrDefaultAsync();

            details.AllServers = await GetServerOptionsAsync();
            details.SelectedServerIds = await _db.BatchServers
                .Where(x => x.BatchId == id)
                .Select(x => x.ServerId)
                .ToListAsync();

            var completedRuns = details.Runs
                .Where(r => r.Status is RunStatus.Completed or RunStatus.CompletedWithErrors)
                .ToList();

            var targetRun = runId.HasValue
                ? completedRuns.FirstOrDefault(r => r.Id == runId.Value)
                : completedRuns.FirstOrDefault();

            if (targetRun is not null)
            {
                details.SelectedRunId = targetRun.Id;
                details.Search = search?.Trim();

                var query = _db.MeterRows(targetRun.Id)
                    .Where(r => r.BatchId == id && r.Online == OnlineStatus.Online && r.Data == DataStatus.Missing);

                if (!string.IsNullOrWhiteSpace(details.Search))
                {
                    var term = details.Search;
                    query = query.Where(r =>
                        r.MeterNumber.Contains(term) ||
                        (r.ServerName != null && r.ServerName.Contains(term)) ||
                        (r.GroupName != null && r.GroupName.Contains(term)));
                }

                page = Math.Max(1, page);
                var total = await query.CountAsync();
var items = await query
    .OrderBy(r => r.BatchId)
    .ThenBy(r => r.MeterNumber)
    .Skip((page - 1) * pageSize)
    .Take(pageSize)
    .ToListAsync();

                details.OnlineMissingMeters = new PagedResult<MeterResultRow>
                {
                    Items = items,
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = total
                };
            }
        }

        return details;
    }

    public async Task<List<UploadedFileGroup>> GetUploadedFileGroupsAsync()
    {
        var uploads = await _db.UploadedBatchFiles
            .AsNoTracking()
            .Select(u => new
            {
                u.FileHash,
                u.FileName,
                u.UploadedAt,
                HasCompletedRun = _db.BatchProcessingRuns.Any(r =>
                    (r.BatchId == u.BatchId || r.RunBatches.Any(rb => rb.BatchId == u.BatchId)) &&
                    (r.Status == RunStatus.Completed || r.Status == RunStatus.CompletedWithErrors))
            })
            .ToListAsync();

        return uploads
            .GroupBy(u => u.FileHash)
            .Select(g => new UploadedFileGroup
            {
                FileHash = g.Key,
                FileName = g.First().FileName,
                UploadedAt = g.Max(x => x.UploadedAt),
                BatchCount = g.Count(),
                CompletedBatchCount = g.Count(x => x.HasCompletedRun)
            })
            .Where(g => g.BatchCount > 1)
            .OrderByDescending(g => g.UploadedAt)
            .Take(50)
            .ToList();
    }

    public async Task<int> StartRunAsync(int batchId, IReadOnlyList<int> serverIds, string userId)
    {
        var ids = serverIds.Distinct().ToList();
        if (ids.Count == 0)
            throw new InvalidOperationException("Select at least one server.");

        var valid = await _db.Servers.CountAsync(s => s.IsActive && ids.Contains(s.Id));
        if (valid != ids.Count)
            throw new InvalidOperationException("One or more selected servers are not available.");

        var count = await _db.BatchMeters.CountAsync(m => m.BatchId == batchId);
        if (count == 0)
            throw new InvalidOperationException("This batch has no meters.");

        var active = await _db.BatchProcessingRuns.AnyAsync(r =>
            (r.BatchId == batchId || r.RunBatches.Any(rb => rb.BatchId == batchId)) &&
            (r.Status == RunStatus.Queued || r.Status == RunStatus.Running));
        if (active)
            throw new InvalidOperationException("This batch is already being processed.");

        var existing = await _db.BatchServers.Where(x => x.BatchId == batchId).ToListAsync();

        foreach (var e in existing.Where(e => !ids.Contains(e.ServerId)))
            _db.BatchServers.Remove(e);

        foreach (var sid in ids.Where(sid => existing.All(e => e.ServerId != sid)))
            _db.BatchServers.Add(new BatchServer { BatchId = batchId, ServerId = sid });

        var run = new BatchProcessingRun
        {
            BatchId = batchId,
            StartedById = userId,
            TotalMeters = count
        };
        run.RunBatches.Add(new RunBatch { Run = run, BatchId = batchId });

        _db.BatchProcessingRuns.Add(run);
        await _db.SaveChangesAsync();

        await _audit.LogAsync("RunStarted", "BatchProcessingRun", run.Id.ToString(), userId);
        await _queue.EnqueueAsync(run.Id);
        return run.Id;
    }

    public async Task<StartRunsResult> StartRunsAsync(
        IReadOnlyList<int> batchIds,
        IReadOnlyList<int> serverIds,
        string userId)
    {
        var bIds = batchIds.Distinct().ToList();
        if (bIds.Count == 0)
            throw new InvalidOperationException("Select at least one batch to process.");

        var sIds = serverIds.Distinct().ToList();
        if (sIds.Count == 0)
            throw new InvalidOperationException("Select at least one server.");

        var validServers = await _db.Servers.CountAsync(s => s.IsActive && sIds.Contains(s.Id));
        if (validServers != sIds.Count)
            throw new InvalidOperationException("One or more selected servers are not available.");

        var batches = await _db.BillingBatches
            .Where(b => bIds.Contains(b.Id))
            .Select(b => new
            {
                b.Id,
                b.BatchNumber,
                b.BillingDate,
                MeterCount = b.Meters.Count,
                IsActive = _db.BatchProcessingRuns.Any(r =>
                    (r.BatchId == b.Id || r.RunBatches.Any(rb => rb.BatchId == b.Id)) &&
                    (r.Status == RunStatus.Queued || r.Status == RunStatus.Running))
            })
            .ToListAsync();

        var orderedBatches = batches
            .OrderBy(x => x.BatchNumber.Length)
            .ThenBy(x => x.BatchNumber, StringComparer.Ordinal)
            .ToList();

        var result = new StartRunsResult();
        var eligible = new List<(int Id, string BatchNumber, DateTime? BillingDate, int MeterCount)>();

        foreach (var b in orderedBatches)
        {
            if (b.IsActive)
            {
                result.Skipped.Add($"Batch {b.BatchNumber} is already queued or running.");
                continue;
            }

            if (b.MeterCount == 0)
            {
                result.Skipped.Add($"Batch {b.BatchNumber} has no meters.");
                continue;
            }

            eligible.Add((b.Id, b.BatchNumber, b.BillingDate, b.MeterCount));
        }

        if (eligible.Count == 0)
            return result;

        var eligibleIds = eligible.Select(x => x.Id).ToList();
        var existingServers = await _db.BatchServers
            .Where(x => eligibleIds.Contains(x.BatchId))
            .ToListAsync();

        foreach (var b in eligible)
        {
            var currentBatchServers = existingServers.Where(x => x.BatchId == b.Id).ToList();

            foreach (var e in currentBatchServers.Where(e => !sIds.Contains(e.ServerId)))
                _db.BatchServers.Remove(e);

            foreach (var sid in sIds.Where(sid => currentBatchServers.All(e => e.ServerId != sid)))
                _db.BatchServers.Add(new BatchServer { BatchId = b.Id, ServerId = sid });
        }

        var run = new BatchProcessingRun
        {
            BatchId = eligible[0].Id,
            StartedById = userId,
            TotalMeters = eligible.Sum(x => x.MeterCount)
        };

        foreach (var b in eligible)
        {
            run.RunBatches.Add(new RunBatch
            {
                Run = run,
                BatchId = b.Id
            });
        }

        _db.BatchProcessingRuns.Add(run);
        await _db.SaveChangesAsync();

        await _audit.LogAsync(
            "MultiBatchRunStarted",
            "BatchProcessingRun",
            $"{run.Id} (Batches: {string.Join(",", eligible.Select(x => x.BatchNumber))})",
            userId);

        await _queue.EnqueueAsync(run.Id);
        result.RunIds.Add(run.Id);

        return result;
    }

    public async Task<RunProgress?> GetRunProgressAsync(int runId)
    {
        var run = await _db.BatchProcessingRuns
            .AsNoTracking()
            .Include(r => r.Batch)
            .Include(r => r.RunBatches)
                .ThenInclude(rb => rb.Batch)
            .FirstOrDefaultAsync(r => r.Id == runId);

        if (run is null)
            return null;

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

        var batchesInRun = run.RunBatches
            .Where(rb => rb.Batch is not null)
            .Select(rb => rb.Batch!)
            .OrderBy(b => b.BatchNumber.Length)
            .ThenBy(b => b.BatchNumber, StringComparer.Ordinal)
            .ToList();

        if (batchesInRun.Count == 0 && run.Batch is not null)
            batchesInRun.Add(run.Batch);

        var progress = new RunProgress
        {
            RunId = run.Id,
            BatchId = run.BatchId,
            BatchNumber = run.Batch?.BatchNumber ?? "",
            BillingDate = run.Batch?.BillingDate,
            ServerNamesDisplay = string.Join(", ", serverNames),
            Status = run.Status,
            TotalMeters = run.TotalMeters,
            OnlineCount = run.OnlineCount,
            OfflineCount = run.OfflineCount,
            DataAvailableCount = run.DataAvailableCount,
            DataMissingCount = run.DataMissingCount,
            NotFoundCount = run.NotFoundCount,
            NotCheckedCount = run.NotCheckedCount,
            ServersTotal = run.ServersTotal,
            ServersDone = run.ServersDone,
            ServersFailed = run.ServersFailed,
            QueuedAt = run.QueuedAt,
            StartedAt = run.StartedAt,
            EndedAt = run.EndedAt
        };

        if (progress.IsFinished)
        {
            var allRowsForSummary = await _db.MeterRows(runId)
                .Select(r => new { r.BatchId, r.Found, r.Online, r.Data })
                .ToListAsync();

            foreach (var b in batchesInRun)
            {
                var rows = allRowsForSummary.Where(x => x.BatchId == b.Id).ToList();
                progress.Batches.Add(new RunBatchSummaryItem
                {
                    BatchId = b.Id,
                    BatchNumber = b.BatchNumber,
                    BillingDate = b.BillingDate,
                    TotalMeters = rows.Count,
                    OnlineCount = rows.Count(x => x.Online == OnlineStatus.Online),
                    OfflineCount = rows.Count(x => x.Online == OnlineStatus.Offline),
                    DataAvailableCount = rows.Count(x => x.Data == DataStatus.Available),
                    DataMissingCount = rows.Count(x => x.Data == DataStatus.Missing),
                    NotFoundCount = rows.Count(x => !x.Found && x.Online == OnlineStatus.Unknown),
                    NotCheckedCount = rows.Count(x => x.Online == OnlineStatus.NotChecked)
                });
            }
        }

        return progress;
    }

    public async Task<PagedResult<MeterResultRow>> GetRunResultsAsync(
        int runId,
        string? filter,
        int page,
        int pageSize = 50,
        int? batchId = null)
    {
        page = Math.Max(1, page);
        var query = _db.MeterRows(runId).ApplyFilter(filter);

        if (batchId.HasValue)
            query = query.Where(r => r.BatchId == batchId.Value);

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(r => r.BatchNumber.Length)
            .ThenBy(r => r.BatchNumber)
            .ThenBy(r => r.MeterNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<MeterResultRow>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public Task<List<ServerOption>> GetServerOptionsAsync() =>
        _db.Servers.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new ServerOption
            {
                Id = s.Id,
                Name = s.Name,
                IpAddress = s.IpAddress,
                Group = s.Group != null ? s.Group.Name : null
            })
            .ToListAsync();

    // ---------------- Delete Batch ----------------

    public async Task<bool> DeleteBatchAsync(int batchId, string userId)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        try
        {
            var batch = await _db.BillingBatches
                .FirstOrDefaultAsync(b => b.Id == batchId);

            if (batch is null)
                return false;

            bool isRunning = await _db.BatchProcessingRuns
                .AnyAsync(r =>
                    (r.BatchId == batchId || r.RunBatches.Any(rb => rb.BatchId == batchId)) &&
                    (r.Status == RunStatus.Queued ||
                     r.Status == RunStatus.Running));

            if (isRunning)
            {
                throw new InvalidOperationException(
                    "This batch cannot be deleted because it is currently being processed.");
            }

            var runIdsQuery = _db.BatchProcessingRuns
                .Where(r => r.BatchId == batchId)
                .Select(r => r.Id);

            var meterIdsQuery = _db.BatchMeters
                .Where(m => m.BatchId == batchId)
                .Select(m => m.Id);

            await _db.RunBatches
                .Where(x => x.BatchId == batchId || runIdsQuery.Contains(x.RunId))
                .ExecuteDeleteAsync();

            await _db.MeterServerMappings
                .Where(x =>
                    runIdsQuery.Contains(x.RunId) ||
                    meterIdsQuery.Contains(x.BatchMeterId))
                .ExecuteDeleteAsync();

            await _db.MeterStatusResults
                .Where(x =>
                    runIdsQuery.Contains(x.RunId) ||
                    meterIdsQuery.Contains(x.BatchMeterId))
                .ExecuteDeleteAsync();

            await _db.DailyDataAvailabilities
                .Where(x =>
                    runIdsQuery.Contains(x.RunId) ||
                    meterIdsQuery.Contains(x.BatchMeterId))
                .ExecuteDeleteAsync();

            await _db.ServerRunStatuses
                .Where(x => runIdsQuery.Contains(x.RunId))
                .ExecuteDeleteAsync();

            await _db.GeneratedReports
                .Where(x => runIdsQuery.Contains(x.RunId))
                .ExecuteDeleteAsync();

            await _db.ErrorLogs
                .Where(x => x.RunId != null && runIdsQuery.Contains(x.RunId.Value))
                .ExecuteDeleteAsync();

            await _db.BatchMeters
                .Where(x => x.BatchId == batchId)
                .ExecuteDeleteAsync();

            await _db.BatchServers
                .Where(x => x.BatchId == batchId)
                .ExecuteDeleteAsync();

            await _db.UploadedBatchFiles
                .Where(x => x.BatchId == batchId)
                .ExecuteDeleteAsync();

            await _db.BatchProcessingRuns
                .Where(x => x.BatchId == batchId)
                .ExecuteDeleteAsync();

            await _db.BillingBatches
                .Where(x => x.Id == batchId)
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();

            await _audit.LogAsync(
                "BatchDeleted",
                "BillingBatch",
                batchId.ToString(),
                userId);

            return true;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}