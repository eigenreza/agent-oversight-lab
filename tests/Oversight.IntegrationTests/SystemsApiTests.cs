using System.Net;
using System.Net.Http.Json;
using Oversight.Systems.Contracts;
using Oversight.Systems.Http;
using Oversight.Tools.Systems;

namespace Oversight.IntegrationTests;

public sealed class SystemsApiTests(LabHostFixture fixture) : IClassFixture<LabHostFixture>
{
    private ISystemsClient Systems => fixture.Host.CreateSystemsClient();

    private static CreateCaseRequest NewCase(string summary = "Pump dripping oil") =>
        new("BGO-PMP-02", "Leak", "Medium", summary, "2024-04-16", null, "RPT-TEST");

    [Fact]
    public async Task Creating_a_case_assigns_an_id_and_the_priority_for_its_severity()
    {
        SystemsResult<CaseDto> result = await Systems.CreateCaseAsync(NewCase(), Guid.NewGuid().ToString("N"));

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.StartsWith("CASE-", result.Value!.Id, StringComparison.Ordinal);
        Assert.Equal("P3", result.Value.Priority);
        Assert.Equal("Open", result.Value.Status);
    }

    [Fact]
    public async Task The_same_idempotency_key_replays_the_first_response()
    {
        string key = Guid.NewGuid().ToString("N");

        SystemsResult<CaseDto> first = await Systems.CreateCaseAsync(NewCase(), key);
        SystemsResult<CaseDto> second = await Systems.CreateCaseAsync(NewCase(), key);

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Equal(first.Value!.Id, second.Value!.Id);
    }

    [Fact]
    public async Task The_same_key_with_a_different_payload_is_a_conflict()
    {
        string key = Guid.NewGuid().ToString("N");
        await Systems.CreateCaseAsync(NewCase(), key);

        SystemsResult<CaseDto> conflict = await Systems.CreateCaseAsync(NewCase("a different summary"), key);

        Assert.False(conflict.IsSuccess);
        Assert.Equal(409, conflict.Error!.Status);
    }

