using System.Text.Json;
using System.Text.Json.Serialization;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Application.Bills;
using Microsoft.AspNetCore.Mvc;

namespace MichiPey.Api.Contracts;

// Public JSON contracts of the API (camelCase). Requests reject unknown properties, so a client cannot
// set fields it is not supposed to (mass assignment, OWASP A01).

/// <summary>Body of <c>POST /api/auth/login</c>.</summary>
/// <param name="Email">E-mail.</param>
/// <param name="Password">Password.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoginRequest(string Email, string Password);

/// <summary>Body of <c>POST /api/auth/refresh</c> and <c>POST /api/auth/logout</c>.</summary>
/// <param name="RefreshToken">Refresh token.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RefreshRequest(string RefreshToken);

/// <summary>Current user, from <c>GET /api/auth/me</c>.</summary>
/// <param name="Id">User identifier.</param>
/// <param name="DisplayName">Display name.</param>
public sealed record MeResponse(Guid Id, string DisplayName);

/// <summary>One participant of <see cref="CreateBillRequest"/>.</summary>
/// <param name="Label">Optional nickname (D14); empty becomes "Persona N".</param>
/// <param name="Amount">Share, only for <c>CUSTOM</c>.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ParticipantRequest(string? Label = null, decimal? Amount = null);

/// <summary>Body of <c>POST /api/bills</c>.</summary>
/// <param name="Title">Title, 1 to 80 characters.</param>
/// <param name="TotalAmount">Total, at most two decimals.</param>
/// <param name="SplitMethod"><c>EQUAL</c> or <c>CUSTOM</c>.</param>
/// <param name="Participants">1 to 20 participants in order.</param>
/// <param name="CurrencyCode">Only <c>MXN</c> (default).</param>
/// <param name="BankAccountId">Receiving account; omit to use the default one.</param>
/// <example>
/// <code>
/// { "title": "Mesa 4", "totalAmount": 1000.00, "currencyCode": "MXN", "splitMethod": "EQUAL",
///   "participants": [ {}, { "label": "Ana" }, {} ] }
/// </code>
/// </example>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateBillRequest(
    string Title, decimal TotalAmount, string SplitMethod, IReadOnlyList<ParticipantRequest> Participants, string CurrencyCode = "MXN",
    Guid? BankAccountId = null);

/// <summary>Message of the SSE stream <c>GET /api/bills/{id}/events</c>.</summary>
/// <param name="Change">What changed (<c>SNAPSHOT</c> for the first message, <c>PING</c> for keep-alives).</param>
/// <param name="Bill">Current state of the bill; null for keep-alives.</param>
public sealed record BillStreamMessage(string Change, BillView? Bill);

/// <summary>Source-generated JSON serializers of the API contracts.</summary>
[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(RefreshRequest))]
[JsonSerializable(typeof(SessionTokens))]
[JsonSerializable(typeof(MeResponse))]
[JsonSerializable(typeof(CreateBillRequest))]
[JsonSerializable(typeof(BillView))]
[JsonSerializable(typeof(QrView))]
[JsonSerializable(typeof(BankAccount))]
[JsonSerializable(typeof(IReadOnlyList<BankAccount>))]
[JsonSerializable(typeof(BillStreamMessage))]
[JsonSerializable(typeof(ProblemDetails))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
public sealed partial class ApiJsonContext : JsonSerializerContext;
