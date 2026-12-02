using MdmBilling.Models;
using MdmBilling.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace MdmBilling.Controllers;

[Authorize(Roles = AppRoles.DownloadReports)]
public class ReportsController : BaseController
{
    private readonly ReportService _reports;
    private readonly UserManager<ApplicationUser> _users;

    public ReportsController(
        ReportService reports,
        UserManager<ApplicationUser> users)
    {
        _reports = reports;
        _users = users;
    }

    public async Task<IActionResult> Download(
        int runId,
        ReportFormat format)
    {
        if (!User.IsInRole(AppRoles.SuperAdmin))
        {
            var user = await _users.GetUserAsync(User);

            if (user is null || !user.CanDownloadReports)
            {
                return Forbid();
            }
        }

        try
        {
            var file = await _reports.GetAsync(
                runId,
                format,
                UserId
            );

            return File(
                file.Content,
                file.ContentType,
                file.FileName
            );
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;

            return RedirectToAction(
                "Run",
                "Batches",
                new { id = runId }
            );
        }
    }

    public async Task<IActionResult> DownloadGroupExcel(
        int runId,
        int? batchId = null)
    {
        if (!User.IsInRole(AppRoles.SuperAdmin))
        {
            var user = await _users.GetUserAsync(User);

            if (user is null || !user.CanDownloadReports)
            {
                return Forbid();
            }
        }

        try
        {
            var file = await _reports.GetGroupExcelAsync(
                runId,
                UserId
            );

            return File(
                file.Content,
                file.ContentType,
                file.FileName
            );
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;

            if (batchId.HasValue)
            {
                return RedirectToAction(
                    "Details",
                    "Batches",
                    new { id = batchId.Value }
                );
            }

            return RedirectToAction(
                "Run",
                "Batches",
                new { id = runId }
            );
        }
    }

    [HttpGet, HttpPost]
public async Task<IActionResult> DownloadAbstract(
    List<int>? selectedBatchIds,
    string? fileHash)
{
    if (!User.IsInRole(AppRoles.SuperAdmin))
    {
        var user = await _users.GetUserAsync(User);
        if (user is null || !user.CanDownloadReports)
        {
            return Forbid();
        }
    }

    try
    {
        var file = await _reports.GetBatchAbstractAsync(
            selectedBatchIds,
            fileHash,
            UserId);

        return File(file.Content, file.ContentType, file.FileName);
    }
    catch (InvalidOperationException ex)
    {
        TempData["Error"] = ex.Message;
        return RedirectToAction("Index", "Batches");
    }
}

[HttpGet]
public async Task<IActionResult> DownloadAllBatchesAbstract()
{
    if (!User.IsInRole(AppRoles.SuperAdmin))
    {
        var user = await _users.GetUserAsync(User);
        if (user is null || !user.CanDownloadReports)
        {
            return Forbid();
        }
    }

    try
    {
        var file = await _reports.GetAllCompletedBatchesAbstractAsync(UserId);
        return File(file.Content, file.ContentType, file.FileName);
    }
    catch (InvalidOperationException ex)
    {
        TempData["Error"] = ex.Message;
        return RedirectToAction("Index", "Batches");
    }
}

[HttpGet]
public async Task<IActionResult> DownloadConsolidatedRunExcel(int runId)
{
    if (!User.IsInRole(AppRoles.SuperAdmin))
    {
        var user = await _users.GetUserAsync(User);
        if (user is null || !user.CanDownloadReports)
        {
            return Forbid();
        }
    }

    try
    {
        var file = await _reports.GetConsolidatedRunExcelAsync(runId, UserId);
        return File(file.Content, file.ContentType, file.FileName);
    }
    catch (InvalidOperationException ex)
    {
        TempData["Error"] = ex.Message;
        return RedirectToAction("Run", "Batches", new { id = runId });
    }
}
}