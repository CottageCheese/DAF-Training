using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

[Collection("TrainingTests")]
public class ConcurrentStartTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task CompetitiveTraining_TwoStartsThenConcurrentSubmits_PersistsSingleCompletion()
    {
        var (trainingId, questionIds, correctAnswerIds) = await SeedCompetitiveTrainingAsync();

        var client = await CreateFreshUserClientAsync();

        // Two Start calls — both will currently succeed because neither is yet completed.
        var start1 = await client.PostAsync($"/api/trainings/{trainingId}/start", null);
        start1.EnsureSuccessStatusCode();
        var model1 = await start1.Content.ReadFromJsonAsync<TakeTrainingViewModel>();

        var start2 = await client.PostAsync($"/api/trainings/{trainingId}/start", null);
        start2.EnsureSuccessStatusCode();
        var model2 = await start2.Content.ReadFromJsonAsync<TakeTrainingViewModel>();

        model1!.AttemptId.Should().NotBe(model2!.AttemptId, "the race produces two separate in-progress attempts");

        var selections = questionIds
            .Zip(correctAnswerIds, (qId, aId) => new { questionId = qId, selectedAnswerId = aId })
            .ToList();

        var submit1 = client.PostAsJsonAsync($"/api/trainings/attempts/{model1.AttemptId}/submit", selections);
        var submit2 = client.PostAsJsonAsync($"/api/trainings/attempts/{model2.AttemptId}/submit", selections);
        var responses = await Task.WhenAll(submit1, submit2);

        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var notFoundCount = responses.Count(r => r.StatusCode == HttpStatusCode.NotFound);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var completedCount = await db.TrainingAttempts.AsNoTracking()
            .CountAsync(a => a.TrainingId == trainingId && a.CompletedAt != null);

        var statuses = string.Join(",", responses.Select(r => (int)r.StatusCode));
        okCount.Should().Be(1, $"only one submit may complete a Competitive training; statuses=[{statuses}]");
        notFoundCount.Should().Be(1, $"the loser must 404; statuses=[{statuses}]");
        completedCount.Should().Be(1, "Competitive mode must have exactly one completed attempt");
    }

    private async Task<(int trainingId, int[] questionIds, int[] correctAnswerIds)> SeedCompetitiveTrainingAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var training = new Training
        {
            Title = $"Competitive {Guid.NewGuid():N}",
            Description = "Competitive concurrency test",
            CreatedByUserId = "seed",
            CreatedByEmail = "seed@test.local",
            CreatedAt = DateTime.UtcNow,
            PublishedAt = DateTime.UtcNow.AddMinutes(-1),
            Mode = TrainingMode.Competitive
        };
        db.Trainings.Add(training);
        await db.SaveChangesAsync();

        var questionIds = new int[3];
        var correctAnswerIds = new int[3];
        for (var i = 0; i < 3; i++)
        {
            var q = new Question { TrainingId = training.Id, Text = $"Q{i + 1}", DisplayOrder = i + 1 };
            db.Questions.Add(q);
            await db.SaveChangesAsync();
            questionIds[i] = q.Id;

            var correct = new Answer { QuestionId = q.Id, Text = "Correct", IsCorrect = true };
            var wrong = new Answer { QuestionId = q.Id, Text = "Wrong", IsCorrect = false };
            db.Answers.AddRange(correct, wrong);
            await db.SaveChangesAsync();
            correctAnswerIds[i] = correct.Id;
        }

        return (training.Id, questionIds, correctAnswerIds);
    }
}
