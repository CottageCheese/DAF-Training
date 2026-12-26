using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TrainingProject.Contracts;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

[Collection("TrainingTests")]
public class GetTrainingsTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task GetTrainings_Authenticated_Returns200WithList()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync("/api/trainings");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var trainings = await response.Content.ReadFromJsonAsync<List<TrainingListViewModel>>();
        trainings.Should().NotBeNull();
        trainings.Should().Contain(q => q.Id == Seed.PublishedTrainingId);
    }

    [Fact]
    public async Task GetTrainings_DoesNotReturnDraftTraining()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync("/api/trainings");

        var trainings = await response.Content.ReadFromJsonAsync<List<TrainingListViewModel>>();
        trainings.Should().NotContain(q => q.Id == Seed.DraftTrainingId);
    }

    [Fact]
    public async Task GetTrainings_NoAuth_Returns401()
    {
        var response = await Client.GetAsync("/api/trainings");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetTrainings_ResponseShape_HasAllRequiredFields()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync("/api/trainings");

        var trainings = await response.Content.ReadFromJsonAsync<List<TrainingListViewModel>>();
        var training = trainings!.First(q => q.Id == Seed.PublishedTrainingId);

        training.Title.Should().Be(Seed.PublishedTrainingTitle);
        training.QuestionCount.Should().Be(3);
        training.CreatedAt.Should().NotBe(default);
    }
}
