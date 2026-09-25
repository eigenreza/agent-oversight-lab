using Oversight.Systems.Contracts;

namespace Oversight.Tools.Systems;

/// <summary>An error returned by an enterprise system, carried as a value instead of an exception.</summary>
public sealed record SystemsError(int Status, string Title, string? Detail)
{
    public override string ToString() => Detail is null ? $"{Status} {Title}" : $"{Status} {Title}: {Detail}";
}

/// <summary>Typed result of a call to an enterprise system: either a value or an error, never both.</summary>
public sealed record SystemsResult<T>
{
    private SystemsResult(T? value, SystemsError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public SystemsError? Error { get; }

    public bool IsSuccess => Error is null;

    public static SystemsResult<T> Ok(T value) => new(value, null);

    public static SystemsResult<T> Fail(SystemsError error) => new(default, error);

    public static SystemsResult<T> Fail(int status, string title, string? detail = null) => new(default, new SystemsError(status, title, detail));
}

/// <summary>
/// The port through which tools reach the enterprise systems. The HTTP adapter talks to the mock API;
/// tests substitute a fake. Write calls take the idempotency key that makes retries safe.
/// </summary>
public interface ISystemsClient
{
    Task<SystemsResult<IReadOnlyList<SiteDto>>> ListSitesAsync(CancellationToken cancellationToken = default);

    Task<SystemsResult<IReadOnlyList<AssetSearchResult>>> SearchAssetsAsync(string? query, string? siteId, CancellationToken cancellationToken = default);

    Task<SystemsResult<AssetDto>> GetAssetAsync(string assetId, CancellationToken cancellationToken = default);

    Task<SystemsResult<IReadOnlyList<CaseDto>>> FindCasesAsync(string? assetId, string? siteId, string? status, CancellationToken cancellationToken = default);

    Task<SystemsResult<CaseDto>> GetCaseAsync(string caseId, CancellationToken cancellationToken = default);

    Task<SystemsResult<IReadOnlyList<PartSearchResult>>> SearchPartsAsync(string? query, string? category, CancellationToken cancellationToken = default);

    Task<SystemsResult<PartDto>> GetPartAsync(string partId, CancellationToken cancellationToken = default);

    Task<SystemsResult<IReadOnlyList<ContactDto>>> FindContactsAsync(string? email, string? siteId, CancellationToken cancellationToken = default);

    Task<SystemsResult<IReadOnlyList<ProcedureSearchResult>>> SearchProceduresAsync(string? query, int top, CancellationToken cancellationToken = default);

    Task<SystemsResult<ProcedureDto>> GetProcedureAsync(string sectionId, CancellationToken cancellationToken = default);

    Task<SystemsResult<CaseDto>> CreateCaseAsync(CreateCaseRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<CaseNoteDto>> AddCaseNoteAsync(string caseId, AddCaseNoteRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<CaseDto>> SetPriorityAsync(string caseId, SetPriorityRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<CostEstimateDto>> RecordCostEstimateAsync(string caseId, RecordCostEstimateRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<InspectionDto>> RequestInspectionAsync(RequestInspectionRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<OrderDto>> PlaceOrderAsync(PlaceOrderRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<MailDto>> SendMailAsync(SendMailRequest request, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<SystemsResult<NotificationDto>> NotifyDutyManagerAsync(NotifyDutyManagerRequest request, string idempotencyKey, CancellationToken cancellationToken = default);
}
