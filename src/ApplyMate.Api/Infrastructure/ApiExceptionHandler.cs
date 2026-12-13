using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;

namespace ApplyMate.Api;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var correlationId = httpContext.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
            ?? httpContext.TraceIdentifier;

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Request aborted by client. Path={Path} CorrelationId={CorrelationId}",
                httpContext.Request.Path, correlationId);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (statusCode, code, message) = exception switch
        {
            GeminiApiException geminiEx => MapGeminiException(geminiEx),
            BadHttpRequestException badReq => (StatusCodes.Status400BadRequest, "BAD_REQUEST", badReq.Message),
            ArgumentException argEx => (StatusCodes.Status400BadRequest, "VALIDATION_ERROR", argEx.Message),
            JsonException => (StatusCodes.Status400BadRequest, "INVALID_JSON", "The request body contains invalid JSON."),
            KeyNotFoundException notFoundEx => (StatusCodes.Status404NotFound, "NOT_FOUND", notFoundEx.Message),
            InvalidOperationException invEx => (StatusCodes.Status400BadRequest, "INVALID_OPERATION", invEx.Message),
            TimeoutException => (StatusCodes.Status504GatewayTimeout, "TIMEOUT", "The upstream operation timed out."),
            _ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", "An unexpected server error occurred.")
        };

        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled API error. Code={Code} Path={Path} CorrelationId={CorrelationId}",
                code, httpContext.Request.Path, correlationId);
        }
        else
        {
            if (httpContext.RequestServices.GetService<IHostEnvironment>()?.IsEnvironment("Testing") == true)
            {
                logger.LogWarning(exception,
                    "Handled client/domain error. Status={Status} Code={Code} Path={Path} CorrelationId={CorrelationId} Message={Message}",
                    statusCode, code, httpContext.Request.Path, correlationId, message);
            }
            else
            {
                logger.LogWarning("Handled client/domain error. Status={Status} Code={Code} Path={Path} CorrelationId={CorrelationId} Message={Message}",
                    statusCode, code, httpContext.Request.Path, correlationId, message);
            }
        }

        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = "application/json";

        var payload = new ApiErrorResponse(message, code, correlationId);
        await httpContext.Response.WriteAsJsonAsync(payload, cancellationToken);
        return true;
    }

    private static (int StatusCode, string Code, string Message) MapGeminiException(GeminiApiException ex) =>
        ex.Category switch
        {
            GeminiErrorCategory.NotConfigured => (StatusCodes.Status400BadRequest, "GEMINI_NOT_CONFIGURED", ex.SafeMessage),
            GeminiErrorCategory.AuthenticationFailed => (StatusCodes.Status502BadGateway, "GEMINI_AUTH_FAILED", ex.SafeMessage),
            GeminiErrorCategory.ModelUnavailable => (StatusCodes.Status502BadGateway, "GEMINI_MODEL_UNAVAILABLE", ex.SafeMessage),
            GeminiErrorCategory.RateLimited or GeminiErrorCategory.QuotaExceeded => (StatusCodes.Status429TooManyRequests, "GEMINI_RATE_LIMITED", ex.SafeMessage),
            GeminiErrorCategory.Timeout => (StatusCodes.Status504GatewayTimeout, "GEMINI_TIMEOUT", ex.SafeMessage),
            GeminiErrorCategory.InvalidRequest => (StatusCodes.Status400BadRequest, "GEMINI_INVALID_REQUEST", ex.SafeMessage),
            _ => (StatusCodes.Status502BadGateway, "GEMINI_UPSTREAM_ERROR", ex.SafeMessage)
        };
}
