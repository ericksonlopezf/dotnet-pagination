// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.MongoDB;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using NSubstitute;
using Xunit;
using SortDirection = EricksonLopez.Pagination.Abstractions.SortDirection;

namespace EricksonLopez.Pagination.MongoDB.Tests;

[Collection("MongoDB")]
public class MongoMutantKillerTests
{
    private readonly IMongoDatabase _db;

    public MongoMutantKillerTests(MongoDbFixture fixture)
    {
        var client = new MongoClient(fixture.Container!.GetConnectionString());
        _db = client.GetDatabase("pagination_mutant_killer_tests");
    }

    public enum SamplePriority
    {
        Low = 1,
        Medium = 2,
        High = 3
    }

    public sealed class NestedInfo
    {
        public string Code { get; set; } = string.Empty;
    }

    public sealed class MutantEntity
    {
        [BsonId]
        public ObjectId Id { get; set; }
        public int Group { get; set; }
        public int Seq { get; set; }
        public string Name { get; set; } = string.Empty;
        public double Score { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public SamplePriority Priority { get; set; }
        public NestedInfo Nested { get; set; } = new();
        public string TenantId { get; set; } = "t1";
        public bool IsActive { get; set; }
        public int? OptionalRank { get; set; }
        public decimal Price { get; set; }
        public float Ratio { get; set; }

        // Extra columns for 16-column boundary check
        public int C1 { get; set; }
        public int C2 { get; set; }
        public int C3 { get; set; }
        public int C4 { get; set; }
        public int C5 { get; set; }
        public int C6 { get; set; }
        public int C7 { get; set; }
        public int C8 { get; set; }
        public int C9 { get; set; }
        public int C10 { get; set; }
        public int C11 { get; set; }
        public int C12 { get; set; }
        public int C13 { get; set; }
        public int C14 { get; set; }
        public int C15 { get; set; }
        public int C16 { get; set; }
        public int C17 { get; set; }
    }

    public sealed class MutantProjection
    {
        public ObjectId Id { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    private IMongoCollection<MutantEntity> CreateCollection(string prefix)
        => _db.GetCollection<MutantEntity>($"{prefix}_{Guid.NewGuid():N}");

    [Fact]
    public async Task CursorFormatting_AllBranchesAndEmptyDecodedGuard_WorkCorrectly()
    {
        MongoCursorFormatting.FormatCursorValue<object?>(null).Should().BeNull();
        MongoCursorFormatting.FormatCursorValue(12.345m).Should().Be("12.345");
        MongoCursorFormatting.FormatCursorValue(1.5f).Should().Be("1.5");
        MongoCursorFormatting.FormatCursorValue(2.75d).Should().Be("2.75");

        var dto = new DateTimeOffset(2026, 5, 1, 8, 30, 0, TimeSpan.FromHours(2));
        MongoCursorFormatting.FormatCursorValue(dto).Should().Be(dto.ToString("O", CultureInfo.InvariantCulture));

        var dtUtc = new DateTime(2026, 5, 1, 8, 30, 0, DateTimeKind.Utc);
        MongoCursorFormatting.FormatCursorValue(dtUtc).Should().Be(dtUtc.ToString("O", CultureInfo.InvariantCulture));

        MongoCursorFormatting.FormatCursorValue("plain").Should().Be("plain");

        // Empty or whitespace DecodeAsync throws InvalidPaginationCursorException
        var emptyEncoder = Substitute.For<ICursorEncoder>();
        emptyEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<string?>(string.Empty));

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(async () =>
            await MongoCursorFormatting.TryDecodeCursorAsync<int>("tok", emptyEncoder, DefaultMongoCursorDecoderRegistry.Instance, CancellationToken.None));
        ex.OpaqueCursor.Should().Be("tok");
        ex.Message.Should().Contain("empty");

        // Null/whitespace opaqueCursor -> returns (false, default) without invoking encoder
        var spyEncoder = Substitute.For<ICursorEncoder>();
        var decodedEmpty = await MongoCursorFormatting.TryDecodeCursorAsync<int>("   ", spyEncoder, DefaultMongoCursorDecoderRegistry.Instance, CancellationToken.None);
        decodedEmpty.HasValue.Should().BeFalse();
        await spyEncoder.DidNotReceiveWithAnyArgs().DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());

