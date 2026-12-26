using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Exceptions;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Domain.Services;

public class AdminTrainingService(ApplicationDbContext db, IDistributedCache cache, ILogger<AdminTrainingService> logger)
    : IAdminTrainingService
{
    public async Task<PagedResult<AdminTrainingListViewModel>> GetAllTrainingsAsync(int page = 1, int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = db.Trainings.AsNoTracking();
        var total = await query.CountAsync(ct);

        var items = await query
            .Select(q => new AdminTrainingListViewModel
            {
                Id = q.Id,
                Title = q.Title,
                Description = q.Description,
                CreatedAt = q.CreatedAt,
                CreatedByEmail = q.CreatedByEmail,
                PublishedAt = q.PublishedAt,
                IsPublished = q.PublishedAt != null && q.PublishedAt <= DateTime.UtcNow,
                QuestionCount = q.Questions.Count(),
                Mode = q.Mode,
                PassingScorePercent = q.PassingScorePercent,
                AnonymousResults = q.AnonymousResults
            })
            .OrderByDescending(q => q.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<AdminTrainingListViewModel>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<AdminTrainingDetailViewModel?> GetTrainingDetailAsync(int trainingId, CancellationToken ct = default)
    {
        var training = await db.Trainings
            .AsNoTracking()
            .Include(q => q.Questions.OrderBy(qu => qu.DisplayOrder))
            .ThenInclude(q => q.Answers)
            .FirstOrDefaultAsync(q => q.Id == trainingId, ct);

        if (training is null) return null;

        var hasAttempts = await db.TrainingAttempts.AnyAsync(a => a.TrainingId == trainingId, ct);
        return MapToDetail(training, hasAttempts);
    }

    public async Task<AdminTrainingDetailViewModel> CreateTrainingAsync(
        CreateTrainingRequest request, string userId, string userEmail, CancellationToken ct = default)
    {
        // Training-only deployment: force Training mode on create regardless of request.
        var mode = TrainingMode.Training;
        ValidateModeConfig(mode, request.PassingScorePercent);

        var training = new Training
        {
            Title = request.Title,
            Description = request.Description,
            CreatedAt = DateTime.UtcNow,
            CreatedByUserId = userId,
            CreatedByEmail = userEmail,
            Mode = mode,
            PassingScorePercent = request.PassingScorePercent,
            AnonymousResults = false
        };

        db.Add(training);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Training {TrainingId} created by {UserEmail}", training.Id, userEmail);
        return MapToDetail(training, modeLocked: false);
    }

    public async Task<AdminTrainingDetailViewModel?> UpdateTrainingAsync(int trainingId, UpdateTrainingRequest request,
        CancellationToken ct = default)
    {
        var training = await db.Trainings
            .Include(q => q.Questions.OrderBy(qu => qu.DisplayOrder))
            .ThenInclude(q => q.Answers)
            .FirstOrDefaultAsync(q => q.Id == trainingId, ct);

        if (training is null) return null;

        var hasAttempts = await db.TrainingAttempts.AnyAsync(a => a.TrainingId == trainingId, ct);
        if (hasAttempts && training.Mode != request.Mode)
            throw new DomainValidationException("Training mode cannot be changed once attempts have been submitted.");

        ValidateModeConfig(request.Mode, request.PassingScorePercent);

        training.Title = request.Title;
        training.Description = request.Description;
        training.PublishedAt = request.PublishedAt;
        training.Mode = request.Mode;
        training.PassingScorePercent = request.Mode == TrainingMode.Training ? request.PassingScorePercent : null;
        training.AnonymousResults = request.Mode == TrainingMode.Survey && request.AnonymousResults;

        await db.SaveChangesAsync(ct);

        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey, ct);
        logger.LogInformation("Training {TrainingId} updated", trainingId);
        return MapToDetail(training, hasAttempts);
    }

    private static void ValidateModeConfig(TrainingMode mode, int? passingScorePercent)
    {
        if (mode == TrainingMode.Training && passingScorePercent is null)
            throw new DomainValidationException("Passing score is required for Training mode.");
    }

    public async Task<bool> DeleteTrainingAsync(int trainingId, CancellationToken ct = default)
    {
        var training = await db.Trainings
            .Include(q => q.Questions)
            .FirstOrDefaultAsync(q => q.Id == trainingId, ct);
        if (training is null) return false;

        var questionIds = training.Questions.Select(q => q.Id).ToList();
        await db.TrainingAttemptAnswers
            .Where(aa => questionIds.Contains(aa.QuestionId))
            .ExecuteDeleteAsync(ct);

        await db.TrainingAttempts
            .Where(a => a.TrainingId == trainingId)
            .ExecuteDeleteAsync(ct);

        db.Remove(training);
        await db.SaveChangesAsync(ct);

        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey, ct);
        logger.LogInformation("Training {TrainingId} deleted", trainingId);
        return true;
    }

    public async Task<AdminQuestionViewModel> AddQuestionAsync(int trainingId, UpsertQuestionRequest request,
        CancellationToken ct = default)
    {
        if (!request.Answers.Any(a => a.IsCorrect))
            throw new DomainValidationException("At least one answer must be marked as correct.");

        var question = new Question
        {
            TrainingId = trainingId,
            Text = request.Text,
            DisplayOrder = request.DisplayOrder,
            Answers = request.Answers.Select(a => new Answer
            {
                Text = a.Text,
                IsCorrect = a.IsCorrect
            }).ToList()
        };

        db.Add(question);
        await db.SaveChangesAsync(ct);

        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey, ct);
        logger.LogInformation("Question {QuestionId} added to training {TrainingId}", question.Id, trainingId);
        return MapToQuestion(question);
    }

    public async Task<AdminQuestionViewModel?> UpdateQuestionAsync(int questionId, UpsertQuestionRequest request,
        CancellationToken ct = default)
    {
        if (!request.Answers.Any(a => a.IsCorrect))
            throw new DomainValidationException("At least one answer must be marked as correct.");

        var question = await db.Questions
            .Include(q => q.Answers)
            .FirstOrDefaultAsync(q => q.Id == questionId, ct);

        if (question is null) return null;

        question.Text = request.Text;
        question.DisplayOrder = request.DisplayOrder;

        // Remove attempt answers referencing this question before replacing answers
        await db.TrainingAttemptAnswers
            .Where(aa => aa.QuestionId == questionId)
            .ExecuteDeleteAsync(ct);

        // Remove old answers and replace with new set
        db.RemoveRange(question.Answers);

        question.Answers = request.Answers.Select(a => new Answer
        {
            QuestionId = questionId,
            Text = a.Text,
            IsCorrect = a.IsCorrect
        }).ToList();

        await db.SaveChangesAsync(ct);

        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey, ct);
        logger.LogInformation("Question {QuestionId} updated", questionId);
        return MapToQuestion(question);
    }

    public async Task<bool> DeleteQuestionAsync(int questionId, CancellationToken ct = default)
    {
        var question = await db.Questions.FirstOrDefaultAsync(q => q.Id == questionId, ct);
        if (question is null) return false;

        await db.TrainingAttemptAnswers
            .Where(aa => aa.QuestionId == questionId)
            .ExecuteDeleteAsync(ct);

        db.Remove(question);
        await db.SaveChangesAsync(ct);

        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey, ct);
        logger.LogInformation("Question {QuestionId} deleted", questionId);
        return true;
    }

    public async Task<SurveyResultsViewModel?> GetSurveyResultsAsync(int trainingId, CancellationToken ct = default)
    {
        var training = await db.Trainings
            .AsNoTracking()
            .Include(q => q.Questions.OrderBy(qu => qu.DisplayOrder))
            .ThenInclude(q => q.Answers)
            .FirstOrDefaultAsync(q => q.Id == trainingId, ct);

        if (training is null || training.Mode != TrainingMode.Survey) return null;

        var questionIds = training.Questions.Select(q => q.Id).ToList();

        var counts = await db.TrainingAttemptAnswers
            .AsNoTracking()
            .Where(aa => questionIds.Contains(aa.QuestionId) && aa.Attempt.CompletedAt != null)
            .GroupBy(aa => new { aa.QuestionId, aa.SelectedAnswerId })
            .Select(g => new { g.Key.QuestionId, g.Key.SelectedAnswerId, Count = g.Count() })
            .ToListAsync(ct);

        var responseCount = await db.TrainingAttempts
            .AsNoTracking()
            .CountAsync(a => a.TrainingId == trainingId && a.CompletedAt != null, ct);

        return new SurveyResultsViewModel
        {
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            ResponseCount = responseCount,
            AnonymousResults = training.AnonymousResults,
            Questions = training.Questions.Select(q =>
            {
                var qCounts = counts.Where(c => c.QuestionId == q.Id).ToList();
                var total = qCounts.Sum(c => c.Count);
                return new SurveyQuestionResult
                {
                    QuestionId = q.Id,
                    QuestionText = q.Text,
                    DisplayOrder = q.DisplayOrder,
                    TotalResponses = total,
                    Answers = q.Answers.Select(a =>
                    {
                        var count = qCounts.FirstOrDefault(c => c.SelectedAnswerId == a.Id)?.Count ?? 0;
                        return new SurveyAnswerResult
                        {
                            AnswerId = a.Id,
                            AnswerText = a.Text,
                            Count = count,
                            Percentage = total == 0 ? 0 : Math.Round(count * 100.0 / total, 1)
                        };
                    }).ToList()
                };
            }).ToList()
        };
    }

    public async Task<TrainingResultsViewModel?> GetTrainingResultsAsync(int trainingId, CancellationToken ct = default)
    {
        var training = await db.Trainings
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == trainingId, ct);

        if (training is null || training.Mode != TrainingMode.Training) return null;

        var threshold = training.PassingScorePercent ?? 0;

        var attempts = await db.TrainingAttempts
            .AsNoTracking()
            .Where(a => a.TrainingId == trainingId && a.CompletedAt != null)
            .Select(a => new
            {
                a.UserId,
                UserEmail = a.User.Email ?? string.Empty,
                a.Score,
                a.TotalQuestions,
                a.CompletedAt
            })
            .ToListAsync(ct);

        var users = attempts
            .GroupBy(a => a.UserId)
            .Select(g =>
            {
                var best = g.OrderByDescending(a => a.TotalQuestions == 0 ? 0 : a.Score * 100.0 / a.TotalQuestions)
                            .First();
                var bestPct = best.TotalQuestions == 0
                    ? 0
                    : Math.Round(best.Score * 100.0 / best.TotalQuestions, 1);
                var passed = bestPct >= threshold;
                var firstPassed = g
                    .Where(a => a.TotalQuestions > 0 && a.Score * 100.0 / a.TotalQuestions >= threshold)
                    .OrderBy(a => a.CompletedAt)
                    .FirstOrDefault()?.CompletedAt;

                return new TrainingUserResult
                {
                    UserId = g.Key,
                    UserEmail = g.First().UserEmail,
                    AttemptCount = g.Count(),
                    BestScore = best.Score,
                    TotalQuestions = best.TotalQuestions,
                    BestPercentage = bestPct,
                    HasPassed = passed,
                    LastAttemptAt = g.Max(a => a.CompletedAt!.Value),
                    FirstPassedAt = firstPassed
                };
            })
            .OrderByDescending(u => u.HasPassed)
            .ThenByDescending(u => u.BestPercentage)
            .ThenBy(u => u.UserEmail)
            .ToList();

        return new TrainingResultsViewModel
        {
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            PassingScorePercent = threshold,
            TotalAttempts = attempts.Count,
            PassCount = users.Count(u => u.HasPassed),
            FailCount = users.Count(u => !u.HasPassed),
            UniqueUserCount = users.Count,
            UniquePassedUserCount = users.Count(u => u.HasPassed),
            Users = users
        };
    }

    private static AdminTrainingDetailViewModel MapToDetail(Training training, bool modeLocked)
    {
        return new AdminTrainingDetailViewModel
        {
            Id = training.Id,
            Title = training.Title,
            Description = training.Description,
            CreatedAt = training.CreatedAt,
            CreatedByEmail = training.CreatedByEmail,
            PublishedAt = training.PublishedAt,
            IsPublished = training.IsPublished,
            Mode = training.Mode,
            PassingScorePercent = training.PassingScorePercent,
            AnonymousResults = training.AnonymousResults,
            ModeLocked = modeLocked,
            Questions = training.Questions
                .OrderBy(q => q.DisplayOrder)
                .Select(MapToQuestion)
                .ToList()
        };
    }

    private static AdminQuestionViewModel MapToQuestion(Question q)
    {
        return new AdminQuestionViewModel
        {
            Id = q.Id,
            Text = q.Text,
            DisplayOrder = q.DisplayOrder,
            Answers = q.Answers.Select(a => new AdminAnswerViewModel
            {
                Id = a.Id,
                Text = a.Text,
                IsCorrect = a.IsCorrect
            }).ToList()
        };
    }
}
