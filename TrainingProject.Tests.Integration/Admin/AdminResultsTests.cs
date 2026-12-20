using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

[Collection("AdminTests")]
public class AdminResultsTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    private async Task<int> CreateTrainingAsync(HttpClient client, TrainingMode mode)
    {
        var response = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = $"Results Test {Guid.NewGuid():N}",
            description = "For results endpoint coverage",
            passingScorePercent = 70
        });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();
        var id = created!.Id;

        // API forces Training mode on create; mutate directly for mode-specific coverage.
        if (mode != TrainingMode.Training)
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var entity = await db.Trainings.FindAsync(id);
            entity!.Mode = mode;
            await db.SaveChangesAsync();
        }

        return id;
    }

    [Fact]
    public async Task GetSurveyResults_SurveyModeTraining_Returns200()
    {
        var client = await CreateAdminClientAsync();
        var id = await CreateTrainingAsync(client, TrainingMode.Survey);

        var response = await client.GetAsync($"/api/admin/trainings/{id}/survey-results");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var results = await response.Content.ReadFromJsonAsync<SurveyResultsViewModel>();
        results!.TrainingId.Should().Be(id);
        results.ResponseCount.Should().Be(0);
    }

    [Fact]
    public async Task GetSurveyResults_NonSurveyTraining_Returns404()
    {
        // Seeded published training is Training mode — survey endpoint should 404
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}/survey-results");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetSurveyResults_NonExistentTraining_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync("/api/admin/trainings/999999/survey-results");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetSurveyResults_RegularUser_Returns403()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}/survey-results");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetTrainingResults_TrainingModeTraining_Returns200()
    {
        var client = await CreateAdminClientAsync();
        var id = await CreateTrainingAsync(client, TrainingMode.Training);

        var response = await client.GetAsync($"/api/admin/trainings/{id}/training-results");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var results = await response.Content.ReadFromJsonAsync<TrainingResultsViewModel>();
        results!.TrainingId.Should().Be(id);
        results.PassingScorePercent.Should().Be(70);
        results.TotalAttempts.Should().Be(0);
    }

    [Fact]
    public async Task GetTrainingResults_NonTrainingModeTraining_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var surveyId = await CreateTrainingAsync(client, TrainingMode.Survey);

        var response = await client.GetAsync($"/api/admin/trainings/{surveyId}/training-results");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetTrainingResults_NonExistentTraining_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync("/api/admin/trainings/999999/training-results");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetTrainingResults_RegularUser_Returns403()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}/training-results");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
