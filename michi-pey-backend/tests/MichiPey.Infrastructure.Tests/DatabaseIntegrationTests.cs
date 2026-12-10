using System.Globalization;
using MichiPey.Application;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Application.Bills;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Webhooks;
using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;
using MichiPey.Domain.Bills;
using MichiPey.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;

namespace MichiPey.Infrastructure.Tests;

/// <summary>
/// Real PostgreSQL 18 (database &lt;DB_NAME&gt;_test inside the container, prepared by bootstrap.sh). Skipped when
/// the MICHIPEY_TEST_DB_* variables are not set: run them with <c>bash /vagrant/scripts/test.sh</c>.
/// </summary>
public sealed class DatabaseFixture : IAsyncDisposable
{
    public DatabaseFixture()
    {
        var host = Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_HOST");
        if (string.IsNullOrEmpty(host))
        {
            return;
        }

        Database = new DatabaseOptions
        {
            Host = host,
            Port = int.Parse(Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_PORT") ?? "5432", CultureInfo.InvariantCulture),
            Name = Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_NAME") ?? "michipey_test",
            Username = Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_USER") ?? "michipey_owner",
            Password = Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_PASSWORD") ?? string.Empty,
        };
        DatabaseMigrator.Migrate(Database.ToConnectionString("michipey-tests"), NullLogger.Instance);

        var encryption = TestKeys.Encryption();
        var settings = new Dictionary<string, string?>
        {
            ["MichiPey:Database:Host"] = Database.Host,
            ["MichiPey:Database:Port"] = Database.Port.ToString(CultureInfo.InvariantCulture),
            ["MichiPey:Database:Name"] = Database.Name,
            ["MichiPey:Database:Username"] = Database.Username,
            ["MichiPey:Database:Password"] = Database.Password,
            ["MichiPey:Encryption:CurrentKeyVersion"] = "1",
            ["MichiPey:Encryption:Keys:1"] = encryption.Keys["1"],
            ["MichiPey:Encryption:HashKey"] = encryption.HashKey,
            ["MichiPey:Jwt:SigningKeyPem"] = TestKeys.Jwt().SigningKeyPem,
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddMichiPeyApplication(configuration)
            .AddMichiPeyInfrastructure(configuration, "michipey-tests", withMessaging: false);
        services.RemoveAll<IIntegrationEventPublisher>();
        services.AddScoped<IIntegrationEventPublisher>(_ => Events);
        services.RemoveAll<IPeyClient>();
        services.AddSingleton(Pey);
        services.AddScoped<BankAccountAdministration>();
        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public DatabaseOptions? Database { get; }

    public ServiceProvider? Services { get; }

    public IPeyClient Pey { get; } = Substitute.For<IPeyClient>();

    public Application.Tests.CapturingPublisherShim Events { get; } = new();

    public bool IsAvailable => Services is not null;

    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Services!.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    public async ValueTask DisposeAsync()
    {
        if (Services is not null)
        {
            await Services.DisposeAsync();
        }
    }
}

public sealed class DatabaseIntegrationTests(DatabaseFixture db) : IClassFixture<DatabaseFixture>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Full_flow_create_bill_issue_qr_webhook_and_settle()
    {
        Assert.SkipUnless(db.IsAvailable, "Set MICHIPEY_TEST_DB_* (bash /vagrant/scripts/test.sh) to run database tests.");

        var peyAccount = "acc-" + Guid.NewGuid().ToString("N")[..12];
        await db.RunAsync(async sp => { await sp.GetRequiredService<BankAccountAdministration>().UpsertDefaultAsync(peyAccount, "Caja", Ct); return 0; });

        // Staff user and login
        var email = $"caja-{Guid.NewGuid():N}@example.com";
        (await db.RunAsync(sp => sp.GetRequiredService<StaffAdministration>().CreateIfMissingAsync(email, "Caja 1", "contraseña-de-prueba", Ct))).ShouldBeTrue();
        var session = await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(email.ToUpperInvariant(), "contraseña-de-prueba", "127.0.0.1", Ct));
        session.ShouldNotBeNull();
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(email, "incorrecta-123", "127.0.0.1", Ct))).ShouldBeNull();
        var staffId = await db.RunAsync(async sp => (await sp.GetRequiredService<IStaffUserRepository>().FindByEmailAsyncInTransaction(sp, email)).Id);

