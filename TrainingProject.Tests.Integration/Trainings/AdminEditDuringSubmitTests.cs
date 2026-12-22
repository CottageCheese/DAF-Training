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
public class AdminEditDuringSubmitTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task SubmitAttempt_AfterAdminReplacedAnswers_Returns400AndReleasesClaim()
    {
        var user = await CreateFreshUserClientAsync();
        var admin = await CreateAdminClientAsync();

        var start = await user.PostAsync($"/api/trainings/{Seed.PublishedTrainingId}/start", null);
        start.EnsureSuccessStatusCode();
        var model = await start.Content.ReadFromJsonAsync<TakeTrainingViewModel>();
        var attemptId = model!.AttemptId;

        var staleSelections = Seed.QuestionIds
            .Zip(Seed.CorrectAnswerIds, (qId, aId) => new { questionId = qId, selectedAnswerId = aId })
            .ToList();

        // Admin replaces answers for each question — stale SelectedAnswerIds now orphaned.
        foreach (var qId in Seed.QuestionIds)
        {
            var edit = await admin.PutAsJsonAsync(
                $"/api/admin/trainings/{Seed.PublishedTrainingId}/questions/{qId}",
                new
                {
                    text = "Revised",
                    displayOrder = 1,
                    answers = new[]
                    {
                        new { text = "New correct", isCorrect = true },
                        new { text = "New wrong", isCorrect = false }
                    }
                });
            edit.EnsureSuccessStatusCode();
        }

        var submit = await user.PostAsJsonAsync(
            $"/api/trainings/attempts/{attemptId}/submit", staleSelections);

        submit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await submit.Content.ReadAsStringAsync();
        body.Should().Contain("modified");

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var attempt = await db.TrainingAttempts.AsNoTracking().SingleAsync(a => a.Id == attemptId);
        attempt.CompletedAt.Should().BeNull("claim must be released so the user can restart");
        attempt.Score.Should().Be(0);

        var answerRows = await db.TrainingAttemptAnswers.AsNoTracking()
            .CountAsync(a => a.AttemptId == attemptId);
        answerRows.Should().Be(0, "no partial answer rows should persist");
    }
}
