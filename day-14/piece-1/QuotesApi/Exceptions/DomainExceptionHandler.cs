using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using QuotesApi.Models;

namespace QuotesApi.Exceptions;

//Translates domain invariant violations into 4xx problem responses.
//Registered before GlobalExceptionHandler; anything else falls through to it.
public sealed class DomainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not DomainException domainException)
        {
            return false;
        }

        var status = domainException is DomainNotFoundException
            ? StatusCodes.Status404NotFound
            : StatusCodes.Status400BadRequest;

        var problemDetails = new ProblemDetails
        {
            Type = "about:blank",
            Title = status == StatusCodes.Status404NotFound
                ? "Resource not found."
                : "A business rule was violated.",
            Status = status,
            Detail = domainException.Message,
            Instance = httpContext.Request.Path.ToString()
        };

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }
}
