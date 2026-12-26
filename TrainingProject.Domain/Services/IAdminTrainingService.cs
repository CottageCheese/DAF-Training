using TrainingProject.Contracts;

namespace TrainingProject.Domain.Services;

public interface IAdminTrainingService
{
    Task<PagedResult<AdminTrainingListViewModel>> GetAllTrainingsAsync(int page = 1, int pageSize = 20,
        CancellationToken ct = default);

    Task<AdminTrainingDetailViewModel?> GetTrainingDetailAsync(int trainingId, CancellationToken ct = default);

    Task<AdminTrainingDetailViewModel> CreateTrainingAsync(CreateTrainingRequest request, string userId, string userEmail,
        CancellationToken ct = default);

    Task<AdminTrainingDetailViewModel?> UpdateTrainingAsync(int trainingId, UpdateTrainingRequest request,
        CancellationToken ct = default);

    Task<bool> DeleteTrainingAsync(int trainingId, CancellationToken ct = default);

    Task<AdminQuestionViewModel> AddQuestionAsync(int trainingId, UpsertQuestionRequest request,
        CancellationToken ct = default);

    Task<AdminQuestionViewModel?> UpdateQuestionAsync(int questionId, UpsertQuestionRequest request,
        CancellationToken ct = default);

    Task<bool> DeleteQuestionAsync(int questionId, CancellationToken ct = default);

    Task<SurveyResultsViewModel?> GetSurveyResultsAsync(int trainingId, CancellationToken ct = default);

    Task<TrainingResultsViewModel?> GetTrainingResultsAsync(int trainingId, CancellationToken ct = default);
}
