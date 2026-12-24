using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Contracts;
using TrainingProject.Domain.Exceptions;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Services;
using TrainingProject.Domain.Tests.Infrastructure;

namespace TrainingProject.Domain.Tests.Services;

public class TrainingModeBehaviorTests : DomainTestBase
{
    private readonly AdminTrainingService _admin;

    public TrainingModeBehaviorTests()
    {
        _admin = new AdminTrainingService(Db, Cache, NullLogger<AdminTrainingService>.Instance);
    }

    // --- ValidateModeConfig ---

    [Fact]
    public async Task CreateTrainingAsync_TrainingWithoutPassingScore_Throws()
    {
        var request = new CreateTrainingRequest
        {
            Title = "T",
            Mode = TrainingMode.Training,
            PassingScorePercent = null
        };

        var act = () => _admin.CreateTrainingAsync(request, "u", "e@t.local");

        await act.Should().ThrowAsync<DomainValidationException>();
    }

    [Fact]
    public async Task CreateTrainingAsync_ForcesTrainingModeRegardlessOfRequest_Survey()
    {
        // Training-only deployment: Mode is forced to Training on create.
        var request = new CreateTrainingRequest
        {
            Title = "S",
            Mode = TrainingMode.Survey,
            PassingScorePercent = 80,
            AnonymousResults = true
        };

        var result = await _admin.CreateTrainingAsync(request, "u", "e@t.local");

        result.Mode.Should().Be(TrainingMode.Training);
        result.PassingScorePercent.Should().Be(80);
        result.AnonymousResults.Should().BeFalse();
    }

    [Fact]
    public async Task CreateTrainingAsync_ForcesTrainingModeRegardlessOfRequest_Competitive()
    {
        // Training-only deployment: Mode is forced to Training on create.
        var request = new CreateTrainingRequest
        {
            Title = "C",
            Mode = TrainingMode.Competitive,
            PassingScorePercent = 60,
            AnonymousResults = true
        };

        var result = await _admin.CreateTrainingAsync(request, "u", "e@t.local");

        result.Mode.Should().Be(TrainingMode.Training);
        result.AnonymousResults.Should().BeFalse();
    }

    // --- Mode immutability once attempts exist ---

