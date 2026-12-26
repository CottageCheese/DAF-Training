using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;

namespace TrainingProject.Api.Controllers;

[ApiController]
[Route("api/admin/audit")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
public class AdminAuditController(ApplicationDbContext db) : ControllerBase
{
    /// <summary>Returns the most recent training completion audit entries.</summary>
    [HttpGet("training")]
    [ProducesResponseType(typeof(List<TrainingAuditLogViewModel>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTrainingAuditLog(
        [FromQuery] int take = 200,
        [FromQuery] int skip = 0,
        CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 1000);
        skip = Math.Clamp(skip, 0, 100_000);

        var total = await db.TrainingAuditLogs.CountAsync(ct);
        Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var entries = await db.TrainingAuditLogs
            .AsNoTracking()
            .OrderByDescending(l => l.RecordedAt)
            .Skip(skip)
            .Take(take)
            .Select(l => new TrainingAuditLogViewModel
            {
                AttemptId = l.AttemptId,
                TrainingId = l.TrainingId,
                TrainingTitle = l.TrainingTitle,
                UserDisplayName = l.UserDisplayName,
                Score = l.Score,
                TotalQuestions = l.TotalQuestions,
                Percentage = l.Percentage,
                Passed = l.Passed,
                CompletedAt = l.CompletedAt,
                RecordedAt = l.RecordedAt
            })
            .ToListAsync(ct);

        return Ok(entries);
    }

    /// <summary>Returns recent admin-performed actions (DLQ replays, outbox retries, etc.).</summary>
    [HttpGet("admin-actions")]
    [ProducesResponseType(typeof(List<AdminActionAuditViewModel>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAdminActionAuditLog(
        [FromQuery] int take = 200,
        [FromQuery] int skip = 0,
        CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, 1000);
        skip = Math.Clamp(skip, 0, 100_000);

        var total = await db.AdminActionAuditLogs.CountAsync(ct);
        Response.Headers["X-Total-Count"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var entries = await db.AdminActionAuditLogs
            .AsNoTracking()
            .OrderByDescending(l => l.OccurredAt)
            .Skip(skip)
            .Take(take)
            .Select(l => new AdminActionAuditViewModel
            {
                Id = l.Id,
                UserName = l.UserName,
                Action = l.Action,
                Target = l.Target,
                OccurredAt = l.OccurredAt,
                Success = l.Success,
                Notes = l.Notes
            })
            .ToListAsync(ct);

        return Ok(entries);
    }
}
