// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AotSmokeTest.Generated;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.Blazor;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Generated;
using EricksonLopez.Pagination.Grpc;
using EricksonLopez.Pagination.Redis;
using EricksonLopez.Pagination.Relay;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable S1118, S927, S6966
namespace EricksonLopez.Pagination.AotSmokeTest;

[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF Core DbContext construction warning, not EricksonLopez.Pagination")]
[UnconditionalSuppressMessage("AOT", "IL2026", Justification = "EF Core DbContext construction warning, not EricksonLopez.Pagination")]
public class AppDbContext : DbContext
{
    public DbSet<User> Users => Set<User>();
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseSqlite("DataSource=:memory:");
}

[GenerateFilterProvider]
public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public readonly record struct CustomCursorKey(int Value) : IParsable<CustomCursorKey>
{
    public static CustomCursorKey Parse(string s, IFormatProvider? provider)
        => new(int.Parse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture));

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out CustomCursorKey result)
    {
        if (int.TryParse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture, out var v))
        {
            result = new CustomCursorKey(v);
            return true;
        }
        result = default;
        return false;
    }

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

class Program
{
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "EF Core DbContext warning, not EricksonLopez.Pagination")]
    [UnconditionalSuppressMessage("AOT", "IL2026", Justification = "EF Core DbContext warning, not EricksonLopez.Pagination")]
    static async Task<int> Main(string[] args)
    {
        Console.WriteLine("Starting Native AOT smoke test...");

        // 1. Abstractions: Value equality & Offset / Cursor / Filter / Sort Parameters
        var offsetParams = new PaginationParameters { Page = 1, PageSize = 10 };
        if (default(PaginationParameters) != PaginationParameters.Default)
            return Fail("default(PaginationParameters) != Default");

        var users = new[]
        {
            new User { Id = 1, Name = "Alice", IsActive = true, CreatedAt = DateTime.UnixEpoch },
            new User { Id = 2, Name = "Bob", IsActive = false, CreatedAt = DateTime.UnixEpoch.AddDays(1) }
        };

        var pagedList = DefaultPagedListFactory.Instance.CreatePagedList(
            users, totalCount: users.Length, page: offsetParams.Page, pageSize: offsetParams.PageSize, hasNextPage: null);
        Console.WriteLine($"Offset Count: {pagedList.Count}, TotalPages: {pagedList.TotalPages}");

        // 2. Core: CursorPagedList + CountedCursorPagedList + LazyMap
        var cursorPagedList = new CursorPagedList<User>(users, startCursor: "start", endCursor: "end", hasPreviousPage: false, hasNextPage: false);
        var countedCursor = new CountedCursorPagedList<User>(users, totalCount: 2, startCursor: "start", endCursor: "end", hasPreviousPage: false, hasNextPage: false);
        var mapped = pagedList.LazyMap(u => u.Name);
        if (mapped.Count != 2 || countedCursor.ExactTotalCount != 2)
            return Fail("PagedList / CountedCursorPagedList / LazyMap check failed");

        // 3. Core: HmacCursorEncoder (Decode + DecodeAsync + ReplayStore) & Base64CursorEncoder
        var replayStore = new InMemoryCursorReplayStore(maxCapacity: 100);
        using var hmac = new HmacCursorEncoder(
            "a-very-long-secret-key-for-hmac-32-chars!!"u8,
            timeToLive: TimeSpan.FromMinutes(5),
            replayStore: replayStore);
        var encodedHmac = hmac.Encode("cursor_123");
        var decodedHmacAsync = await hmac.DecodeAsync(encodedHmac).ConfigureAwait(false);
        if (decodedHmacAsync != "cursor_123")
            return Fail("HmacCursorEncoder.DecodeAsync failed");

        var b64 = new Base64CursorEncoder();
        var decodedB64 = await b64.DecodeAsync(b64.Encode("cursor_456")).ConfigureAwait(false);
        if (decodedB64 != "cursor_456")
            return Fail("Base64CursorEncoder.DecodeAsync failed");

        // 4. Abstractions: Sort & Filter parsing
        var sort = SortParameters.From("Name asc, Id desc");
        var filter = FilterParameters.From("Name~=Ali|Name=Bob,Id>=1,IsActive=true");
        if (!sort.HasValue || !filter.HasValue)
            return Fail("SortParameters / FilterParameters failed");

        // 5. SourceGenerators: FilterProviderGenerator (reflection-free AOT filtering)
        var filterExpr = UserFilterProvider.Instance.Build(filter);
        if (filterExpr is null)
            return Fail("UserFilterProvider returned null");
        var matched = users.Where(filterExpr.Compile()).ToList();
        if (matched.Count != 1 || matched[0].Name != "Alice")
            return Fail("UserFilterProvider predicate evaluation failed");

        // 6. SourceGenerators: CursorDecoderGenerator (ModuleInitializer + DI registration + custom IParsable)
        var services = new ServiceCollection();
        services.AddAotCursorDecoders();
        services.AddPaginationBlazor();
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<ICursorDecoderRegistry>();
        if (!registry.TryGetDecoder<CustomCursorKey>(out var directDecoder) || directDecoder is null || directDecoder("42").Value != 42)
            return Fail("Direct SharedRegistry TryGetDecoder<CustomCursorKey> failed");
        var customParams = new CursorPaginationParameters { After = hmac.Encode("42") };
        var decodedKey = await DecodeCustomKeyAsync(customParams, hmac, registry).ConfigureAwait(false);
        if (decodedKey is null || decodedKey.Value.Value != 42)
            return Fail("AOT CursorDecoderRegistry failed");

        // 7. AspNetCore: PagedResponse, CursorPagedResponse, source-gen JSON serialization
        var aspPagedResponse = new PagedResponse<User>
        {
            Items = pagedList,
            TotalCount = pagedList.TotalCount,
            Page = pagedList.Page,
            PageSize = pagedList.PageSize,
            TotalPages = pagedList.TotalPages,
            HasNextPage = pagedList.HasNextPage,
            HasPreviousPage = pagedList.HasPreviousPage
        };
        var aspCursorResponse = new CursorPagedResponse<User>
        {
            Edges = [new AspNetCore.Edge<User> { Node = users[0], Cursor = "c1" }],
            PageInfo = new RelayPageInfo { HasNextPage = true, HasPreviousPage = false, StartCursor = "c1", EndCursor = "c1" }
        };
        var pageInfoJson = JsonSerializer.Serialize(
            aspCursorResponse.PageInfo,
            PaginationJsonSerializerContext.Default.RelayPageInfo);
        if (aspPagedResponse.Items.Count != 2 || aspCursorResponse.Edges.Count != 1 || !pageInfoJson.Contains("\"hasNextPage\":true", StringComparison.Ordinal))
            return Fail("AspNetCore models / JsonSerializerContext failed");

        // 8. Relay: ToRelayConnection with signed ICursorEncoder
        var relayConnection = cursorPagedList.ToRelayConnection(u => u.Id.ToString(CultureInfo.InvariantCulture), hmac);
        if (relayConnection.Edges.Count != 2 || string.IsNullOrEmpty(relayConnection.PageInfo.StartCursor))
            return Fail("Relay ToRelayConnection failed");

        // 9. Grpc: Message conversions (ToParameters & ToMessage)
        var grpcMsg = new PaginationParametersMessage { Page = 2, PageSize = 25 };
        var grpcParams = grpcMsg.ToParameters();
        var grpcPaged = pagedList.ToMessage();
        if (grpcParams.Page != 2 || grpcParams.PageSize != 25 || grpcPaged.TotalCount != 2)
            return Fail("Grpc conversion failed");

        // 10. Result: ExecuteResultAsync
        var resultSuccess = await EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync(
            () => Task.FromResult<IPagedList<User>>(pagedList)).ConfigureAwait(false);
        var resultFailure = await EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync<IPagedList<User>>(
            () => Task.FromException<IPagedList<User>>(new InvalidPaginationCursorException("bad", "tok"))).ConfigureAwait(false);
        if (!resultSuccess.IsSuccess || resultFailure.IsSuccess)
            return Fail("Result ExecuteResultAsync failed");

        // 11. Redis & Blazor AOT-compatible options/types
        var redisOpts = new RedisCursorReplayStoreOptions { KeyPrefix = "aot:" };
        var uiOpts = PaginationUIOptions.Bootstrap;
        if (redisOpts.KeyPrefix != "aot:" || string.IsNullOrEmpty(uiOpts.ActiveClass))
            return Fail("Redis / Blazor options failed");

        // 12. EntityFrameworkCore AOT-safe KeysetBuilder chain construction (and IVT verification)
        var efQuery = Enumerable.Empty<User>().AsQueryable();
        var keysetBuilder = efQuery.Keyset(new CursorPaginationParameters { First = 10 }, cursorEncoder: hmac)
            .Ascending(u => u.Id)
            .WithTenant("tenant-aot");
        if (keysetBuilder is null)
            return Fail("EF Core KeysetBuilder failed");

        Console.WriteLine("SUCCESS: All AOT-compatible packages and source generators executed cleanly!");
        return 0;
    }

    [UnconditionalSuppressMessage("AOT", "IL2026", Justification = "AOT-safe when ICursorDecoderRegistry is provided by CursorDecoderGenerator")]
    private static ValueTask<CustomCursorKey?> DecodeCustomKeyAsync(
        CursorPaginationParameters parameters,
        ICursorEncoder encoder,
        ICursorDecoderRegistry registry)
        => parameters.DecodeAfterAsync<CustomCursorKey>(encoder, registry);

    private static int Fail(string message)
    {
        Console.Error.WriteLine($"FAILURE: {message}");
        return 1;
    }
}