        // Refresh rotation and reuse detection
        var rotated = await db.RunAsync(sp => sp.GetRequiredService<AuthService>().RefreshAsync(session.RefreshToken, null, Ct));
        rotated.ShouldNotBeNull();
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().RefreshAsync(session.RefreshToken, null, Ct))).ShouldBeNull();
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().RefreshAsync(rotated.RefreshToken, null, Ct))).ShouldBeNull("reuse revokes every session");

        // Bill of 1000 among 3
        var bill = await db.RunAsync(sp => sp.GetRequiredService<BillCommands>().CreateAsync(new CreateBillCommand(
            staffId, "Mesa 4", 1000m, "MXN", SplitMethod.Equal, [new(null, null), new("Ana", null), new(null, null)], null, "127.0.0.1"), Ct));
        bill.Participants.Select(p => p.ShareAmount).ShouldBe([333.34m, 333.33m, 333.33m]);

        // Issue a QR for person 1; a second request within 15 s is refused
        var idc = "idc" + Guid.NewGuid().ToString("N")[..10];
        db.Pey.CreateCodiQrAsync(Arg.Is<PeyCreateQrRequest>(r => r.PeyBankAccountId == peyAccount), Arg.Any<CancellationToken>())
            .Returns(new PeyCreatedQr(idc, "{\"TYP\":19,\"ic\":{\"IDC\":\"" + idc + "\"}}"));
        var first = bill.Participants[0];
        var issued = await db.RunAsync(sp => sp.GetRequiredService<IssueQrHandler>().HandleAsync(new IssueQrCommand(staffId, bill.Id, first.Id, null), Ct));
        issued.Outcome.ShouldBe(IssueQrOutcome.Issued);
        (await db.RunAsync(sp => sp.GetRequiredService<IssueQrHandler>().HandleAsync(new IssueQrCommand(staffId, bill.Id, first.Id, null), Ct)))
            .Outcome.ShouldBe(IssueQrOutcome.TooSoon);

        var view = await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(bill.Id, staffId, Ct));
        view!.Participants[0].ActiveQr!.QrString.ShouldContain(idc);
        view.Participants[0].NextQrAvailableAt.ShouldNotBeNull();

        // Pey webhook: stored once, processed once
        var tx = "tx" + Guid.NewGuid().ToString("N")[..12];
        var payload = $$$"""{"type":"codi.qr.payment_received","transactionId":"{{{tx}}}","codiQrId":"{{{idc}}}","amount":333.34,"datePaid":{{{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}},"metadata":{"clabe":"000000000000000000","trackingKey":"T1","bankCode":40012}}""";
        var messageId = "msg_" + Guid.NewGuid().ToString("N");
        (await db.RunAsync(sp => sp.GetRequiredService<ReceiveWebhookHandler>().HandleAsync(new VerifiedWebhook(messageId, DateTimeOffset.UtcNow, payload), Ct))).ShouldBeTrue();
        (await db.RunAsync(sp => sp.GetRequiredService<ReceiveWebhookHandler>().HandleAsync(new VerifiedWebhook(messageId, DateTimeOffset.UtcNow, payload), Ct))).ShouldBeFalse();
        var webhookId = db.Events.Published.OfType<Application.Messages.WebhookEventReceived>().Last().WebhookEventId;

        db.Pey.GetQrTransactionsAsync(idc, Arg.Any<CancellationToken>()).Returns([new PeyQrTransaction(tx, true, 333.34m, "MXN", DateTimeOffset.UtcNow)]);
        await db.RunAsync(async sp => { await sp.GetRequiredService<ProcessWebhookHandler>().HandleAsync(webhookId, Ct); return 0; });
        await db.RunAsync(async sp => { await sp.GetRequiredService<ProcessWebhookHandler>().HandleAsync(webhookId, Ct); return 0; });

        view = await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(bill.Id, staffId, Ct));
        view!.Participants[0].Status.ShouldBe("PAID");
        view.Participants[0].ActiveQr.ShouldBeNull();
        view.PaidAmount.ShouldBe(333.34m);
        (await CountAsync("SELECT count(*) FROM michipey.payment WHERE pey_transaction_id = @p", tx)).ShouldBe(1);
        (await CountAsync("SELECT count(*) FROM michipey.codi_qr_attempt WHERE pey_codi_qr_id = @p AND status = 'PAID' AND qr_string_encrypted IS NULL", idc)).ShouldBe(1);

        // The other two pay through reconciliation; the bill settles
        foreach (var participant in bill.Participants.Skip(1))
        {
            await Task.Delay(10, Ct);
            var otherIdc = "idc" + Guid.NewGuid().ToString("N")[..10];
            db.Pey.CreateCodiQrAsync(Arg.Is<PeyCreateQrRequest>(r => r.Metadata["participantId"] == participant.Id.ToString()), Arg.Any<CancellationToken>())
                .Returns(new PeyCreatedQr(otherIdc, "qr-" + otherIdc));
            var otherIssued = await db.RunAsync(sp => sp.GetRequiredService<IssueQrHandler>().HandleAsync(new IssueQrCommand(staffId, bill.Id, participant.Id, null), Ct));
            db.Pey.GetQrTransactionsAsync(otherIdc, Arg.Any<CancellationToken>())
                .Returns([new PeyQrTransaction("tx" + Guid.NewGuid().ToString("N")[..12], true, participant.ShareAmount, "MXN", DateTimeOffset.UtcNow)]);
            var found = await db.RunAsync(sp => sp.GetRequiredService<QrMaintenanceJob>()
                .CheckWithPeyAsync(new CodiQrAttemptRef(otherIssued.Qr!.AttemptId, participant.Id, bill.Id), Ct));
            found.ShouldBe(1);
        }

        view = await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(bill.Id, staffId, Ct));
        view!.Status.ShouldBe("SETTLED");
        view.PendingAmount.ShouldBe(0m);

        var ex = await Should.ThrowAsync<DomainException>(() => db.RunAsync(async sp => { await sp.GetRequiredService<BillCommands>().CancelAsync(bill.Id, staffId, null, Ct); return 0; }));
        ex.Code.ShouldBe(DomainErrors.BillNotOpen);
    }

    [Fact]
    public async Task Each_user_only_sees_and_operates_their_own_bills()
    {
        Assert.SkipUnless(db.IsAvailable, "Set MICHIPEY_TEST_DB_* (bash /vagrant/scripts/test.sh) to run database tests.");
        await db.RunAsync(async sp =>
        {
            await sp.GetRequiredService<BankAccountAdministration>().UpsertDefaultAsync("acc-" + Guid.NewGuid().ToString("N")[..12], "Caja", Ct);
            return 0;
        });
        async Task<Guid> NewUserAsync(string name) => (await db.RunAsync(sp => sp.GetRequiredService<StaffAccounts>().RegisterAsync(
            new RegisterStaffCommand(name, $"{name}-{Guid.NewGuid():N}@example.com", "una-contraseña-larga", true, null), Ct))).Id;
        Task<BillView> NewBillAsync(Guid owner, string title) => db.RunAsync(sp => sp.GetRequiredService<BillCommands>().CreateAsync(
            new CreateBillCommand(owner, title, 100m, "MXN", SplitMethod.Equal, [new(null, null), new(null, null)], null, null), Ct));

        var ana = await NewUserAsync("ana");
        var beto = await NewUserAsync("beto");
        var older = await NewBillAsync(ana, "Mesa 1");
        await Task.Delay(5, Ct);
        var newer = await NewBillAsync(ana, "Mesa 2");
        var cancelled = await NewBillAsync(ana, "Mesa 3");
        await db.RunAsync(async sp => { await sp.GetRequiredService<BillCommands>().CancelAsync(cancelled.Id, ana, null, Ct); return 0; });
        var betos = await NewBillAsync(beto, "Mesa de Beto");

        // List: only the user's OPEN bills, newest first, with amounts and counts
        var list = await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().ListOpenAsync(ana, Ct));
        list.Select(b => b.Id).ShouldBe([newer.Id, older.Id]);
        list[0].ShouldBe(new BillSummary(newer.Id, "Mesa 2", "OPEN", "MXN", 100m, 0m, 100m, "EQUAL", 2, 0, list[0].CreatedAt));
        (await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().ListOpenAsync(beto, Ct))).Select(b => b.Id).ShouldBe([betos.Id]);

        // Beto cannot read, charge or cancel Ana's bill: it answers as if it did not exist
        (await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(older.Id, beto, Ct))).ShouldBeNull();
        (await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(older.Id, ana, Ct))).ShouldNotBeNull();
        (await Should.ThrowAsync<NotFoundException>(() => db.RunAsync(sp => sp.GetRequiredService<IssueQrHandler>().HandleAsync(
            new IssueQrCommand(beto, older.Id, older.Participants[0].Id, null), Ct)))).Code.ShouldBe("BILL_NOT_FOUND");
        (await Should.ThrowAsync<NotFoundException>(() => db.RunAsync(async sp =>
        {
            await sp.GetRequiredService<BillCommands>().CancelAsync(older.Id, beto, null, Ct);
            return 0;
        }))).Code.ShouldBe("BILL_NOT_FOUND");
        (await db.RunAsync(sp => sp.GetRequiredService<BillQueries>().GetAsync(older.Id, ana, Ct)))!.Status.ShouldBe("OPEN");
    }

    [Fact]
    public async Task Register_profile_and_email_change_against_the_real_schema()
    {
        Assert.SkipUnless(db.IsAvailable, "Set MICHIPEY_TEST_DB_* (bash /vagrant/scripts/test.sh) to run database tests.");
        const string password = "una-contraseña-larga";
        var tag = Guid.NewGuid().ToString("N")[..10];
        var email = $"Caja-{tag}@Example.com";

        // Register: e-mail stored normalised and encrypted, consent with hashed IP, then login works
        var profile = await db.RunAsync(sp => sp.GetRequiredService<StaffAccounts>().RegisterAsync(
            new RegisterStaffCommand("Cocina Patito", email, password, true, "203.0.113.9"), Ct));
        profile.Email.ShouldBe(email.ToLowerInvariant());
        (await CountAsync("SELECT count(*) FROM michipey.privacy_consent WHERE staff_user_id = @p::uuid AND ip_hash IS NOT NULL", profile.Id.ToString())).ShouldBe(1);
        (await CountAsync("SELECT count(*) FROM michipey.staff_user WHERE position(convert_to(@p, 'UTF8') in email_encrypted) > 0", profile.Email))
            .ShouldBe(0, "the address is not stored in clear");
        var session = await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(email, password, null, Ct));
        session.ShouldNotBeNull();

        var duplicate = await Should.ThrowAsync<DomainException>(() => db.RunAsync(sp => sp.GetRequiredService<StaffAccounts>().RegisterAsync(
            new RegisterStaffCommand("Otra", email.ToUpperInvariant(), password, true, null), Ct)));
        duplicate.Code.ShouldBe(DomainErrors.EmailAlreadyInUse);

        // The unique index that backs EMAIL_ALREADY_IN_USE has the name ApiErrorHandler expects
        (await CountAsync("SELECT count(*) FROM pg_constraint WHERE conname = @p", "staff_user_email_hash_key")).ShouldBe(1);

        // A second device, then change the e-mail from the first one: only the first session survives
        var other = await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(email, password, null, Ct));
        var current = await db.RunAsync(async sp =>
            (await sp.GetRequiredService<IStaffUserRepository>().FindByEmailAsyncInTransaction(sp, email)).Id);
        current.ShouldBe(profile.Id);
        var sessionId = await SessionIdOfAsync(session.RefreshToken);
        var newEmail = $"hola-{tag}@example.com";
        var updated = await db.RunAsync(sp => sp.GetRequiredService<StaffAccounts>().UpdateProfileAsync(
            new UpdateProfileCommand(profile.Id, sessionId, "Cocina Patito CDMX", newEmail, password, null), Ct));
        updated!.Email.ShouldBe(newEmail);
        updated.DisplayName.ShouldBe("Cocina Patito CDMX");

        (await db.RunAsync(sp => sp.GetRequiredService<StaffAccounts>().GetProfileAsync(profile.Id, Ct))).ShouldBe(updated);
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(email, password, null, Ct))).ShouldBeNull("the old e-mail no longer logs in");
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().LoginAsync(newEmail, password, null, Ct))).ShouldNotBeNull();
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().RefreshAsync(session.RefreshToken, null, Ct))).ShouldNotBeNull("this session stays");
        (await db.RunAsync(sp => sp.GetRequiredService<AuthService>().RefreshAsync(other!.RefreshToken, null, Ct))).ShouldBeNull("the other device was closed");
    }

    private async Task<Guid> SessionIdOfAsync(string refreshToken)
    {
        var hash = await db.RunAsync(sp => Task.FromResult(sp.GetRequiredService<IRefreshTokenFactory>().Hash(refreshToken)));
        await using var connection = new NpgsqlConnection(db.Database!.ToConnectionString("michipey-tests"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT id FROM michipey.refresh_token WHERE token_hash = @h", connection);
        command.Parameters.AddWithValue("h", hash);
        return (Guid)(await command.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task Application_role_cannot_change_payments_or_the_schema()
    {
        Assert.SkipUnless(db.IsAvailable, "Set MICHIPEY_TEST_DB_* (bash /vagrant/scripts/test.sh) to run database tests.");
        var appPassword = Environment.GetEnvironmentVariable("MICHIPEY_TEST_DB_APP_PASSWORD");
        Assert.SkipWhen(string.IsNullOrEmpty(appPassword), "MICHIPEY_TEST_DB_APP_PASSWORD not set.");

        var app = new DatabaseOptions { Host = db.Database!.Host, Port = db.Database.Port, Name = db.Database.Name, Username = "michipey_app", Password = appPassword! };
        await using var connection = new NpgsqlConnection(app.ToConnectionString("michipey-tests"));
        await connection.OpenAsync(Ct);

        foreach (var sql in new[]
        {
            "UPDATE michipey.payment SET amount = 1",
            "DELETE FROM michipey.audit_log",
            "CREATE TABLE michipey.intruder (id int)",
            "UPDATE michipey.business_bank_account SET alias = 'x'",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, sql);
        }
    }

    private async Task<long> CountAsync(string sql, string parameter)
    {
        await using var connection = new NpgsqlConnection(db.Database!.ToConnectionString("michipey-tests"));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("p", parameter);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}

internal static class RepositoryTestExtensions
{
    public static async Task<StaffUser> FindByEmailAsyncInTransaction(this IStaffUserRepository users, IServiceProvider sp, string email)
    {
        var uow = sp.GetRequiredService<IUnitOfWork>();
        await uow.BeginAsync(CancellationToken.None);
        var user = await users.FindByEmailAsync(email, CancellationToken.None);
        await uow.RollbackAsync(CancellationToken.None);
        return user ?? throw new InvalidOperationException("Staff user not found.");
    }
}
