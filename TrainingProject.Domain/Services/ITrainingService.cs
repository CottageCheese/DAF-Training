using TrainingProject.Contracts;

namespace TrainingProject.Domain.Services;

public interface ITrainingService
{
    Task<List<TrainingListViewModel>> GetActiveTrainingsAsync(CancellationToken ct = default);

    Task<List<TrainingListViewModel>> GetActiveTrainingsForUserAsync(string userId, CancellationToken ct = default);
    Task<TakeTrainingViewModel?> StartAttemptAsync(int trainingId, string userId, CancellationToken ct = default);

    Task<TrainingResultViewModel?> SubmitAttemptAsync(SubmitTrainingViewModel submission, string userId,
        CancellationToken ct = default);

    Task<TrainingResultViewModel?> GetResultAsync(int attemptId, string userId, CancellationToken ct = default);
    Task<List<UserAttemptHistoryViewModel>> GetUserAttemptHistoryAsync(string userId, CancellationToken ct = default);
}
