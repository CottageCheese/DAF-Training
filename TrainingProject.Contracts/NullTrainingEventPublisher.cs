namespace TrainingProject.Contracts;

public sealed class NullTrainingEventPublisher : ITrainingEventPublisher
{
    public Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
    {
        return Task.CompletedTask;
    }
}
