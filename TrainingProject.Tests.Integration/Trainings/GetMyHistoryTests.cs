using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TrainingProject.Contracts;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

[Collection("TrainingTests")]
public class GetMyHistoryTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task GetMyHistory_AuthenticatedUser_Returns200WithSeededAttempt()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync("/api/trainings/my-history");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var history = await response.Content.ReadFromJsonAsync<List<UserAttemptHistoryViewModel>>();
        history.Should().NotBeNull();
        history!.Should().ContainSingle(h => h.AttemptId == Seed.CompletedAttemptId);
    }

    [Fact]
    public async Task GetMyHistory_NoAuth_Returns401()
    {
        var response = await Client.GetAsync("/api/trainings/my-history");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetMyHistory_FreshUser_ReturnsEmptyList()
    {
        var client = await CreateFreshUserClientAsync();
        var response = await client.GetAsync("/api/trainings/my-history");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var history = await response.Content.ReadFromJsonAsync<List<UserAttemptHistoryViewModel>>();
        history.Should().BeEmpty();
    }
}
