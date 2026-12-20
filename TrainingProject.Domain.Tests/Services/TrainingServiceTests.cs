using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Services;
using TrainingProject.Domain.Tests.Infrastructure;

namespace TrainingProject.Domain.Tests.Services;

public class TrainingServiceTests : DomainTestBase
{
    private readonly TrainingService _svc;

    public TrainingServiceTests()
    {
        _svc = new TrainingService(Db, Cache, NullLogger<TrainingService>.Instance, new NullTrainingEventPublisher());
    }

    [Fact]
    public async Task GetActiveTrainingsAsync_ReturnsPublished_ExcludesDraft()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var result = await _svc.GetActiveTrainingsAsync();

        result.Should().ContainSingle(q => q.Title == seed.PublishedTraining.Title);
        result.Should().NotContain(q => q.Title == seed.DraftTraining.Title);
    }

    [Fact]
    public async Task GetActiveTrainingsAsync_ExcludesFuturePublishedAt()
    {
        Db.Trainings.Add(new Training
        {
            Title = "Future Training",
            CreatedByUserId = "u1",
            CreatedByEmail = "u@test.local",
            CreatedAt = DateTime.UtcNow,
            PublishedAt = DateTime.UtcNow.AddDays(1)
        });
        await Db.SaveChangesAsync();

        var result = await _svc.GetActiveTrainingsAsync();

        result.Should().NotContain(q => q.Title == "Future Training");
    }

    [Fact]
    public async Task StartAttemptAsync_Published_ReturnsViewModel()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var result = await _svc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);

        result.Should().NotBeNull();
        result!.TrainingTitle.Should().Be(seed.PublishedTraining.Title);
        result.Questions.Should().HaveCount(2);
    }

    [Fact]
    public async Task StartAttemptAsync_Draft_ReturnsNull()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var result = await _svc.StartAttemptAsync(seed.DraftTraining.Id, seed.User.Id);

        result.Should().BeNull();
    }

    [Fact]
    public async Task SubmitAttemptAsync_AllCorrect_ScoreEqualsTotal()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var takeVm = await _svc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);
        var submission = new SubmitTrainingViewModel
        {
            AttemptId = takeVm!.AttemptId,
            Selections = seed.QuestionIds
                .Zip(seed.CorrectAnswerIds,
                    (q, a) => new QuestionAnswerSelection { QuestionId = q, SelectedAnswerId = a })
                .ToList()
        };

        var result = await _svc.SubmitAttemptAsync(submission, seed.User.Id);

        result.Should().NotBeNull();
        result!.Score.Should().Be(2);
        result.TotalQuestions.Should().Be(2);
    }

    [Fact]
    public async Task SubmitAttemptAsync_AllWrong_ScoreIsZero()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var takeVm = await _svc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);
        var submission = new SubmitTrainingViewModel
        {
            AttemptId = takeVm!.AttemptId,
            Selections = seed.QuestionIds
                .Zip(seed.WrongAnswerIds,
                    (q, a) => new QuestionAnswerSelection { QuestionId = q, SelectedAnswerId = a })
                .ToList()
        };

        var result = await _svc.SubmitAttemptAsync(submission, seed.User.Id);

        result!.Score.Should().Be(0);
    }

    [Fact]
    public async Task GetResultAsync_CompletedAttempt_ReturnsResult()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var takeVm = await _svc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);
        var submission = new SubmitTrainingViewModel
        {
            AttemptId = takeVm!.AttemptId,
            Selections = seed.QuestionIds
                .Zip(seed.CorrectAnswerIds,
                    (q, a) => new QuestionAnswerSelection { QuestionId = q, SelectedAnswerId = a })
                .ToList()
        };
        await _svc.SubmitAttemptAsync(submission, seed.User.Id);

        var result = await _svc.GetResultAsync(takeVm.AttemptId, seed.User.Id);

        result.Should().NotBeNull();
        result!.AttemptId.Should().Be(takeVm.AttemptId);
    }

    [Fact]
    public async Task GetResultAsync_WrongUser_ReturnsNull()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var takeVm = await _svc.StartAttemptAsync(seed.PublishedTraining.Id, seed.User.Id);
        var submission = new SubmitTrainingViewModel
        {
            AttemptId = takeVm!.AttemptId,
            Selections = seed.QuestionIds
                .Zip(seed.CorrectAnswerIds,
                    (q, a) => new QuestionAnswerSelection { QuestionId = q, SelectedAnswerId = a })
                .ToList()
        };
        await _svc.SubmitAttemptAsync(submission, seed.User.Id);

        var result = await _svc.GetResultAsync(takeVm.AttemptId, "wrong-user-id");

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetUserAttemptHistoryAsync_ReturnsOnlyCompletedForUser_NewestFirst()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var older = AddAttempt(seed.PublishedTraining.Id, seed.User.Id,
            completedAt: DateTime.UtcNow.AddHours(-2), score: 2);
        var newer = AddAttempt(seed.PublishedTraining.Id, seed.User.Id,
            completedAt: DateTime.UtcNow.AddHours(-1), score: 1);
        var inProgress = AddAttempt(seed.PublishedTraining.Id, seed.User.Id,
            completedAt: null, score: 0);
        await Db.SaveChangesAsync();

        var history = await _svc.GetUserAttemptHistoryAsync(seed.User.Id);

        history.Should().HaveCount(2);
        history[0].AttemptId.Should().Be(newer.Id);
        history[1].AttemptId.Should().Be(older.Id);
        history.Should().OnlyContain(h => h.TrainingTitle == seed.PublishedTraining.Title);
        history.Should().NotContain(h => h.AttemptId == inProgress.Id);
    }

    [Fact]
    public async Task GetUserAttemptHistoryAsync_ExcludesOtherUsers()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        AddAttempt(seed.PublishedTraining.Id, seed.User.Id,
            completedAt: DateTime.UtcNow, score: 2);
        await Db.SaveChangesAsync();

        var other = await _svc.GetUserAttemptHistoryAsync("other-user");

        other.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUserAttemptHistoryAsync_NoAttempts_ReturnsEmpty()
    {
        await DomainTestSeeder.SeedAsync(Db);

        var history = await _svc.GetUserAttemptHistoryAsync("nobody");

        history.Should().BeEmpty();
    }

    [Theory]
    [InlineData(10, 10, "Excellent")]
    [InlineData(9, 10, "Excellent")]
    [InlineData(7, 10, "Good")]
    [InlineData(5, 10, "Pass")]
    [InlineData(4, 10, "Needs Improvement")]
    public void TrainingResultViewModel_Grade_CorrectLabel(int score, int total, string expectedGrade)
    {
        var vm = new TrainingResultViewModel { Score = score, TotalQuestions = total };
        vm.Grade.Should().Be(expectedGrade);
    }

    private TrainingAttempt AddAttempt(int trainingId, string userId, DateTime? completedAt, int score)
    {
        var attempt = new TrainingAttempt
        {
            TrainingId = trainingId,
            UserId = userId,
            StartedAt = DateTime.UtcNow.AddHours(-3),
            CompletedAt = completedAt,
            Score = score,
            TotalQuestions = 2
        };
        Db.TrainingAttempts.Add(attempt);
        return attempt;
    }
}