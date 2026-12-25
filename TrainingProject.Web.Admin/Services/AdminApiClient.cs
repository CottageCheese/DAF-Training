using TrainingProject.Contracts;
using TrainingProject.Web.Common.Services;

namespace TrainingProject.Web.Admin.Services;

public class AdminApiClient(
    HttpClient http,
    ITokenStorageService tokenStorage,
    IHttpClientFactory httpClientFactory) : ApiClientBase(http, tokenStorage), IAdminApiClient
{
    // Separate un-resilient client for DLQ replay endpoints — the API caps
    // replay-all at 60s wall-clock, which exceeds StandardResilienceHandler's
    // 10s AttemptTimeout + 30s TotalRequestTimeout. Using the resilient primary
    // client would (a) time out at 10s and retry mid-run, inflating counters
    // and audit rows, and (b) hard-kill the caller at 30s before the API
    // finishes draining the DLQ. The long-poll client is registered with a
    // 90s Timeout and no retry/circuit-breaker.
    internal const string LongPollClientName = "admin-longpoll";
    private HttpClient LongPollClient => httpClientFactory.CreateClient(LongPollClientName);

    public async Task<PagedResult<AdminTrainingListViewModel>> GetAdminTrainingsAsync(int page = 1, int pageSize = 20)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/trainings?page={page}&pageSize={pageSize}");
        if (response is null || !response.IsSuccessStatusCode) return new PagedResult<AdminTrainingListViewModel>();
        return await response.Content.ReadFromJsonAsync<PagedResult<AdminTrainingListViewModel>>(JsonOpts)
               ?? new PagedResult<AdminTrainingListViewModel>();
    }

    public async Task<AdminTrainingDetailViewModel?> GetAdminTrainingAsync(int id)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/trainings/{id}");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>(JsonOpts);
    }

    public async Task<AdminTrainingDetailViewModel?> CreateTrainingAsync(CreateTrainingRequest request)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, "api/admin/trainings", request);
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>(JsonOpts);
    }

    public async Task<AdminTrainingDetailViewModel?> UpdateTrainingAsync(int id, UpdateTrainingRequest request)
    {
        var response = await SendWithAuthAsync(HttpMethod.Put, $"api/admin/trainings/{id}", request);
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<AdminTrainingDetailViewModel>(JsonOpts);
    }

    public async Task<bool> DeleteTrainingAsync(int id)
    {
        var response = await SendWithAuthAsync(HttpMethod.Delete, $"api/admin/trainings/{id}");
        return response?.IsSuccessStatusCode == true;
    }

    public async Task<AdminQuestionViewModel?> AddQuestionAsync(
        int trainingId, string text, int displayOrder, List<(string Text, bool IsCorrect)> answers)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, $"api/admin/trainings/{trainingId}/questions",
            new
            {
                text,
                displayOrder,
                answers = answers.Select(a => new { text = a.Text, isCorrect = a.IsCorrect }).ToList()
            });
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<AdminQuestionViewModel>(JsonOpts);
    }

    public async Task<AdminQuestionViewModel?> UpdateQuestionAsync(
        int trainingId, int questionId, string text, int displayOrder, List<(string Text, bool IsCorrect)> answers)
    {
        var response = await SendWithAuthAsync(HttpMethod.Put,
            $"api/admin/trainings/{trainingId}/questions/{questionId}",
            new
            {
                text,
                displayOrder,
                answers = answers.Select(a => new { text = a.Text, isCorrect = a.IsCorrect }).ToList()
            });
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<AdminQuestionViewModel>(JsonOpts);
    }

    public async Task<bool> DeleteQuestionAsync(int trainingId, int questionId)
    {
        var response = await SendWithAuthAsync(HttpMethod.Delete,
            $"api/admin/trainings/{trainingId}/questions/{questionId}");
        return response?.IsSuccessStatusCode == true;
    }

    public async Task<SurveyResultsViewModel?> GetSurveyResultsAsync(int trainingId)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/trainings/{trainingId}/survey-results");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<SurveyResultsViewModel>(JsonOpts);
    }

    public async Task<TrainingResultsViewModel?> GetTrainingResultsAsync(int trainingId)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/trainings/{trainingId}/training-results");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<TrainingResultsViewModel>(JsonOpts);
    }

    public async Task<TrainingAuditLogPageViewModel> GetTrainingAuditPageAsync(int skip = 0, int take = 200)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/audit/training?skip={skip}&take={take}");
        if (response is null || !response.IsSuccessStatusCode) return new TrainingAuditLogPageViewModel { Skip = skip, Take = take };
        var items = await response.Content.ReadFromJsonAsync<List<TrainingAuditLogViewModel>>(JsonOpts)
                    ?? new List<TrainingAuditLogViewModel>();
        return new TrainingAuditLogPageViewModel { Items = items, Total = ReadTotalCount(response), Skip = skip, Take = take };
    }

    public async Task<AdminActionAuditPageViewModel> GetAdminActionAuditPageAsync(int skip = 0, int take = 200)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, $"api/admin/audit/admin-actions?skip={skip}&take={take}");
        if (response is null || !response.IsSuccessStatusCode) return new AdminActionAuditPageViewModel { Skip = skip, Take = take };
        var items = await response.Content.ReadFromJsonAsync<List<AdminActionAuditViewModel>>(JsonOpts)
                    ?? new List<AdminActionAuditViewModel>();
        return new AdminActionAuditPageViewModel { Items = items, Total = ReadTotalCount(response), Skip = skip, Take = take };
    }

    private static int ReadTotalCount(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-Total-Count", out var values)
            && int.TryParse(values.FirstOrDefault(), out var parsed))
            return parsed;
        return 0;
    }

    public async Task<MessagingHealthViewModel?> GetMessagingHealthAsync()
    {
        var response = await SendWithAuthAsync(HttpMethod.Get, "api/admin/messaging/stats");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<MessagingHealthViewModel>(JsonOpts);
    }

    public async Task<List<DlqMessageViewModel>> PeekDlqAsync(string subscription, int take = 20)
    {
        var response = await SendWithAuthAsync(HttpMethod.Get,
            $"api/admin/messaging/dlq/{Uri.EscapeDataString(subscription)}?take={take}");
        if (response is null || !response.IsSuccessStatusCode) return new List<DlqMessageViewModel>();
        return await response.Content.ReadFromJsonAsync<List<DlqMessageViewModel>>(JsonOpts)
               ?? new List<DlqMessageViewModel>();
    }

    public async Task<DlqReplayResult?> ReplayDlqAllAsync(string subscription)
    {
        var response = await SendWithAuthAsync(LongPollClient, HttpMethod.Post,
            $"api/admin/messaging/dlq/{Uri.EscapeDataString(subscription)}/replay-all");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<DlqReplayResult>(JsonOpts);
    }

    public async Task<DlqReplayResult?> ReplayDlqOneAsync(string subscription, long sequenceNumber)
    {
        var response = await SendWithAuthAsync(LongPollClient, HttpMethod.Post,
            $"api/admin/messaging/dlq/{Uri.EscapeDataString(subscription)}/replay/{sequenceNumber}");
        if (response is null || !response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<DlqReplayResult>(JsonOpts);
    }

    public async Task<bool> RetryOutboxRowAsync(int id)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, $"api/admin/messaging/outbox/{id}/retry");
        return response?.IsSuccessStatusCode == true;
    }

    public async Task<bool> DiscardOutboxRowAsync(int id)
    {
        var response = await SendWithAuthAsync(HttpMethod.Post, $"api/admin/messaging/outbox/{id}/discard");
        return response?.IsSuccessStatusCode == true;
    }
}
