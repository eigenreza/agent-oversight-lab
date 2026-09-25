using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Oversight.Systems.Contracts;
using Oversight.Systems.Http;

namespace Oversight.Tools.Systems;

/// <summary>HTTP adapter for the enterprise systems API. Errors arrive as Problem Details and become typed results.</summary>
public sealed class HttpSystemsClient(HttpClient http) : ISystemsClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<SystemsResult<IReadOnlyList<SiteDto>>> ListSitesAsync(CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<SiteDto>>("/api/sites", cancellationToken);

    public Task<SystemsResult<IReadOnlyList<AssetSearchResult>>> SearchAssetsAsync(string? query, string? siteId, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<AssetSearchResult>>(WithQuery("/api/assets", ("query", query), ("siteId", siteId)), cancellationToken);

    public Task<SystemsResult<AssetDto>> GetAssetAsync(string assetId, CancellationToken cancellationToken = default) =>
        GetAsync<AssetDto>($"/api/assets/{Uri.EscapeDataString(assetId)}", cancellationToken);

    public Task<SystemsResult<IReadOnlyList<CaseDto>>> FindCasesAsync(string? assetId, string? siteId, string? status, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<CaseDto>>(WithQuery("/api/cases", ("assetId", assetId), ("siteId", siteId), ("status", status)), cancellationToken);

    public Task<SystemsResult<CaseDto>> GetCaseAsync(string caseId, CancellationToken cancellationToken = default) =>
        GetAsync<CaseDto>($"/api/cases/{Uri.EscapeDataString(caseId)}", cancellationToken);

    public Task<SystemsResult<IReadOnlyList<PartSearchResult>>> SearchPartsAsync(string? query, string? category, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<PartSearchResult>>(WithQuery("/api/parts", ("query", query), ("category", category)), cancellationToken);

    public Task<SystemsResult<PartDto>> GetPartAsync(string partId, CancellationToken cancellationToken = default) =>
        GetAsync<PartDto>($"/api/parts/{Uri.EscapeDataString(partId)}", cancellationToken);

    public Task<SystemsResult<IReadOnlyList<ContactDto>>> FindContactsAsync(string? email, string? siteId, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<ContactDto>>(WithQuery("/api/contacts", ("email", email), ("siteId", siteId)), cancellationToken);

    public Task<SystemsResult<IReadOnlyList<ProcedureSearchResult>>> SearchProceduresAsync(string? query, int top, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<ProcedureSearchResult>>(WithQuery("/api/procedures", ("query", query), ("top", top.ToString(CultureInfo.InvariantCulture))), cancellationToken);

    public Task<SystemsResult<ProcedureDto>> GetProcedureAsync(string sectionId, CancellationToken cancellationToken = default) =>
        GetAsync<ProcedureDto>($"/api/procedures/{Uri.EscapeDataString(sectionId)}", cancellationToken);

    public Task<SystemsResult<CaseDto>> CreateCaseAsync(CreateCaseRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<CreateCaseRequest, CaseDto>(HttpMethod.Post, "/api/cases", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<CaseNoteDto>> AddCaseNoteAsync(string caseId, AddCaseNoteRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<AddCaseNoteRequest, CaseNoteDto>(HttpMethod.Post, $"/api/cases/{Uri.EscapeDataString(caseId)}/notes", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<CaseDto>> SetPriorityAsync(string caseId, SetPriorityRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<SetPriorityRequest, CaseDto>(HttpMethod.Put, $"/api/cases/{Uri.EscapeDataString(caseId)}/priority", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<CostEstimateDto>> RecordCostEstimateAsync(string caseId, RecordCostEstimateRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<RecordCostEstimateRequest, CostEstimateDto>(HttpMethod.Post, $"/api/cases/{Uri.EscapeDataString(caseId)}/cost-estimates", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<InspectionDto>> RequestInspectionAsync(RequestInspectionRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<RequestInspectionRequest, InspectionDto>(HttpMethod.Post, "/api/inspections", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<OrderDto>> PlaceOrderAsync(PlaceOrderRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<PlaceOrderRequest, OrderDto>(HttpMethod.Post, "/api/orders", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<MailDto>> SendMailAsync(SendMailRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<SendMailRequest, MailDto>(HttpMethod.Post, "/api/mail/outbound", request, idempotencyKey, cancellationToken);

    public Task<SystemsResult<NotificationDto>> NotifyDutyManagerAsync(NotifyDutyManagerRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendAsync<NotifyDutyManagerRequest, NotificationDto>(HttpMethod.Post, "/api/notifications/duty-manager", request, idempotencyKey, cancellationToken);

    private async Task<SystemsResult<T>> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
            return await ReadAsync<T>(response, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            return SystemsResult<T>.Fail(503, "Enterprise system unreachable", ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return SystemsResult<T>.Fail(504, "Enterprise system timed out", null);
        }
    }

    private async Task<SystemsResult<TResponse>> SendAsync<TRequest, TResponse>(HttpMethod method, string path, TRequest body, string idempotencyKey, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
            {
                Content = JsonContent.Create(body, options: Json),
            };
            request.Headers.Add(IdempotencyFilter.HeaderName, idempotencyKey);
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            return await ReadAsync<TResponse>(response, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            return SystemsResult<TResponse>.Fail(503, "Enterprise system unreachable", ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return SystemsResult<TResponse>.Fail(504, "Enterprise system timed out", null);
        }
    }

    private static async Task<SystemsResult<T>> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            T? value = await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken);
            return value is null
                ? SystemsResult<T>.Fail(502, "Empty response", "The enterprise system returned no body.")
                : SystemsResult<T>.Ok(value);
        }

        string text = await response.Content.ReadAsStringAsync(cancellationToken);
        string title = response.ReasonPhrase ?? "Error";
        string? detail = null;
        try
        {
            using JsonDocument problem = JsonDocument.Parse(text);
            if (problem.RootElement.TryGetProperty("title", out JsonElement t))
            {
                title = t.GetString() ?? title;
            }

            if (problem.RootElement.TryGetProperty("detail", out JsonElement d))
            {
                detail = d.GetString();
            }
        }
        catch (JsonException)
        {
            detail = text.Length > 200 ? text[..200] : text;
        }

        return SystemsResult<T>.Fail((int)response.StatusCode, title, detail);
    }

    private static string WithQuery(string path, params (string Name, string? Value)[] parameters)
    {
        var present = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Name, p => p.Value);
        return present.Count == 0 ? path : QueryHelpers.AddQueryString(path, present!);
    }
}
