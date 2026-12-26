using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Contracts;
using TrainingProject.Domain.Services;
using TrainingProject.Domain.Tests.Infrastructure;

namespace TrainingProject.Domain.Tests.Services;

public class AdminTrainingServiceTests : DomainTestBase
{
    private readonly AdminTrainingService _svc;

    public AdminTrainingServiceTests()
    {
        _svc = new AdminTrainingService(Db, Cache, NullLogger<AdminTrainingService>.Instance);
    }

    [Fact]
    public async Task GetAllTrainingsAsync_ReturnsBothPublishedAndDraft()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var result = await _svc.GetAllTrainingsAsync();

        result.Items.Should().HaveCount(2);
        result.Items.Should().Contain(q => q.Title == seed.PublishedTraining.Title);
        result.Items.Should().Contain(q => q.Title == seed.DraftTraining.Title);
    }

    [Fact]
    public async Task GetAllTrainingsAsync_OrderedByCreatedAtDescending()
    {
        await DomainTestSeeder.SeedAsync(Db);

        var result = await _svc.GetAllTrainingsAsync();

        result.Items.Should().BeInDescendingOrder(q => q.CreatedAt);
    }

    [Fact]
    public async Task CreateTrainingAsync_PersistsWithCorrectMetadata()
    {
        var request = new CreateTrainingRequest
        {
            Title = "New Training",
            Description = "Desc",
            Mode = TrainingMode.Training,
            PassingScorePercent = 70
        };

        var result = await _svc.CreateTrainingAsync(request, "user-1", "creator@test.local");

        result.Title.Should().Be("New Training");
        result.Description.Should().Be("Desc");
        (await _svc.GetAllTrainingsAsync()).Items.Should().ContainSingle(q => q.Title == "New Training");
    }

    [Fact]
    public async Task UpdateTrainingAsync_UpdatesFields()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var request = new UpdateTrainingRequest
        {
            Title = "Updated Title",
            Description = "Updated Desc",
            PublishedAt = DateTime.UtcNow.AddDays(-1)
        };

        var result = await _svc.UpdateTrainingAsync(seed.PublishedTraining.Id, request);

        result.Should().NotBeNull();
        result!.Title.Should().Be("Updated Title");
        result.Description.Should().Be("Updated Desc");
        result.IsPublished.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateTrainingAsync_NonExistent_ReturnsNull()
    {
        var result = await _svc.UpdateTrainingAsync(9999, new UpdateTrainingRequest { Title = "x" });

        result.Should().BeNull();
    }

    [Fact]
    public async Task DeleteTrainingAsync_RemovesTraining()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);

        var deleted = await _svc.DeleteTrainingAsync(seed.DraftTraining.Id);

        deleted.Should().BeTrue();
        (await _svc.GetAllTrainingsAsync()).Items.Should().NotContain(q => q.Title == seed.DraftTraining.Title);
    }

    [Fact]
    public async Task DeleteTrainingAsync_NonExistent_ReturnsFalse()
    {
        var result = await _svc.DeleteTrainingAsync(9999);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task AddQuestionAsync_PersistsQuestionAndAnswers()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var request = new UpsertQuestionRequest
        {
            Text = "New Question",
            DisplayOrder = 3,
            Answers =
            [
                new UpsertAnswerRequest { Text = "Answer A", IsCorrect = true },
                new UpsertAnswerRequest { Text = "Answer B", IsCorrect = false }
            ]
        };

        var result = await _svc.AddQuestionAsync(seed.PublishedTraining.Id, request);

        result.Text.Should().Be("New Question");
        result.Answers.Should().HaveCount(2);
        result.Answers.Should().ContainSingle(a => a.IsCorrect);
    }

    [Fact]
    public async Task UpdateQuestionAsync_ReplacesAllAnswers()
    {
        var seed = await DomainTestSeeder.SeedAsync(Db);
        var original = await _svc.GetTrainingDetailAsync(seed.PublishedTraining.Id);
        var questionId = original!.Questions.First().Id;

        var request = new UpsertQuestionRequest
        {
            Text = "Updated Question",
            DisplayOrder = 1,
            Answers =
            [
                new UpsertAnswerRequest { Text = "New A", IsCorrect = true },
                new UpsertAnswerRequest { Text = "New B", IsCorrect = false },
                new UpsertAnswerRequest { Text = "New C", IsCorrect = false }
            ]
        };

        var result = await _svc.UpdateQuestionAsync(questionId, request);

        result.Should().NotBeNull();
        result!.Text.Should().Be("Updated Question");
        result.Answers.Should().HaveCount(3);
    }

    [Fact]
    public async Task DeleteQuestionAsync_NonExistent_ReturnsFalse()
    {
        var result = await _svc.DeleteQuestionAsync(9999);

        result.Should().BeFalse();
    }
}