        // Valid decode roundtrip via TryDecodeCursorAsync
        var realEncoder = new HmacCursorEncoder("MongoCursorFormattingSecret_Key_2026!");
        var validTok = realEncoder.Encode("42");
        var decodedValid = await MongoCursorFormatting.TryDecodeCursorAsync<int>(validTok, realEncoder, DefaultMongoCursorDecoderRegistry.Instance, CancellationToken.None);
        decodedValid.Should().Be((true, 42));
    }

    [Fact]
    public async Task GuardClauses_ExactParamNamesAndBoundariesAcrossExtensions_AreEnforced()
    {
        IMongoCollection<MutantEntity> nullCol = null!;
        IQueryable<MutantEntity> nullQuery = null!;
        IFindFluent<MutantEntity, MutantEntity> nullFind = null!;

        var col = CreateCollection("guards");
        var find = col.Find(FilterDefinition<MutantEntity>.Empty);
        var query = col.AsQueryable();

        var pag = new PaginationParameters { Page = 1, PageSize = 5 };
        var cur = new CursorPaginationParameters { First = 5 };

        // Keyset builder entry guards
        Assert.Throws<ArgumentNullException>(() => nullQuery.Keyset(cur)).ParamName.Should().Be("source");
        Assert.Throws<ArgumentOutOfRangeException>(() => query.Keyset(cur, defaultPageSize: 0)).ParamName.Should().Be("defaultPageSize");
        Assert.Throws<ArgumentOutOfRangeException>(() => query.Keyset(cur, defaultPageSize: -1)).ParamName.Should().Be("defaultPageSize");

        // FindFluent extensions guards
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullFind.ToPagedListAsync(pag))).ParamName.Should().Be("find");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => find.ToPagedListAsync(pag, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullFind.ToCursorPagedListAsync(x => x.Id, cur))).ParamName.Should().Be("find");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => find.ToCursorPagedListAsync<MutantEntity, ObjectId>(null!, cur))).ParamName.Should().Be("keySelector");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => find.ToCursorPagedListAsync(x => x.Id, cur, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");

        // AsyncEnumerable extensions guards
        Assert.Throws<ArgumentNullException>(() => nullQuery.ToPagedAsyncEnumerable(pag)).ParamName.Should().Be("source");
        Assert.Throws<ArgumentOutOfRangeException>(() => query.ToPagedAsyncEnumerable(pag, maxPageSize: 0)).ParamName.Should().Be("maxPageSize");
        Assert.Throws<ArgumentOutOfRangeException>(() => query.ToPagedAsyncEnumerable(pag, maxPageSize: -1)).ParamName.Should().Be("maxPageSize");

        // Offset pagination guards
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToPagedListAsync(pag))).ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToPagedListAsync(pag, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToPagedListAsync(x => x.Name, pag))).ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => query.ToPagedListAsync<MutantEntity, string>(null!, pag))).ParamName.Should().Be("selector");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToPagedListAsync(x => x.Name, pag, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");

        // ObjectId pagination guards
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullCol.ToCursorPagedListAsync(null, x => x.Id, cur))).ParamName.Should().Be("collection");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => col.ToCursorPagedListAsync(null, null!, cur))).ParamName.Should().Be("keySelector");

        // Cursor pagination extensions guards (both direct and projected)
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToCursorPagedListAsync(x => x.Id, cur))).ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => query.ToCursorPagedListAsync<MutantEntity, ObjectId>(null!, cur))).ParamName.Should().Be("keySelector");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToCursorPagedListAsync(x => x.Id, cur, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToCursorPagedListAsync(x => x.Id, x => new MutantProjection { Id = x.Id, Label = x.Name }, cur))).ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => query.ToCursorPagedListAsync<MutantEntity, ObjectId, MutantProjection>(null!, x => new MutantProjection(), cur))).ParamName.Should().Be("keySelector");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => query.ToCursorPagedListAsync<MutantEntity, ObjectId, MutantProjection>(x => x.Id, null!, cur))).ParamName.Should().Be("projection");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToCursorPagedListAsync(x => x.Id, x => new MutantProjection(), cur, maxPageSize: 0))).ParamName.Should().Be("maxPageSize");
    }

    [Fact]
    public async Task KeysetBuilder_ColumnValidationSortingAndErrorGuards_WorkEndToEnd()
    {
        var query = CreateCollection("kb_errors").AsQueryable();
        var cur = new CursorPaginationParameters { First = 5 };

        // Empty columns throws InvalidOperationException
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            query.Keyset(cur).ToCursorPagedListAsync());

        // Null selectors & nullable key property rejection
        Assert.Throws<ArgumentNullException>(() => query.Keyset(cur).Ascending<int>(null!)).ParamName.Should().Be("selector");
        Assert.Throws<ArgumentNullException>(() => query.Keyset(cur).Descending<int>(null!)).ParamName.Should().Be("selector");
        Assert.Throws<InvalidOperationException>(() => query.Keyset(cur).Ascending(x => x.OptionalRank));
        Assert.Throws<InvalidOperationException>(() => query.Keyset(cur).Descending(x => x.OptionalRank));

        // SortBy empty/null/whitespace & unknown/disallowed properties + Descending(string)
        var sortEmpty = query.Keyset(cur).SortBy(new SortParameters { Value = null });
        sortEmpty.Should().NotBeNull();
        Assert.Throws<ArgumentException>(() => query.Keyset(cur).SortBy(new SortParameters { Value = "NoSuchProperty" }));
        Assert.Throws<InvalidOperationException>(() =>
            query.Keyset(cur).SortBy(new SortParameters { Value = "Seq" }, allowedProperties: new[] { "Name" }));
        Assert.Throws<ArgumentException>(() =>
            query.Keyset(cur).Descending("NoSuchProperty"));
        query.Keyset(cur).Descending("Seq").Should().NotBeNull();

        // WithTenant null/whitespace
        Assert.Throws<ArgumentException>(() => query.Keyset(cur).WithTenant("   "));

        // Exact 16-column limit succeeds; 17th throws InvalidOperationException
        var builder16 = query.Keyset(cur)
            .Ascending(x => x.C1).Ascending(x => x.C2).Ascending(x => x.C3).Ascending(x => x.C4)
            .Ascending(x => x.C5).Ascending(x => x.C6).Ascending(x => x.C7).Ascending(x => x.C8)
            .Ascending(x => x.C9).Ascending(x => x.C10).Ascending(x => x.C11).Ascending(x => x.C12)
            .Ascending(x => x.C13).Ascending(x => x.C14).Ascending(x => x.C15).Ascending(x => x.C16);

        Assert.Throws<InvalidOperationException>(() => builder16.Ascending(x => x.C17));
        Assert.Throws<InvalidOperationException>(() => builder16.Descending(x => x.C17));
        Assert.Throws<InvalidOperationException>(() => builder16.SortBy(new SortParameters { Value = "C17" }));
    }

    [Fact]
    public async Task KeysetBuilder_MultiColumnTieBreakerNestedSortEscapingEnumAndLastWithoutBefore_WorksOnRealMongo()
    {
        var col = CreateCollection("kb_real");
        var baseTime = new DateTime(2026, 4, 10, 12, 0, 0, DateTimeKind.Utc);
        var docs = new[]
        {
            new MutantEntity { Id = ObjectId.GenerateNewId(), Group = 1, Seq = 1, Name = "alpha|one%1", Score = 1.5, CreatedUtc = baseTime, OccurredAt = baseTime, Priority = SamplePriority.Low, IsActive = false, Nested = new NestedInfo { Code = "B" }, TenantId = "t1" },
            new MutantEntity { Id = ObjectId.GenerateNewId(), Group = 1, Seq = 2, Name = "beta|two%2", Score = 2.5, CreatedUtc = baseTime.AddSeconds(1), OccurredAt = baseTime.AddSeconds(1), Priority = SamplePriority.Medium, IsActive = true, Nested = new NestedInfo { Code = "A" }, TenantId = "t1" },
            new MutantEntity { Id = ObjectId.GenerateNewId(), Group = 1, Seq = 3, Name = "gamma|three", Score = 3.5, CreatedUtc = baseTime.AddSeconds(2), OccurredAt = baseTime.AddSeconds(2), Priority = SamplePriority.High, Nested = new NestedInfo { Code = "C" }, TenantId = "t1" },
            new MutantEntity { Id = ObjectId.GenerateNewId(), Group = 2, Seq = 1, Name = "delta%four", Score = 4.5, CreatedUtc = baseTime.AddSeconds(3), OccurredAt = baseTime.AddSeconds(3), Priority = SamplePriority.High, Nested = new NestedInfo { Code = "D" }, TenantId = "t1" },
            new MutantEntity { Id = ObjectId.GenerateNewId(), Group = 2, Seq = 2, Name = "epsilon", Score = 5.5, CreatedUtc = baseTime.AddSeconds(4), OccurredAt = baseTime.AddSeconds(4), Priority = SamplePriority.Low, Nested = new NestedInfo { Code = "E" }, TenantId = "t1" }
        };
        await col.InsertManyAsync(docs);
        var query = col.AsQueryable();
        var encoder = new HmacCursorEncoder("MongoKeysetMultiColSecret_Key_2026_123456!");

        // Multi-column keyset forward + backward (tests equalityChain & OrElse tie-breaker across Group==1!)
        var p1 = await query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        p1.Select(x => (x.Group, x.Seq)).Should().Equal((1, 1), (1, 2));
        p1.HasNextPage.Should().BeTrue();

        var p2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = p1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        p2.Select(x => (x.Group, x.Seq)).Should().Equal((1, 3), (2, 1));
        p2.HasPreviousPage.Should().BeTrue();

        var pBack = await query.Keyset(new CursorPaginationParameters { Last = 2, Before = p2.StartCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        pBack.Select(x => (x.Group, x.Seq)).Should().Equal((1, 1), (1, 2));

        // Last WITHOUT Before (backward from tail)
        var pTail = await query.Keyset(new CursorPaginationParameters { Last = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .ToCursorPagedListAsync();
        pTail.Select(x => (x.Group, x.Seq)).Should().Equal((2, 1), (2, 2));
        pTail.HasNextPage.Should().BeFalse();
        pTail.HasPreviousPage.Should().BeTrue();

        // String key containing '|' and '%', Enum column, DateTimeOffset, double, Nested property via SortBy(" , Nested.Code desc , Name asc ")
        var pStr = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.Name)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var pStrNext = await query.Keyset(new CursorPaginationParameters { First = 2, After = pStr.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Name)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        pStrNext[0].Name.Should().Be("beta|two%2");

        var pNested = await query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .SortBy(new SortParameters { Value = " , Nested.Code desc , Name asc " })
            .Descending(x => x.Priority)
            .Ascending(x => x.OccurredAt)
            .Ascending(x => x.Score)
            .ToCursorPagedListAsync();
        pNested[0].Nested.Code.Should().Be("E");

        // Malformed cursor branches in ParseCursorAsync
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = new string('z', 4097) }, cursorEncoder: encoder)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        var badDecodeEncoder = Substitute.For<ICursorEncoder>();
        badDecodeEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>(string.Empty), ValueTask.FromResult<string?>(new string('x', 4097)));
        var emptyDecodePage = await query.Keyset(new CursorPaginationParameters { First = 2, After = "c1" }, cursorEncoder: badDecodeEncoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .ToCursorPagedListAsync();
        emptyDecodePage.Select(x => (x.Group, x.Seq)).Should().Equal((1, 1), (1, 2));

        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = "c2" }, cursorEncoder: badDecodeEncoder)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        var singleColCursor = encoder.Encode("S|123");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = singleColCursor }, cursorEncoder: encoder)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        // Wrong part count in M|v2|
        var wrongParts = encoder.Encode("M|v2|deadbeef");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = wrongParts }, cursorEncoder: encoder)
                .Ascending(x => x.Group)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        // Wrong fingerprint & malformed int in M|v2|
        var wrongFp = encoder.Encode("M|v2|00000000|1|" + docs[0].Id);
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = wrongFp }, cursorEncoder: encoder)
                .Ascending(x => x.Group)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        var fp = query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Id)
            .GetKeysetSchemaFingerprint();
        var badIntV2 = encoder.Encode($"M|v2|{fp}|not-an-int|{docs[0].Id}");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = badIntV2 }, cursorEncoder: encoder)
                .Ascending(x => x.Group)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        var badOidV2 = encoder.Encode($"M|v2|{fp}|1|not-an-oid");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = badOidV2 }, cursorEncoder: encoder)
                .Ascending(x => x.Group)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());

        // Enum keyset multi-page (Page 1 + Page 2 with After -> hits enum equalityChain & BuildComparison)
        var pEnum1 = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.Priority)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var pEnum2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = pEnum1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Priority)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        pEnum2.Should().HaveCount(2);

        // bool keyset on real MongoDB (implements ToString(IFormatProvider) + CompareTo(bool) without '<')
        var pBool1 = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.IsActive)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var pBool2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = pBool1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.IsActive)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        pBool2.Should().HaveCount(2);

        // Legacy cursor telemetry when acceptLegacyCursors = true
        var legacyHits = 0L;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (inst, l) =>
        {
            if (inst.Meter.Name.StartsWith("EricksonLopez.Pagination", StringComparison.Ordinal))
                l.EnableMeasurementEvents(inst);
        };
        meterListener.SetMeasurementEventCallback<long>((_, val, _, _) => Interlocked.Add(ref legacyHits, val));
        meterListener.Start();

        var legacyCursor = encoder.Encode("M|1");
        var legacyPage = await query.Keyset(
                new CursorPaginationParameters { First = 2, After = legacyCursor },
                cursorEncoder: encoder,
                acceptLegacyCursors: true)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        legacyPage.Should().NotBeEmpty();
        legacyHits.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task AllMongoExtensions_ForwardingBoundariesAndProjectedLast_WorkOnRealMongo()
    {
        var col = CreateCollection("ext_real");
        var encoder = new HmacCursorEncoder("MongoExtForwardSecret_Key_2026_123456!");
        var docs = Enumerable.Range(1, 5).Select(i => new MutantEntity
        {
            Id = ObjectId.GenerateNewId(),
            Group = i,
            Name = $"item-{i}",
            Score = i * 1.25,
            CreatedUtc = new DateTime(2026, 1, i, 0, 0, 0, DateTimeKind.Utc)
        }).ToArray();
        await col.InsertManyAsync(docs);

        // ObjectIdCursorPagedListAsync forwarding direction=Descending + custom maxPageSize=2 + encoder
        var oidDesc = await col.ToCursorPagedListAsync(
            filter: null,
            x => x.Id,
            new CursorPaginationParameters { First = 10 },
            direction: SortDirection.Descending,
            maxPageSize: 2,
            cursorEncoder: encoder);
        oidDesc.Should().HaveCount(2);
        oidDesc[0].Group.Should().Be(5);

        // FindFluent ToPagedListAsync & ToCursorPagedListAsync with maxPageSize=1 boundary + DateTime key
        var findPaged = await col.Find(FilterDefinition<MutantEntity>.Empty)
            .SortBy(x => x.Group)
            .ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: false, maxPageSize: 1);
        findPaged.Should().ContainSingle(x => x.Group == 1);
        findPaged.HasNextPage.Should().BeTrue();

        var findCursor = await col.Find(FilterDefinition<MutantEntity>.Empty)
            .ToCursorPagedListAsync(
                x => x.CreatedUtc,
                new CursorPaginationParameters { First = 2 },
                maxPageSize: 2,
                cursorEncoder: encoder);
        findCursor.Should().HaveCount(2);
        findCursor.EndCursor.Should().NotBeNullOrWhiteSpace();

        // Offset queryable maxPageSize=1 boundary + countTotal=false
        var queryOffset = await col.AsQueryable()
            .OrderBy(x => x.Group)
            .ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: false, maxPageSize: 1);
        queryOffset.Should().ContainSingle(x => x.Group == 1);

        // AsyncEnumerable ToPagedAsyncEnumerable with maxPageSize=1 boundary
        var streamed = new List<MutantEntity>();
        await foreach (var item in col.AsQueryable().OrderBy(x => x.Group).ToPagedAsyncEnumerable(
            new PaginationParameters { Page = 1, PageSize = 5 }, maxPageSize: 1))
        {
            streamed.Add(item);
        }
        streamed.Should().ContainSingle(x => x.Group == 1);

        // Projected ToCursorPagedListAsync with Last without Before & DateTime key
        var projLast = await col.AsQueryable().ToCursorPagedListAsync(
            x => x.CreatedUtc,
            x => new MutantProjection { Id = x.Id, Label = x.Name },
            new CursorPaginationParameters { Last = 2 },
            maxPageSize: 2,
            cursorEncoder: encoder);
        projLast.Select(p => p.Label).Should().Equal("item-4", "item-5");
        projLast.HasPreviousPage.Should().BeTrue();
        projLast.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public async Task Gate2Fixes_UnprefixedCursorsBeforeWithoutLastAndApplySortHardening_WorkOnRealMongo()
    {
        var col = CreateCollection("gate2_fixes");
        var encoder = new HmacCursorEncoder("Gate2MongoRegressionSecret_Key_2026_123!");
        var docs = Enumerable.Range(1, 5).Select(i => new MutantEntity
        {
            Id = ObjectId.GenerateNewId(),
            Group = i,
            Seq = i,
            Name = $"item-{i}",
            Nested = new NestedInfo { Code = $"N{i}" },
            TenantId = "t1"
        }).ToArray();
        await col.InsertManyAsync(docs);
        var query = col.AsQueryable();

        // [P1-01] Unprefixed cursor rejected by default and with WithTenant; accepted only when acceptLegacyCursors=true without tenant
        var unprefixedCursor = encoder.Encode("3");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = unprefixedCursor }, cursorEncoder: encoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());

        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2, After = unprefixedCursor }, cursorEncoder: encoder, acceptLegacyCursors: true)
                .WithTenant("t1")
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());

        var unprefixedAccepted = await query.Keyset(
                new CursorPaginationParameters { First = 2, After = unprefixedCursor },
                cursorEncoder: encoder,
                acceptLegacyCursors: true)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        unprefixedAccepted.Select(x => x.Group).Should().Equal(4, 5);

        // [P1-02] Before-without-Last treated as backward across KeysetBuilder, MongoCursorPaginationExtensions, and FindFluent
        var pForward = await query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        var pPage2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = pForward.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        pPage2.Select(x => x.Group).Should().Equal(3, 4);

        var kbBeforeOnly = await query.Keyset(new CursorPaginationParameters { Before = pPage2.StartCursor }, defaultPageSize: 2, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        kbBeforeOnly.Select(x => x.Group).Should().Equal(1, 2);

        var curExtPage1 = await query.ToCursorPagedListAsync(
            x => x.Group,
            new CursorPaginationParameters { First = 2 },
            cursorEncoder: encoder);
        var curExtPage2 = await query.ToCursorPagedListAsync(
            x => x.Group,
            new CursorPaginationParameters { First = 2, After = curExtPage1.EndCursor },
            cursorEncoder: encoder);
        var curExtBeforeOnly = await query.ToCursorPagedListAsync(
            x => x.Group,
            new CursorPaginationParameters { Before = curExtPage2.StartCursor },
            defaultPageSize: 2,
            cursorEncoder: encoder);
        curExtBeforeOnly.Select(x => x.Group).Should().Equal(1, 2);

        var projBeforeOnly = await query.ToCursorPagedListAsync(
            x => x.Group,
            x => new MutantProjection { Id = x.Id, Label = x.Name },
            new CursorPaginationParameters { Before = curExtPage2.StartCursor },
            defaultPageSize: 2,
            cursorEncoder: encoder);
        projBeforeOnly.Select(x => x.Label).Should().Equal("item-1", "item-2");

        var ffBeforeOnly = await col.Find(FilterDefinition<MutantEntity>.Empty)
            .ToCursorPagedListAsync(
                x => x.Group,
                new CursorPaginationParameters { Before = curExtPage2.StartCursor },
                defaultPageSize: 2,
                cursorEncoder: encoder);
        ffBeforeOnly.Select(x => x.Group).Should().Equal(1, 2);

        // [P2-04] ApplySort supports nested property path and enforces allowedProperties
        var sortedNested = await query
            .ApplySort(
                new SortParameters { Value = "Nested.Code desc" },
                SortDirection.Ascending,
                defaultSort: null,
                allowedProperties: new[] { "Nested.Code" })
            .ToListAsync();
        sortedNested[0].Nested.Code.Should().Be("N5");

        var disallowedAct = () => query.ApplySort(
            new SortParameters { Value = "Group asc" },
            SortDirection.Ascending,
            defaultSort: null,
            allowedProperties: new[] { "Nested.Code" });
        disallowedAct.Should().Throw<InvalidOperationException>();
    }
}
