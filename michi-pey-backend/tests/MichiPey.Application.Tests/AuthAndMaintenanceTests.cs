using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Messages;
using MichiPey.Domain.CodiQr;
using NSubstitute;

namespace MichiPey.Application.Tests;

public sealed class AuthServiceTests
{
    private static readonly DeviceInfo Phone = new("device:3f2c1a6e-8b7d-4c1e-9f0a-2b3c4d5e6f70", "Pixel 8 - Android 15");
    private static readonly LoginFailureStats NoFailures = new(0, null, 0, null);

    private readonly Fixture _f = new();
    private readonly IStaffUserRepository _users = Substitute.For<IStaffUserRepository>();
    private readonly IRefreshTokenRepository _tokens = Substitute.For<IRefreshTokenRepository>();
    private readonly IStaffSessionRepository _sessions = Substitute.For<IStaffSessionRepository>();
    private readonly ILoginFailureRepository _failures = Substitute.For<ILoginFailureRepository>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IAccessTokenIssuer _issuer = Substitute.For<IAccessTokenIssuer>();
    private readonly IRefreshTokenFactory _factory = Substitute.For<IRefreshTokenFactory>();
    private readonly StaffUser _user = new(Guid.CreateVersion7(), "Caja 1", "$argon2id$...", true);

