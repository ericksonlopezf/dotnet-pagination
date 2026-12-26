// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Xunit;

namespace EricksonLopez.Pagination.LinqToDB.Tests;

[Collection("PaginationDiagnostics")]
public sealed class MutationKillingLinqToDBRound2Tests : IDisposable
{
    private readonly SqliteConnection _connection;

    public MutationKillingLinqToDBRound2Tests()
    {
        _connection = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    [Table("L2DbRound2Rows")]
    private sealed class Round2Row
    {
        [Column, PrimaryKey] public int Id { get; set; }
        [Column] public long LongId { get; set; }
        [Column, NotNull] public string Code { get; set; } = string.Empty;
        [Column] public int? NullableScore { get; set; }
        [Column] public TestState EnumVal { get; set; }
        [Column] public DateTime CreatedAt { get; set; }
        [Column] public DateTimeOffset CreatedOffset { get; set; }
        [Column] public Guid GuidKey { get; set; }
    }

    private sealed class SixteenStringRow
    {
        public string? S1 { get; set; }
        public string? S2 { get; set; }
        public string? S3 { get; set; }
        public string? S4 { get; set; }
        public string? S5 { get; set; }
        public string? S6 { get; set; }
        public string? S7 { get; set; }
        public string? S8 { get; set; }
        public string? S9 { get; set; }
        public string? S10 { get; set; }
        public string? S11 { get; set; }
        public string? S12 { get; set; }
        public string? S13 { get; set; }
        public string? S14 { get; set; }
        public string? S15 { get; set; }
        public string? S16 { get; set; }
    }

    private sealed class PassThroughEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => opaqueCursor;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(opaqueCursor);
    }

    private sealed class CapturingWhereProvider<T> : IQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public List<Expression> WhereExpressions { get; } = new();
        public int ExecuteCount { get; private set; }

        public CapturingWhereProvider(IQueryable<T> inner) => _inner = inner;

