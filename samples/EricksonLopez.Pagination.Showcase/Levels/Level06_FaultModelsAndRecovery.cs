// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level06_FaultModelsAndRecovery : ILevel
{
    public int LevelNumber => 6;
    public string Title => "Fault Models, Cryptographic Security, ProblemDetails & Result Pattern";

    public async Task RunAsync()
    {
        byte[] key = ShowcaseCryptoHelper.CreateEphemeralKeyBytes();
        var replayStore = new InMemoryCursorReplayStore(maxCapacity: 1_000);
        using var encoder = new HmacCursorEncoder(
            secretKey: key,
            timeToLive: TimeSpan.FromMinutes(5),
            clockSkewTolerance: TimeSpan.FromSeconds(10),
            replayStore: replayStore);

        // 1. Valid encode + async decode + replay rejection
        string token = encoder.Encode("1042")!;
        string? decoded = await encoder.DecodeAsync(token);
        if (decoded != "1042")
        {
            throw new InvalidOperationException("HmacCursorEncoder.DecodeAsync failed to decode valid token.");
        }

        bool replayCaught = false;
        try
        {
            _ = await encoder.DecodeAsync(token);
        }
        catch (ReplayedPaginationCursorException ex)
        {
            replayCaught = ex.Nonce is not null;
        }

        if (!replayCaught)
        {
            throw new InvalidOperationException("Expected ReplayedPaginationCursorException on second cursor use.");
        }

        // 2. Tamper detection
        string tampered = token[..^2] + "XX";
        bool tamperCaught = false;
        try
        {
            _ = encoder.Decode(tampered);
        }
        catch (InvalidPaginationCursorException)
        {
            tamperCaught = true;
        }

        // 3. PaginationExceptionHandler.TryHandleAsync -> HTTP 400 ProblemDetails
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProblemDetails();
        await using var sp = services.BuildServiceProvider();

        var handler = new PaginationExceptionHandler();
        var httpContext = new DefaultHttpContext { RequestServices = sp };
        httpContext.Response.Body = new MemoryStream();

        bool handledExpired = await handler.TryHandleAsync(
            httpContext,
            new ExpiredPaginationCursorException(token, DateTimeOffset.UtcNow.AddMinutes(-1)),
            default);
        int statusAfterExpired = httpContext.Response.StatusCode;

        var replayCtx = new DefaultHttpContext { RequestServices = sp };
        replayCtx.Response.Body = new MemoryStream();
        bool handledReplay = await handler.TryHandleAsync(
            replayCtx,
            new ReplayedPaginationCursorException("Replay", new InvalidOperationException("inner"), token, "n1"),
            default);

        var unhandledCtx = new DefaultHttpContext { RequestServices = sp };
        bool handledOther = await handler.TryHandleAsync(unhandledCtx, new InvalidOperationException("unrelated"), default);

        // 4. EricksonLopez.Pagination.Result functional mapping
        var okResult = await EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync(() =>
            Task.FromResult<IPagedList<int>>(PagedList<int>.WithCount([1, 2, 3], PaginationParameters.Default, 3)));

        var errResult = await EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync<IPagedList<int>>(() =>
            Task.FromException<IPagedList<int>>(new ReplayedPaginationCursorException("Replayed", token, "nonce-1")));

        _ = PaginationErrors.InvalidCursor;
        _ = PaginationErrors.ExpiredCursor;
        _ = PaginationErrors.ReplayedCursor;

        if (!tamperCaught || !handledExpired || statusAfterExpired != 410 || !handledReplay ||
            replayCtx.Response.StatusCode != 409 || handledOther ||
            okResult.IsFailure || errResult.IsSuccess)
        {
            throw new InvalidOperationException("Fault model or Result mapping assertion failed.");
        }

        Console.WriteLine($"  Security Guards   : replayCaught={replayCaught}, tamperCaught={tamperCaught}");
        Console.WriteLine($"  ProblemDetails    : expiredStatus={statusAfterExpired}, handledReplay={handledReplay}, ignoredOther={!handledOther}");
        Console.WriteLine($"  Result Pattern    : okCount={okResult.Value.Count}, errCode={errResult.Error.Code}");
    }
}
