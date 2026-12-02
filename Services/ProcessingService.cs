
using System.Collections.Concurrent;
using System.Diagnostics;
using MdmBilling.Data;
using MdmBilling.Models;
using MdmBilling.Services.Udil;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MdmBilling.Services;

public class ProcessingService
{
    private readonly AppDbContext _db;
    private readonly IUdilReader _udil;
    private readonly ProcessingOptions _opt;
    private readonly ILogger<ProcessingService> _log;

    public ProcessingService(
        AppDbContext db,
        IUdilReader udil,
        IOptions<ProcessingOptions> options,
        ILogger<ProcessingService> log)
    {
        _db = db;
        _udil = udil;
        _opt = options.Value;
        _log = log;
    }

public async Task ProcessRunAsync(int runId, CancellationToken ct)
{
    var run = await _db.BatchProcessingRuns
        .Include(r => r.Batch)
        .Include(r => r.RunBatches)
            .ThenInclude(rb => rb.Batch)
        .FirstAsync(r => r.Id == runId, ct);

    run.Status = RunStatus.Running;
    run.StartedAt = DateTime.UtcNow;

    await _db.SaveChangesAsync(ct);

    var batchesInRun = run.RunBatches
        .Where(rb => rb.Batch is not null)
        .Select(rb => rb.Batch!)
        .ToList();

    if (batchesInRun.Count == 0 && run.Batch is not null)
    {
        batchesInRun.Add(run.Batch);
    }

    var missingDateBatches = batchesInRun
        .Where(b => b.BillingDate is null)
        .Select(b => b.BatchNumber)
        .ToList();

    if (batchesInRun.Count == 0 || missingDateBatches.Count > 0)
    {
        run.Status = RunStatus.Failed;
        run.EndedAt = DateTime.UtcNow;

        var msg = batchesInRun.Count == 0
            ? "No batches are linked to this processing run."
            : $"Billing date is not selected for batch(es): {string.Join(", ", missingDateBatches)}.";

        _db.ErrorLogs.Add(new ErrorLog
        {
            RunId = run.Id,
            Message = msg
        });

        await _db.SaveChangesAsync(ct);
        _log.LogWarning("Run {RunId} failed: {Message}", run.Id, msg);
        return;
    }

    var batchIds = batchesInRun.Select(b => b.Id).ToList();
    var billingDateByBatchId = batchesInRun.ToDictionary(
        b => b.Id,
        b => b.BillingDate!.Value.Date);

    _log.LogInformation(
        "Processing run {RunId} for {BatchCount} batch(es): {Batches}",
        run.Id,
        batchesInRun.Count,
        string.Join(", ", batchesInRun.Select(b => b.BatchNumber)));

    // Load all meters across every batch in this run.
    var meters = await _db.BatchMeters
        .AsNoTracking()
        .Where(m => batchIds.Contains(m.BatchId))
        .Select(m => new
        {
            m.Id,
            m.BatchId,
            Number = m.MeterNumber
        })
        .ToListAsync(ct);

    run.TotalMeters = meters.Count;

    // Load active servers selected for the batches in this run.
    var servers = await _db.Servers
        .AsNoTracking()
        .Include(s => s.Connections)
        .Where(s =>
            s.IsActive &&
            _db.BatchServers.Any(bs =>
                batchIds.Contains(bs.BatchId) &&
                bs.ServerId == s.Id))
        .ToListAsync(ct);

    if (servers.Count == 0)
    {
        run.Status = RunStatus.Failed;
        run.EndedAt = DateTime.UtcNow;

        _db.ErrorLogs.Add(new ErrorLog
        {
            RunId = run.Id,
            Message = "No active server is selected for this run."
        });

        await _db.SaveChangesAsync(ct);
        return;
    }

    run.ServersTotal = servers.Count;

    foreach (var server in servers)
    {
        _db.ServerRunStatuses.Add(new ServerRunStatus
        {
            RunId = run.Id,
            ServerId = server.Id
        });
    }

    await _db.SaveChangesAsync(ct);

    var statusRows = await _db.ServerRunStatuses
        .Where(x => x.RunId == run.Id)
        .ToListAsync(ct);

    // Group distinct meter numbers by billing date (usually 1 date across the run).
    var metersByDate = meters
        .Where(m => !string.IsNullOrWhiteSpace(m.Number))
        .GroupBy(m => billingDateByBatchId[m.BatchId])
        .ToDictionary(
            g => g.Key,
            g => g.Select(x => x.Number.Trim())
                  .Distinct(StringComparer.OrdinalIgnoreCase)
                  .ToList());

    // Key: (ServerId, BillingDate) -> ServerCheckResult
    var results = new ConcurrentDictionary<(int ServerId, DateTime BillingDate), ServerCheckResult>();

    using var gate = new SemaphoreSlim(Math.Max(1, _opt.MaxParallelServers));
    using var dbLock = new SemaphoreSlim(1, 1);

    var tasks = servers.Select(async server =>
    {
        await gate.WaitAsync(ct);

        var sw = Stopwatch.StartNew();
        var serverSucceeded = true;
        string? firstError = null;

        try
        {
            foreach (var (billingDate, numbersForDate) in metersByDate)
            {
                var res = await CheckServerAsync(server, numbersForDate, billingDate, ct);
                results[(server.Id, billingDate)] = res;

                if (!res.Succeeded)
                {
                    serverSucceeded = false;
                    firstError ??= res.Error;
                }
            }
        }
        finally
        {
            gate.Release();
        }

        sw.Stop();

        await dbLock.WaitAsync(ct);

        try
        {
            var row = statusRows.First(x => x.ServerId == server.Id);
            row.State = serverSucceeded ? ServerRunState.Succeeded : ServerRunState.Failed;
            row.ErrorMessage = firstError;
            row.DurationMs = (int)sw.ElapsedMilliseconds;

            run.ServersDone++;

            if (!serverSucceeded)
            {
                run.ServersFailed++;
                _db.ErrorLogs.Add(new ErrorLog
                {
                    RunId = run.Id,
                    ServerId = server.Id,
                    Message = firstError ?? "Server check failed"
                });
            }

            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            dbLock.Release();
        }
    }).ToList();

    await Task.WhenAll(tasks);

    // Build lookup per billing date from successful server checks.
    var failedServersByDate = metersByDate.Keys.ToDictionary(
        d => d,
        d => results.Where(kv => kv.Key.BillingDate == d && !kv.Value.Succeeded).Count());

    var hitsByDate = metersByDate.Keys.ToDictionary(
        d => d,
        d => results
            .Where(kv => kv.Key.BillingDate == d && kv.Value.Succeeded)
            .SelectMany(kv => kv.Value.Meters
                .Where(m => m.Found)
                .Select(m => (kv.Key.ServerId, Meter: m)))
            .GroupBy(x => x.Meter.MeterNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(x => x.ServerId).ToList(),
                StringComparer.OrdinalIgnoreCase));

    foreach (var meter in meters)
    {
        var billingDate = billingDateByBatchId[meter.BatchId];
        var hits = hitsByDate[billingDate];
        var failedServers = failedServersByDate[billingDate];

        var map = new MeterServerMapping
        {
            RunId = run.Id,
            BatchMeterId = meter.Id
        };

        var st = new MeterStatusResult
        {
            RunId = run.Id,
            BatchMeterId = meter.Id
        };

        var da = new DailyDataAvailability
        {
            RunId = run.Id,
            BatchMeterId = meter.Id
        };

        if (hits.TryGetValue(meter.Number.Trim(), out var list))
        {
            var first = list[0];

            map.Found = true;
            map.ServerId = first.ServerId;

            st.OnlineStatus = first.Meter.Online;
            st.Remarks = list.Count > 1
                ? $"Found on {list.Count} servers; the first one was used. {first.Meter.Remarks}"
                : first.Meter.Remarks;

            da.DataStatus = first.Meter.Data;
            da.MissingDetails = first.Meter.Data == DataStatus.Missing
                ? first.Meter.Remarks
                : null;

            if (first.Meter.Online == OnlineStatus.Online)
                run.OnlineCount++;
            else if (first.Meter.Online == OnlineStatus.Offline)
                run.OfflineCount++;

            if (first.Meter.Data == DataStatus.Available)
                run.DataAvailableCount++;
            else if (first.Meter.Data == DataStatus.Missing)
                run.DataMissingCount++;
        }
        else if (failedServers > 0)
        {
            st.OnlineStatus = OnlineStatus.NotChecked;
            da.DataStatus = DataStatus.NotChecked;
            st.Remarks = $"Not found on the servers that answered. {failedServers} server(s) could not be checked.";
            run.NotCheckedCount++;
        }
        else
        {
            st.OnlineStatus = OnlineStatus.Unknown;
            da.DataStatus = DataStatus.Unknown;
            st.Remarks = "Not found on the selected servers.";
            run.NotFoundCount++;
        }

        _db.MeterServerMappings.Add(map);
        _db.MeterStatusResults.Add(st);
        _db.DailyDataAvailabilities.Add(da);
    }

    var totalFailedServers = statusRows.Count(s => s.State == ServerRunState.Failed);
    run.Status = totalFailedServers == 0
        ? RunStatus.Completed
        : totalFailedServers == servers.Count
            ? RunStatus.Failed
            : RunStatus.CompletedWithErrors;

    run.EndedAt = DateTime.UtcNow;
    await _db.SaveChangesAsync(ct);
}

