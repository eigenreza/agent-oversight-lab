using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Oversight.Systems.Persistence;

namespace Oversight.Systems.Http;

/// <summary>
/// Makes every write safe to retry. A client sends an Idempotency-Key header; the first call runs and its
/// response is stored; a repeat with the same key and the same payload gets the stored response back;
/// a repeat with the same key but a different payload is refused with 409.
/// </summary>
public sealed class IdempotencyFilter(SystemsDatabase database, TimeProvider clock) : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        HttpRequest request = context.HttpContext.Request;
        string key = request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return Problems.UnprocessableEntity(
                "Idempotency-Key header is required",
                "Every write to the enterprise systems must carry an Idempotency-Key header so that retries cannot duplicate the write.");
        }

        string route = $"{request.Method} {request.Path}";
        string requestHash = HashArguments(context.Arguments);

        using (SqliteConnection connection = database.Open())
        {
            IdempotencyRow? existing = await connection.QuerySingleOrDefaultAsync<IdempotencyRow>(
                "SELECT key, route, request_hash, status_code, response_body FROM idempotency_keys WHERE key = @key",
                new { key });
            if (existing is not null)
            {
                if (!string.Equals(existing.Route, route, StringComparison.Ordinal) ||
                    !string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                {
                    return Problems.Conflict(
                        "Idempotency-Key reused with a different request",
                        "This key was already used for a different operation or payload. Use a new key for a new write.");
                }

                return Results.Content(existing.ResponseBody, "application/json", Encoding.UTF8, (int)existing.StatusCode);
            }
        }

        object? result = await next(context);

        if (result is IValueHttpResult { Value: not null } valued && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } status)
        {
            string body = JsonSerializer.Serialize(valued.Value, valued.Value.GetType(), JsonOptions);
            using SqliteConnection connection = database.Open();
            await connection.ExecuteAsync(
                "INSERT OR IGNORE INTO idempotency_keys(key, route, request_hash, status_code, response_body, created_on) VALUES (@key, @route, @requestHash, @statusCode, @body, @createdOn)",
                new
                {
                    key,
                    route,
                    requestHash,
                    statusCode = status.StatusCode,
                    body,
                    createdOn = clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
                });
        }

        return result;
    }

    private static string HashArguments(IList<object?> arguments)
    {
        var payload = new StringBuilder();
        foreach (object? argument in arguments)
        {
            if (argument is null || argument is HttpContext || argument is CancellationToken)
            {
                continue;
            }

            Type type = argument.GetType();
            bool isContract = type.Namespace?.StartsWith("Oversight.Systems.Contracts", StringComparison.Ordinal) == true;
            if (argument is string || type.IsPrimitive || type.IsEnum || isContract)
            {
                payload.Append(JsonSerializer.Serialize(argument, type, JsonOptions)).Append('\n');
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload.ToString())));
    }
}
