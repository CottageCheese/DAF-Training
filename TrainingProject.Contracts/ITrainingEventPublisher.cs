namespace TrainingProject.Contracts;

public interface ITrainingEventPublisher
{
    Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default);
}
