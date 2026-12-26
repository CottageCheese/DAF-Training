using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;
using TrainingProject.Domain.Services;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

[Collection("AdminTests")]
public class AdminTrainingCrudTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    private async Task EvictTrainingCacheAsync()
    {
        var cache = Factory.Services.GetRequiredService<IDistributedCache>();
        await cache.RemoveAsync(TrainingService.ActiveTrainingsCacheKey);
    }

    [Fact]
    public async Task GetAllTrainings_Admin_Returns200WithDraftsAndPublished()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync("/api/admin/trainings");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var paged = await response.Content.ReadFromJsonAsync<PagedResult<AdminTrainingListViewModel>>();
        paged!.Items.Should().Contain(q => q.Id == Seed.PublishedTrainingId);
        paged.Items.Should().Contain(q => q.Id == Seed.DraftTrainingId);
    }

    [Fact]
    public async Task GetAllTrainings_RegularUser_Returns403()
    {
        var client = await CreateUserClientAsync();
        var response = await client.GetAsync("/api/admin/trainings");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetAllTrainings_NoAuth_Returns401()
    {
        var response = await Client.GetAsync("/api/admin/trainings");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetTraining_ExistingId_Returns200WithQuestionsAndAnswers()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var training = await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();
        training!.Id.Should().Be(Seed.PublishedTrainingId);
        training.Questions.Should().HaveCount(3);
        training.Questions.All(q => q.Answers.Count > 0).Should().BeTrue();
        // Admin view exposes IsCorrect
        training.Questions.SelectMany(q => q.Answers).Any(a => a.IsCorrect).Should().BeTrue();
    }

    [Fact]
    public async Task GetTraining_NonExistentId_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.GetAsync("/api/admin/trainings/999999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateTraining_ValidRequest_Returns201WithId()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = "New Admin Training",
            description = "Created in test",
            mode = TrainingMode.Training,
            passingScorePercent = 70
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var training = await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();
        training!.Id.Should().BeGreaterThan(0);
        training.IsPublished.Should().BeFalse();
    }

    [Fact]
    public async Task CreateTraining_MissingTitle_Returns400()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = "",
            description = "No title"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateTraining_TitleTooLong_Returns400()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = new string('A', 201),
            description = "Title too long"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateTraining_SetPublishedAt_IsPublishedTrue()
    {
        // Create a fresh training first
        var client = await CreateAdminClientAsync();
        var createResponse = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = "To Publish",
            description = "Will be published",
            mode = TrainingMode.Training,
            passingScorePercent = 70
        });
        var created = await createResponse.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();

        await EvictTrainingCacheAsync();

        var updateResponse = await client.PutAsJsonAsync($"/api/admin/trainings/{created!.Id}", new
        {
            title = "To Publish",
            mode = TrainingMode.Training,
            passingScorePercent = 70,
            publishedAt = DateTime.UtcNow.AddHours(-1).ToString("o")
        });

        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResponse.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();
        updated!.IsPublished.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateTraining_ClearPublishedAt_IsPublishedFalse()
    {
        var client = await CreateAdminClientAsync();
        // Start with the already-published training — update to set publishedAt null
        var updateResponse = await client.PutAsJsonAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}", new
        {
            title = Seed.PublishedTrainingTitle,
            mode = TrainingMode.Training,
            passingScorePercent = 70,
            publishedAt = (string?)null
        });

        await EvictTrainingCacheAsync();

        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResponse.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();
        updated!.IsPublished.Should().BeFalse();

        // Restore for other tests
        await client.PutAsJsonAsync($"/api/admin/trainings/{Seed.PublishedTrainingId}", new
        {
            title = Seed.PublishedTrainingTitle,
            mode = TrainingMode.Training,
            passingScorePercent = 70,
            publishedAt = DateTime.UtcNow.AddHours(-1).ToString("o")
        });
        await EvictTrainingCacheAsync();
    }

    [Fact]
    public async Task UpdateTraining_NonExistentId_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.PutAsJsonAsync("/api/admin/trainings/999999", new
        {
            title = "Ghost Training"
        });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteTraining_ExistingId_Returns204()
    {
        var client = await CreateAdminClientAsync();

        // Create a training to delete
        var createResponse = await client.PostAsJsonAsync("/api/admin/trainings", new
        {
            title = "To Delete",
            description = "Will be deleted",
            mode = TrainingMode.Training,
            passingScorePercent = 70
        });
        var created = await createResponse.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>();

        var deleteResponse = await client.DeleteAsync($"/api/admin/trainings/{created!.Id}");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Subsequent GET returns 404
        var getResponse = await client.GetAsync($"/api/admin/trainings/{created.Id}");
        getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteTraining_NonExistentId_Returns404()
    {
        var client = await CreateAdminClientAsync();
        var response = await client.DeleteAsync("/api/admin/trainings/999999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
