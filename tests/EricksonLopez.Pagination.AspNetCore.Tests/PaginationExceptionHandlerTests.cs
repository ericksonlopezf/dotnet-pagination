// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EricksonLopez.Pagination.AspNetCore.Tests;

public class PaginationExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_NonCursorException_ReturnsFalse()
    {
        var handler = new PaginationExceptionHandler();
        var context = new DefaultHttpContext();

        var result = await handler.TryHandleAsync(context, new InvalidOperationException("Normal error"), CancellationToken.None);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task TryHandleAsync_CursorException_ReturnsTrueAndWritesResponse()
    {
        var handler = new PaginationExceptionHandler();
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection().BuildServiceProvider();
        var stream = new MemoryStream();
        context.Response.Body = stream;

        var exception = new InvalidPaginationCursorException("Bad cursor", "invalid-value", new InvalidOperationException());

        var result = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        result.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        context.Response.ContentType.Should().StartWith("application/problem+json");

        stream.Position = 0;
        using var reader = new StreamReader(stream);
        var responseBody = await reader.ReadToEndAsync();

        responseBody.Should().Contain("Invalid Pagination Cursor");
        responseBody.Should().Contain("Bad cursor");
        responseBody.Should().Contain("invalid-value");
        responseBody.Should().Contain("https://tools.ietf.org/html/rfc9110#section-15.5.1");
        responseBody.Should().Contain("\"cursor\":");
    }

    [Fact]
    public async Task TryHandleAsync_ExpiredCursorException_Returns410GoneProblemDetails()
    {
        var handler = new PaginationExceptionHandler();
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection().BuildServiceProvider();
        var stream = new MemoryStream();
        context.Response.Body = stream;

        var exception = new ExpiredPaginationCursorException("expired-cursor", DateTimeOffset.UtcNow.AddMinutes(-5));

        var result = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        result.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status410Gone);
        context.Response.ContentType.Should().StartWith("application/problem+json");

        stream.Position = 0;
        using var reader = new StreamReader(stream);
        var responseBody = await reader.ReadToEndAsync();

        responseBody.Should().Contain("Expired Pagination Cursor");
        responseBody.Should().Contain("expired-cursor");
        responseBody.Should().Contain("https://tools.ietf.org/html/rfc9110#section-15.5.11");
    }

    [Fact]
    public async Task TryHandleAsync_ReplayedCursorException_Returns409ConflictProblemDetails()
    {
        var handler = new PaginationExceptionHandler();
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection().BuildServiceProvider();
        var stream = new MemoryStream();
        context.Response.Body = stream;

        var exception = new ReplayedPaginationCursorException("replayed-cursor");

        var result = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        result.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        context.Response.ContentType.Should().StartWith("application/problem+json");

        stream.Position = 0;
        using var reader = new StreamReader(stream);
        var responseBody = await reader.ReadToEndAsync();

        responseBody.Should().Contain("Replayed Pagination Cursor");
        responseBody.Should().Contain("replayed-cursor");
        responseBody.Should().Contain("https://tools.ietf.org/html/rfc9110#section-15.5.10");
    }
}





