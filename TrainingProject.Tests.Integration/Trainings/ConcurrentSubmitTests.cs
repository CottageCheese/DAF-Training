using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

[Collection("TrainingTests")]
public class ConcurrentSubmitTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task SubmitAttempt_FiredTwiceConcurrently_PersistsSingleCompletion()
    {
        var client = await CreateFreshUserClientAsync();
        var startResponse = await client.PostAsync($"/api/trainings/{Seed.PublishedTrainingId}/start", null);
        startResponse.EnsureSuccessStatusCode();
        var model = await startResponse.Content.ReadFromJsonAsync<TakeTrainingViewModel>();
        var attemptId = model!.AttemptId;

        var selections = Seed.QuestionIds
            .Zip(Seed.CorrectAnswerIds, (qId, aId) => new { questionId = qId, selectedAnswerId = aId })
            .ToList();

        var url = $"/api/trainings/attempts/{attemptId}/submit";
        var first = client.PostAsJsonAsync(url, selections);
        var second = client.PostAsJsonAsync(url, selections);
        var responses = await Task.WhenAll(first, second);

        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var notFoundCount = responses.Count(r => r.StatusCode == HttpStatusCode.NotFound);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var attempt = await db.TrainingAttempts.AsNoTracking().SingleAsync(a => a.Id == attemptId);
        attempt.CompletedAt.Should().NotBeNull();

        // Guard against duplicate answer rows — one per question, no more.
        var answerCount = await db.TrainingAttemptAnswers.AsNoTracking()
            .CountAsync(a => a.AttemptId == attemptId);

        var statuses = string.Join(",", responses.Select(r => (int)r.StatusCode));
        okCount.Should().Be(1,
            $"exactly one submit must win; statuses=[{statuses}] answer rows={answerCount}");
        notFoundCount.Should().Be(1,
            $"the loser should 404; statuses=[{statuses}] answer rows={answerCount}");
        answerCount.Should().Be(Seed.QuestionIds.Count());
    }
}
