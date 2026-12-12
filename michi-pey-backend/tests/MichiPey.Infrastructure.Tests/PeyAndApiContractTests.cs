using System.Text.Json;
using MichiPey.Api.Contracts;
using MichiPey.Api.Infrastructure;
using MichiPey.Api.Realtime;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Domain.Common;
using MichiPey.Infrastructure.Pey;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace MichiPey.Infrastructure.Tests;

public sealed class PeyClientTests : IDisposable
{
    private readonly WireMockServer _server = WireMockServer.Start();

    public void Dispose() => _server.Dispose();

    private PeyClient Client() => new(
        new HttpClient { BaseAddress = new Uri(_server.Url + "/"), Timeout = TimeSpan.FromSeconds(5) },
        Options.Create(new PeyOptions { ApiKey = "test-api-key" }), NullLogger<PeyClient>.Instance);

    [Fact]
    public async Task Create_qr_sends_the_documented_body_and_bearer_key()
    {
        _server.Given(Request.Create().WithPath("/codi/qr").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(201).WithBody("""{"id":"35a13c183a","qrString":"{\"TYP\":19}","qrImage":null}"""));

        var created = await Client().CreateCodiQrAsync(
            new PeyCreateQrRequest(333.34m, "Mesa 4 (1/3)", 1200, "42", "01JBAVWE4NS5TGXHWGMX3KH23Q", new Dictionary<string, string> { ["billId"] = "b" }),
            TestContext.Current.CancellationToken);

        created.ShouldBe(new PeyCreatedQr("35a13c183a", "{\"TYP\":19}"));
        var request = _server.LogEntries.Single().RequestMessage!;
        request.Headers!["Authorization"]!.Single().ShouldBe("Bearer test-api-key");
        using var body = JsonDocument.Parse(request.Body!);
        body.RootElement.GetProperty("amount").GetDecimal().ShouldBe(333.34m);
        body.RootElement.GetProperty("expiration").GetInt32().ShouldBe(1200);
        body.RootElement.GetProperty("numRef").GetString().ShouldBe("42");
        body.RootElement.GetProperty("bankAccountId").GetString().ShouldBe("01JBAVWE4NS5TGXHWGMX3KH23Q");
        body.RootElement.GetProperty("metadata").GetProperty("billId").GetString().ShouldBe("b");
        body.RootElement.TryGetProperty("generateImage", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Transactions_follow_next_token_pages()
    {
        _server.Given(Request.Create().WithPath("/transaction/codi/qr/idc-1").WithParam("nextToken", "p2").UsingGet())
            .RespondWith(Response.Create().WithBody("""{"items":[{"id":"tx-2","status":"PENDING","amount":10,"currency":"MXN"}],"nextToken":null}"""));
        _server.Given(Request.Create().WithPath("/transaction/codi/qr/idc-1").UsingGet()).AtPriority(10)
            .RespondWith(Response.Create().WithBody("""{"items":[{"id":"tx-1","status":"PAID","amount":"150.5","currency":"MXN","datePaid":1790724818,"extra":1}],"nextToken":"p2"}"""));

        var items = await Client().GetQrTransactionsAsync("idc-1", TestContext.Current.CancellationToken);

        items.Count.ShouldBe(2);
        items[0].ShouldBe(new PeyQrTransaction("tx-1", true, 150.5m, "MXN", DateTimeOffset.FromUnixTimeSeconds(1790724818)));
        items[1].IsPaid.ShouldBeFalse();
    }

    [Fact]
    public async Task Validation_errors_are_not_transient()
    {
        _server.Given(Request.Create().WithPath("/codi/qr").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(400).WithBody("""{"code":"INVALID_AMOUNT","error":"amount"}"""));

        var ex = await Should.ThrowAsync<PeyException>(() => Client().CreateCodiQrAsync(
            new PeyCreateQrRequest(1m, "x", 1200, "1", "acc", new Dictionary<string, string>()), TestContext.Current.CancellationToken));

        ex.StatusCode.ShouldBe(400);
        ex.ErrorCode.ShouldBe("INVALID_AMOUNT");
        ex.IsTransient.ShouldBeFalse();
    }

    [Fact]
    public async Task Server_errors_are_transient_and_queries_are_retried_once()
    {
        _server.Given(Request.Create().WithPath("/transaction/codi/qr/idc-1").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(503).WithBody("""{"code":"SERVICE_UNAVAILABLE"}"""));

        var ex = await Should.ThrowAsync<PeyException>(() => Client().GetQrTransactionsAsync("idc-1", TestContext.Current.CancellationToken));

        ex.IsTransient.ShouldBeTrue();
        _server.LogEntries.Count().ShouldBe(2);
    }

    [Fact]
    public async Task Missing_api_key_fails_before_calling_pey()
    {
        var client = new PeyClient(new HttpClient { BaseAddress = new Uri(_server.Url + "/") }, Options.Create(new PeyOptions()), NullLogger<PeyClient>.Instance);

        var ex = await Should.ThrowAsync<PeyException>(() => client.GetQrTransactionsAsync("x", TestContext.Current.CancellationToken));
        ex.ErrorCode.ShouldBe(PeyException.NotConfigured);
        ex.IsTransient.ShouldBeFalse();
        _server.LogEntries.ShouldBeEmpty();
    }
}

public sealed class PeyWebhookPayloadReaderTests
{
    // Example of the codi.qr.payment_received webhook from docs.pey.mx.
    private const string Payload = """
        {"type":"codi.qr.payment_received","transactionId":"01M3QR8H0RH0XBCKYYD242YXNV","codiQrId":"35a13c183a",
         "apiKeyId":"01M3QMMR6X9CBVDY1SF3G8QWNW","bankAccountId":"01JBAVWE4NS5TGXHWGMX3KH23Q","amount":150,
         "concept":"(dev) Order 345","numRef":"34567","datePaid":1790724818,
         "metadata":{"clabe":"000000000000000000","bankCode":40012,"accountType":40,"description":"(dev) Order 345",
                     "trackingKey":"0192191042","externalMetadata":{"billId":"x"}}}
        """;

    private readonly PeyWebhookPayloadReader _reader = new();

    [Fact]
    public void Reads_the_payment_notice_without_the_payer_clabe()
    {
        var notice = _reader.ReadPaymentReceived(Payload);

        notice.ShouldBe(new PaymentNotice("01M3QR8H0RH0XBCKYYD242YXNV", "35a13c183a", 150m, Money.Mxn,
            DateTimeOffset.FromUnixTimeSeconds(1790724818), "0192191042", 40012));
        notice!.ToString().ShouldNotContain("000000000000000000");
        _reader.ReadEventType(Payload).ShouldBe("codi.qr.payment_received");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"type":"codi.qr.payment_received"}""")]
    [InlineData("""{"type":"codi.qr.payment_received","transactionId":"t","codiQrId":"q","amount":0,"datePaid":1}""")]
    public void Invalid_payloads_are_rejected(string json)
    {
        _reader.ReadPaymentReceived(json).ShouldBeNull();
    }
}

public sealed class ApiContractTests
{

    [Fact]
    public void Create_bill_request_uses_camel_case()
    {
        var request = JsonSerializer.Deserialize(
            """{"title":"Mesa 4","totalAmount":1000.00,"currencyCode":"MXN","splitMethod":"EQUAL","participants":[{},{"label":"Ana"}],"bankAccountId":null}""",
            ApiJsonContext.Default.CreateBillRequest)!;

        request.TotalAmount.ShouldBe(1000.00m);
        request.Participants.Count.ShouldBe(2);
        request.Participants[1].Label.ShouldBe("Ana");
    }

    [Fact]
    public void Unknown_properties_are_rejected()
    {
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize(
            """{"title":"x","totalAmount":1,"currencyCode":"MXN","splitMethod":"EQUAL","participants":[],"bankAccountId":null,"status":"SETTLED"}""",
            ApiJsonContext.Default.CreateBillRequest));
    }

    [Fact]
    public void Missing_required_values_are_rejected()
    {
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("""{"email":null,"password":"x"}""", ApiJsonContext.Default.LoginRequest));
    }

    [Fact]
    public void Register_request_rejects_fields_the_backend_assigns()
    {
        var request = JsonSerializer.Deserialize(
            """{"displayName":"Cocina Patito","email":"caja@cocinapatito.mx","password":"una-contraseña-larga","acceptedTerms":true}""",
            ApiJsonContext.Default.RegisterRequest)!;
        request.AcceptedTerms.ShouldBeTrue();

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize(
            """{"displayName":"x","email":"a@b.mx","password":"una-contraseña-larga","acceptedTerms":true,"termsVersion":"2026-12-v1"}""",
            ApiJsonContext.Default.RegisterRequest));
    }

    [Fact]
    public void Profile_update_accepts_partial_bodies_but_not_other_fields()
    {
        var request = JsonSerializer.Deserialize("""{"displayName":"Cocina Patito CDMX"}""", ApiJsonContext.Default.UpdateProfileRequest)!;
        request.Email.ShouldBeNull();

        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("""{"status":"DISABLED"}""", ApiJsonContext.Default.UpdateProfileRequest));
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize("""{"password":"nueva-contraseña-12"}""", ApiJsonContext.Default.UpdateProfileRequest));
    }

    [Theory]
    [InlineData(DomainErrors.EmailAlreadyInUse, 409)]
    [InlineData(DomainErrors.InvalidEmail, 422)]
    [InlineData(DomainErrors.WeakPassword, 422)]
    [InlineData(DomainErrors.TermsNotAccepted, 422)]
    [InlineData(DomainErrors.InvalidCurrentPassword, 422)]
    [InlineData(DomainErrors.ShareBelowMinimum, 422)]
    [InlineData(DomainErrors.ParticipantAlreadyPaid, 409)]
    [InlineData(DomainErrors.BillNotOpen, 409)]
    [InlineData(DomainErrors.BillHasNoPayments, 409)]
    [InlineData(DomainErrors.ParticipantNotFound, 404)]
    [InlineData(DomainErrors.QrRequestedTooSoon, 429)]
    public void Domain_errors_map_to_http_statuses(string code, int status)
    {
        ApiErrorHandler.StatusFor(code).ShouldBe(status);
    }

    [Fact]
    public async Task Hub_delivers_changes_only_to_subscribers_of_that_bill()
    {
        var hub = new BillEventHub();
        var bill = Guid.NewGuid();
        using var subscription = hub.Subscribe(bill);
        var change = new BillChanged(bill, BillChanges.ParticipantPaid, null, DateTimeOffset.UtcNow);

        hub.Publish(new BillChanged(Guid.NewGuid(), BillChanges.QrIssued, null, DateTimeOffset.UtcNow));
        BillChangedHandler.Handle(change, hub);

        (await subscription.Reader.ReadAsync(TestContext.Current.CancellationToken)).ShouldBe(change);
        hub.CountSubscribers(bill).ShouldBe(1);
        subscription.Dispose();
        hub.CountSubscribers(bill).ShouldBe(0);
    }
}
