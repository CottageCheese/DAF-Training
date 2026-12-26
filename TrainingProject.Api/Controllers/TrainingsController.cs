using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Contracts;
using TrainingProject.Domain.Services;

namespace TrainingProject.Api.Controllers;

[ApiController]
[Route("api/trainings")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TrainingsController(ITrainingService trainingService) : ControllerBase
{
    /// <summary>Returns all active trainings.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<TrainingListViewModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetTrainings(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var trainings = userId is null
            ? await trainingService.GetActiveTrainingsAsync(ct)
            : await trainingService.GetActiveTrainingsForUserAsync(userId, ct);
        return Ok(trainings);
    }

    /// <summary>Starts a training attempt and returns questions with shuffled answers.</summary>
    [HttpPost("{trainingId:int}/start")]
    [ProducesResponseType(typeof(TakeTrainingViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> StartAttempt(int trainingId, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();

        var model = await trainingService.StartAttemptAsync(trainingId, userId, ct);
        if (model is null) return NotFound(new { message = "Training not found or inactive." });

        return Ok(model);
    }

    /// <summary>Submits answers for an attempt and returns the result.</summary>
    [HttpPost("attempts/{attemptId:int}/submit")]
    [ProducesResponseType(typeof(TrainingResultViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SubmitAttempt(int attemptId, [FromBody] List<QuestionAnswerSelection> selections,
        CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();

        var submission = new SubmitTrainingViewModel { AttemptId = attemptId, Selections = selections };
        var result = await trainingService.SubmitAttemptAsync(submission, userId, ct);

        if (result is null) return NotFound(new { message = "Attempt not found or already completed." });

        return Ok(result);
    }

    /// <summary>Returns all completed training attempts for the authenticated user.</summary>
    [HttpGet("my-history")]
    [ProducesResponseType(typeof(List<UserAttemptHistoryViewModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMyHistory(CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();

        var history = await trainingService.GetUserAttemptHistoryAsync(userId, ct);
        return Ok(history);
    }

    /// <summary>Returns the result of a previously completed attempt.</summary>
    [HttpGet("attempts/{attemptId:int}/result")]
    [ProducesResponseType(typeof(TrainingResultViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetResult(int attemptId, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();

        var result = await trainingService.GetResultAsync(attemptId, userId, ct);
        if (result is null) return NotFound(new { message = "Result not found." });

        return Ok(result);
    }
}
