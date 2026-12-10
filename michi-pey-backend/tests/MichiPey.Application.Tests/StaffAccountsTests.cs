using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Domain.Common;
using NSubstitute;

namespace MichiPey.Application.Tests;

public sealed class StaffRulesTests
{
    [Theory]
    [InlineData("  Caja@CocinaPatito.MX ", "caja@cocinapatito.mx")]
    [InlineData("ana.lopez+caja@example.com", "ana.lopez+caja@example.com")]
    public void Valid_emails_are_trimmed_and_lower_cased(string raw, string expected)
    {
        StaffRules.NormalizeEmail(raw).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("caja")]
    [InlineData("caja@localhost")]
    [InlineData("Caja <caja@example.com>")]
    [InlineData("caja @example.com")]
    [InlineData("a@b.c,d@e.f")]
    public void Invalid_emails_are_rejected(string? raw)
    {
        Should.Throw<DomainException>(() => StaffRules.NormalizeEmail(raw)).Code.ShouldBe(DomainErrors.InvalidEmail);
    }

    [Fact]
    public void Too_long_email_is_rejected()
    {
        Should.Throw<DomainException>(() => StaffRules.NormalizeEmail(new string('a', 250) + "@b.mx")).Code.ShouldBe(DomainErrors.InvalidEmail);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("corta-11ch")]
    [InlineData("12345678901")]
    public void Short_passwords_are_weak(string? password)
    {
        Should.Throw<DomainException>(() => StaffRules.RequirePassword(password)).Code.ShouldBe(DomainErrors.WeakPassword);
    }

    [Fact]
    public void Password_length_is_bounded_on_both_sides()
    {
        StaffRules.RequirePassword(new string('x', 12));
        StaffRules.RequirePassword(new string('x', 128));
        Should.Throw<DomainException>(() => StaffRules.RequirePassword(new string('x', 129))).Code.ShouldBe(DomainErrors.WeakPassword);
    }

    [Theory]
    [InlineData("una-contraseña\nlarga")]
    [InlineData("una-contraseña-larga\n")]
    [InlineData("una-contraseña-larga\r\n")]
    [InlineData("una\tcontraseña-larga")]
    [InlineData("una-contraseña-larga\0")]
    public void Passwords_with_line_breaks_tabs_or_control_characters_are_rejected(string password)
    {
        Should.Throw<DomainException>(() => StaffRules.RequirePassword(password)).Code.ShouldBe(DomainErrors.WeakPassword);
    }

    [Theory]
    [InlineData("  una frase con espacios  ")]
    [InlineData("Ñandú!@#$%^&*()_+")]
    [InlineData("contraseña 🐱 con emoji")]
    public void Spaces_symbols_and_any_letter_are_allowed(string password)
    {
        StaffRules.RequirePassword(password);
        StaffRules.IsAcceptablePassword(password).ShouldBeTrue();
    }

    [Fact]
    public void Display_name_allows_80_characters()
    {
        StaffRules.RequireDisplayName("  Cocina Patito ").ShouldBe("Cocina Patito");
        StaffRules.RequireDisplayName(new string('n', 80)).Length.ShouldBe(80);
        Should.Throw<DomainException>(() => StaffRules.RequireDisplayName(new string('n', 81))).Code.ShouldBe(DomainErrors.InvalidText);
        Should.Throw<DomainException>(() => StaffRules.RequireDisplayName("   ")).Code.ShouldBe(DomainErrors.InvalidText);
    }
}

public sealed class StaffAccountsTests
{
    private const string Password = "una-contraseña-larga";

    private readonly Fixture _f = new();
    private readonly IStaffUserRepository _users = Substitute.For<IStaffUserRepository>();
    private readonly IRefreshTokenRepository _tokens = Substitute.For<IRefreshTokenRepository>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly StaffUser _user = new(Guid.CreateVersion7(), "Cocina Patito", "$argon2id$...", true);

