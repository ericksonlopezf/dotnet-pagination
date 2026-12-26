// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level08_ExtensibilityAndSeams : ILevel
{
    public int LevelNumber => 8;
    public string Title => "Custom Extensibility, DI Seam Replacement & Diagnostics";

    public async Task RunAsync()
    {
        // 1. Custom ICursorEncoder, ICursorReplayStore, ICursorDecoderRegistry
        ICursorEncoder customEncoder = new PrefixedBase64UrlEncoder("v3_custom:");
        string? encoded = customEncoder.Encode("99");
        string? decoded = await customEncoder.DecodeAsync(encoded);

        ICursorReplayStore customReplay = new ConcurrentSetReplayStore();
        bool firstAcquire = customReplay.TryAcquireNonce("nonce-abc", TimeSpan.FromMinutes(1));
        bool secondAcquire = await customReplay.TryAcquireNonceAsync("nonce-abc", TimeSpan.FromMinutes(1));

        var registry = new InMemoryCursorDecoderRegistry();
        registry.Register<int>(static s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
        bool foundDecoder = registry.TryGetDecoder<int>(out var intDecoder);
        int parsedVal = intDecoder!("123");
        bool unregistered = registry.Unregister<int>();
        registry.Clear();

        // 2. Custom IFilterOperatorProvider<ShowcaseProduct> & FilterExpressionExtensions (And/Or/Not)
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level08_ExtensibilityAndSeams));
        var operatorProvider = new StartsWithCiOperatorProvider();
        var customOpResults = await db.Products
            .AsNoTracking()
            .ApplyFilter(FilterParameters.From("Name%=Catalog Item 00"), operatorProvider)
            .OrderBy(p => p.Id)
            .ToPagedListAsync(new PaginationParameters(1, 10));

        Expression<Func<ShowcaseProduct, bool>> isCloud = p => p.Category == "Cloud";
        Expression<Func<ShowcaseProduct, bool>> isExpensive = p => p.Price >= 200m;
        Expression<Func<ShowcaseProduct, bool>> isArchived = p => p.Status == ShowcaseProductStatus.Archived;
        var combinedExpr = isCloud.And(isExpensive).Or(isArchived.Not());
        int combinedCount = await db.Products.AsNoTracking().CountAsync(combinedExpr);

        // 3. FilterUnknownFieldBehavior.Ignore vs ThrowException
        var ignoredFilterCount = await db.Products
            .AsNoTracking()
            .ApplyFilter(
                FilterParameters.From("UnknownProp=abc,Category=Books"),
                unknownFieldBehavior: FilterUnknownFieldBehavior.Ignore)
            .CountAsync();

        // 4. Diagnostics, Metrics, LogEvents & PaginationStartupSecurityWarning
        PaginationDiagnostics.LoggerFactory = NullLoggerFactory.Instance;
        using var meterListener = new MeterListener();
        PaginationDiagnostics.MeterFactory = null;
        _ = PaginationDiagnostics.LegacyCursorCounter;
        _ = PaginationDiagnostics.CreateLogger<ShowcaseProduct>();

        PaginationLogEvents.LogCursorExpired(null, "c_exp", DateTimeOffset.UtcNow);
        PaginationLogEvents.LogCursorTampered(null, "c_tamp");
        PaginationLogEvents.LogCursorReplayed(null, "c_rep", "n1");
        PaginationMetrics.RecordCursorError("tampered");
        PaginationMetrics.RecordOffsetQuery(1, 20);
        PaginationMetrics.RecordKeysetQuery(20);

        var env = new DummyHostEnvironment { EnvironmentName = Environments.Development };
        var startupServices = new ServiceCollection();
        startupServices.AddLogging();
        startupServices.AddSingleton<IHostEnvironment>(env);
        startupServices.AddPagination();
        await using var startupProvider = startupServices.BuildServiceProvider();
        var warningService = startupProvider.GetServices<IHostedService>().FirstOrDefault();
        if (warningService is not null)
        {
            await warningService.StartAsync(CancellationToken.None);
            await warningService.StopAsync(CancellationToken.None);
        }

        if (decoded != "99" || !firstAcquire || secondAcquire || !foundDecoder || parsedVal != 123 ||
            !unregistered || customOpResults.Count == 0 || combinedCount == 0 || ignoredFilterCount == 0)
        {
            throw new InvalidOperationException("Extensibility seam validation failed.");
        }

        Console.WriteLine($"  Custom Seams : encoderDecoded={decoded}, replayFirst={firstAcquire}, replaySecond={secondAcquire}");
        Console.WriteLine($"  Filter/Expr  : customOpCount={customOpResults.Count}, combined={combinedCount}, ignoreUnknown={ignoredFilterCount}");
    }

    private sealed class PrefixedBase64UrlEncoder : ICursorEncoder
    {
        private readonly string _prefix;
        public PrefixedBase64UrlEncoder(string prefix) => _prefix = prefix;

        public string? Encode(string? rawCursor) =>
            rawCursor is null ? null : Convert.ToBase64String(Encoding.UTF8.GetBytes(_prefix + rawCursor));

        public string? Decode(string? opaqueCursor)
        {
            if (string.IsNullOrEmpty(opaqueCursor)) return null;
            string raw = Encoding.UTF8.GetString(Convert.FromBase64String(opaqueCursor));
            return raw.StartsWith(_prefix, StringComparison.Ordinal) ? raw[_prefix.Length..] : throw new InvalidPaginationCursorException("Prefix mismatch", opaqueCursor);
        }

        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Decode(opaqueCursor));
    }

    private sealed class ConcurrentSetReplayStore : ICursorReplayStore
    {
        private readonly ConcurrentDictionary<string, byte> _seen = new(StringComparer.Ordinal);
        public bool TryAcquireNonce(string nonce, TimeSpan timeToLive) => _seen.TryAdd(nonce, 0);
        public Task<bool> TryAcquireNonceAsync(string nonce, TimeSpan timeToLive, CancellationToken cancellationToken = default)
            => Task.FromResult(TryAcquireNonce(nonce, timeToLive));
    }

    private sealed class StartsWithCiOperatorProvider : IFilterOperatorProvider<ShowcaseProduct>
    {
        public IReadOnlyDictionary<string, FilterOperatorHandler<ShowcaseProduct>> Operators { get; } =
            new Dictionary<string, FilterOperatorHandler<ShowcaseProduct>>(StringComparer.OrdinalIgnoreCase)
            {
                ["%="] = static (prop, val) =>
                {
                    var method = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
                    return Expression.Call(prop, method, Expression.Constant(val));
                }
            };
    }

    private sealed class DummyHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Showcase";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
