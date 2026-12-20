using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TrainingProject.Api.Controllers;
using TrainingProject.Contracts;
using TrainingProject.Domain.Services;

namespace TrainingProject.Api.Tests.Controllers;

public class AdminQuestionCrudTests
{
    private readonly FakeAdminService _service = new();
    private AdminController Sut() => new(_service);

    private static UpsertQuestionRequest ValidRequest() => new()
    {
        Text = "Q?",
        DisplayOrder = 1,
        Answers = new()
        {
            new UpsertAnswerRequest { Text = "A", IsCorrect = true },
            new UpsertAnswerRequest { Text = "B", IsCorrect = false }
        }
    };

    [Fact]
    public async Task AddQuestion_Valid_Returns201_WithBody()
    {
        _service.AddResult = new AdminQuestionViewModel { Id = 7, Text = "Q?" };

        var result = await Sut().AddQuestion(trainingId: 1, ValidRequest(), CancellationToken.None);

        var status = result.Should().BeOfType<ObjectResult>().Subject;
        status.StatusCode.Should().Be(StatusCodes.Status201Created);
        status.Value.Should().BeOfType<AdminQuestionViewModel>()
            .Which.Id.Should().Be(7);
        _service.AddCalls.Should().Be(1);
    }

    [Fact]
    public async Task AddQuestion_InvalidModelState_Returns400_WithoutCallingService()
    {
        var controller = Sut();
        controller.ModelState.AddModelError("Text", "required");

        var result = await controller.AddQuestion(1, ValidRequest(), CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
        _service.AddCalls.Should().Be(0);
    }

    [Fact]
    public async Task UpdateQuestion_ServiceReturnsNull_Returns404()
    {
        _service.UpdateResult = null;

        var result = await Sut().UpdateQuestion(1, 99, ValidRequest(), CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task UpdateQuestion_Valid_Returns200_WithBody()
    {
        _service.UpdateResult = new AdminQuestionViewModel { Id = 5, Text = "Updated" };

        var result = await Sut().UpdateQuestion(1, 5, ValidRequest(), CancellationToken.None);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeOfType<AdminQuestionViewModel>()
            .Which.Text.Should().Be("Updated");
    }

    [Fact]
    public async Task UpdateQuestion_InvalidModelState_Returns400_WithoutCallingService()
    {
        var controller = Sut();
        controller.ModelState.AddModelError("Answers", "required");

        var result = await controller.UpdateQuestion(1, 5, ValidRequest(), CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
        _service.UpdateCalls.Should().Be(0);
    }

    [Fact]
    public async Task DeleteQuestion_Existing_Returns204()
    {
        _service.DeleteResult = true;

        var result = await Sut().DeleteQuestion(1, 5, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteQuestion_NotFound_Returns404()
    {
        _service.DeleteResult = false;

        var result = await Sut().DeleteQuestion(1, 5, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
    }

    private sealed class FakeAdminService : IAdminTrainingService
    {
        public AdminQuestionViewModel AddResult { get; set; } = new();
        public AdminQuestionViewModel? UpdateResult { get; set; }
        public bool DeleteResult { get; set; }

        public int AddCalls { get; private set; }
        public int UpdateCalls { get; private set; }

        public Task<AdminQuestionViewModel> AddQuestionAsync(int trainingId, UpsertQuestionRequest request, CancellationToken ct = default)
        {
            AddCalls++;
            return Task.FromResult(AddResult);
        }

        public Task<AdminQuestionViewModel?> UpdateQuestionAsync(int questionId, UpsertQuestionRequest request, CancellationToken ct = default)
        {
            UpdateCalls++;
            return Task.FromResult(UpdateResult);
        }

        public Task<bool> DeleteQuestionAsync(int questionId, CancellationToken ct = default)
            => Task.FromResult(DeleteResult);

        public Task<PagedResult<AdminTrainingListViewModel>> GetAllTrainingsAsync(int page = 1, int pageSize = 20, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<AdminTrainingDetailViewModel?> GetTrainingDetailAsync(int id, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<AdminTrainingDetailViewModel> CreateTrainingAsync(CreateTrainingRequest request, string userId, string userEmail, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<AdminTrainingDetailViewModel?> UpdateTrainingAsync(int id, UpdateTrainingRequest request, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<bool> DeleteTrainingAsync(int id, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<SurveyResultsViewModel?> GetSurveyResultsAsync(int id, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<TrainingResultsViewModel?> GetTrainingResultsAsync(int id, CancellationToken ct = default)
            => throw new NotImplementedException();
    }
}