    public AuthServiceTests()
    {
        _issuer.Issue(Arg.Any<StaffUser>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset>()).Returns(new AccessToken("jwt", Fixture.Start.AddMinutes(15)));
        _factory.Create().Returns(("refresh-new", [1, 2, 3]));
        _factory.Hash(Arg.Any<string>()).Returns([9, 9, 9]);
        _failures.GetStatsAsync(default!, default!, default, Ct).ReturnsForAnyArgs(NoFailures);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AuthService Service() =>
        new(_f.Uow, _users, _tokens, _sessions, _failures, _hasher, _issuer, _factory, _f.Audit, new AuthOptions(), _f.Clock);

    private void ValidUser()
    {
        _users.FindByEmailAsync("caja@example.com", Arg.Any<CancellationToken>()).Returns(_user);
        _hasher.Verify("correcta-123", _user.PasswordHash).Returns(true);
    }

    [Fact]
    public async Task Unknown_user_spends_the_same_time_gets_no_session_and_counts_as_a_failure()
    {
        var result = await Service().LoginAsync("nadie@example.com", "x", Phone, null, Ct);

        result.Outcome.ShouldBe(LoginOutcome.InvalidCredentials);
        result.Tokens.ShouldBeNull();
        _hasher.Received(1).VerifyDummy("x");
        await _failures.Received(1).AddAsync("nadie@example.com", Phone.Key, Fixture.Start, Arg.Any<CancellationToken>());
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "LOGIN_FAILED"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wrong_password_is_recorded_for_this_phone_and_closes_nothing()
    {
        _users.FindByEmailAsync("caja@example.com", Arg.Any<CancellationToken>()).Returns(_user);

        var result = await Service().LoginAsync("caja@example.com", "incorrecta-1", Phone, null, Ct);

        result.Outcome.ShouldBe(LoginOutcome.InvalidCredentials);
        await _failures.Received(1).AddAsync("caja@example.com", Phone.Key, Fixture.Start, Arg.Any<CancellationToken>());
        _sessions.ReceivedCalls().ShouldBeEmpty("failed logins never close open sessions");
        _tokens.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Correct_password_opens_a_session_for_this_phone_with_a_stored_refresh_hash()
    {
        ValidUser();
        StaffSession? session = null;
        await _sessions.AddAsync(Arg.Do<StaffSession>(s => session = s), Arg.Any<CancellationToken>());

        var result = await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct);

        result.Outcome.ShouldBe(LoginOutcome.Succeeded);
        result.Tokens!.AccessToken.ShouldBe("jwt");
        result.Tokens.RefreshToken.ShouldBe("refresh-new");
        session!.DeviceKey.ShouldBe(Phone.Key);
        session.DeviceLabel.ShouldBe("Pixel 8 - Android 15");
        await _tokens.Received(1).AddAsync(
            Arg.Is<RefreshTokenRecord>(t => t.TokenHash.SequenceEqual(new byte[] { 1, 2, 3 }) && t.SessionId == session.Id), Arg.Any<CancellationToken>());
        await _failures.Received(1).ClearAsync("caja@example.com", Phone.Key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_new_login_replaces_only_the_session_of_the_same_phone()
    {
        ValidUser();

        await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct);

        await _sessions.Received(1).RevokeDeviceAsync(_user.Id, Phone.Key, Fixture.Start, Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllAsync(default, default, Ct);
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default, Ct);
    }

    [Fact]
    public async Task Access_token_carries_the_session_id()
    {
        ValidUser();
        StaffSession? session = null;
        await _sessions.AddAsync(Arg.Do<StaffSession>(s => session = s), Arg.Any<CancellationToken>());

        await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct);

        _issuer.Received(1).Issue(_user, session!.Id, Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task Five_failures_from_this_phone_lock_it_before_the_password_is_checked()
    {
        ValidUser();
        var lastFailure = Fixture.Start.AddMinutes(-2);
        _failures.GetStatsAsync("caja@example.com", Phone.Key, Fixture.Start - LoginLockPolicy.Window, Arg.Any<CancellationToken>())
            .Returns(new LoginFailureStats(5, lastFailure, 5, lastFailure));

        var result = await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct);

        result.Outcome.ShouldBe(LoginOutcome.Locked);
        result.RetryAfterSeconds.ShouldBe(180);
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
        await _failures.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default, Ct);
        _sessions.ReceivedCalls().ShouldBeEmpty();
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "LOGIN_LOCKED"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_lock_ends_five_minutes_after_the_last_failure()
    {
        ValidUser();
        var lastFailure = Fixture.Start.AddMinutes(-5);
        _failures.GetStatsAsync(default!, default!, default, Ct).ReturnsForAnyArgs(new LoginFailureStats(5, lastFailure, 5, lastFailure));

        (await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct)).Outcome.ShouldBe(LoginOutcome.Succeeded);
    }

    [Fact]
    public async Task Twenty_failures_from_many_phones_pause_new_logins_of_that_email()
    {
        ValidUser();
        var lastFailure = Fixture.Start.AddMinutes(-1);
        _failures.GetStatsAsync(default!, default!, default, Ct).ReturnsForAnyArgs(new LoginFailureStats(0, null, 20, lastFailure));

        var result = await Service().LoginAsync("caja@example.com", "correcta-123", Phone, null, Ct);

        result.Outcome.ShouldBe(LoginOutcome.Locked);
        result.RetryAfterSeconds.ShouldBe(240);
    }

    [Fact]
    public async Task Reusing_a_revoked_refresh_token_revokes_every_session()
    {
        var rotated = new RefreshTokenRecord(
            Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), Fixture.Start.AddHours(-1), Guid.NewGuid(), Guid.NewGuid());
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(rotated);

        var tokens = await Service().RefreshAsync("stolen", null, Ct);

        tokens.ShouldBeNull();
        await _sessions.Received(1).RevokeAllAsync(_user.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_token_closed_by_logout_or_a_new_login_is_refused_without_closing_other_sessions()
    {
        var closed = new RefreshTokenRecord(
            Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), Fixture.Start.AddHours(-1), Guid.NewGuid());
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(closed);

        (await Service().RefreshAsync("closed", null, Ct)).ShouldBeNull();

        _sessions.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Refresh_rotates_the_token_inside_the_same_session()
    {
        var sessionId = Guid.NewGuid();
        var current = new RefreshTokenRecord(Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), null, sessionId);
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(current);
        _users.GetAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);

        var tokens = await Service().RefreshAsync("current", null, Ct);

        tokens!.RefreshToken.ShouldBe("refresh-new");
        await _tokens.Received(1).RevokeAsync(current.Id, Arg.Any<DateTimeOffset>(), Arg.Is<Guid?>(g => g != null), Arg.Any<CancellationToken>());
        await _tokens.Received(1).AddAsync(Arg.Is<RefreshTokenRecord>(t => t.SessionId == sessionId), Arg.Any<CancellationToken>());
        await _sessions.Received(1).TouchAsync(sessionId, Fixture.Start, Arg.Any<CancellationToken>());
        _issuer.Received(1).Issue(_user, sessionId, Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task A_token_from_before_sessions_gets_a_session_on_refresh()
    {
        var current = new RefreshTokenRecord(Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start.AddDays(-1), Fixture.Start.AddDays(6), null);
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(current);
        _users.GetAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);

        (await Service().RefreshAsync("current", "203.0.113.9", Ct)).ShouldNotBeNull();

        await _sessions.Received(1).AddAsync(Arg.Is<StaffSession>(s => s.StaffUserId == _user.Id && s.DeviceKey == "ip:203.0.113.9"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logout_closes_the_session_of_this_phone()
    {
        var sessionId = Guid.NewGuid();
        var current = new RefreshTokenRecord(Guid.NewGuid(), _user.Id, [9, 9, 9], Fixture.Start, Fixture.Start.AddDays(7), null, sessionId);
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(current);

        await Service().LogoutAsync(_user.Id, "current", null, Ct);

        await _sessions.Received(1).RevokeAsync(sessionId, Fixture.Start, Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllAsync(default, default, Ct);
    }

    [Fact]
    public async Task Logout_only_revokes_tokens_of_the_same_user()
    {
        var other = new RefreshTokenRecord(Guid.NewGuid(), Guid.NewGuid(), [9, 9, 9], Fixture.Start, Fixture.Start.AddDays(7), null, Guid.NewGuid());
        _tokens.GetByHashForUpdateAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(other);

        await Service().LogoutAsync(_user.Id, "someone-else", null, Ct);

        await _tokens.DidNotReceiveWithAnyArgs().RevokeAsync(default, default, default, Ct);
        _sessions.ReceivedCalls().ShouldBeEmpty();
    }
}

public sealed class DeviceInfoTests
{
    [Fact]
    public void A_valid_installation_id_identifies_the_phone()
    {
        var device = DeviceInfo.From(" 3F2C1A6E-8B7D-4C1E-9F0A-2B3C4D5E6F70 ", "  Pixel 8 - Android 15 ", "203.0.113.9");

        device.Key.ShouldBe("device:3f2c1a6e-8b7d-4c1e-9f0a-2b3c4d5e6f70");
        device.Label.ShouldBe("Pixel 8 - Android 15");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("02:00:00:00:00:00")]
    public void Without_a_valid_id_the_client_address_is_used(string? deviceId) =>
        DeviceInfo.From(deviceId, null, "203.0.113.9").Key.ShouldBe("ip:203.0.113.9");

    [Theory]
    [InlineData("Pixel\n8")]
    [InlineData("Pixel\t8")]
    [InlineData("Pixel 8 · Android 15")]
    [InlineData("Teléfono")]
    public void Labels_with_control_or_non_ascii_characters_are_dropped(string label) =>
        DeviceInfo.From(null, label, "203.0.113.9").Label.ShouldBeNull();

    [Fact]
    public void Labels_longer_than_100_characters_are_dropped() =>
        DeviceInfo.From(null, new string('a', 101), null).Label.ShouldBeNull();
}

public sealed class LoginLockPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 14, 28, 0, TimeSpan.Zero);

    [Fact]
    public void Four_failures_do_not_lock() =>
        LoginLockPolicy.LockedUntil(new LoginFailureStats(4, Now, 4, Now)).ShouldBeNull();

    [Fact]
    public void Five_failures_from_one_phone_lock_it_for_five_minutes() =>
        LoginLockPolicy.LockedUntil(new LoginFailureStats(5, Now, 5, Now)).ShouldBe(Now.AddMinutes(5));

    [Fact]
    public void Nineteen_failures_spread_over_many_phones_do_not_lock_the_email() =>
        LoginLockPolicy.LockedUntil(new LoginFailureStats(1, Now, 19, Now)).ShouldBeNull();

    [Fact]
    public void The_later_end_wins_when_both_limits_are_reached() =>
        LoginLockPolicy.LockedUntil(new LoginFailureStats(5, Now.AddMinutes(-3), 20, Now)).ShouldBe(Now.AddMinutes(5));

    [Fact]
    public void Retry_after_rounds_up_and_is_never_zero()
    {
        LoginLockPolicy.RetryAfterSeconds(Now.AddSeconds(0.2), Now).ShouldBe(1);
        LoginLockPolicy.RetryAfterSeconds(Now, Now).ShouldBe(1);
        LoginLockPolicy.RetryAfterSeconds(Now.AddSeconds(90.5), Now).ShouldBe(91);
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
