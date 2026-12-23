using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Contracts;
using TrainingProject.Web.Admin.Models.ViewModels;
using TrainingProject.Web.Admin.Services;

namespace TrainingProject.Web.Admin.Controllers;

[Authorize(Roles = "Admin")]
public class AdminController(IAdminApiClient apiClient) : Controller
{
    // Training List

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var trainings = await apiClient.GetAdminTrainingsAsync(page, pageSize);
        return View(trainings);
    }

    // Create Training

    [HttpGet]
    public IActionResult Create()
    {
        return View(new CreateTrainingFormModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateTrainingFormModel model)
    {
        // Training-only deployment: force Training mode regardless of posted value.
        model.Mode = TrainingMode.Training;

        if (model.PassingScorePercent is null)
            ModelState.AddModelError(nameof(model.PassingScorePercent), "Passing score is required for Training mode.");

        if (!ModelState.IsValid) return View(model);

        var training = await apiClient.CreateTrainingAsync(new CreateTrainingRequest
        {
            Title = model.Title,
            Description = model.Description,
            Mode = TrainingMode.Training,
            PassingScorePercent = model.PassingScorePercent,
            AnonymousResults = false
        });
        if (training is null)
        {
            TempData["Error"] = "Failed to create training. Please try again.";
            return View(model);
        }

        TempData["Success"] = $"Training \"{training.Title}\" created. Add questions below.";
        return RedirectToAction(nameof(Details), new { id = training.Id });
    }

    // Edit Training

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var training = await apiClient.GetAdminTrainingAsync(id);
        if (training is null) return NotFound();

        return View(new EditTrainingFormModel
        {
            Id = training.Id,
            Title = training.Title,
            Description = training.Description,
            PublishedAt = training.PublishedAt,
            Mode = training.Mode,
            PassingScorePercent = training.PassingScorePercent,
            AnonymousResults = training.AnonymousResults,
            ModeLocked = training.ModeLocked
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditTrainingFormModel model)
    {
        // Training-only deployment: force Training mode regardless of posted value.
        model.Mode = TrainingMode.Training;

        if (model.PassingScorePercent is null)
            ModelState.AddModelError(nameof(model.PassingScorePercent), "Passing score is required for Training mode.");

        if (!ModelState.IsValid) return View(model);

        var training = await apiClient.UpdateTrainingAsync(model.Id, new UpdateTrainingRequest
        {
            Title = model.Title,
            Description = model.Description,
            PublishedAt = model.PublishedAt,
            Mode = TrainingMode.Training,
            PassingScorePercent = model.PassingScorePercent,
            AnonymousResults = false
        });
        if (training is null)
        {
            TempData["Error"] = "Failed to update training. Please try again.";
            return View(model);
        }

        TempData["Success"] = "Training updated successfully.";
        return RedirectToAction(nameof(Details), new { id = training.Id });
    }

    // Training Details

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var training = await apiClient.GetAdminTrainingAsync(id);
        if (training is null) return NotFound();
        return View(training);
    }

    // Survey Results

    [HttpGet]
    public async Task<IActionResult> SurveyResults(int id)
    {
        var results = await apiClient.GetSurveyResultsAsync(id);
        if (results is null) return NotFound();
        return View(results);
    }

    // Training Results

    [HttpGet]
    public async Task<IActionResult> TrainingResults(int id)
    {
        var results = await apiClient.GetTrainingResultsAsync(id);
        if (results is null) return NotFound();
        return View(results);
    }

    // Audit Log

    [HttpGet]
    public async Task<IActionResult> AuditLog(int page = 1)
    {
        const int pageSize = 200;
        if (page < 1) page = 1;
        var skip = (page - 1) * pageSize;
        var result = await apiClient.GetTrainingAuditPageAsync(skip, pageSize);

        var totalPages = result.Total == 0 ? 1 : (int)Math.Ceiling(result.Total / (double)pageSize);
        if (page > totalPages)
        {
            page = totalPages;
            skip = (page - 1) * pageSize;
            result = await apiClient.GetTrainingAuditPageAsync(skip, pageSize);
        }

        ViewBag.Page = page;
        ViewBag.PageSize = pageSize;
        return View(result);
    }

    [HttpGet]
    public async Task<IActionResult> AdminActionLog(int page = 1)
    {
        const int pageSize = 200;
        if (page < 1) page = 1;
        var skip = (page - 1) * pageSize;
        var result = await apiClient.GetAdminActionAuditPageAsync(skip, pageSize);

        // Clamp page down if request overshoots the actual total (e.g. ?page=99999).
        var totalPages = result.Total == 0 ? 1 : (int)Math.Ceiling(result.Total / (double)pageSize);
        if (page > totalPages)
        {
            page = totalPages;
            skip = (page - 1) * pageSize;
            result = await apiClient.GetAdminActionAuditPageAsync(skip, pageSize);
        }

        ViewBag.Page = page;
        ViewBag.PageSize = pageSize;
        return View(result);
    }

    // Delete Training

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteTraining(int id)
    {
        var deleted = await apiClient.DeleteTrainingAsync(id);
        if (!deleted)
            TempData["Error"] = "Failed to delete training.";
        else
            TempData["Success"] = "Training deleted successfully.";

        return RedirectToAction(nameof(Index));
    }

    // Add Question

    [HttpGet]
    public async Task<IActionResult> AddQuestion(int trainingId)
    {
        var training = await apiClient.GetAdminTrainingAsync(trainingId);
        if (training is null) return NotFound();

        return View(new QuestionFormModel
        {
            TrainingId = trainingId,
            DisplayOrder = training.Questions.Count + 1
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddQuestion(QuestionFormModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var answers = BuildAnswerList(model);
        if (answers is null)
        {
            ModelState.AddModelError(nameof(model.CorrectAnswerIndex),
                "Please select a valid correct answer.");
            return View(model);
        }

        var question = await apiClient.AddQuestionAsync(model.TrainingId, model.Text, model.DisplayOrder, answers);
        if (question is null)
        {
            TempData["Error"] = "Failed to add question. Please try again.";
            return View(model);
        }

        TempData["Success"] = "Question added.";
        return RedirectToAction(nameof(Details), new { id = model.TrainingId });
    }

    // Edit Question

    [HttpGet]
    public async Task<IActionResult> EditQuestion(int trainingId, int questionId)
    {
        var training = await apiClient.GetAdminTrainingAsync(trainingId);
        var question = training?.Questions.FirstOrDefault(q => q.Id == questionId);
        if (question is null) return NotFound();

        var answers = question.Answers.ToList();
        var correctIndex = answers.FindIndex(a => a.IsCorrect);

        return View(new QuestionFormModel
        {
            TrainingId = trainingId,
            QuestionId = questionId,
            Text = question.Text,
            DisplayOrder = question.DisplayOrder,
            Answer1 = answers.Count > 0 ? answers[0].Text : string.Empty,
            Answer2 = answers.Count > 1 ? answers[1].Text : string.Empty,
            Answer3 = answers.Count > 2 ? answers[2].Text : null,
            Answer4 = answers.Count > 3 ? answers[3].Text : null,
            CorrectAnswerIndex = correctIndex >= 0 ? correctIndex : 0
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditQuestion(QuestionFormModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var answers = BuildAnswerList(model);
        if (answers is null)
        {
            ModelState.AddModelError(nameof(model.CorrectAnswerIndex),
                "Please select a valid correct answer.");
            return View(model);
        }

        var question = await apiClient.UpdateQuestionAsync(
            model.TrainingId, model.QuestionId, model.Text, model.DisplayOrder, answers);

        if (question is null)
        {
            TempData["Error"] = "Failed to update question. Please try again.";
            return View(model);
        }

        TempData["Success"] = "Question updated.";
        return RedirectToAction(nameof(Details), new { id = model.TrainingId });
    }

    // Delete Question

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuestion(int trainingId, int questionId)
    {
        var deleted = await apiClient.DeleteQuestionAsync(trainingId, questionId);
        if (!deleted) TempData["Error"] = "Failed to delete question.";
        else TempData["Success"] = "Question deleted.";

        return RedirectToAction(nameof(Details), new { id = trainingId });
    }

    // Helpers

    private static List<(string Text, bool IsCorrect)>? BuildAnswerList(QuestionFormModel model)
    {
        var texts = new List<string?> { model.Answer1, model.Answer2, model.Answer3, model.Answer4 };
        var nonEmpty = texts.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();

        if (nonEmpty.Count < 2) return null;
        if (model.CorrectAnswerIndex < 0 || model.CorrectAnswerIndex >= nonEmpty.Count) return null;

        return nonEmpty.Select((t, i) => (t!, i == model.CorrectAnswerIndex)).ToList();
    }
}
