using TrainingProject.Contracts;
using TrainingProject.Web.Common.Services;

namespace TrainingProject.Web.Admin.Services;

/// <summary>API client for the admin site.</summary>
public interface IAdminApiClient : IAuthApiClient
{
    Task<PagedResult<AdminTrainingListViewModel>> GetAdminTrainingsAsync(int page = 1, int pageSize = 20);
    Task<AdminTrainingDetailViewModel?> GetAdminTrainingAsync(int id);
    Task<AdminTrainingDetailViewModel?> CreateTrainingAsync(CreateTrainingRequest request);
    Task<AdminTrainingDetailViewModel?> UpdateTrainingAsync(int id, UpdateTrainingRequest request);
    Task<bool> DeleteTrainingAsync(int id);

    Task<AdminQuestionViewModel?> AddQuestionAsync(int trainingId, string text, int displayOrder,
        List<(string Text, bool IsCorrect)> answers);

    Task<AdminQuestionViewModel?> UpdateQuestionAsync(int trainingId, int questionId, string text, int displayOrder,
        List<(string Text, bool IsCorrect)> answers);

    Task<bool> DeleteQuestionAsync(int trainingId, int questionId);

    Task<SurveyResultsViewModel?> GetSurveyResultsAsync(int trainingId);
    Task<TrainingResultsViewModel?> GetTrainingResultsAsync(int trainingId);

    Task<List<TrainingAuditLogViewModel>> GetTrainingAuditLogAsync(int take = 200);
    Task<List<AdminActionAuditViewModel>> GetAdminActionAuditLogAsync(int take = 200);
    Task<AdminActionAuditPageViewModel> GetAdminActionAuditPageAsync(int skip = 0, int take = 200);

    Task<MessagingHealthViewModel?> GetMessagingHealthAsync();
    Task<List<DlqMessageViewModel>> PeekDlqAsync(string subscription, int take = 20);
    Task<DlqReplayResult?> ReplayDlqAllAsync(string subscription);
    Task<DlqReplayResult?> ReplayDlqOneAsync(string subscription, long sequenceNumber);
    Task<bool> RetryOutboxRowAsync(int id);
    Task<bool> DiscardOutboxRowAsync(int id);
}