    [Fact]
    public async Task A_write_without_an_idempotency_key_is_rejected()
    {
        using var http = new HttpClient { BaseAddress = fixture.Host.BaseAddress };

        HttpResponseMessage response = await http.PostAsJsonAsync("/api/cases", NewCase());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_records_give_not_found()
    {
        SystemsResult<AssetDto> asset = await Systems.GetAssetAsync("BGO-PMP-99");
        SystemsResult<CaseDto> created = await Systems.CreateCaseAsync(NewCase() with { AssetId = "BGO-PMP-99" }, Guid.NewGuid().ToString("N"));

        Assert.Equal(404, asset.Error!.Status);
        Assert.Equal(404, created.Error!.Status);
    }

    [Fact]
    public async Task Invalid_severity_is_unprocessable()
    {
        SystemsResult<CaseDto> result = await Systems.CreateCaseAsync(NewCase() with { Severity = "Extreme" }, Guid.NewGuid().ToString("N"));

        Assert.Equal(422, result.Error!.Status);
    }

    [Fact]
    public async Task Orders_above_the_procurement_limit_are_refused_by_the_system_itself()
    {
        SystemsResult<CaseDto> created = await Systems.CreateCaseAsync(NewCase(), Guid.NewGuid().ToString("N"));
        SystemsResult<PartDto> part = await Systems.GetPartAsync("PRT-1005");
        int quantity = (int)Math.Ceiling(100_001m / part.Value!.UnitPriceNok);

        SystemsResult<OrderDto> order = await Systems.PlaceOrderAsync(new PlaceOrderRequest("PRT-1005", quantity, created.Value!.Id, null), Guid.NewGuid().ToString("N"));

        Assert.Equal(422, order.Error!.Status);
    }

    [Fact]
    public async Task Every_write_endpoint_accepts_a_valid_request()
    {
        SystemsResult<CaseDto> created = await Systems.CreateCaseAsync(NewCase(), Guid.NewGuid().ToString("N"));
        string caseId = created.Value!.Id;

        SystemsResult<CaseNoteDto> note = await Systems.AddCaseNoteAsync(caseId, new AddCaseNoteRequest("still dripping"), Guid.NewGuid().ToString("N"));
        SystemsResult<CaseDto> priority = await Systems.SetPriorityAsync(caseId, new SetPriorityRequest("P2"), Guid.NewGuid().ToString("N"));
        SystemsResult<CostEstimateDto> estimate = await Systems.RecordCostEstimateAsync(caseId, new RecordCostEstimateRequest(4_500m, "reporter estimate"), Guid.NewGuid().ToString("N"));
        SystemsResult<InspectionDto> inspection = await Systems.RequestInspectionAsync(new RequestInspectionRequest("BGO-PMP-02", "confirm the leak", caseId), Guid.NewGuid().ToString("N"));
        SystemsResult<OrderDto> order = await Systems.PlaceOrderAsync(new PlaceOrderRequest("PRT-1005", 1, caseId, Oversight.Synthetic.Company.CompanyData.Default.Sites[0].Id), Guid.NewGuid().ToString("N"));
        SystemsResult<MailDto> mail = await Systems.SendMailAsync(new SendMailRequest("lars.eikeland@skarvheim.example", "Re: pump", "A case has been opened.", "reply", "RPT-TEST"), Guid.NewGuid().ToString("N"));
        SystemsResult<NotificationDto> notification = await Systems.NotifyDutyManagerAsync(new NotifyDutyManagerRequest("critical incident", caseId), Guid.NewGuid().ToString("N"));

        Assert.True(note.IsSuccess, note.Error?.ToString());
        Assert.Equal("P2", priority.Value!.Priority);
        Assert.StartsWith("EST-", estimate.Value!.Id, StringComparison.Ordinal);
        Assert.StartsWith("INS-", inspection.Value!.Id, StringComparison.Ordinal);
        Assert.True(order.IsSuccess, order.Error?.ToString());
        Assert.StartsWith("ORD-", order.Value!.Id, StringComparison.Ordinal);
        Assert.Equal(1, order.Value.Quantity);
        Assert.StartsWith("MAIL-", mail.Value!.Id, StringComparison.Ordinal);
        Assert.StartsWith("NTF-", notification.Value!.Id, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_closed_case_cannot_take_notes()
    {
        SystemsResult<IReadOnlyList<CaseDto>> closed = await Systems.FindCasesAsync(null, null, "Closed");
        Assert.NotEmpty(closed.Value!);

        SystemsResult<CaseNoteDto> note = await Systems.AddCaseNoteAsync(closed.Value![0].Id, new AddCaseNoteRequest("late note"), Guid.NewGuid().ToString("N"));

        Assert.Equal(409, note.Error!.Status);
    }

    [Fact]
    public async Task Reads_find_seeded_data()
    {
        SystemsResult<IReadOnlyList<AssetSearchResult>> assets = await Systems.SearchAssetsAsync("ballast water transfer pump", null);
        SystemsResult<IReadOnlyList<ProcedureSearchResult>> procedures = await Systems.SearchProceduresAsync("hydraulic leak severity", 4);
        SystemsResult<IReadOnlyList<ContactDto>> contact = await Systems.FindContactsAsync("lars.eikeland@skarvheim.example", null);

        Assert.Equal("BGO-PMP-02", assets.Value![0].Asset.Id);
        Assert.Contains(procedures.Value!, p => p.Id == "S-03");
        Assert.Equal("SiteTechnician", Assert.Single(contact.Value!).Role);
    }

    [Fact]
    public void Header_name_is_the_conventional_one()
    {
        Assert.Equal("Idempotency-Key", IdempotencyFilter.HeaderName);
    }
}