        public IQueryable CreateQuery(Expression expression) => new CapturingWhereQueryable<T>(_inner.Provider.CreateQuery<T>(expression), this);

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            if (expression is MethodCallExpression m && m.Method.Name == nameof(Queryable.Where))
            {
                WhereExpressions.Add(expression);
            }
            var next = _inner.Provider.CreateQuery<TElement>(expression);
            return new CapturingWhereQueryable<TElement>(next, this);
        }

        public object? Execute(Expression expression) { ExecuteCount++; return _inner.Provider.Execute(expression); }
        public TResult Execute<TResult>(Expression expression) { ExecuteCount++; return _inner.Provider.Execute<TResult>(expression); }
    }

    private sealed class CapturingWhereQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        private readonly CapturingWhereProvider<T>? _rootProvider;

        public CapturingWhereQueryable(IQueryable<T> inner, IQueryProvider provider)
        {
            _inner = inner;
            Provider = provider;
            _rootProvider = provider as CapturingWhereProvider<T>;
        }

        public Type ElementType => typeof(T);
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (var item in _inner) yield return item;
            await Task.CompletedTask;
        }
    }

    private DataConnection CreateDb()
    {
        var db = new DataConnection(new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString));
        db.CreateTable<Round2Row>(tableOptions: TableOptions.CheckExistence);
        return db;
    }

    // 16-Column Projection Slot Escaping, Null Coalescing & Index Bounds

    [Fact]
    public async Task KeysetBuilder_Projected16Strings_Escaping_Nulls_And_1To15ColumnCounts_KillMutants()
    {
        var enc = new PassThroughEncoder();

        var data = new[]
        {
            new SixteenStringRow
            {
                S1 = "1%a|1", S2 = "2%b|2", S3 = "3%c|3", S4 = "4%d|4",
                S5 = "5%e|5", S6 = "6%f|6", S7 = "7%g|7", S8 = "8%h|8",
                S9 = "9%i|9", S10 = "10%j|10", S11 = "11%k|11", S12 = "12%l|12",
                S13 = "13%m|13", S14 = "14%n|14", S15 = "15%o|15", S16 = "16%p|16"
            },
            new SixteenStringRow
            {
                S1 = null, S2 = null, S3 = null, S4 = null,
                S5 = null, S6 = null, S7 = null, S8 = null,
                S9 = null, S10 = null, S11 = null, S12 = null,
                S13 = null, S14 = null, S15 = null, S16 = null
            }
        }.AsQueryable();

        // 16 columns: verify % -> %25 and | -> %7C on StartCursor, and null -> "" (not "Stryker was here!") on EndCursor
        var page16 = await data.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: enc)
            .Descending(x => x.S1!).Descending(x => x.S2!).Descending(x => x.S3!).Descending(x => x.S4!)
            .Descending(x => x.S5!).Descending(x => x.S6!).Descending(x => x.S7!).Descending(x => x.S8!)
            .Descending(x => x.S9!).Descending(x => x.S10!).Descending(x => x.S11!).Descending(x => x.S12!)
            .Descending(x => x.S13!).Descending(x => x.S14!).Descending(x => x.S15!).Descending(x => x.S16!)
            .ToCursorPagedListAsync(x => x.S1);

        var startParts = page16.StartCursor!.Split('|');
        startParts.Should().HaveCount(19); // M, v2, fp, 16 slots
        for (int i = 0; i < 16; i++)
        {
            startParts[3 + i].Should().Contain("%25").And.Contain("%7C");
        }

        var endParts = page16.EndCursor!.Split('|');
        endParts.Should().HaveCount(19);
        for (int i = 0; i < 16; i++)
        {
            endParts[3 + i].Should().Be(string.Empty);
        }

        // Test every column count k = 1..15 in projected ToCursorPagedListAsync to kill _columns.Count >= k mutants
        var selectors = new System.Linq.Expressions.Expression<Func<SixteenStringRow, string>>[]
        {
            x => x.S1!, x => x.S2!, x => x.S3!, x => x.S4!,
            x => x.S5!, x => x.S6!, x => x.S7!, x => x.S8!,
            x => x.S9!, x => x.S10!, x => x.S11!, x => x.S12!,
            x => x.S13!, x => x.S14!, x => x.S15!, x => x.S16!
        };

        for (int k = 1; k <= 15; k++)
        {
            var builder = data.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc);
            for (int c = 0; c < k; c++)
            {
                builder = builder.Descending(selectors[c]);
            }
            var res = await builder.ToCursorPagedListAsync(x => x.S1);
            res.StartCursor!.Split('|').Should().HaveCount(3 + k);
        }
    }

    // KeysetBuilder Validation, Direction, Fingerprint, Enum & Percent Escaping

    [Fact]
    public async Task KeysetBuilder_NonMemberSelectors_SortByGuards_IsBackward_And_EmptyResults_KillMutants()
    {
        using var db = CreateDb();
        for (int i = 1; i <= 4; i++)
        {
            await db.InsertAsync(new Round2Row
            {
                Id = i,
                LongId = i * 10L,
                Code = i == 1 ? "A%1" : i == 2 ? "A%2" : $"Z{i}",
                NullableScore = i,
                EnumVal = i <= 2 ? TestState.One : TestState.Two,
                CreatedAt = new DateTime(2026, 3, i, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, i, 10, 0, 0, TimeSpan.Zero),
                GuidKey = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}")
            });
        }

        var table = db.GetTable<Round2Row>();

        // 1. Non-MemberExpression nullable selector uses fallback name "Property" in error message
        Action nonMemberAsc = () => table.Keyset(new CursorPaginationParameters()).Ascending(x => (int?)x.Id);
        Action nonMemberDesc = () => table.Keyset(new CursorPaginationParameters()).Descending(x => (int?)x.Id);
        nonMemberAsc.Should().Throw<InvalidOperationException>().WithMessage("*'Property'*");
        nonMemberDesc.Should().Throw<InvalidOperationException>().WithMessage("*'Property'*");

        // 2. SortBy column whitelist rejection & nullable property rejection
        Action sortWhitelist = () => table.Keyset(new CursorPaginationParameters())
            .SortBy(new SortParameters { Value = "Id asc" }, allowedProperties: ["Code"]);
        Action sortNullable = () => table.Keyset(new CursorPaginationParameters())
            .SortBy(new SortParameters { Value = "NullableScore asc" });
        sortWhitelist.Should().Throw<InvalidOperationException>();
        sortNullable.Should().Throw<InvalidOperationException>();

        // 3. Empty CursorPaginationParameters() -> forward ASC on ToCursorPagedListAsync(), ToCursorPagedListAsync(selector), ToPagedAsyncEnumerable(), ToStreamingAsyncEnumerable()
        var defaultNonProj = await table.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToCursorPagedListAsync();
        defaultNonProj.Select(x => x.Id).Should().Equal(1, 2, 3, 4);

        var defaultProj = await table.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        defaultProj.Should().Equal(1, 2, 3, 4);
        defaultProj.HasPreviousPage.Should().BeFalse();
        defaultProj.HasNextPage.Should().BeFalse();

        // Last-only and Before-only on ToCursorPagedListAsync() & ToCursorPagedListAsync(selector)
        var lastOnlyNonProj = await table.Keyset(new CursorPaginationParameters { Last = 2 }).Ascending(x => x.Id).ToCursorPagedListAsync();
        lastOnlyNonProj.Select(x => x.Id).Should().Equal(3, 4);

        var lastOnlyProj = await table.Keyset(new CursorPaginationParameters { Last = 2 }).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        lastOnlyProj.Should().Equal(3, 4);
        lastOnlyProj.HasPreviousPage.Should().BeTrue();
        lastOnlyProj.HasNextPage.Should().BeFalse();

        var beforeOnlyNonProj = await table.Keyset(new CursorPaginationParameters { Before = lastOnlyNonProj.StartCursor }).Ascending(x => x.Id).ToCursorPagedListAsync();
        beforeOnlyNonProj.Select(x => x.Id).Should().Equal(1, 2);

        var beforeOnlyProj = await table.Keyset(new CursorPaginationParameters { Before = lastOnlyProj.StartCursor }).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        beforeOnlyProj.Should().Equal(1, 2);
        beforeOnlyProj.HasPreviousPage.Should().BeFalse();
        beforeOnlyProj.HasNextPage.Should().BeTrue();

        // Forward last page with After != null and hasMore == false -> HasPreviousPage == true, HasNextPage == false
        var fwdLastProj = await table.Keyset(new CursorPaginationParameters { First = 5, After = beforeOnlyProj.EndCursor })
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync(x => x.Id);
        fwdLastProj.Should().Equal(3, 4);
        fwdLastProj.HasPreviousPage.Should().BeTrue();
        fwdLastProj.HasNextPage.Should().BeFalse();

        // Empty table non-projected ToCursorPagedListAsync() -> StartCursor/EndCursor null
        var emptyNonProj = await table.Where(x => x.Id > 999).Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.Id).ToCursorPagedListAsync();
        emptyNonProj.Should().BeEmpty();
        emptyNonProj.StartCursor.Should().BeNull();
        emptyNonProj.EndCursor.Should().BeNull();

        // defaultPageSize: int.MaxValue on in-memory IQueryable across ToCursorPagedListAsync(), ToCursorPagedListAsync(sel), and ToPagedAsyncEnumerable()
        var mem = new[] { new Round2Row { Id = 1 }, new Round2Row { Id = 2 } }.AsQueryable();
        var max1 = await mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToCursorPagedListAsync();
        max1.Should().HaveCount(2);
        var max2 = await mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToCursorPagedListAsync(x => x.Id);
        max2.Should().HaveCount(2);
        var max3 = new List<int>();
        await foreach (var item in mem.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue).Ascending(x => x.Id).ToPagedAsyncEnumerable())
        {
            max3.Add(item.Id);
        }
        max3.Should().Equal(1, 2);

        // ToPagedAsyncEnumerable and ToStreamingAsyncEnumerable with empty parameters
        var streamAll = new List<int>();
        await foreach (var item in table.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 2))
        {
            streamAll.Add(item.Id);
        }
        streamAll.Should().Equal(1, 2, 3, 4);

        // StreamBatchesAsync empty columns message
        Func<Task> noColsBatch = async () =>
        {
            await foreach (var _ in mem.Keyset(new CursorPaginationParameters()).StreamBatchesAsync(1)) { }
        };
        await noColsBatch.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("At least one column must be specified for keyset pagination.*");

        // Post-loop cancellation check in ExecuteBatchedStreamAsync (line 596)
        using var cts = new CancellationTokenSource();
        Func<Task> cancelAfterYield = async () =>
        {
            await foreach (var _ in mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 10, cancellationToken: cts.Token))
            {
                cts.Cancel();
            }
        };
        await cancelAfterYield.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task KeysetBuilder_Fingerprint_LegacyMessages_Diagnostics_EnumComposite_And_GuidCompareTo_KillMutants()
    {
        var enc = new PassThroughEncoder();
        var mem = new[]
        {
            new Round2Row
            {
                Id = 1, LongId = 1, Code = "10%A", EnumVal = TestState.One,
                CreatedAt = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero),
                GuidKey = Guid.Parse("11111111-1111-1111-1111-111111111111")
            },
            new Round2Row
            {
                Id = 2, LongId = 2, Code = "20%B", EnumVal = TestState.Two,
                CreatedAt = new DateTime(2026, 3, 2, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, 2, 10, 0, 0, TimeSpan.Zero),
                GuidKey = Guid.Parse("22222222-2222-2222-2222-222222222222")
            }
        }.AsQueryable();

        // 1. Fingerprint assertions (exact 8-char hex, differs by direction, tenant, entity, property, property type, expression vs member)
        var fpAsc = mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpDesc = mem.Keyset(new CursorPaginationParameters()).Descending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpLong = mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.LongId).GetKeysetSchemaFingerprint();
        var fpExpr = mem.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id + 0).GetKeysetSchemaFingerprint();
        var fpTenA = mem.Keyset(new CursorPaginationParameters()).WithTenant("alpha").Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpTenB = mem.Keyset(new CursorPaginationParameters()).WithTenant("bravo").Ascending(x => x.Id).GetKeysetSchemaFingerprint();
        var fpOtherEntity = Array.Empty<SixteenStringRow>().AsQueryable().Keyset(new CursorPaginationParameters()).Ascending(x => x.S1!).GetKeysetSchemaFingerprint();

        // Exact FNV-1a verification against "Round2Row" + "Id" + "System.Int32" + 0x01
        fpAsc.Should().MatchRegex("^[0-9A-F]{8}$");
        fpAsc.Should().NotBe(fpDesc).And.NotBe(fpLong).And.NotBe(fpExpr);
        fpTenA.Should().NotBe(fpTenB);
        fpOtherEntity.Should().NotBe(fpAsc);

        // Verify exact FNV-1a hash calculation for fpAsc (kills |=, &=, /= mutants)
        uint expectedHash = 2166136261u;
        const uint prime = 16777619u;
        foreach (char c in typeof(Round2Row).ToString()) { expectedHash ^= (byte)c; expectedHash *= prime; }
        foreach (char c in "Id") { expectedHash ^= (byte)c; expectedHash *= prime; }
        foreach (char c in typeof(int).ToString()) { expectedHash ^= (byte)c; expectedHash *= prime; }
        expectedHash ^= 0x01;
        expectedHash *= prime;
        fpAsc.Should().Be(expectedHash.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));

        // 2. Percent escaping & unescaping in EncodeCursor / ParseCursorAsync
        var pctPage1 = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPage1.EndCursor.Should().EndWith("|10%25A");
        var pctPage2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = pctPage1.EndCursor }, cursorEncoder: enc).Ascending(x => x.Code).ToCursorPagedListAsync();
        pctPage2.Should().ContainSingle(x => x.Id == 2);

        // 3. Decoded cursor length exact boundary 4096 vs 4097
        var cursor4096 = new string('a', 4096);
        var cursor4097 = new string('a', 4097);
        Func<Task> len4096 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = cursor4096 }, cursorEncoder: enc, acceptLegacyCursors: true).Ascending(x => x.Code).ToCursorPagedListAsync();
        await len4096.Should().NotThrowAsync(); // 4096 decoded is valid 1-part string cursor
        // Create encoded cursor <= 4096 chars that decodes to 4097 chars via Base64? Wait: Base64(4097) > 4096, so use custom expanding encoder
        var expandingEncoder = new ExpandingEncoder(4097);
        Func<Task> len4097 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "short" }, cursorEncoder: expandingEncoder).Ascending(x => x.Code).ToCursorPagedListAsync();
        await len4097.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Decoded cursor exceeds maximum allowed length of 4096 characters.*");

        // 4. Legacy v1 & unprefixed cursor exact messages + MeterListener verification
        Func<Task> tenantV1 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc)
            .WithTenant("t1").Ascending(x => x.Id).ToCursorPagedListAsync();
        await tenantV1.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy v1 cursor format is unconditionally forbidden when multi-tenant isolation (WithTenant) is active.*");

        Func<Task> rejectV1 = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc, acceptLegacyCursors: false)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        await rejectV1.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true in PaginationCoreOptions to re-enable, or let all active v1 cursors expire before setting it to false.*");

        Func<Task> tenantUnprefixed = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "1" }, cursorEncoder: enc)
            .WithTenant("t1").Ascending(x => x.Id).ToCursorPagedListAsync();
        await tenantUnprefixed.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Unprefixed legacy cursor format is unconditionally forbidden when multi-tenant isolation (WithTenant) is active.*");

        Func<Task> rejectUnprefixed = () => mem.Keyset(new CursorPaginationParameters { First = 1, After = "1" }, cursorEncoder: enc, acceptLegacyCursors: false)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        await rejectUnprefixed.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Unprefixed legacy cursor format is not accepted when AcceptLegacyCursors is false.*");

        long legacyMetricCount = 0;
        var loggedWarnings = new List<string>();
        var prevLoggerFactory = PaginationDiagnostics.LoggerFactory;
        try
        {
            PaginationDiagnostics.LoggerFactory = new CapturingLoggerFactory(loggedWarnings);
            using var listener = new MeterListener();
            listener.InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == "EricksonLopez.Pagination" && instrument.Name == "pagination.legacy_cursor_accepted")
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => legacyMetricCount += measurement);
            listener.Start();

            var legacyAccepted = await mem.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: enc, acceptLegacyCursors: true)
                .Ascending(x => x.Id).ToCursorPagedListAsync();
            legacyAccepted.Should().ContainSingle(x => x.Id == 2);
        }
        finally
        {
            PaginationDiagnostics.LoggerFactory = prevLoggerFactory;
        }
        legacyMetricCount.Should().BeGreaterThanOrEqualTo(1);
        loggedWarnings.Should().Contain(m => m.Contains("A legacy v1 keyset cursor was successfully parsed") && m.Contains("or let all active v1 cursors expire before setting it to false."));

        // 5. Enum as primary keyset column (forward + backward) kills BuildCompositePredicate enum block + BuildComparison/OrEqual enum branches
        var enumFwd1 = await mem.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        var enumFwd2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = enumFwd1.EndCursor }).Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        enumFwd2.Should().ContainSingle(x => x.Id == 2);
        var enumBack = await mem.Keyset(new CursorPaginationParameters { Last = 1, Before = enumFwd2.StartCursor }).Ascending(x => x.EnumVal).Ascending(x => x.Id).ToCursorPagedListAsync();
        enumBack.Should().ContainSingle(x => x.Id == 1);

        // 6. Guid descending forward with After -> wantLessThan = true in BuildComparison & BuildComparisonOrEqual CompareTo fallback
        var guidDesc1 = await mem.Keyset(new CursorPaginationParameters { First = 1 }).Descending(x => x.GuidKey).Ascending(x => x.Id).ToCursorPagedListAsync();
        guidDesc1.Should().ContainSingle(x => x.Id == 2);
        var guidDesc2 = await mem.Keyset(new CursorPaginationParameters { First = 1, After = guidDesc1.EndCursor }).Descending(x => x.GuidKey).Ascending(x => x.Id).ToCursorPagedListAsync();
        guidDesc2.Should().ContainSingle(x => x.Id == 1);

        // 7. DateTime & DateTimeOffset "O" format + null string property in CompileStringAccessor
        var dtPage = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.CreatedAt).ToCursorPagedListAsync();
        dtPage.StartCursor.Should().Contain("2026-03-01T10:00:00.0000000Z");
        var dtoPage = await mem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.CreatedOffset).ToCursorPagedListAsync();
        dtoPage.StartCursor.Should().Contain("2026-03-01T10:00:00.0000000+00:00");

        var nullStrMem = new[] { new SixteenStringRow { S1 = null } }.AsQueryable();
        var nullStrPage = await nullStrMem.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: enc).Ascending(x => x.S1!).ToCursorPagedListAsync();
        nullStrPage.StartCursor.Should().EndWith("|"); // ends with empty string "", not "Stryker was here!"

        // 8. BuildCompositePredicate single-column vs multi-column bounding check via CapturingWhereProvider
        var capProvider = new CapturingWhereProvider<Round2Row>(mem);
        var capQuery = new CapturingWhereQueryable<Round2Row>(mem, capProvider);
        await capQuery.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpAsc}|1" }, cursorEncoder: enc)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        capProvider.WhereExpressions.Should().ContainSingle();
        var singleWhereLambda = ((UnaryExpression)((MethodCallExpression)capProvider.WhereExpressions[0]).Arguments[1]).Operand as LambdaExpression;
        singleWhereLambda!.Body.NodeType.Should().Be(ExpressionType.GreaterThan);
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        private readonly List<string> _messages;
        public CapturingLoggerFactory(List<string> messages) => _messages = messages;
        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_messages);
        public void Dispose() { }

        private sealed class CapturingLogger : ILogger
        {
            private readonly List<string> _messages;
            public CapturingLogger(List<string> messages) => _messages = messages;
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => _messages.Add(formatter(state, exception));
        }
    }

    private sealed class ExpandingEncoder : ICursorEncoder
    {
        private readonly int _decodedLength;
        public ExpandingEncoder(int decodedLength) => _decodedLength = decodedLength;
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => new string('x', _decodedLength);
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(new string('x', _decodedLength));
    }

    // QueryableCursorProjectionExtensions & QueryableLinqToDBExtensions

    [Fact]
    public async Task QueryableCursorProjection_And_OffsetExtensions_KillRemainingMutants()
    {
        var enc = new PassThroughEncoder();
        var data = new[]
        {
            new Round2Row
            {
                Id = 1, Code = "A",
                CreatedAt = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero)
            },
            new Round2Row
            {
                Id = 2, Code = "B",
                CreatedAt = new DateTime(2026, 3, 2, 10, 0, 0, DateTimeKind.Utc),
                CreatedOffset = new DateTimeOffset(2026, 3, 2, 10, 0, 0, TimeSpan.Zero)
            }
        }.AsQueryable();

        // maxPageSize clamping & options.MaxPageSize clamping on QueryableCursorProjectionExtensions
        var clamped = await data.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 5 },
            maxPageSize: 1);
        clamped.Should().Equal(1);

        var clampedByOpts = await data.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 5 },
            maxPageSize: null,
            options: new PaginationCoreOptions { MaxPageSize = 1 });
        clampedByOpts.Should().Equal(1);

        // Empty parameters & Before == "" -> forward ASC
        var emptyParams = await data.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { Before = "" });
        emptyParams.Should().Equal(1, 2);

        // defaultPageSize: int.MaxValue, maxPageSize: int.MaxValue -> returns 2 items (kills Take(int.MinValue))
        var maxProj = await data.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters(),
            defaultPageSize: int.MaxValue,
            maxPageSize: int.MaxValue);
        maxProj.Should().Equal(1, 2);

        // FormatCursorKey exact "O" for DateTime & DateTimeOffset, and null reference key -> "" (kills "Stryker was here!")
        var dtProj = await data.ToCursorPagedListAsync(
            x => x.CreatedAt, x => x.CreatedAt, r => r,
            new CursorPaginationParameters { First = 1 },
            cursorEncoder: enc);
        dtProj.StartCursor.Should().Be("2026-03-01T10:00:00.0000000Z");

        var dtoProj = await data.ToCursorPagedListAsync(
            x => x.CreatedOffset, x => x.CreatedOffset, r => r,
            new CursorPaginationParameters { First = 1 },
            cursorEncoder: enc);
        dtoProj.StartCursor.Should().Be("2026-03-01T10:00:00.0000000+00:00");

        var nullRefData = new[] { new SixteenStringRow { S1 = null } }.AsQueryable();
        var nullRefProj = await nullRefData.ToCursorPagedListAsync(
            x => x.S1, x => x.S1!, r => r,
            new CursorPaginationParameters { First = 1 },
            cursorEncoder: enc);
        nullRefProj.StartCursor.Should().Be(string.Empty);

        // QueryableLinqToDBExtensions: exact PageSize boundary (items.Count == effectivePageSize) on ToPagedListWithoutCountAsync (kills > vs >=)
        using var db = CreateDb();
        await db.InsertAsync(new Round2Row { Id = 1, Code = "A" });
        await db.InsertAsync(new Round2Row { Id = 2, Code = "B" });
        var table = db.GetTable<Round2Row>();

        var exactNoCount = await table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(new PaginationParameters { Page = 1, PageSize = 2 });
        exactNoCount.Select(x => x.Id).Should().Equal(1, 2);
        exactNoCount.HasNextPage.Should().BeFalse();

        var exactProjNoCount = await table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 2 });
        exactProjNoCount.Should().Equal(1, 2);
        exactProjNoCount.HasNextPage.Should().BeFalse();
    }

    private readonly struct NoCompareToStruct
    {
        public readonly int Val;
        public NoCompareToStruct(int v) => Val = v;
        public override string ToString() => Val.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class NonGenericRow
    {
        public int Id { get; set; }
        public int GroupId { get; set; }
        public NoCompareToStruct Key { get; set; }
    }

    private sealed class ExceptionOrEmptyEncoder : ICursorEncoder
    {
        private readonly Exception? _exception;
        private readonly string? _decoded;
        public ExceptionOrEmptyEncoder(Exception? exception, string? decoded = null)
        {
            _exception = exception;
            _decoded = decoded;
        }
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => _exception != null ? throw _exception : _decoded;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => _exception != null ? ValueTask.FromException<string?>(_exception) : ValueTask.FromResult(_decoded);
    }

    [Fact]
    public async Task KeysetBuilder_And_Extensions_Round3BoundaryAndFallbackBranches_KillRemainingMutants()
    {
        var enc = new PassThroughEncoder();
        var rows = new[]
        {
            new NonGenericRow { Id = 1, GroupId = 10, Key = new NoCompareToStruct(1) },
            new NonGenericRow { Id = 2, GroupId = 10, Key = new NoCompareToStruct(2) },
            new NonGenericRow { Id = 3, GroupId = 20, Key = new NoCompareToStruct(3) },
            new NonGenericRow { Id = 4, GroupId = 20, Key = new NoCompareToStruct(4) }
        }.AsQueryable();

        // 1. Opaque cursor length 4097 (> 4096) rejection vs 4096 acceptance, empty/null decoded cursor, and single-column "S|" prefix rejection
        var raw4097 = new string('z', 4097);
        Func<Task> opaqueTooLong = () => rows.Keyset(new CursorPaginationParameters { First = 1, After = raw4097 }, cursorEncoder: enc)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        await opaqueTooLong.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("Cursor exceeds maximum allowed length of 4096 characters.*");

        var decoded4096Encoder = new ExpandingEncoder(4096);
        var ok4096 = await new[] { new SixteenStringRow { S1 = "a" } }.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 1, After = "tok" }, cursorEncoder: decoded4096Encoder, acceptLegacyCursors: true)
            .Ascending(x => x.S1!).ToCursorPagedListAsync();
        ok4096.Should().BeEmpty();

        var emptyDecoded = await rows.Keyset(new CursorPaginationParameters { First = 2, After = "non-empty" }, cursorEncoder: new ExceptionOrEmptyEncoder(null, ""))
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        emptyDecoded.Select(x => x.Id).Should().Equal(1, 2);

        var nullDecoded = await rows.Keyset(new CursorPaginationParameters { First = 2, After = "non-empty" }, cursorEncoder: new ExceptionOrEmptyEncoder(null, null))
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        nullDecoded.Select(x => x.Id).Should().Equal(1, 2);

        Func<Task> singleColPrefix = () => rows.Keyset(new CursorPaginationParameters { First = 1, After = "S|1" }, cursorEncoder: enc)
            .Ascending(x => x.Id).ToCursorPagedListAsync();
        await singleColPrefix.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("*Expected a multi-column keyset cursor, but received a single-column cursor.*");

        // 2. Non-comparable struct (lacks CompareTo(T) and comparison operators) throws InvalidOperationException in BuildComparison (1-col) & BuildComparisonOrEqual (2-col)
        var buildComp = typeof(KeysetBuilder<NonGenericRow>).GetMethod("BuildComparison", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var buildCompEq = typeof(KeysetBuilder<NonGenericRow>).GetMethod("BuildComparisonOrEqual", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var pExpr = Expression.Parameter(typeof(NoCompareToStruct), "k");
        Action invokeComp = () => buildComp.Invoke(null, new object[] { pExpr, pExpr, true });
        Action invokeCompEq = () => buildCompEq.Invoke(null, new object[] { pExpr, pExpr, false });
        invokeComp.Should().Throw<System.Reflection.TargetInvocationException>().WithInnerException<InvalidOperationException>();
        invokeCompEq.Should().Throw<System.Reflection.TargetInvocationException>().WithInnerException<InvalidOperationException>();

        var areEqual = typeof(KeysetBuilder<NonGenericRow>).GetMethod("AreKeyValuesEqual", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        ((bool)areEqual.Invoke(null, new object[] { new object[] { 1 }, new object[] { 1, 2 } })!).Should().BeFalse();
        ((bool)areEqual.Invoke(null, new object[] { new object[] { 1, 2 }, new object[] { 1, 3 } })!).Should().BeFalse();
        ((bool)areEqual.Invoke(null, new object[] { new object[] { 1, 2 }, new object[] { 1, 2 } })!).Should().BeTrue();

        var builder1 = rows.Keyset(new CursorPaginationParameters(), cursorEncoder: enc).Ascending(x => x.Id);
        var getProj = typeof(KeysetBuilder<NonGenericRow>).GetMethod("GetCursorProjection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .MakeGenericMethod(typeof(int));
        getProj.Invoke(builder1, new object?[] { null }).Should().BeNull();

        // 3. Multi-column streaming across 3 chunks where first column stays equal (10 == 10) and second column advances (1 -> 2)
        var streamed = new List<int>();
        await foreach (var item in rows.Keyset(new CursorPaginationParameters(), cursorEncoder: enc)
            .Ascending(x => x.GroupId).Ascending(x => x.Id)
            .ToStreamingAsyncEnumerable(chunkSize: 1))
        {
            streamed.Add(item.Id);
        }
        streamed.Should().Equal(1, 2, 3, 4);

        // 4. QueryableCursorProjectionExtensions exception filter (InvalidOperationException, ArgumentException, NotSupportedException) and string backward/descending comparisons
        Func<Task> invOpDec = () => rows.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "bad" },
            cursorEncoder: new ExceptionOrEmptyEncoder(new InvalidOperationException("inv")));
        await invOpDec.Should().ThrowAsync<InvalidPaginationCursorException>();

        Func<Task> argExDec = () => rows.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "bad" },
            cursorEncoder: new ExceptionOrEmptyEncoder(new ArgumentException("arg")));
        await argExDec.Should().ThrowAsync<InvalidPaginationCursorException>();

        Func<Task> notSupDec = () => rows.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "bad" },
            cursorEncoder: new ExceptionOrEmptyEncoder(new NotSupportedException("raw")));
        await notSupDec.Should().ThrowAsync<NotSupportedException>();

        using var db = CreateDb();
        await db.InsertAsync(new Round2Row { Id = 1, Code = "A" });
        await db.InsertAsync(new Round2Row { Id = 2, Code = "B" });
        await db.InsertAsync(new Round2Row { Id = 3, Code = "C" });
        var table = db.GetTable<Round2Row>();

        var strBackAsc = await table.ToCursorPagedListAsync(
            x => x.Code, x => x.Code, r => r,
            new CursorPaginationParameters { Last = 1, Before = "C" },
            direction: SortDirection.Ascending,
            cursorEncoder: enc);
        strBackAsc.Should().Equal("B");

        var strFwdDesc = await table.ToCursorPagedListAsync(
            x => x.Code, x => x.Code, r => r,
            new CursorPaginationParameters { First = 1, After = "C" },
            direction: SortDirection.Descending,
            cursorEncoder: enc);
        strFwdDesc.Should().Equal("B");

        var strBackDesc = await table.ToCursorPagedListAsync(
            x => x.Code, x => x.Code, r => r,
            new CursorPaginationParameters { Last = 1, Before = "A" },
            direction: SortDirection.Descending,
            cursorEncoder: enc);
        strBackDesc.Should().Equal("B");

        // 5. QueryableLinqToDBExtensions skip <= int.MaxValue vs skip > int.MaxValue boundary
        Func<Task> overflow1 = () => table.ToPagedListAsync(new PaginationParameters { Page = 21476, PageSize = 100000 }, maxPageSize: 100000);
        Func<Task> overflow2 = () => table.ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 21476, PageSize = 100000 }, maxPageSize: 100000);
        await overflow1.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await overflow2.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var underSkipMax1 = await table.Where(x => x.Id > 999).ToPagedListAsync(new PaginationParameters { Page = 21475, PageSize = 100000 }, countTotal: true, maxPageSize: 100000);
        var underSkipMax2 = await table.Where(x => x.Id > 999).ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 21475, PageSize = 100000 }, countTotal: true, maxPageSize: 100000);
        underSkipMax1.Should().BeEmpty();
        underSkipMax2.Should().BeEmpty();
    }
}
