// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.LinqToDB.Tests;

public sealed class MutationKillingLinqToDBTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public MutationKillingLinqToDBTests()
    {
        _connection = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    private sealed class NonComparableBox
    {
        public string Text { get; set; } = string.Empty;
    }

    [Table("L2DbAllTypes")]
    private sealed class AllTypeRow
    {
        [Column, PrimaryKey] public int Id { get; set; }
        [Column] public long LongVal { get; set; }
        [Column, NotNull] public string StringVal { get; set; } = string.Empty;
        [Column] public Guid GuidVal { get; set; }
        [Column] public DateTime DateTimeVal { get; set; }
        [Column] public decimal DecimalVal { get; set; }
        [Column] public double DoubleVal { get; set; }
        [Column] public float FloatVal { get; set; }
        [Column] public bool BoolVal { get; set; }
        [Column] public short ShortVal { get; set; }
        [Column] public byte ByteVal { get; set; }
        [Column] public TestState EnumVal { get; set; }
    }

    private sealed class CustomDecRegistry : ICursorDecoderRegistry
    {
        public void Register<TKey>(Func<string, TKey> decoder) { }
        public void Clear() { }
        public bool Unregister<TKey>() => false;
        public bool TryGetDecoder<TKey>(out Func<string, TKey>? decoder)
        {
            if (typeof(TKey) == typeof(int))
            {
                decoder = s => (TKey)(object)(int.Parse(s) + 100);
                return true;
            }
            if (typeof(TKey) == typeof(NonComparableBox))
            {
                decoder = s => (TKey)(object)new NonComparableBox { Text = s };
                return true;
            }
            decoder = null;
            return false;
        }
    }

    private DataConnection CreateDb()
    {
        var db = new DataConnection(new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString));
        db.CreateTable<AllTypeRow>(tableOptions: TableOptions.CheckExistence);
        return db;
    }

    [Fact]
    public async Task KeysetStreamingLinqToDBExtensions_NullGuards_Descending_AndCustomEncoder()
    {
        using var db = CreateDb();
        await db.InsertAsync(new AllTypeRow { Id = 1, StringVal = "A" });
        await db.InsertAsync(new AllTypeRow { Id = 2, StringVal = "B" });
        await db.InsertAsync(new AllTypeRow { Id = 3, StringVal = "C" });

        var table = db.GetTable<AllTypeRow>();

        Action nullSource = () => ((IQueryable<AllTypeRow>)null!).AsKeysetStreamAsync(x => x.Id);
        Action nullSelector = () => table.AsKeysetStreamAsync<AllTypeRow, int>(null!);
        nullSource.Should().Throw<ArgumentNullException>();
        nullSelector.Should().Throw<ArgumentNullException>();

        // Descending direction coverage (kills direction == SortDirection.Ascending ? ... mutant)
        var desc = new List<int>();
        await foreach (var item in table.AsKeysetStreamAsync(x => x.Id, SortDirection.Descending, batchSize: 2, cursorEncoder: Base64CursorEncoder.Default))
        {
            desc.Add(item.Id);
        }
        desc.Should().Equal(3, 2, 1);
    }

    [Fact]
    public async Task KeysetBuilder_AllPrimitiveTypes_SortBy_LegacyOptIn_And_StreamingEdgeCases()
    {
        using var db = CreateDb();
        var baseDate = new DateTime(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 1; i <= 4; i++)
        {
            await db.InsertAsync(new AllTypeRow
            {
                Id = i,
                LongVal = i * 10L,
                StringVal = i == 2 ? "P%2|X" : $"S{i}",
                GuidVal = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"),
                DateTimeVal = baseDate.AddHours(i),
                DecimalVal = i * 1.25m,
                DoubleVal = i * 2.5d,
                FloatVal = i * 3.5f,
                BoolVal = i > 2,
                ShortVal = (short)(i * 5),
                ByteVal = (byte)i,
                EnumVal = i <= 2 ? TestState.One : TestState.Two
            });
        }

        var table = db.GetTable<AllTypeRow>();

        // SortBy multi-column + Ascending/Descending allowedProperties whitelist + nullable error
        var allowed = new[] { "EnumVal", "Id" };
        var sorted = await table
            .Keyset(new CursorPaginationParameters { First = 2 })
            .SortBy(new SortParameters { Value = "EnumVal desc, Id asc" }, allowed)
            .ToCursorPagedListAsync();
        sorted.Select(x => x.Id).Should().Equal(3, 4);

        // Escaping & unescaping % and | in composite cursor
        var p1 = await table.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.Id).ToCursorPagedListAsync();
        var multiPage = await table
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(x => x.ByteVal)
            .Ascending(x => x.StringVal)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var multiPage2 = await table
            .Keyset(new CursorPaginationParameters { First = 2, After = multiPage.EndCursor })
            .Ascending(x => x.ByteVal)
            .Ascending(x => x.StringVal)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        multiPage2.Select(x => x.Id).Should().Equal(3, 4);

        // Guid backward BuildComparisonOrEqual CompareTo fallback
        var guidFwd = await table
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Descending(x => x.GuidVal)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var guidBack = await table
            .Keyset(new CursorPaginationParameters { Last = 2, Before = guidFwd.EndCursor })
            .Descending(x => x.GuidVal)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        guidBack.Select(x => x.Id).Should().Equal(4);

        // Legacy v1 opt-in (acceptLegacyCursors: true without WithTenant) accepts M| and unprefixed cursors
        var enc = Base64CursorEncoder.Default;
        var legacyM = await table
            .Keyset(new CursorPaginationParameters { First = 1, After = enc.Encode("M|2") }, cursorEncoder: enc, acceptLegacyCursors: true)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        legacyM.Should().ContainSingle(x => x.Id == 3);

        var legacyRaw = await table
            .Keyset(new CursorPaginationParameters { First = 1, After = enc.Encode("2") }, cursorEncoder: enc, acceptLegacyCursors: true)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        legacyRaw.Should().ContainSingle(x => x.Id == 3);

        // Unprefixed rejected when acceptLegacyCursors: false (default)
        Func<Task> defaultRejectRaw = () => table
            .Keyset(new CursorPaginationParameters { First = 1, After = enc.Encode("2") }, cursorEncoder: enc)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        await defaultRejectRaw.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Projection > 16 columns, null selector, 0 cols, backward & empty table
        Action projNull = () => table.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToCursorPagedListAsync<int>(null!).GetAwaiter().GetResult();
        projNull.Should().Throw<ArgumentNullException>();

        var b17 = table.Keyset(new CursorPaginationParameters { First = 2 });
        for (int k = 0; k < 17; k++) b17 = b17.Ascending(x => x.Id);
        Func<Task> proj17 = () => b17.ToCursorPagedListAsync(x => x.Id);
        await proj17.Should().ThrowAsync<InvalidOperationException>();

        var emptyProj = await table
            .Where(x => x.Id > 999)
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync(x => x.Id);
        emptyProj.Should().BeEmpty();
        emptyProj.StartCursor.Should().BeNull();
        emptyProj.EndCursor.Should().BeNull();

        // ToPagedAsyncEnumerable(CancellationToken) with Before-only, cancellation, and exact boundary
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> canceledStream = async () =>
        {
            await foreach (var _ in table.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.Id).ToPagedAsyncEnumerable(cts.Token))
            {
            }
        };
        await canceledStream.Should().ThrowAsync<OperationCanceledException>();

        Action beforePagedStream = () => table.Keyset(new CursorPaginationParameters { Before = p1.EndCursor }).Ascending(x => x.Id).ToPagedAsyncEnumerable();
        beforePagedStream.Should().Throw<InvalidOperationException>();

        // ToStreamingAsyncEnumerable chunkSize <= 0 & Before-only
        Func<Task> zeroChunk = async () =>
        {
            await foreach (var _ in table.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).ToStreamingAsyncEnumerable(chunkSize: 0))
            {
            }
        };
        await zeroChunk.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> beforeFullStream = async () =>
        {
            await foreach (var _ in table.Keyset(new CursorPaginationParameters { Before = p1.EndCursor }).Ascending(x => x.Id).ToStreamingAsyncEnumerable())
            {
            }
        };
        await beforeFullStream.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task QueryableLinqToDBExtensions_And_ProjectedCursorExtensions_CoverAllBranches()
    {
        using var db = CreateDb();
        for (int i = 1; i <= 5; i++)
        {
            await db.InsertAsync(new AllTypeRow
            {
                Id = i,
                StringVal = $"R{i}",
                GuidVal = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"),
                DateTimeVal = new DateTime(2026, 1, i, 10, 0, 0, DateTimeKind.Utc),
                DecimalVal = i * 1.5m
            });
        }
        var table = db.GetTable<AllTypeRow>();

        // Offset pagination with options.MaxPageSize, count == 0, ToPagedListWithoutCountAsync
        var opts = new PaginationCoreOptions { MaxPageSize = 2 };
        var clamped = await table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(new PaginationParameters { Page = 1, PageSize = 10 }, maxPageSize: null, options: opts);
        clamped.Should().HaveCount(2);
        clamped.HasNextPage.Should().BeTrue();
        clamped.TotalCount.Should().BeNull();

        var projectedClamped = await table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(
            x => x.StringVal, new PaginationParameters { Page = 1, PageSize = 10 }, maxPageSize: null, options: opts);
        projectedClamped.Should().Equal("R1", "R2");
        projectedClamped.HasNextPage.Should().BeTrue();

        var emptyProjected = await table.Where(x => x.Id > 999).ToPagedListAsync(x => x.Id, new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true);
        emptyProjected.TotalCount.Should().Be(0);

        // Projected cursor extensions: SortDirection.Descending, Guid (CompareTo value-type fallback), DecoderRegistry, invalid coercion, empty
        var descProj1 = await table.ToCursorPagedListAsync(
            x => new { x.Id, x.GuidVal },
            x => x.GuidVal,
            r => r.GuidVal,
            new CursorPaginationParameters { First = 2 },
            direction: SortDirection.Descending);
        descProj1.Select(x => x.Id).Should().Equal(5, 4);

        var descProj2 = await table.ToCursorPagedListAsync(
            x => new { x.Id, x.GuidVal },
            x => x.GuidVal,
            r => r.GuidVal,
            new CursorPaginationParameters { First = 2, After = descProj1.EndCursor },
            direction: SortDirection.Descending);
        descProj2.Select(x => x.Id).Should().Equal(3, 2);

        var descProjBack = await table.ToCursorPagedListAsync(
            x => new { x.Id, x.GuidVal },
            x => x.GuidVal,
            r => r.GuidVal,
            new CursorPaginationParameters { Last = 2, Before = descProj2.StartCursor },
            direction: SortDirection.Descending);
        descProjBack.Select(x => x.Id).Should().Equal(5, 4);

        // ICursorDecoderRegistry custom decoder override
        var regOpts = new PaginationCoreOptions { CursorDecoderRegistry = new CustomDecRegistry() };
        var customDecoded = await table.ToCursorPagedListAsync(
            x => x.Id,
            x => x.Id,
            r => r,
            new CursorPaginationParameters { First = 2, After = Base64CursorEncoder.Default.Encode("-97") },
            cursorEncoder: Base64CursorEncoder.Default,
            options: regOpts);
        // -97 + 100 = 3 -> returns Id > 3 (4, 5)
        customDecoded.Should().Equal(4, 5);

        // Non-comparable reference key throws InvalidOperationException
        var nonComp = new[] { new NonComparableBox { Text = "a" } }.AsQueryable();
        Func<Task> nonCompAct = () => nonComp.ToCursorPagedListAsync(
            x => x.Text,
            x => x,
            _ => new NonComparableBox(),
            new CursorPaginationParameters { First = 1, After = Base64CursorEncoder.Default.Encode("1") },
            cursorEncoder: Base64CursorEncoder.Default,
            options: new PaginationCoreOptions { CursorDecoderRegistry = new CustomDecRegistry() });
        await nonCompAct.Should().ThrowAsync<InvalidOperationException>();

        // Bad coercion in projected cursor throws InvalidPaginationCursorException
        Func<Task> badCoerce = () => table.ToCursorPagedListAsync(
            x => x.Id,
            x => x.Id,
            r => r,
            new CursorPaginationParameters { First = 1, After = Base64CursorEncoder.Default.Encode("NotAnInt") },
            cursorEncoder: Base64CursorEncoder.Default);
        await badCoerce.Should().ThrowAsync<InvalidPaginationCursorException>();

        // KeysetBuilder null-selector guards ([P2-03])
        Action nullAsc = () => table.Keyset(new CursorPaginationParameters()).Ascending<int>(null!);
        Action nullDesc = () => table.Keyset(new CursorPaginationParameters()).Descending<int>(null!);
        nullAsc.Should().Throw<ArgumentNullException>();
        nullDesc.Should().Throw<ArgumentNullException>();

        // QueryableCursorProjectionExtensions DateTime "O" roundtrip under comma/non-invariant culture ([P2-03])
        var prevCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
            var dt1 = await table.ToCursorPagedListAsync(
                x => new { x.Id, x.DateTimeVal },
                x => x.DateTimeVal,
                r => r.DateTimeVal,
                new CursorPaginationParameters { First = 2 });
            dt1.Should().HaveCount(2);
            var dt2 = await table.ToCursorPagedListAsync(
                x => new { x.Id, x.DateTimeVal },
                x => x.DateTimeVal,
                r => r.DateTimeVal,
                new CursorPaginationParameters { First = 2, After = dt1.EndCursor });
            dt2.Select(x => x.Id).Should().Equal(3, 4);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = prevCulture;
        }
    }

    [Table("L2DbSixteenCols")]
    private sealed class SixteenColRow
    {
        [Column, PrimaryKey] public int C1 { get; set; }
        [Column] public int C2 { get; set; }
        [Column] public int C3 { get; set; }
        [Column] public int C4 { get; set; }
        [Column] public int C5 { get; set; }
        [Column] public int C6 { get; set; }
        [Column] public int C7 { get; set; }
        [Column] public int C8 { get; set; }
        [Column] public int C9 { get; set; }
        [Column] public int C10 { get; set; }
        [Column] public int C11 { get; set; }
        [Column] public int C12 { get; set; }
        [Column] public int C13 { get; set; }
        [Column] public int C14 { get; set; }
        [Column, NotNull] public string C15 { get; set; } = string.Empty;
        [Column] public Guid C16 { get; set; }
    }

    [Fact]
    public async Task KeysetBuilder_16ColumnProjection_CoversAllSlots()
    {
        using var db = new DataConnection(new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString));
        db.CreateTable<SixteenColRow>(tableOptions: TableOptions.CheckExistence);

        await db.InsertAsync(new SixteenColRow { C1 = 1, C2 = 1, C3 = 1, C4 = 1, C5 = 1, C6 = 1, C7 = 1, C8 = 1, C9 = 1, C10 = 1, C11 = 1, C12 = 1, C13 = 1, C14 = 1, C15 = "a", C16 = Guid.Parse("11111111-1111-1111-1111-111111111111") });
        await db.InsertAsync(new SixteenColRow { C1 = 2, C2 = 2, C3 = 2, C4 = 2, C5 = 2, C6 = 2, C7 = 2, C8 = 2, C9 = 2, C10 = 2, C11 = 2, C12 = 2, C13 = 2, C14 = 2, C15 = "b", C16 = Guid.Parse("22222222-2222-2222-2222-222222222222") });

        var table = db.GetTable<SixteenColRow>();
        var p1 = await table.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.C1).Ascending(x => x.C2).Ascending(x => x.C3).Ascending(x => x.C4)
            .Ascending(x => x.C5).Ascending(x => x.C6).Ascending(x => x.C7).Ascending(x => x.C8)
            .Ascending(x => x.C9).Ascending(x => x.C10).Ascending(x => x.C11).Ascending(x => x.C12)
            .Ascending(x => x.C13).Ascending(x => x.C14).Ascending(x => x.C15).Ascending(x => x.C16)
            .ToCursorPagedListAsync(e => new { e.C1, e.C15 });
        p1.Should().ContainSingle(r => r.C1 == 1);

        var p2 = await table.Keyset(new CursorPaginationParameters { First = 1, After = p1.EndCursor })
            .Ascending(x => x.C1).Ascending(x => x.C2).Ascending(x => x.C3).Ascending(x => x.C4)
            .Ascending(x => x.C5).Ascending(x => x.C6).Ascending(x => x.C7).Ascending(x => x.C8)
            .Ascending(x => x.C9).Ascending(x => x.C10).Ascending(x => x.C11).Ascending(x => x.C12)
            .Ascending(x => x.C13).Ascending(x => x.C14).Ascending(x => x.C15).Ascending(x => x.C16)
            .ToCursorPagedListAsync(e => new { e.C1, e.C15 });
        p2.Should().ContainSingle(r => r.C1 == 2);
    }

    private sealed class Null16Row
    {
        public string S1 { get; set; } = string.Empty;
        public string S2 { get; set; } = string.Empty;
        public string S3 { get; set; } = string.Empty;
        public string S4 { get; set; } = string.Empty;
        public string S5 { get; set; } = string.Empty;
        public string S6 { get; set; } = string.Empty;
        public string S7 { get; set; } = string.Empty;
        public string S8 { get; set; } = string.Empty;
        public string S9 { get; set; } = string.Empty;
        public string S10 { get; set; } = string.Empty;
        public string S11 { get; set; } = string.Empty;
        public string S12 { get; set; } = string.Empty;
        public string S13 { get; set; } = string.Empty;
        public string S14 { get; set; } = string.Empty;
        public string S15 { get; set; } = string.Empty;
        public string S16 { get; set; } = string.Empty;
    }

    private sealed class NoOpL2Converter : System.ComponentModel.TypeConverter
    {
        public override bool CanConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object? ConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
            => new NoOpComparableL2(int.Parse((string)value, System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class PlainL2Converter : System.ComponentModel.TypeConverter
    {
        public override bool CanConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object? ConvertFrom(System.ComponentModel.ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
            => new PlainStructL2(int.Parse((string)value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [System.ComponentModel.TypeConverter(typeof(NoOpL2Converter))]
    private readonly struct NoOpComparableL2 : IComparable<NoOpComparableL2>
    {
        public readonly int Val;
        public NoOpComparableL2(int v) => Val = v;
        public int CompareTo(NoOpComparableL2 other) => Val.CompareTo(other.Val);
        public override string ToString() => Val.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    [System.ComponentModel.TypeConverter(typeof(PlainL2Converter))]
    private readonly struct PlainStructL2 : IComparable
    {
        public readonly int Val;
        public PlainStructL2(int v) => Val = v;
        public int CompareTo(object? obj) => obj is PlainStructL2 other ? Val.CompareTo(other.Val) : 1;
        public override string ToString() => Val.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private readonly struct ProviderOnlyToStringStruct : IComparable<ProviderOnlyToStringStruct>
    {
        public readonly int Val;
        public ProviderOnlyToStringStruct(int v) => Val = v;
        public int CompareTo(ProviderOnlyToStringStruct other) => Val.CompareTo(other.Val);
        public string ToString(IFormatProvider? provider) => Val.ToString(provider);
    }

    private sealed class KeyVariantRow
    {
        public int Id { get; set; }
        public NoOpComparableL2 NoOp { get; set; }
        public NoOpComparableL2 NoOp2 { get; set; }
        public PlainStructL2 Plain { get; set; }
        public ProviderOnlyToStringStruct ProvOnly { get; set; }
    }

    private sealed class ThrowingEncoder : ICursorEncoder
    {
        private readonly Exception? _ex;
        private readonly string? _decoded;
        public ThrowingEncoder(Exception? ex, string? decoded = null) { _ex = ex; _decoded = decoded; }
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => _ex != null ? throw _ex : _decoded;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
            => _ex != null ? ValueTask.FromException<string?>(_ex) : new ValueTask<string?>(_decoded);
    }

    [Fact]
    public async Task CoveragePush_Null16Slots_StreamBatches_CompareTo_ToStringFallbacks_And_ProjectedEdgeCases()
    {
        // 1. 16 null string slots -> GetCursorProjection(null) + p.C1..p.C16 ?? ""
        var null16 = new[]
        {
            new Null16Row
            {
                S1 = null!, S2 = null!, S3 = null!, S4 = null!,
                S5 = null!, S6 = null!, S7 = null!, S8 = null!,
                S9 = null!, S10 = null!, S11 = null!, S12 = null!,
                S13 = null!, S14 = null!, S15 = null!, S16 = null!
            }
        }.AsQueryable();

        var nullProj = await null16.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.S1).Ascending(x => x.S2).Ascending(x => x.S3).Ascending(x => x.S4)
            .Ascending(x => x.S5).Ascending(x => x.S6).Ascending(x => x.S7).Ascending(x => x.S8)
            .Ascending(x => x.S9).Ascending(x => x.S10).Ascending(x => x.S11).Ascending(x => x.S12)
            .Ascending(x => x.S13).Ascending(x => x.S14).Ascending(x => x.S15).Ascending(x => x.S16)
            .ToCursorPagedListAsync(e => e.S1);
        nullProj.Should().HaveCount(1);

        var empty16 = Array.Empty<Null16Row>().AsQueryable();
        var emptyProj = await empty16.Keyset(new CursorPaginationParameters { First = 1 }).Ascending(x => x.S1).ToCursorPagedListAsync(e => e.S1);
        emptyProj.StartCursor.Should().BeNull();
        emptyProj.EndCursor.Should().BeNull();

        // 2. StreamBatchesAsync guards (batchSize <= 0, 0 columns, duplicate-key stall on non-filtering AsQueryable, AreKeyValuesEqual)
        var dupSrc = new[] { new KeyVariantRow { Id = 1 }, new KeyVariantRow { Id = 1 } }.AsQueryable();
        Func<Task> badBatch = async () =>
        {
            await foreach (var _ in dupSrc.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).StreamBatchesAsync(0)) { }
        };
        await badBatch.Should().ThrowAsync<ArgumentOutOfRangeException>();

        Func<Task> noColsBatch = async () =>
        {
            await foreach (var _ in dupSrc.Keyset(new CursorPaginationParameters()).StreamBatchesAsync(1)) { }
        };
        await noColsBatch.Should().ThrowAsync<InvalidOperationException>();

        // 3. KeysetBuilder BuildComparison/BuildComparisonOrEqual CompareTo fallback (Guid & bool) + CompileStringAccessor ToString(IFormatProvider) + object.ToString()
        var variants = new[]
        {
            new KeyVariantRow { Id = 1, Plain = new PlainStructL2(10), ProvOnly = new ProviderOnlyToStringStruct(20) },
            new KeyVariantRow { Id = 2, Plain = new PlainStructL2(20), ProvOnly = new ProviderOnlyToStringStruct(30) }
        }.AsQueryable();

        // PlainStructL2 (object.ToString()) + ProviderOnlyToStringStruct (ToString(IFormatProvider))
        var strAccessorPage = await variants.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.ProvOnly).Ascending(x => x.Plain).ToCursorPagedListAsync();
        strAccessorPage.Should().HaveCount(1);

        // Guid + bool composite keyset on in-memory IQueryable exercises BuildComparison & BuildComparisonOrEqual CompareTo fallback (lines 881-888 & 925-932)
        var guidMem = new[]
        {
            new AllTypeRow { Id = 1, StringVal = "A", BoolVal = false, GuidVal = Guid.Parse("11111111-1111-1111-1111-111111111111") },
            new AllTypeRow { Id = 2, StringVal = "B", BoolVal = true, GuidVal = Guid.Parse("22222222-2222-2222-2222-222222222222") }
        }.AsQueryable();

        var guidBool1 = await guidMem.Keyset(new CursorPaginationParameters { First = 1 })
            .Ascending(x => x.BoolVal).Ascending(x => x.GuidVal).ToCursorPagedListAsync();
        var guidBool2 = await guidMem.Keyset(new CursorPaginationParameters { First = 1, After = guidBool1.EndCursor })
            .Ascending(x => x.BoolVal).Ascending(x => x.GuidVal).ToCursorPagedListAsync();
        guidBool2.Should().ContainSingle(r => r.Id == 2);

        // BoolVal in QueryableCursorProjectionExtensions hits value-type IComparable<bool> fallback (lines 243-248)
        var boolProj1 = await guidMem.ToCursorPagedListAsync(x => x, x => x.BoolVal, r => r.BoolVal, new CursorPaginationParameters { First = 1 });
        var boolProj2 = await guidMem.ToCursorPagedListAsync(x => x, x => x.BoolVal, r => r.BoolVal, new CursorPaginationParameters { First = 1, After = boolProj1.EndCursor });
        boolProj2.Should().ContainSingle(r => r.Id == 2);

        using var db = CreateDb();
        await db.InsertAsync(new AllTypeRow { Id = 1, StringVal = "A", DateTimeVal = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        await db.InsertAsync(new AllTypeRow { Id = 2, StringVal = "B", DateTimeVal = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc) });
        var tbl = db.GetTable<AllTypeRow>();

        // Non-filtering queryable exercises StreamBatchesAsync duplicate-key stall & AreKeyValuesEqual == true (lines 587-606)
        var nonFilt = new NonFilteringL2Queryable<KeyVariantRow>(new[] { new KeyVariantRow { Id = 1 }, new KeyVariantRow { Id = 1 } }.AsQueryable());
        Func<Task> stalledBatch = async () =>
        {
            await foreach (var _ in nonFilt.Keyset(new CursorPaginationParameters()).Ascending(x => x.Id).StreamBatchesAsync(1)) { }
        };
        await stalledBatch.Should().ThrowAsync<InvalidOperationException>().WithMessage("*stalled*");

        // 4. QueryableCursorProjectionExtensions DecodeCursorValueAsync catch paths, DateTimeOffset, String (IComparable<string>), and PlainStructL2 throw
        Func<Task> rethrowInvalidCursor = () => variants.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "bad" },
            cursorEncoder: new ThrowingEncoder(new InvalidPaginationCursorException("boom", "bad")));
        await rethrowInvalidCursor.Should().ThrowAsync<InvalidPaginationCursorException>();

        Func<Task> wrapFormatEx = () => variants.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "bad" },
            cursorEncoder: new ThrowingEncoder(new FormatException("fmt")));
        await wrapFormatEx.Should().ThrowAsync<InvalidPaginationCursorException>();

        var nullDecoded = await variants.ToCursorPagedListAsync(
            x => x.Id, x => x.Id, r => r,
            new CursorPaginationParameters { First = 1, After = "ignored" },
            cursorEncoder: new ThrowingEncoder(null, decoded: null));
        nullDecoded.Should().HaveCount(1);

        // String key exercises reference-type IComparable<string> branch in BuildComparisonPredicate (lines 247-254)
        var strP1 = await tbl.ToCursorPagedListAsync(x => x, x => x.StringVal, r => r.StringVal, new CursorPaginationParameters { First = 1 });
        var strP2 = await tbl.ToCursorPagedListAsync(x => x, x => x.StringVal, r => r.StringVal, new CursorPaginationParameters { First = 1, After = strP1.EndCursor });
        strP2.Should().ContainSingle(r => r.Id == 2);

        // Value-type without operator or IComparable throws in BuildComparisonPredicate (lines 239-241)
        Func<Task> valTypeThrow = () => variants.ToCursorPagedListAsync(
            x => x, x => x.Plain, r => r.Plain,
            new CursorPaginationParameters { First = 1, After = Base64CursorEncoder.Default.Encode("10") },
            cursorEncoder: Base64CursorEncoder.Default,
            options: new PaginationCoreOptions { CursorDecoderRegistry = new PlainStructRegistry() });
        await valTypeThrow.Should().ThrowAsync<InvalidOperationException>();

        // DateTimeOffset FormatCursorKey branch (line 197)
        var dtoSrc = new[]
        {
            new { Id = 1, Dto = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) },
            new { Id = 2, Dto = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero) }
        }.AsQueryable();
        var dtoPage = await dtoSrc.ToCursorPagedListAsync(x => x, x => x.Dto, r => r.Dto, new CursorPaginationParameters { First = 1 });
        dtoPage.EndCursor.Should().NotBeNullOrEmpty();
    }

    private sealed class PlainStructRegistry : ICursorDecoderRegistry
    {
        public void Register<TKey>(Func<string, TKey> decoder) { }
        public void Clear() { }
        public bool Unregister<TKey>() => false;
        public bool TryGetDecoder<TKey>(out Func<string, TKey>? decoder)
        {
            if (typeof(TKey) == typeof(PlainStructL2))
            {
                decoder = s => (TKey)(object)new PlainStructL2(int.Parse(s));
                return true;
            }
            decoder = null;
            return false;
        }
    }

    private sealed class NonFilteringL2Provider<T> : IQueryProvider
    {
        private readonly IQueryable<T> _inner;
        public NonFilteringL2Provider(IQueryable<T> inner) => _inner = inner;
        public IQueryable CreateQuery(System.Linq.Expressions.Expression expression) => new NonFilteringL2Queryable<T>(_inner, this);
        public IQueryable<TElement> CreateQuery<TElement>(System.Linq.Expressions.Expression expression)
        {
            if (typeof(TElement) == typeof(T) &&
                expression is System.Linq.Expressions.MethodCallExpression m &&
                m.Method.Name == nameof(Queryable.Where))
            {
                return (IQueryable<TElement>)(object)new NonFilteringL2Queryable<T>(_inner, this);
            }
            var next = _inner.Provider.CreateQuery<TElement>(expression);
            return new NonFilteringL2Queryable<TElement>(next, new NonFilteringL2Provider<TElement>(next));
        }
        public object? Execute(System.Linq.Expressions.Expression expression) => _inner.Provider.Execute(expression);
        public TResult Execute<TResult>(System.Linq.Expressions.Expression expression) => _inner.Provider.Execute<TResult>(expression);
    }

    private sealed class NonFilteringL2Queryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly IQueryable<T> _inner;
        public NonFilteringL2Queryable(IQueryable<T> inner, IQueryProvider? provider = null)
        {
            _inner = inner;
            Provider = provider ?? new NonFilteringL2Provider<T>(inner);
        }
        public Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public async IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            foreach (var item in _inner) yield return item;
            await Task.CompletedTask;
        }
    }
}
