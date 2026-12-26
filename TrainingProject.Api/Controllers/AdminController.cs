using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Contracts;
using TrainingProject.Domain.Services;

namespace TrainingProject.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
public class AdminController(IAdminTrainingService adminService) : ControllerBase
{
    // Trainings

    /// <summary>Returns all trainings (published and drafts), paginated.</summary>
    [HttpGet("trainings")]
    [ProducesResponseType(typeof(PagedResult<AdminTrainingListViewModel>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTrainings(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var trainings = await adminService.GetAllTrainingsAsync(page, pageSize, ct);
        return Ok(trainings);
    }

    /// <summary>Returns a single training with all questions and answers.</summary>
    [HttpGet("trainings/{id:int}")]
    [ProducesResponseType(typeof(AdminTrainingDetailViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTraining(int id, CancellationToken ct)
    {
        var training = await adminService.GetTrainingDetailAsync(id, ct);
        if (training is null) return NotFound();
        return Ok(training);
    }

    /// <summary>Creates a new training template.</summary>
    [HttpPost("trainings")]
    [ProducesResponseType(typeof(AdminTrainingDetailViewModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateTraining([FromBody] CreateTrainingRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var userEmail = User.FindFirstValue(ClaimTypes.Email)
                        ?? User.FindFirstValue("email") ?? string.Empty;

        var training = await adminService.CreateTrainingAsync(request, userId, userEmail, ct);
        return CreatedAtAction(nameof(GetTraining), new { id = training.Id }, training);
    }

    /// <summary>Updates training metadata and/or publish date.</summary>
    [HttpPut("trainings/{id:int}")]
    [ProducesResponseType(typeof(AdminTrainingDetailViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateTraining(int id, [FromBody] UpdateTrainingRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var training = await adminService.UpdateTrainingAsync(id, request, ct);
        if (training is null) return NotFound();
        return Ok(training);
    }

    /// <summary>Returns aggregated survey results for a Survey-mode training.</summary>
    [HttpGet("trainings/{id:int}/survey-results")]
    [ProducesResponseType(typeof(SurveyResultsViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSurveyResults(int id, CancellationToken ct)
    {
        var results = await adminService.GetSurveyResultsAsync(id, ct);
        if (results is null) return NotFound();
        return Ok(results);
    }

    /// <summary>Returns per-user training completion results for a Training-mode training.</summary>
    [HttpGet("trainings/{id:int}/training-results")]
    [ProducesResponseType(typeof(TrainingResultsViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTrainingResults(int id, CancellationToken ct)
    {
        var results = await adminService.GetTrainingResultsAsync(id, ct);
        if (results is null) return NotFound();
        return Ok(results);
    }

    /// <summary>Deletes a training and all its questions/answers.</summary>
    [HttpDelete("trainings/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTraining(int id, CancellationToken ct)
    {
        var deleted = await adminService.DeleteTrainingAsync(id, ct);
        if (!deleted) return NotFound();
        return NoContent();
    }

    // Questions

    /// <summary>Adds a question (with answers) to a training.</summary>
    [HttpPost("trainings/{trainingId:int}/questions")]
    [ProducesResponseType(typeof(AdminQuestionViewModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> AddQuestion(int trainingId, [FromBody] UpsertQuestionRequest request,
        CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var question = await adminService.AddQuestionAsync(trainingId, request, ct);
        return StatusCode(StatusCodes.Status201Created, question);
    }

    /// <summary>Updates a question and replaces all its answers.</summary>
    [HttpPut("trainings/{trainingId:int}/questions/{questionId:int}")]
    [ProducesResponseType(typeof(AdminQuestionViewModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateQuestion(int trainingId, int questionId,
        [FromBody] UpsertQuestionRequest request, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var question = await adminService.UpdateQuestionAsync(questionId, request, ct);
        if (question is null) return NotFound();
        return Ok(question);
    }

    /// <summary>Deletes a question and its answers.</summary>
    [HttpDelete("trainings/{trainingId:int}/questions/{questionId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteQuestion(int trainingId, int questionId, CancellationToken ct)
    {
        var deleted = await adminService.DeleteQuestionAsync(questionId, ct);
        if (!deleted) return NotFound();
        return NoContent();
    }
}
