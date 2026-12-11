using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Messages;
using MichiPey.Domain.CodiQr;
using NSubstitute;

namespace MichiPey.Application.Tests;

public sealed class AuthServiceTests
{
    private readonly Fixture _f = new();
    private readonly IStaffUserRepository _users = Substitute.For<IStaffUserRepository>();
    private readonly IRefreshTokenRepository _tokens = Substitute.For<IRefreshTokenRepository>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IAccessTokenIssuer _issuer = Substitute.For<IAccessTokenIssuer>();
    private readonly IRefreshTokenFactory _factory = Substitute.For<IRefreshTokenFactory>();
    private readonly StaffUser _user = new(Guid.CreateVersion7(), "Caja 1", "$argon2id$...", true);

    public AuthServiceTests()
    {
        _issuer.Issue(Arg.Any<StaffUser>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset>()).Returns(new AccessToken("jwt", Fixture.Start.AddMinutes(15)));
        _factory.Create().Returns(("refresh-new", [1, 2, 3]));
        _factory.Hash(Arg.Any<string>()).Returns([9, 9, 9]);
    }

    private AuthService Service() => new(_f.Uow, _users, _tokens, _hasher, _issuer, _factory, _f.Audit, new AuthOptions(), _f.Clock);

    [Fact]
    public async Task Unknown_user_spends_the_same_time_and_gets_no_session()
    {
        var tokens = await Service().LoginAsync("nadie@example.com", "x", null, TestContext.Current.CancellationToken);

        tokens.ShouldBeNull();
        _hasher.Received(1).VerifyDummy("x");
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "LOGIN_FAILED"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correct_password_opens_a_session_with_a_stored_refresh_hash()
    {
        _users.FindByEmailAsync("caja@example.com", Arg.Any<CancellationToken>()).Returns(_user);
        _hasher.Verify("correcta-123", _user.PasswordHash).Returns(true);

        var tokens = await Service().LoginAsync("caja@example.com", "correcta-123", null, TestContext.Current.CancellationToken);

        tokens.ShouldNotBeNull();
        tokens.AccessToken.ShouldBe("jwt");
        tokens.RefreshToken.ShouldBe("refresh-new");
        await _tokens.Received(1).AddAsync(Arg.Is<RefreshTokenRecord>(t => t.TokenHash.SequenceEqual(new byte[] { 1, 2, 3 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Access_token_carries_the_id_of_its_refresh_token_as_session()
    {
        _users.FindByEmailAsync("caja@example.com", Arg.Any<CancellationToken>()).Returns(_user);
        _hasher.Verify("correcta-123", _user.PasswordHash).Returns(true);
        RefreshTokenRecord? stored = null;
        await _tokens.AddAsync(Arg.Do<RefreshTokenRecord>(t => stored = t), Arg.Any<CancellationToken>());

        await Service().LoginAsync("caja@example.com", "correcta-123", null, TestContext.Current.CancellationToken);

        _issuer.Received(1).Issue(_user, stored!.Id, Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task Reusing_a_revoked_refresh_token_revokes_every_session()
    {
        var revoked = new RefreshTokenRecord(Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), Fixture.Start.AddHours(-1));
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(revoked);

        var tokens = await Service().RefreshAsync("stolen", null, TestContext.Current.CancellationToken);

        tokens.ShouldBeNull();
        await _tokens.Received(1).RevokeAllAsync(_user.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refresh_rotates_the_token()
    {
        var current = new RefreshTokenRecord(Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), null);
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(current);
        _users.GetAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);

        var tokens = await Service().RefreshAsync("current", null, TestContext.Current.CancellationToken);

        tokens!.RefreshToken.ShouldBe("refresh-new");
        await _tokens.Received(1).RevokeAsync(current.Id, Arg.Any<DateTimeOffset>(), Arg.Is<Guid?>(g => g != null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logout_only_revokes_tokens_of_the_same_user()
    {
        var other = new RefreshTokenRecord(Guid.NewGuid(), Guid.NewGuid(), [9, 9, 9], Fixture.Start, Fixture.Start.AddDays(7), null);
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(other);

        await Service().LogoutAsync(_user.Id, "someone-else", null, TestContext.Current.CancellationToken);

        await _tokens.DidNotReceiveWithAnyArgs().RevokeAsync(default, default, default, TestContext.Current.CancellationToken);
    }
}

public sealed class QrMaintenanceJobTests
{
    private readonly Fixture _f = new();

    private QrMaintenanceJob Job() => new(_f.Uow, _f.Bills, _f.Attempts, _f.Pey, _f.Recorder(), _f.Events, _f.Timings, _f.Clock);

    [Fact]
    public async Task Expires_an_active_qr_after_twenty_minutes()
    {
        var bill = _f.NewBill();
        var attempt = _f.ActiveAttempt(bill.Participants[0]);
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Clock.Advance(TimeSpan.FromMinutes(20));

        var expired = await Job().ExpireAsync(new CodiQrAttemptRef(attempt.Id, attempt.ParticipantId, bill.Id), TestContext.Current.CancellationToken);

        expired.ShouldBe(1);
        attempt.Status.ShouldBe(QrAttemptStatus.Expired);
        _f.Events.Changes.Single().Change.ShouldBe(BillChanges.QrExpired);
    }

    [Fact]
    public async Task Does_not_expire_before_time()
    {
        var bill = _f.NewBill();
        var attempt = _f.ActiveAttempt(bill.Participants[0]);
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Clock.Advance(TimeSpan.FromMinutes(19));

        (await Job().ExpireAsync(new CodiQrAttemptRef(attempt.Id, attempt.ParticipantId, bill.Id), TestContext.Current.CancellationToken)).ShouldBe(0);
        attempt.IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task Finds_a_payment_whose_webhook_was_lost_during_the_late_window()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[0];
        var attempt = _f.ActiveAttempt(participant);
        _f.Clock.Advance(TimeSpan.FromMinutes(20));
        attempt.Burn(QrAttemptStatus.Expired, _f.Clock.GetUtcNow());
        _f.Clock.Advance(TimeSpan.FromMinutes(3));
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Attempts.FindByPeyIdAsync(attempt.PeyCodiQrId, Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Pey.GetQrTransactionsAsync(attempt.PeyCodiQrId, Arg.Any<CancellationToken>())
            .Returns([new PeyQrTransaction("tx-late", true, participant.ShareAmount, "MXN", Fixture.Start.AddMinutes(19).AddSeconds(59))]);

        var found = await Job().CheckWithPeyAsync(new CodiQrAttemptRef(attempt.Id, participant.Id, bill.Id), TestContext.Current.CancellationToken);

        found.ShouldBe(1);
        participant.IsPaid.ShouldBeTrue();
        attempt.Status.ShouldBe(QrAttemptStatus.Paid);
        attempt.LastCheckedAt.ShouldBe(_f.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Stops_asking_pey_after_the_late_window()
    {
        var bill = _f.NewBill();
        var attempt = _f.ActiveAttempt(bill.Participants[0]);
        _f.Clock.Advance(TimeSpan.FromMinutes(20));
        attempt.Burn(QrAttemptStatus.Expired, _f.Clock.GetUtcNow());
        _f.Clock.Advance(TimeSpan.FromMinutes(5));
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);

        await Job().CheckWithPeyAsync(new CodiQrAttemptRef(attempt.Id, attempt.ParticipantId, bill.Id), TestContext.Current.CancellationToken);

        await _f.Pey.DidNotReceiveWithAnyArgs().GetQrTransactionsAsync(default!, TestContext.Current.CancellationToken);
    }
}
