// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.LinqToDB;
using LinqToDB;
using LinqToDB.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.LinqToDB.Tests;

[Collection("PaginationDiagnostics")]
public sealed class LinqToDBAdvancedKeysetTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public LinqToDBAdvancedKeysetTests()
    {
        _connection = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    private TestDataConnection GetDatabase()
    {
        var options = new DataOptions<TestDataConnection>(new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString));
        var context = new TestDataConnection(options);

        try
        {
            context.CreateTable<TestEntity>();
            var baseDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var entities = Enumerable.Range(1, 50).Select(i => new TestEntity
            {
                Id = i,
                Name = $"Entity {i:D3}",
                NullableId = i % 5 == 0 ? null : i,
                StateValue = i % 2 == 0 ? TestState.Two : TestState.One,
                CreatedAt = baseDate.AddDays(i % 10)
            });
            context.BulkCopy(entities);
        }
        catch
        {
            // Table might already exist
        }

        return context;
    }

    [Fact]
    public async Task Keyset_ThreeColumnComposite_Ascending_TraversesAllPages()
    {
        using var db = GetDatabase();

        var allItems = new List<TestEntity>();
        string? nextCursor = null;

        do
        {
            var pageCursor = new CursorPaginationParameters { First = 10, After = nextCursor };
            var page = await db.Entities
                .Keyset(pageCursor)
                .Ascending(e => e.CreatedAt)
                .Ascending(e => e.StateValue)
                .Ascending(e => e.Id)
                .ToCursorPagedListAsync();

            allItems.AddRange(page);
            nextCursor = page.EndCursor;
        }
        while (!string.IsNullOrEmpty(nextCursor) && allItems.Count < 50);

        allItems.Count.Should().Be(50);
        var sortedExpected = allItems
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => e.StateValue)
            .ThenBy(e => e.Id)
            .ToList();

        allItems.Select(e => e.Id).Should().Equal(sortedExpected.Select(e => e.Id));
    }

    [Fact]
    public async Task Keyset_BackwardNavigation_WithBeforeCursor_ReturnsPrecedingPage()
    {
        using var db = GetDatabase();

        // 1. Get first page
        var page1 = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 10 })
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        // 2. Get second page
        var page2 = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 10, After = page1.EndCursor })
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        page2[0].Id.Should().Be(11);

        // 3. Navigate backward from page 2 using Before cursor
        var backwardPage = await db.Entities
            .Keyset(new CursorPaginationParameters { Last = 10, Before = page2.StartCursor })
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        backwardPage.Select(e => e.Id).Should().Equal(page1.Select(e => e.Id));
    }

    [Fact]
    public async Task Keyset_WithCustomEncoder_EncodesAndDecodesSuccessfully()
    {
        using var db = GetDatabase();
        var customEncoder = new Base64CursorEncoder();

        var page = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 5 }, cursorEncoder: customEncoder)
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        page.Count.Should().Be(5);
        page.EndCursor.Should().NotBeNullOrEmpty();

        var page2 = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 5, After = page.EndCursor }, cursorEncoder: customEncoder)
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        page2[0].Id.Should().Be(6);
    }

    [Fact]
    public async Task Keyset_WithCancellationToken_HonorsCancellation()
    {
        using var db = GetDatabase();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = async () =>
        {
            await db.Entities
                .Keyset(new CursorPaginationParameters { First = 10 })
                .Ascending(e => e.Id)
                .ToCursorPagedListAsync(cancellationToken: cts.Token);
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void WithTenant_EmptyOrWhitespace_ThrowsArgumentException(string tenantId)
    {
        using var db = GetDatabase();
        var builder = db.Entities.Keyset(new CursorPaginationParameters());
        var act = () => builder.WithTenant(tenantId);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void WithTenant_ProducesDifferentFingerprintPerTenant()
    {
        using var db = GetDatabase();
        var builderBase = db.Entities
            .Keyset(new CursorPaginationParameters())
            .Ascending(e => e.Id);

        var builderTenant1 = builderBase.WithTenant("tenant-1");
        var builderTenant2 = builderBase.WithTenant("tenant-2");

        var fpBase = builderBase.GetKeysetSchemaFingerprint();
        var fpTenant1 = builderTenant1.GetKeysetSchemaFingerprint();
        var fpTenant2 = builderTenant2.GetKeysetSchemaFingerprint();

        fpTenant1.Should().NotBe(fpBase);
        fpTenant2.Should().NotBe(fpBase);
        fpTenant1.Should().NotBe(fpTenant2);
    }

    [Fact]
    public async Task WithTenant_RejectsCursorFromDifferentTenant()
    {
        using var db = GetDatabase();
        var paramsPage1 = new CursorPaginationParameters { First = 2 };

        // Page 1 for tenant-A
        var builderTenantA = db.Entities
            .Keyset(paramsPage1)
            .WithTenant("tenant-A")
            .Ascending(e => e.Id);

        var page1 = await builderTenantA.ToCursorPagedListAsync();
        page1.EndCursor.Should().NotBeNullOrEmpty();

        // Attempt to use tenant-A cursor in tenant-B query
        var paramsPage2 = new CursorPaginationParameters
        {
            First = 2,
            After = page1.EndCursor
        };

        var builderTenantB = db.Entities
            .Keyset(paramsPage2)
            .WithTenant("tenant-B")
            .Ascending(e => e.Id);

        var act = async () => await builderTenantB.ToCursorPagedListAsync();
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.WithMessage("*different keyset*");
    }

    [Fact]
    public async Task WithTenant_AcceptsCursorFromSameTenant()
    {
        using var db = GetDatabase();
        var paramsPage1 = new CursorPaginationParameters { First = 2 };

        // Page 1 for tenant-A
        var builderTenantA = db.Entities
            .Keyset(paramsPage1)
            .WithTenant("tenant-A")
            .Ascending(e => e.Id);

        var page1 = await builderTenantA.ToCursorPagedListAsync();
        page1.EndCursor.Should().NotBeNullOrEmpty();

        // Page 2 for tenant-A using same tenant
        var paramsPage2 = new CursorPaginationParameters
        {
            First = 2,
            After = page1.EndCursor
        };

        var builderTenantAPage2 = db.Entities
            .Keyset(paramsPage2)
            .WithTenant("tenant-A")
            .Ascending(e => e.Id);

        var page2 = await builderTenantAPage2.ToCursorPagedListAsync();
        page2.Count.Should().Be(2);
        page2[0].Id.Should().Be(3);
        page2[1].Id.Should().Be(4);
    }

    [Fact]
    public async Task Keyset_WithCursorExceeding4096_ThrowsInvalidPaginationCursorException()
    {
        using var db = GetDatabase();
        var longCursor = new string('A', 4097);
        var parameters = new CursorPaginationParameters { First = 2, After = longCursor };

        var builder = db.Entities.Keyset(parameters).Ascending(e => e.Id);
        var act = async () => await builder.ToCursorPagedListAsync();
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.WithMessage("*Cursor exceeds maximum allowed length of 4096 characters.*");
    }

    private sealed class ExpandingCursorEncoder : ICursorEncoder
    {
        public string? Encode(string? cursor) => "short";
        public string? Decode(string? cursor) => new string('B', 4097);
        public System.Threading.Tasks.ValueTask<string?> DecodeAsync(string? cursor, System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.ValueTask.FromResult(Decode(cursor));
    }

    [Fact]
    public async Task Keyset_WithDecodedCursorExceeding4096_ThrowsInvalidPaginationCursorException()
    {
        using var db = GetDatabase();
        var parameters = new CursorPaginationParameters { First = 2, After = "short" };

        var builder = db.Entities.Keyset(parameters, cursorEncoder: new ExpandingCursorEncoder()).Ascending(e => e.Id);
        var act = async () => await builder.ToCursorPagedListAsync();
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.WithMessage("*Decoded cursor exceeds maximum allowed length of 4096 characters.*");
    }

    [Fact]
    public async Task Keyset_WithSingleColumnFormatCursor_ThrowsInvalidPaginationCursorException()
    {
        using var db = GetDatabase();
        var singleCursor = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("S|123"));
        var parameters = new CursorPaginationParameters { First = 2, After = singleCursor };

        var builder = db.Entities.Keyset(parameters, cursorEncoder: new Base64CursorEncoder()).Ascending(e => e.Id);
        var act = async () => await builder.ToCursorPagedListAsync();
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.WithMessage("*Expected a multi-column keyset cursor, but received a single-column cursor.*");
    }

    [Fact]
    public async Task Keyset_WithStringAccessorReturningNull_EncodesEmptyString()
    {
        using var db = GetDatabase();
        var parameters = new CursorPaginationParameters { First = 2 };

        var builder = db.Entities.Keyset(parameters)
            .Ascending(e => e.NullableString!);

        var page = await builder.ToCursorPagedListAsync();
        page.Count.Should().Be(2);
        page.StartCursor.Should().NotBeNullOrEmpty();
    }

    private sealed class EmptyDecodeCursorEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => "token";
        public string? Decode(string? opaqueCursor) => string.Empty;
        public System.Threading.Tasks.ValueTask<string?> DecodeAsync(string? opaqueCursor, System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.ValueTask.FromResult(Decode(opaqueCursor));
    }

    [Fact]
    public async Task Keyset_RemainingBranchEdgeCases_CoversAllBuilderPaths()
    {
        using var db = GetDatabase();

        // 1. Non-MemberExpression in Ascending and Descending (76#0, 130#0, 652#0)
        var nonMemberAsc = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(e => e.Id + 0)
            .ToCursorPagedListAsync();
        nonMemberAsc.Count.Should().Be(2);

        var nonMemberDesc = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Descending(e => e.Id + 0)
            .ToCursorPagedListAsync();
        nonMemberDesc.Count.Should().Be(2);

        // 2. Multi-column string Ascending and Descending (_columns.Count > 0 on 112#0 and 166#0)
        var multiStrAsc = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending("Name")
            .Ascending("Id")
            .ToCursorPagedListAsync();
        multiStrAsc.Count.Should().Be(2);

        var multiStrDesc = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending("Name")
            .Descending("Id")
            .ToCursorPagedListAsync();
        multiStrDesc.Count.Should().Be(2);

        // 3. SortBy with whitespace-only segment and bare column without space (196#0, 202#0)
        var sortByPage = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2 })
            .SortBy(SortParameters.From(" , Id, Name asc"))
            .ToCursorPagedListAsync();
        sortByPage.Count.Should().Be(2);

        // 4. Empty decoded cursor returns null values and fetches first page (695#0)
        var emptyDecodedPage = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2, After = "token" }, cursorEncoder: new EmptyDecodeCursorEncoder())
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        emptyDecodedPage.Count.Should().Be(2);

        // 5. Unrecognized prefix (neither M|v2| nor M|) and legacy v1 cursor with LoggerFactory configured (713#0, 722#0)
        var rawUnprefixed = HmacCursorEncoder.DevelopmentDefault.Encode("1");
        var unprefixedPage = await db.Entities
            .Keyset(new CursorPaginationParameters { First = 2, After = rawUnprefixed }, acceptLegacyCursors: true)
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        unprefixedPage.Count.Should().Be(2);

        var origLf = PaginationDiagnostics.LoggerFactory;
        try
        {
            PaginationDiagnostics.LoggerFactory = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
            var legacyToken = HmacCursorEncoder.DevelopmentDefault.Encode("M|1");
            var legacyPage = await db.Entities
                .Keyset(new CursorPaginationParameters { First = 2, After = legacyToken }, acceptLegacyCursors: true)
                .Ascending(e => e.Id)
                .ToCursorPagedListAsync();
            legacyPage.Count.Should().Be(2);
        }
        finally
        {
            PaginationDiagnostics.LoggerFactory = origLf;
        }

        // 6. ParameterReplacer visiting an inner lambda parameter (1013#0) on in-memory queryable
        var memItems = new List<TestEntity>
        {
            new() { Id = 1, Name = "Alpha" },
            new() { Id = 2, Name = "Beta" }
        }.AsQueryable();
        var innerLambdaBuilder = memItems
            .Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(e => e.Name.Any(ch => ch == 'B') ? 1 : 0);
        var p1 = await innerLambdaBuilder.ToCursorPagedListAsync();
        var p2 = await memItems
            .Keyset(new CursorPaginationParameters { First = 1, After = p1.EndCursor })
            .Ascending(e => e.Name.Any(ch => ch == 'B') ? 1 : 0)
            .ToCursorPagedListAsync();
        p2.Count.Should().Be(1);

        // 7. Guid CompareTo fallback in BuildComparison for both lessThan=false and lessThan=true
        var g1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var g2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var guidItems = new[] { g1, g2 }.AsQueryable();
        var gInit = await guidItems.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x).ToCursorPagedListAsync();
        var gFwd = await guidItems.Keyset(new CursorPaginationParameters { First = 1, After = gInit.StartCursor }).Ascending(x => x).ToCursorPagedListAsync();
        gFwd.Should().ContainSingle().Which.Should().Be(g2);
        var gBwd = await guidItems.Keyset(new CursorPaginationParameters { Last = 1, Before = gInit.EndCursor }).Ascending(x => x).ToCursorPagedListAsync();
        gBwd.Should().ContainSingle().Which.Should().Be(g1);
    }
}
