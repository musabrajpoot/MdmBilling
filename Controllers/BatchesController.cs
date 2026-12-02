using MdmBilling.Models;
using MdmBilling.Services;
using MdmBilling.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MdmBilling.Controllers;

[Authorize(Roles = AppRoles.ViewResults)]
public class BatchesController : BaseController
{
    private readonly BatchService _batches;

    public BatchesController(BatchService batches) => _batches = batches;

    public async Task<IActionResult> Index()
    {
        var model = new BatchIndexViewModel
        {
            Batches = await _batches.GetBatchesAsync(),
            Servers = await _batches.GetServerOptionsAsync(),
            UploadedFiles = await _batches.GetUploadedFileGroupsAsync()
        };
        return View(model);
    }

    public async Task<IActionResult> Details(int id, int? runId = null, string? search = null, int page = 1)
    {
        var batch = await _batches.GetBatchAsync(id, runId, search, page);
        return batch is null ? NotFound() : View(batch);
    }

    // ---------------- Upload ----------------

    [HttpGet, Authorize(Roles = AppRoles.RunBatches)]
    public IActionResult Upload() => View(new UploadBatchViewModel());

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = AppRoles.RunBatches)]
    [RequestSizeLimit(52_428_800)] // 50 MB for multi-batch MDM files
    public async Task<IActionResult> Upload(UploadBatchViewModel model)
    {
        if (model.File is null || model.File.Length == 0)
        {
            ModelState.AddModelError(nameof(model.File), "Select an Excel (.xlsx) or CSV (.csv) file.");
        }
        else
        {
            var ext = Path.GetExtension(model.File.FileName).ToLowerInvariant();
            if (ext != ".xlsx" && ext != ".csv")
                ModelState.AddModelError(nameof(model.File), "Only .xlsx and .csv files are allowed.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        await using var stream = model.File!.OpenReadStream();
        var result = await _batches.UploadAsync(model.BillingDate, model.File.FileName, stream, UserId);

        if (result.Errors.Count > 0)
        {
            model.Errors = result.Errors;
            model.Warnings = result.Warnings;
            return View(model);
        }

        if (result.Created.Count > 0)
        {
            var batchSummary = string.Join(", ", result.Created.Select(c => $"{c.BatchNumber} ({c.MeterCount:N0})"));
            TempData["Ok"] = $"Created {result.Created.Count} batch(es) with {result.TotalMeters:N0} total meters: {batchSummary}.";
        }

        var notices = new List<string>();
        notices.AddRange(result.Skipped);
        notices.AddRange(result.Warnings);
        if (notices.Count > 0)
        {
            TempData["Warn"] = string.Join(" | ", notices.Take(10)) +
                               (notices.Count > 10 ? $" (+{notices.Count - 10} more)" : "");
        }

        return RedirectToAction(nameof(Index));
    }

    // ---------------- Start (Single & Multi-Batch) ----------------

    [HttpGet]
    public IActionResult Start(int id) => RedirectToAction(nameof(Details), new { id });

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = AppRoles.RunBatches)]
    public async Task<IActionResult> Start(int id, List<int> selectedServerIds)
    {
        try
        {
            var runId = await _batches.StartRunAsync(id, selectedServerIds, UserId);
            return RedirectToAction(nameof(Run), new { id = runId });
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = AppRoles.RunBatches)]
    public async Task<IActionResult> StartMany(List<int> selectedBatchIds, List<int> selectedServerIds)
    {
        try
        {
            var res = await _batches.StartRunsAsync(selectedBatchIds, selectedServerIds, UserId);

            if (res.Skipped.Count > 0)
            {
                TempData["Warn"] = string.Join(" | ", res.Skipped);
            }

            if (res.RunIds.Count > 0)
            {
                return RedirectToAction(nameof(Run), new { id = res.RunIds[0] });
            }
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    // ---------------- Run page & Progress ----------------

    public async Task<IActionResult> Run(int id, string? filter, int page = 1, int? batchId = null)
    {
        var progress = await _batches.GetRunProgressAsync(id);
        if (progress is null) return NotFound();

        ViewBag.Filter = filter ?? "all";
        ViewBag.BatchId = batchId;

        var results = progress.IsFinished
            ? await _batches.GetRunResultsAsync(id, filter, page, 50, batchId)
            : null;

        return View(new RunViewModel { Progress = progress, Results = results });
    }

    [HttpGet]
    public async Task<IActionResult> RunProgress(int id)
    {
        var p = await _batches.GetRunProgressAsync(id);
        if (p is null) return NotFound();

        return Json(new
        {
            status = p.Status.ToString(),
            isFinished = p.IsFinished,
            percent = p.Percent,
            serversDone = p.ServersDone,
            serversTotal = p.ServersTotal,
            serversFailed = p.ServersFailed
        });
    }

    // ---------------- Delete Batch ----------------

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = AppRoles.RunBatches)]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            var deleted = await _batches.DeleteBatchAsync(id, UserId);

            if (!deleted)
            {
                TempData["Error"] = "Batch not found.";
                return RedirectToAction(nameof(Index));
            }

            TempData["Ok"] = "Batch deleted successfully.";
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }
}