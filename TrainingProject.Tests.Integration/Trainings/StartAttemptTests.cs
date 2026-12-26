using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using TrainingProject.Contracts;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

[Collection("TrainingTests")]
public class StartAttemptTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };


    [Fact]
    public async Task StartAttempt_PublishedTraining_Returns200WithViewModel()
    {
        var client = await CreateFreshUserClientAsync();
        var response = await client.PostAsync($"/api/trainings/{Seed.PublishedTrainingId}/start", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var model = await response.Content.ReadFromJsonAsync<TakeTrainingViewModel>();
        model!.AttemptId.Should().BeGreaterThan(0);
        model.TrainingId.Should().Be(Seed.PublishedTrainingId);
        model.TrainingTitle.Should().Be(Seed.PublishedTrainingTitle);
        model.TotalQuestions.Should().Be(3);
        model.Questions.Should().HaveCount(3);
    }

    [Fact]
    public async Task StartAttempt_EachQuestionHasAnswers_IsCorrectNotExposed()
    {
        var client = await CreateFreshUserClientAsync();
        var response = await client.PostAsync($"/api/trainings/{Seed.PublishedTrainingId}/start", null);

        var raw = await response.Content.ReadAsStringAsync();
        var model = JsonSerializer.Deserialize<TakeTrainingViewModel>(raw, JsonOptions);

        foreach (var question in model!.Questions) question.Answers.Should().HaveCountGreaterThanOrEqualTo(2);

        // Confirm IsCorrect is NOT present in the raw JSON response
        raw.Should().NotContain("\"isCorrect\"", "isCorrect must not be exposed to users");
    }

    [Fact]
    public async Task StartAttempt_DraftTraining_Returns404()
    {
        var client = await CreateUserClientAsync();
        var response = await client.PostAsync($"/api/trainings/{Seed.DraftTrainingId}/start", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StartAttempt_NonExistentTraining_Returns404()
    {
        var client = await CreateUserClientAsync();
        var response = await client.PostAsync("/api/trainings/999999/start", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StartAttempt_NoAuth_Returns401()
    {
        var response = await Client.PostAsync($"/api/trainings/{Seed.PublishedTrainingId}/start", null);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
