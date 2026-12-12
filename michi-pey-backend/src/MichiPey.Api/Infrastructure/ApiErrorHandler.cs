using MichiPey.Application.Abstractions;
using MichiPey.Application.Bills;
using MichiPey.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace MichiPey.Api.Infrastructure;

/// <summary>
/// Turns exceptions into RFC 9457 problem responses with a stable <c>code</c>. Internal details (stack
/// traces, SQL, Pey messages) never reach the client (OWASP A10 Mishandling of Exceptional Conditions).
/// </summary>
internal sealed partial class ApiErrorHandler(IProblemDetailsService problems, ILogger<ApiErrorHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, title) = exception switch
        {
            DomainException ex => (StatusFor(ex.Code), ex.Code, ex.Message),
            NotFoundException ex => (StatusCodes.Status404NotFound, ex.Code, "Not found."),
            PeyException { ErrorCode: PeyException.NotConfigured }
                => (StatusCodes.Status503ServiceUnavailable, "PEY_NOT_CONFIGURED", "The Pey API key is not configured on the server."),
            PeyException { IsTransient: true } => (StatusCodes.Status503ServiceUnavailable, "PEY_UNAVAILABLE", "Pey is not available right now. Try again."),
            PeyException => (StatusCodes.Status502BadGateway, "PEY_REJECTED", "Pey rejected the request."),
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "staff_user_email_hash_key" }
                => (StatusCodes.Status409Conflict, DomainErrors.EmailAlreadyInUse, "This e-mail address is already registered."),
            PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.LockNotAvailable }
                => (StatusCodes.Status409Conflict, "CONCURRENT_UPDATE", "Another request changed the same data. Try again."),
            BadHttpRequestException ex => (ex.StatusCode, "INVALID_REQUEST", "The request is not valid."),
            _ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", "Unexpected error."),
        };

        if (status >= 500)
        {
            LogServerError(logger, exception, code);
        }
        else if (exception is PeyException pey)
        {
            LogPeyRejected(logger, pey.StatusCode, pey.ErrorCode ?? "none");
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Type = $"https://michipey.dev/errors/{code.ToLowerInvariant()}" };
        problem.Extensions["code"] = code;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
    }

    internal static int StatusFor(string code) => code switch
    {
        DomainErrors.ParticipantNotFound => StatusCodes.Status404NotFound,
        DomainErrors.BillNotOpen or DomainErrors.BillHasPayments or DomainErrors.BillHasNoPayments or DomainErrors.ParticipantAlreadyPaid
            or DomainErrors.QrAttemptNotActive
            => StatusCodes.Status409Conflict,
        DomainErrors.QrRequestedTooSoon => StatusCodes.Status429TooManyRequests,
        DomainErrors.EmailAlreadyInUse => StatusCodes.Status409Conflict,
        DomainErrors.TermsAcceptanceRequired => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Request failed with {Code}")]
    private static partial void LogServerError(ILogger logger, Exception exception, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pey rejected a request: HTTP {StatusCode}, code {Code}")]
    private static partial void LogPeyRejected(ILogger logger, int? statusCode, string code);
}
