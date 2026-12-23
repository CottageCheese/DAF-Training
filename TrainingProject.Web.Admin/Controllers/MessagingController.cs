using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Contracts;
using TrainingProject.Web.Admin.Services;

namespace TrainingProject.Web.Admin.Controllers;

[Authorize(Roles = "Admin")]
public class MessagingController(IAdminApiClient apiClient) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Health()
    {
        var health = await apiClient.GetMessagingHealthAsync();
        return View(health ?? new MessagingHealthViewModel());
    }

    [HttpGet]
    public async Task<IActionResult> Dlq(string subscription)
    {
        if (string.IsNullOrWhiteSpace(subscription)) return RedirectToAction(nameof(Health));
        var messages = await apiClient.PeekDlqAsync(subscription, 50);
        ViewData["Subscription"] = subscription;
        return View(messages);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplayAll(string subscription)
    {
        var result = await apiClient.ReplayDlqAllAsync(subscription);
        if (result is null)
            TempData["Error"] = "Replay failed. Check Service Bus connection.";
        else
            TempData["Success"] = $"Replayed {result.Replayed} message(s); {result.Failed} failed.";
        return RedirectToAction(nameof(Dlq), new { subscription });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplayOne(string subscription, long sequenceNumber)
    {
        var result = await apiClient.ReplayDlqOneAsync(subscription, sequenceNumber);
        if (result is null)
            TempData["Error"] = $"Replay failed for sequence {sequenceNumber}.";
        else
            TempData["Success"] = $"Replayed sequence {sequenceNumber} ({result.Replayed} ok, {result.Failed} failed).";
        return RedirectToAction(nameof(Dlq), new { subscription });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RetryOutbox(int id)
    {
        var ok = await apiClient.RetryOutboxRowAsync(id);
        if (!ok) TempData["Error"] = "Failed to reset outbox row.";
        else TempData["Success"] = $"Outbox row {id} reset for retry.";
        return RedirectToAction(nameof(Health));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DiscardOutbox(int id)
    {
        var ok = await apiClient.DiscardOutboxRowAsync(id);
        if (!ok) TempData["Error"] = "Failed to discard outbox row.";
        else TempData["Success"] = $"Outbox row {id} discarded.";
        return RedirectToAction(nameof(Health));
    }
}
