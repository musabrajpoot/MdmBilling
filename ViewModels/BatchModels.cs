using System.ComponentModel.DataAnnotations;
using MdmBilling.Models;
using MdmBilling.Services;

namespace MdmBilling.ViewModels;

// ---------------- Reading the file ----------------

public class ExcelReadResult
{
    // Batch number -> the meters of that batch (no duplicates inside a batch).
    public Dictionary<string, List<string>> MetersByBatch { get; } = new(StringComparer.OrdinalIgnoreCase);

    // Batch numbers that are in the file but have no meters.
    public List<string> EmptyBatches { get; } = new();

    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
}

// ---------------- Upload ----------------

public class CreatedBatch
{
    public int Id { get; set; }
    public string BatchNumber { get; set; } = "";
    public int MeterCount { get; set; }
}

public class UploadResult
{
    public List<CreatedBatch> Created { get; } = new();
    public List<string> Skipped { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public int TotalMeters => Created.Sum(c => c.MeterCount);
}

public class ServerOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string IpAddress { get; set; } = "";
    public string? Group { get; set; }
}

public class UploadBatchViewModel
{
    [DataType(DataType.Date), Display(Name = "Billing date (optional)")]
    public DateTime? BillingDate { get; set; }

    [Display(Name = "File (.xlsx or .csv)")]
    public IFormFile? File { get; set; }

    public List<int> SelectedServerIds { get; set; } = new();
    public List<ServerOption> Servers { get; set; } = new();

    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

// ---------------- Batch list and details ----------------

public class BatchListItem
{
    public int Id { get; set; }
    public string BatchNumber { get; set; } = "";
    public DateTime? BillingDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public int MeterCount { get; set; }
    public int? LatestRunId { get; set; }
    public RunStatus? LatestRunStatus { get; set; }
}

public class UploadedFileGroup
{
    public string FileHash { get; set; } = "";
    public string FileName { get; set; } = "";
    public DateTime UploadedAt { get; set; }
    public int BatchCount { get; set; }
    public int CompletedBatchCount { get; set; }
}

public class BatchIndexViewModel
{
    public List<BatchListItem> Batches { get; set; } = new();
    public List<ServerOption> Servers { get; set; } = new();
    public List<UploadedFileGroup> UploadedFiles { get; set; } = new();
}

public class StartRunsResult
{
    public List<int> RunIds { get; } = new();
    public List<string> Skipped { get; } = new();
}

public class RunListItem
{
    public int Id { get; set; }
    public DateTime QueuedAt { get; set; }
    public RunStatus Status { get; set; }
    public int TotalMeters { get; set; }
    public int OnlineCount { get; set; }
    public int OfflineCount { get; set; }
    public int DataAvailableCount { get; set; }
    public int DataMissingCount { get; set; }
}

public class BatchDetails
{
    public int Id { get; set; }
    public string BatchNumber { get; set; } = "";
    public DateTime? BillingDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public int MeterCount { get; set; }
    public string? FileName { get; set; }
    public List<string> ServerNames { get; set; } = new();
    public List<RunListItem> Runs { get; set; } = new();

    // For the server checklist on the batch page.
    public List<ServerOption> AllServers { get; set; } = new();
    public List<int> SelectedServerIds { get; set; } = new();

    // Online meters with Missing daily billing data for the selected completed run.
    public int? SelectedRunId { get; set; }
    public string? Search { get; set; }
    public PagedResult<MeterResultRow>? OnlineMissingMeters { get; set; }
}