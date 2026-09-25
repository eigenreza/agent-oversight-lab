using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Oversight.Systems.Http;

/// <summary>Problem Details responses with the same shape for every error the mock systems produce.</summary>
public static class Problems
{
    public static IResult NotFound(string what, string id) =>
        Results.Problem(
            title: $"{what} not found",
            detail: $"No {what.ToLowerInvariant()} with id '{id}' exists.",
            statusCode: StatusCodes.Status404NotFound,
            type: "https://httpstatuses.io/404");

    public static IResult UnprocessableEntity(string title, string detail) =>
        Results.Problem(
            title: title,
            detail: detail,
            statusCode: StatusCodes.Status422UnprocessableEntity,
            type: "https://httpstatuses.io/422");

    public static IResult Conflict(string title, string detail) =>
        Results.Problem(
            title: title,
            detail: detail,
            statusCode: StatusCodes.Status409Conflict,
            type: "https://httpstatuses.io/409");

    public static ProblemDetails TooManyRequests() => new()
    {
        Title = "Too many requests",
        Detail = "The enterprise systems accept a limited number of requests per minute. Retry after the window resets.",
        Status = StatusCodes.Status429TooManyRequests,
        Type = "https://httpstatuses.io/429",
    };
}
