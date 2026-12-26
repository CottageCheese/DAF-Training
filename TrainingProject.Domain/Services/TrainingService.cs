using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Exceptions;
using TrainingProject.Domain.Extensions;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Observability;

namespace TrainingProject.Domain.Services;

public class TrainingService(
    ApplicationDbContext db,
    IDistributedCache cache,
    ILogger<TrainingService> logger,
    IOutbox outbox,
    TrainingMetrics metrics) : ITrainingService
{
    public const string ActiveTrainingsCacheKey = "trainings:active";

    private static readonly DistributedCacheEntryOptions CacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
    };

    public async Task<List<TrainingListViewModel>> GetActiveTrainingsAsync(CancellationToken ct = default)
    {
        var cached = await cache.GetAsync<List<TrainingListViewModel>>(ActiveTrainingsCacheKey, ct);
        if (cached is not null) return cached;

        logger.LogInformation("Cache miss for active trainings — querying database");
        var now = DateTime.UtcNow;
        var result = await db.Trainings
            .AsNoTracking()
            .Where(q => q.PublishedAt != null && q.PublishedAt <= now)
            .Select(q => new TrainingListViewModel
            {
                Id = q.Id,
                Title = q.Title,
                Description = q.Description,
                QuestionCount = q.Questions.Count(),
                AttemptCount = q.Attempts.Count(a => a.CompletedAt != null),
                CreatedAt = q.CreatedAt,
                Mode = q.Mode
            })
            .OrderBy(q => q.Title)
            .ToListAsync(ct);

        await cache.SetAsync(ActiveTrainingsCacheKey, result, CacheOptions, ct);
        return result;
    }

    public async Task<List<TrainingListViewModel>> GetActiveTrainingsForUserAsync(string userId,
        CancellationToken ct = default)
    {
        var cached = await GetActiveTrainingsAsync(ct);
        // Clone so per-user flags don't leak into the shared cache entry.
        var trainings = cached.Select(q => new TrainingListViewModel
        {
            Id = q.Id,
            Title = q.Title,
            Description = q.Description,
            QuestionCount = q.QuestionCount,
            AttemptCount = q.AttemptCount,
            CreatedAt = q.CreatedAt,
            Mode = q.Mode
        }).ToList();

        if (trainings.Count == 0) return trainings;

        var trainingIds = trainings.Select(q => q.Id).ToList();

        var attempts = await db.TrainingAttempts
            .AsNoTracking()
            .Where(a => a.UserId == userId && a.CompletedAt != null && trainingIds.Contains(a.TrainingId))
            .Select(a => new
            {
                a.Id,
                a.TrainingId,
                a.Score,
                a.TotalQuestions
            })
            .ToListAsync(ct);

        if (attempts.Count == 0) return trainings;

        var passingByTraining = await db.Trainings
            .AsNoTracking()
            .Where(q => trainingIds.Contains(q.Id))
            .Select(q => new { q.Id, q.PassingScorePercent })
            .ToDictionaryAsync(q => q.Id, q => q.PassingScorePercent ?? 0, ct);

        var byTraining = attempts.GroupBy(a => a.TrainingId).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var training in trainings)
        {
            if (!byTraining.TryGetValue(training.Id, out var userAttempts)) continue;

            training.UserHasCompleted = true;
            var best = userAttempts
                .OrderByDescending(a => a.TotalQuestions == 0 ? 0 : a.Score * 100.0 / a.TotalQuestions)
                .First();
            training.UserBestAttemptId = best.Id;

            var threshold = passingByTraining.GetValueOrDefault(training.Id);
            var bestPct = best.TotalQuestions == 0 ? 0 : best.Score * 100.0 / best.TotalQuestions;
            training.UserHasPassed = bestPct >= threshold;
        }

        return trainings;
    }

    public async Task<TakeTrainingViewModel?> StartAttemptAsync(int trainingId, string userId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var training = await db.Trainings
            .AsNoTracking()
            .Where(q => q.Id == trainingId && q.PublishedAt != null && q.PublishedAt <= now)
            .Include(q => q.Questions.OrderBy(qu => qu.DisplayOrder))
            .ThenInclude(q => q.Answers)
            .FirstOrDefaultAsync(ct);

        if (training is null) return null;

        var completedAttempts = await db.TrainingAttempts
            .AsNoTracking()
            .Where(a => a.TrainingId == trainingId && a.UserId == userId && a.CompletedAt != null)
            .Select(a => new { a.Score, a.TotalQuestions })
            .ToListAsync(ct);

        if (completedAttempts.Count > 0)
        {
            switch (training.Mode)
            {
                case TrainingMode.Competitive:
                    throw new DomainValidationException(
                        "You have already completed this training. Only one attempt is allowed.");
                case TrainingMode.Survey:
                    throw new DomainValidationException(
                        "You have already submitted a response to this survey.");
                case TrainingMode.Training:
                    var threshold = training.PassingScorePercent ?? 0;
                    var alreadyPassed = completedAttempts.Any(a =>
                        a.TotalQuestions > 0 && a.Score * 100.0 / a.TotalQuestions >= threshold);
                    if (alreadyPassed)
                        throw new DomainValidationException(
                            "You have already passed this training. No further attempts are needed.");
                    break;
            }
        }

        var attempt = new TrainingAttempt
        {
            UserId = userId,
            TrainingId = trainingId,
            StartedAt = DateTime.UtcNow,
            TotalQuestions = training.Questions.Count
        };

        db.Add(attempt);
        await db.SaveChangesAsync(ct);

        var startActivity = Activity.Current;
        if (startActivity is not null)
        {
            startActivity.SetTag(ObservabilityTags.TrainingId, training.Id);
            startActivity.SetTag(ObservabilityTags.TrainingMode, training.Mode.ToString());
            startActivity.SetTag(ObservabilityTags.TrainingQuestionCount, training.Questions.Count);
            startActivity.SetTag(ObservabilityTags.AttemptId, attempt.Id);
        }

        return new TakeTrainingViewModel
        {
            AttemptId = attempt.Id,
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            TotalQuestions = training.Questions.Count,
            Questions = training.Questions
                .OrderBy(q => q.DisplayOrder)
                .Select(q => new TrainingQuestionViewModel
                {
                    QuestionId = q.Id,
                    Text = q.Text,
                    DisplayOrder = q.DisplayOrder,
                    Answers = q.Answers
                        .OrderBy(_ => Random.Shared.Next())
                        .Select(a => new TrainingAnswerViewModel
                        {
                            AnswerId = a.Id,
                            Text = a.Text
                        })
                        .ToList()
                })
                .ToList()
        };
    }

    public async Task<TrainingResultViewModel?> SubmitAttemptAsync(SubmitTrainingViewModel submission, string userId,
        CancellationToken ct = default)
    {
        var attempt = await db.TrainingAttempts
            .AsNoTracking()
            .Where(a => a.Id == submission.AttemptId && a.UserId == userId && a.CompletedAt == null)
            .Include(a => a.Training)
            .Include(a => a.User)
            .FirstOrDefaultAsync(ct);

        if (attempt is null) return null;

        var questionIds = submission.Selections.Select(s => s.QuestionId).ToList();
        var questionList = await db.Questions
            .AsNoTracking()
            .Where(q => questionIds.Contains(q.Id) && q.TrainingId == attempt.TrainingId)
            .Include(q => q.Answers)
            .ToListAsync(ct);

        var attemptAnswerList = new List<TrainingAttemptAnswer>();
        var score = 0;

        foreach (var selection in submission.Selections)
        {
            var question = questionList.FirstOrDefault(q => q.Id == selection.QuestionId);
            var selectedAnswer = question?.Answers.FirstOrDefault(a => a.Id == selection.SelectedAnswerId);
            if (question is null || selectedAnswer is null)
                throw new DomainValidationException(
                    "This training was modified while you were taking it. Please restart the attempt.");

            var isCorrect = selectedAnswer.IsCorrect;
            if (isCorrect) score++;

            attemptAnswerList.Add(new TrainingAttemptAnswer
            {
                AttemptId = attempt.Id,
                QuestionId = selection.QuestionId,
                SelectedAnswerId = selection.SelectedAnswerId,
                IsCorrect = isCorrect
            });

            metrics.RecordQuestionAnswered(attempt.TrainingId, selection.QuestionId, isCorrect);
        }

        var completedAt = DateTime.UtcNow;
        var singleCompletionMode =
            attempt.Training.Mode is TrainingMode.Competitive or TrainingMode.Survey;
        var trainingId = attempt.TrainingId;

        var claimQuery = db.TrainingAttempts
            .Where(a => a.Id == attempt.Id && a.UserId == userId && a.CompletedAt == null);
        if (singleCompletionMode)
        {
            claimQuery = claimQuery.Where(a => !db.TrainingAttempts
                .Any(other => other.UserId == userId
                              && other.TrainingId == trainingId
                              && other.CompletedAt != null));
        }

        var claimed = await claimQuery
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Score, score)
                .SetProperty(a => a.CompletedAt, completedAt), ct);

        if (claimed == 0) return null;

        attempt.Score = score;
        attempt.CompletedAt = completedAt;
        logger.LogDebug("Attempt {AttemptId} submitted: score {Score}/{Total}", attempt.Id, score,
            attempt.TotalQuestions);
        db.AddRange(attemptAnswerList);

        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = attempt.Id,
            TrainingId = attempt.TrainingId,
            TrainingTitle = attempt.Training.Title,
            UserId = attempt.UserId,
            UserDisplayName = attempt.User.DisplayName,
            Score = attempt.Score,
            TotalQuestions = attempt.TotalQuestions,
            CompletedAt = attempt.CompletedAt!.Value
        };
        await outbox.EnqueueAsync(nameof(TrainingAttemptCompletedEvent), evt, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Admin edited the question's answers between our load and our persist, so the
            // selected answer IDs no longer exist (FK violation). Release the atomic claim
            // so the user can restart the attempt.
            logger.LogWarning(ex,
                "Attempt {AttemptId} persist failed — releasing claim for retry", attempt.Id);
            await db.TrainingAttempts
                .Where(a => a.Id == attempt.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Score, 0)
                    .SetProperty(a => a.CompletedAt, (DateTime?)null), ct);
            throw new DomainValidationException(
                "This training was modified while you were taking it. Please restart the attempt.");
        }

        var threshold = attempt.Training.PassingScorePercent ?? 70;
        var pct = attempt.TotalQuestions > 0
            ? (double)score / attempt.TotalQuestions * 100
            : 0;
        var passed = pct >= threshold;
        var modeName = attempt.Training.Mode.ToString();
        metrics.RecordAttemptCompleted(modeName, passed);
        metrics.RecordAttemptDuration(
            (completedAt - attempt.StartedAt).TotalMilliseconds,
            attempt.TrainingId, modeName, passed);

        var submitActivity = Activity.Current;
        if (submitActivity is not null)
        {
            submitActivity.SetTag(ObservabilityTags.TrainingId, attempt.TrainingId);
            submitActivity.SetTag(ObservabilityTags.TrainingMode, attempt.Training.Mode.ToString());
            submitActivity.SetTag(ObservabilityTags.AttemptId, attempt.Id);
            submitActivity.SetTag(ObservabilityTags.AttemptScore, score);
            submitActivity.SetTag(ObservabilityTags.AttemptTotal, attempt.TotalQuestions);
            submitActivity.SetTag(ObservabilityTags.AttemptPassed, passed);
        }

        return await BuildResultViewModelAsync(attempt.Id, ct);
    }

    public async Task<TrainingResultViewModel?> GetResultAsync(int attemptId, string userId, CancellationToken ct = default)
    {
        var exists = await db.TrainingAttempts
            .AnyAsync(a => a.Id == attemptId && a.UserId == userId && a.CompletedAt != null, ct);

        if (!exists) return null;

        return await BuildResultViewModelAsync(attemptId, ct);
    }

    public async Task<List<UserAttemptHistoryViewModel>> GetUserAttemptHistoryAsync(string userId,
        CancellationToken ct = default)
    {
        return await db.TrainingAttempts
            .AsNoTracking()
            .Where(a => a.UserId == userId && a.CompletedAt != null)
            .Include(a => a.Training)
            .OrderByDescending(a => a.CompletedAt)
            .Select(a => new UserAttemptHistoryViewModel
            {
                AttemptId = a.Id,
                TrainingTitle = a.Training.Title,
                Score = a.Score,
                TotalQuestions = a.TotalQuestions,
                CompletedAt = a.CompletedAt!.Value,
                Mode = a.Training.Mode
            })
            .ToListAsync(ct);
    }

    private async Task<TrainingResultViewModel> BuildResultViewModelAsync(int attemptId, CancellationToken ct)
    {
        // Single query — no N+1. Question.Answers loaded so correct answer is resolved in memory.
        var attempt = await db.TrainingAttempts
            .AsNoTracking()
            .Include(a => a.Training)
            .Include(a => a.AttemptAnswers)
            .ThenInclude(aa => aa.Question)
            .ThenInclude(q => q.Answers)
            .Include(a => a.AttemptAnswers)
            .ThenInclude(aa => aa.SelectedAnswer)
            .FirstAsync(a => a.Id == attemptId, ct);

        var answerDetails = attempt.AttemptAnswers
            .OrderBy(aa => aa.Question.DisplayOrder)
            .Select(aa => new ResultAnswerViewModel
            {
                QuestionText = aa.Question.Text,
                SelectedAnswerText = aa.SelectedAnswer.Text,
                CorrectAnswerText = aa.Question.CorrectAnswer?.Text ?? string.Empty,
                IsCorrect = aa.IsCorrect
            })
            .ToList();

        return new TrainingResultViewModel
        {
            AttemptId = attempt.Id,
            TrainingTitle = attempt.Training.Title,
            Score = attempt.Score,
            TotalQuestions = attempt.TotalQuestions,
            Mode = attempt.Training.Mode,
            PassingScorePercent = attempt.Training.PassingScorePercent,
            Answers = answerDetails
        };
    }
}