    // ---------------------------------------------------------
    // CHECK ONE SERVER IN CHUNKS WITH RETRIES
    // ---------------------------------------------------------

    private async Task<ServerCheckResult> CheckServerAsync(
        Server server,
        List<string> meters,
        DateTime billingDate,
        CancellationToken ct)
    {
        var all = new List<MeterCheck>(meters.Count);

        foreach (var chunk in meters.Chunk(
            Math.Max(1, _opt.ChunkSize)))
        {
            ServerCheckResult? successfulResult = null;
            string? error = null;

            // Retry failed requests.
            for (var attempt = 1;
                 attempt <= _opt.MaxRetries + 1 &&
                 successfulResult is null;
                 attempt++)
            {
                try
                {
                    var result = await _udil.CheckMetersAsync(
                        server,
                        chunk,
                        billingDate,
                        ct);

                    if (result.Succeeded)
                    {
                        successfulResult = result;
                    }
                    else
                    {
                        error = result.Error;

                        _log.LogWarning(
                            "Server {ServerId} check failed on attempt {Attempt}: {Error}",
                            server.Id,
                            attempt,
                            error);
                    }
                }
                catch (OperationCanceledException)
                    when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    error = ex.Message;

                    _log.LogWarning(
                        ex,
                        "Error checking server {ServerId}, attempt {Attempt}",
                        server.Id,
                        attempt);
                }

                if (successfulResult is null &&
                    attempt <= _opt.MaxRetries)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(
                            _opt.RetryDelaySeconds * attempt),
                        ct);
                }
            }

            if (successfulResult is null)
            {
                return new ServerCheckResult(
                    server.Id,
                    false,
                    error ?? "Server check failed after retries.",
                    Array.Empty<MeterCheck>());
            }

            all.AddRange(successfulResult.Meters);
        }

        return new ServerCheckResult(
            server.Id,
            true,
            null,
            all);
    }
}
