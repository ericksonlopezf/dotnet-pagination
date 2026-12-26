// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Http;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Provides an exception handler that translates pagination cursor exceptions into RFC 9457 ProblemDetails responses.
/// </summary>
public sealed class PaginationExceptionHandler : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    /// <inheritdoc/>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not InvalidPaginationCursorException cursorException)
        {
            return false;
        }

        int statusCode;
        string title;
        string typeUri;

        if (cursorException is ExpiredPaginationCursorException)
        {
            statusCode = StatusCodes.Status410Gone;
            title = "Expired Pagination Cursor";
            typeUri = "https://tools.ietf.org/html/rfc9110#section-15.5.11";
        }
        else if (cursorException is ReplayedPaginationCursorException)
        {
            statusCode = StatusCodes.Status409Conflict;
            title = "Replayed Pagination Cursor";
            typeUri = "https://tools.ietf.org/html/rfc9110#section-15.5.10";
        }
        else
        {
            statusCode = StatusCodes.Status400BadRequest;
            title = "Invalid Pagination Cursor";
            typeUri = "https://tools.ietf.org/html/rfc9110#section-15.5.1";
        }

        var problemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = cursorException.Message,
            Type = typeUri
        };
        problemDetails.Extensions["cursor"] = cursorException.OpaqueCursor;

        var response = httpContext.Response;
        response.StatusCode = statusCode;
        await response.WriteAsJsonAsync(
            problemDetails,
            PaginationJsonSerializerContext.Default.ProblemDetails,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return true;
    }
}