    public StaffAccountsTests()
    {
        _hasher.Hash(Arg.Any<string>()).Returns("$argon2id$new");
        _hasher.Verify(Password, _user.PasswordHash).Returns(true);
        _users.GetAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);
        _users.GetProfileAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(new StaffProfile(_user.Id, "Cocina Patito", "caja@cocinapatito.mx"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StaffAccounts Service() => new(_f.Uow, _users, _tokens, _hasher, _f.Audit, _f.Clock);

    [Fact]
    public async Task Register_creates_an_active_user_with_consent_and_audit_in_one_transaction()
    {
        var profile = await Service().RegisterAsync(
            new RegisterStaffCommand(" Cocina Patito ", "Caja@CocinaPatito.mx", Password, true, "203.0.113.9"), Ct);

        profile.DisplayName.ShouldBe("Cocina Patito");
        profile.Email.ShouldBe("caja@cocinapatito.mx");
        await _users.Received(1).AddAsync(
            Arg.Is<StaffUser>(u => u.Id == profile.Id && u.IsActive && u.PasswordHash == "$argon2id$new"), "caja@cocinapatito.mx", Arg.Any<CancellationToken>());
        await _users.Received(1).AddPrivacyConsentAsync(profile.Id, StaffRules.PrivacyNoticeVersion, Fixture.Start, "203.0.113.9", Arg.Any<CancellationToken>());
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "STAFF_REGISTERED" && a.EntityId == profile.Id), Arg.Any<CancellationToken>());
        await _f.Uow.Received(1).CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Register_requires_accepted_terms()
    {
        var error = await Should.ThrowAsync<DomainException>(() =>
            Service().RegisterAsync(new RegisterStaffCommand("Cocina", "caja@example.com", Password, false, null), Ct));

        error.Code.ShouldBe(DomainErrors.TermsNotAccepted);
        await _users.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task Register_rejects_a_weak_password_before_hashing()
    {
        var error = await Should.ThrowAsync<DomainException>(() =>
            Service().RegisterAsync(new RegisterStaffCommand("Cocina", "caja@example.com", "corta", true, null), Ct));

        error.Code.ShouldBe(DomainErrors.WeakPassword);
        _hasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task Register_refuses_an_email_already_registered()
    {
        _users.FindByEmailAsync("caja@cocinapatito.mx", Arg.Any<CancellationToken>()).Returns(_user);

        var error = await Should.ThrowAsync<DomainException>(() =>
            Service().RegisterAsync(new RegisterStaffCommand("Otra", "caja@cocinapatito.mx", Password, true, null), Ct));

        error.Code.ShouldBe(DomainErrors.EmailAlreadyInUse);
        await _users.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, Ct);
        await _f.Uow.DidNotReceiveWithAnyArgs().CommitAsync(Ct);
    }

    [Fact]
    public async Task Changing_the_name_does_not_need_the_password_nor_close_sessions()
    {
        var profile = await Service().UpdateProfileAsync(
            new UpdateProfileCommand(_user.Id, Guid.NewGuid(), "Cocina Patito CDMX", null, null, null), Ct);

        profile!.DisplayName.ShouldBe("Cocina Patito CDMX");
        profile.Email.ShouldBe("caja@cocinapatito.mx");
        await _users.Received(1).UpdateDisplayNameAsync(_user.Id, "Cocina Patito CDMX", Arg.Any<CancellationToken>());
        await _tokens.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default, Ct);
        await _f.Audit.Received(1).WriteAsync(
            Arg.Is<AuditEntry>(a => a.Action == "PROFILE_UPDATED" && a.Details!["fields"] == "displayName"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Changing_the_email_needs_the_current_password()
    {
        var error = await Should.ThrowAsync<DomainException>(() => Service().UpdateProfileAsync(
            new UpdateProfileCommand(_user.Id, Guid.NewGuid(), null, "hola@cocinapatito.mx", "incorrecta-12345", null), Ct));

        error.Code.ShouldBe(DomainErrors.InvalidCurrentPassword);
        await _users.DidNotReceiveWithAnyArgs().UpdateEmailAsync(default, default!, Ct);
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "PROFILE_UPDATE_REJECTED"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Changing_the_email_keeps_this_session_and_closes_the_others()
    {
        var session = Guid.CreateVersion7();

        var profile = await Service().UpdateProfileAsync(
            new UpdateProfileCommand(_user.Id, session, null, " Hola@CocinaPatito.mx", Password, null), Ct);

        profile!.Email.ShouldBe("hola@cocinapatito.mx");
        await _users.Received(1).UpdateEmailAsync(_user.Id, "hola@cocinapatito.mx", Arg.Any<CancellationToken>());
        await _tokens.Received(1).RevokeAllExceptAsync(_user.Id, session, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _f.Audit.Received(1).WriteAsync(
            Arg.Is<AuditEntry>(a => a.Details!["fields"] == "email" && !a.Details.Values.Any(v => v.Contains('@'))), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Token_without_session_closes_every_session_when_the_email_changes()
    {
        await Service().UpdateProfileAsync(new UpdateProfileCommand(_user.Id, null, null, "hola@cocinapatito.mx", Password, null), Ct);

        await _tokens.Received(1).RevokeAllAsync(_user.Id, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Changing_to_an_email_of_another_user_is_refused()
    {
        _users.FindByEmailAsync("otra@cocinapatito.mx", Arg.Any<CancellationToken>()).Returns(new StaffUser(Guid.NewGuid(), "Otra", "h", true));

        var error = await Should.ThrowAsync<DomainException>(() => Service().UpdateProfileAsync(
            new UpdateProfileCommand(_user.Id, null, null, "otra@cocinapatito.mx", Password, null), Ct));

        error.Code.ShouldBe(DomainErrors.EmailAlreadyInUse);
        await _users.DidNotReceiveWithAnyArgs().UpdateEmailAsync(default, default!, Ct);
    }

    [Fact]
    public async Task Same_email_in_other_case_is_not_a_change()
    {
        var profile = await Service().UpdateProfileAsync(
            new UpdateProfileCommand(_user.Id, null, null, "CAJA@cocinapatito.mx", null, null), Ct);

        profile!.Email.ShouldBe("caja@cocinapatito.mx");
        _hasher.DidNotReceiveWithAnyArgs().Verify(default!, default!);
        await _f.Uow.DidNotReceiveWithAnyArgs().CommitAsync(Ct);
    }

    [Fact]
    public async Task Disabled_user_gets_no_profile()
    {
        var other = Guid.NewGuid();

        (await Service().GetProfileAsync(other, Ct)).ShouldBeNull();
        (await Service().UpdateProfileAsync(new UpdateProfileCommand(other, null, "x", null, null, null), Ct)).ShouldBeNull();
    }
}