    [Fact]
    public async Task UpdateTrainingAsync_ChangingModeAfterAttempts_Throws()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = seed.User.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            Score = 1,
            TotalQuestions = 2
        });
        await Db.SaveChangesAsync();

        var act = () => _admin.UpdateTrainingAsync(seed.PublishedTraining.Id, new UpdateTrainingRequest
        {
            Title = seed.PublishedTraining.Title,
            Mode = TrainingMode.Survey
        });

        await act.Should().ThrowAsync<DomainValidationException>();
    }

    [Fact]
    public async Task UpdateTrainingAsync_SameModeAfterAttempts_Succeeds()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = seed.User.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            Score = 1,
            TotalQuestions = 2
        });
        await Db.SaveChangesAsync();

        var result = await _admin.UpdateTrainingAsync(seed.PublishedTraining.Id, new UpdateTrainingRequest
        {
            Title = "Renamed",
            Mode = seed.PublishedTraining.Mode,
            PassingScorePercent = 70
        });

        result.Should().NotBeNull();
        result!.Title.Should().Be("Renamed");
        result.ModeLocked.Should().BeTrue();
    }

    // --- Survey aggregation ---

    [Fact]
    public async Task GetSurveyResultsAsync_NonSurveyMode_ReturnsNull()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var result = await _admin.GetSurveyResultsAsync(seed.PublishedTraining.Id);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetSurveyResultsAsync_AggregatesAnswerCountsAndPercentages()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Survey;
        await Db.SaveChangesAsync();

        // 3 completed attempts: 2 pick correct[0], 1 picks wrong[0]
        var user2 = NewUser("u2@test.local");
        var user3 = NewUser("u3@test.local");
        Db.Users.AddRange(user2, user3);
        await Db.SaveChangesAsync();

        foreach (var (userId, selected) in new[]
                 {
                     (seed.User.Id, seed.CorrectAnswerIds[0]),
                     (user2.Id, seed.CorrectAnswerIds[0]),
                     (user3.Id, seed.WrongAnswerIds[0])
                 })
        {
            var attempt = new TrainingAttempt
            {
                UserId = userId,
                TrainingId = seed.PublishedTraining.Id,
                StartedAt = DateTime.UtcNow.AddMinutes(-1),
                CompletedAt = DateTime.UtcNow,
                Score = 1,
                TotalQuestions = 2
            };
            Db.TrainingAttempts.Add(attempt);
            await Db.SaveChangesAsync();
            Db.TrainingAttemptAnswers.Add(new TrainingAttemptAnswer
            {
                AttemptId = attempt.Id,
                QuestionId = seed.QuestionIds[0],
                SelectedAnswerId = selected
            });
            await Db.SaveChangesAsync();
        }

        var result = await _admin.GetSurveyResultsAsync(seed.PublishedTraining.Id);

        result.Should().NotBeNull();
        result!.ResponseCount.Should().Be(3);
        var q = result.Questions.First(x => x.QuestionId == seed.QuestionIds[0]);
        q.TotalResponses.Should().Be(3);
        var correctRow = q.Answers.First(a => a.AnswerId == seed.CorrectAnswerIds[0]);
        correctRow.Count.Should().Be(2);
        correctRow.Percentage.Should().Be(66.7);
        var wrongRow = q.Answers.First(a => a.AnswerId == seed.WrongAnswerIds[0]);
        wrongRow.Count.Should().Be(1);
        wrongRow.Percentage.Should().Be(33.3);
    }

    [Fact]
    public async Task GetSurveyResultsAsync_IgnoresIncompleteAttempts()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Survey;
        await Db.SaveChangesAsync();

        var attempt = new TrainingAttempt
        {
            UserId = seed.User.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow,
            CompletedAt = null,
            Score = 0,
            TotalQuestions = 2
        };
        Db.TrainingAttempts.Add(attempt);
        await Db.SaveChangesAsync();
        Db.TrainingAttemptAnswers.Add(new TrainingAttemptAnswer
        {
            AttemptId = attempt.Id,
            QuestionId = seed.QuestionIds[0],
            SelectedAnswerId = seed.CorrectAnswerIds[0]
        });
        await Db.SaveChangesAsync();

        var result = await _admin.GetSurveyResultsAsync(seed.PublishedTraining.Id);

        result!.ResponseCount.Should().Be(0);
        result.Questions.Should().OnlyContain(q => q.TotalResponses == 0);
    }

    // --- Training aggregation ---

    [Fact]
    public async Task GetTrainingResultsAsync_NonTrainingMode_ReturnsNull()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Survey;
        await Db.SaveChangesAsync();

        var result = await _admin.GetTrainingResultsAsync(seed.PublishedTraining.Id);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetTrainingResultsAsync_DerivesPassFailFromThreshold()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Training;
        seed.PublishedTraining.PassingScorePercent = 70;
        await Db.SaveChangesAsync();

        var passer = NewUser("passer@test.local");
        var failer = NewUser("failer@test.local");
        Db.Users.AddRange(passer, failer);
        await Db.SaveChangesAsync();

        // Passer: 2/2 = 100%
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = passer.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow,
            Score = 2,
            TotalQuestions = 2
        });
        // Failer: 1/2 = 50% (below 70)
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = failer.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow.AddMinutes(-1),
            CompletedAt = DateTime.UtcNow,
            Score = 1,
            TotalQuestions = 2
        });
        await Db.SaveChangesAsync();

        var result = await _admin.GetTrainingResultsAsync(seed.PublishedTraining.Id);

        result.Should().NotBeNull();
        result!.PassingScorePercent.Should().Be(70);
        result.UniqueUserCount.Should().Be(2);
        result.UniquePassedUserCount.Should().Be(1);
        result.PassCount.Should().Be(1);
        result.FailCount.Should().Be(1);

        var passerRow = result.Users.First(u => u.UserEmail == "passer@test.local");
        passerRow.HasPassed.Should().BeTrue();
        passerRow.BestPercentage.Should().Be(100);
        passerRow.FirstPassedAt.Should().NotBeNull();

        var failerRow = result.Users.First(u => u.UserEmail == "failer@test.local");
        failerRow.HasPassed.Should().BeFalse();
        failerRow.FirstPassedAt.Should().BeNull();
    }

    [Fact]
    public async Task GetTrainingResultsAsync_UsesBestAttemptPerUser()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Training;
        seed.PublishedTraining.PassingScorePercent = 70;
        await Db.SaveChangesAsync();

        // First attempt fails, second passes
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = seed.User.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            CompletedAt = DateTime.UtcNow.AddMinutes(-9),
            Score = 1,
            TotalQuestions = 2
        });
        Db.TrainingAttempts.Add(new TrainingAttempt
        {
            UserId = seed.User.Id,
            TrainingId = seed.PublishedTraining.Id,
            StartedAt = DateTime.UtcNow.AddMinutes(-2),
            CompletedAt = DateTime.UtcNow.AddMinutes(-1),
            Score = 2,
            TotalQuestions = 2
        });
        await Db.SaveChangesAsync();

        var result = await _admin.GetTrainingResultsAsync(seed.PublishedTraining.Id);

        var row = result!.Users.Single();
        row.AttemptCount.Should().Be(2);
        row.BestPercentage.Should().Be(100);
        row.HasPassed.Should().BeTrue();
    }

    // --- GetActiveTrainingsForUserAsync ---

    [Fact]
    public async Task GetActiveTrainingsForUserAsync_NoAttempts_FlagsAllFalse()
    {
        await DomainTestSeeder.SeedAsync(Db);
        var trainingSvc = NewTrainingService();

        var result = await trainingSvc.GetActiveTrainingsForUserAsync("some-user");

        result.Should().OnlyContain(q => !q.UserHasCompleted && !q.UserHasPassed);
    }

    [Fact]
    public async Task GetActiveTrainingsForUserAsync_CompetitiveAttempt_SetsCompletedFlag()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var attempt = CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 1, 2);
        Db.TrainingAttempts.Add(attempt);
        await Db.SaveChangesAsync();

        var result = await NewTrainingService().GetActiveTrainingsForUserAsync(seed.User.Id);

        var training = result.Single(q => q.Id == seed.PublishedTraining.Id);
        training.UserHasCompleted.Should().BeTrue();
        training.UserHasPassed.Should().BeTrue(); // Competitive: no threshold → 0 default
        training.UserBestAttemptId.Should().Be(attempt.Id);
    }

    [Fact]
    public async Task GetActiveTrainingsForUserAsync_TrainingFailure_PassedIsFalse()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Training;
        seed.PublishedTraining.PassingScorePercent = 70;
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 1, 2));
        await Db.SaveChangesAsync();

        var result = await NewTrainingService().GetActiveTrainingsForUserAsync(seed.User.Id);

        var training = result.Single(q => q.Id == seed.PublishedTraining.Id);
        training.UserHasCompleted.Should().BeTrue();
        training.UserHasPassed.Should().BeFalse();
    }

    [Fact]
    public async Task GetActiveTrainingsForUserAsync_DoesNotMutateCachedList()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 2, 2));
        await Db.SaveChangesAsync();

        var trainingSvc = NewTrainingService();
        _ = await trainingSvc.GetActiveTrainingsForUserAsync(seed.User.Id);
        var pristine = await trainingSvc.GetActiveTrainingsAsync();

        pristine.Should().OnlyContain(q => !q.UserHasCompleted && !q.UserHasPassed);
    }

    // --- Mode-aware retake rules (StartAttemptAsync) ---

    [Fact]
    public async Task StartAttemptAsync_Competitive_SecondAttempt_Throws()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Competitive;
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 1, 2));
        await Db.SaveChangesAsync();

        var trainingSvc = NewTrainingService();
        var act = () => trainingSvc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);

        await act.Should().ThrowAsync<DomainValidationException>()
            .WithMessage("*already completed*");
    }

    [Fact]
    public async Task StartAttemptAsync_Survey_SecondAttempt_Throws()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Survey;
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 0, 2));
        await Db.SaveChangesAsync();

        var trainingSvc = NewTrainingService();
        var act = () => trainingSvc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);

        await act.Should().ThrowAsync<DomainValidationException>()
            .WithMessage("*already submitted*");
    }

    [Fact]
    public async Task StartAttemptAsync_Training_RetakeAllowedUntilPass()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Training;
        seed.PublishedTraining.PassingScorePercent = 70;
        // Prior failed attempt (50%)
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 1, 2));
        await Db.SaveChangesAsync();

        var trainingSvc = NewTrainingService();
        var result = await trainingSvc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task StartAttemptAsync_Training_AfterPass_Throws()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        seed.PublishedTraining.Mode = TrainingMode.Training;
        seed.PublishedTraining.PassingScorePercent = 70;
        // Passing attempt (100%)
        Db.TrainingAttempts.Add(CompletedAttempt(seed.User.Id, seed.PublishedTraining.Id, 2, 2));
        await Db.SaveChangesAsync();

        var trainingSvc = NewTrainingService();
        var act = () => trainingSvc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);

        await act.Should().ThrowAsync<DomainValidationException>()
            .WithMessage("*already passed*");
    }

    private TrainingService NewTrainingService() =>
        new(Db, Cache, NullLogger<TrainingService>.Instance, new NullOutbox(), Metrics);

    private static TrainingAttempt CompletedAttempt(string userId, int trainingId, int score, int total) => new()
    {
        UserId = userId,
        TrainingId = trainingId,
        StartedAt = DateTime.UtcNow.AddMinutes(-5),
        CompletedAt = DateTime.UtcNow.AddMinutes(-4),
        Score = score,
        TotalQuestions = total
    };

    private static ApplicationUser NewUser(string email) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = email,
        NormalizedUserName = email.ToUpperInvariant(),
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        DisplayName = email.Split('@')[0],
        SecurityStamp = Guid.NewGuid().ToString()
    };
}
