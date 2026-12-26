// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using NSubstitute;
using Xunit;
using SortDirection = EricksonLopez.Pagination.Abstractions.SortDirection;

namespace EricksonLopez.Pagination.MongoDB.Tests;

[Collection("MongoDB")]
public sealed class MongoKeysetBuilderAndParityTests : IAsyncLifetime
{
    private readonly MongoDbFixture _fixture;
    private IMongoCollection<KeysetMongoEntity> _collection = null!;

    public MongoKeysetBuilderAndParityTests(MongoDbFixture fixture)
    {
        _fixture = fixture;
    }

    public sealed class KeysetMongoEntity
    {
        [BsonId]
        public ObjectId Id { get; set; }
        public string Category { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public int Priority { get; set; }
        public string TenantId { get; set; } = string.Empty;
    }

    public async Task InitializeAsync()
    {
        if (!_fixture.IsDockerAvailable || _fixture.Container is null)
        {
            return;
        }

        var client = new MongoClient(_fixture.Container.GetConnectionString());
        var db = client.GetDatabase("keyset_parity_" + Guid.NewGuid().ToString("N"));
        _collection = db.GetCollection<KeysetMongoEntity>("items");

        var baseUtc = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var docs = new List<KeysetMongoEntity>
        {
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(1)), Category = "A", CreatedAt = baseUtc.AddMilliseconds(500), Priority = 1, TenantId = "tenant-a" },
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(2)), Category = "A", CreatedAt = baseUtc.AddMilliseconds(400), Priority = 2, TenantId = "tenant-a" },
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(3)), Category = "A", CreatedAt = baseUtc.AddMilliseconds(400), Priority = 3, TenantId = "tenant-a" },
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(4)), Category = "B", CreatedAt = baseUtc.AddMilliseconds(900), Priority = 1, TenantId = "tenant-a" },
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(5)), Category = "B", CreatedAt = baseUtc.AddMilliseconds(700), Priority = 2, TenantId = "tenant-a" },
            new() { Id = ObjectId.GenerateNewId(baseUtc.AddSeconds(6)), Category = "C", CreatedAt = baseUtc.AddMilliseconds(100), Priority = 1, TenantId = "tenant-a" }
        };

        await _collection.InsertManyAsync(docs);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private void EnsureDockerAvailable()
    {
        Skip.If(!_fixture.IsDockerAvailable || _fixture.Container is null, "Docker is not available on this host.");
    }

    [SkippableFact]
    public async Task RealMongoLinq3_MultiColumnKeyset_ForwardAndBackwardInversion_PreservesExactOrder()
    {
        EnsureDockerAvailable();

        var page1 = await _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(x => x.Category)
            .Descending(x => x.CreatedAt)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        page1.Count.Should().Be(2);
        page1[0].Priority.Should().Be(1); // A, +500ms
        page1[1].Priority.Should().Be(2); // A, +400ms, earlier ObjectId
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();

        var page2 = await _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 2, After = page1.EndCursor })
            .Ascending(x => x.Category)
            .Descending(x => x.CreatedAt)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        page2.Count.Should().Be(2);
        page2[0].Priority.Should().Be(3); // A, +400ms, later ObjectId
        page2[1].Category.Should().Be("B");
        page2[1].Priority.Should().Be(1); // B, +900ms
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeTrue();

        var backToPage1 = await _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { Last = 2, Before = page2.StartCursor })
            .Ascending(x => x.Category)
            .Descending(x => x.CreatedAt)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        backToPage1.Count.Should().Be(2);
        backToPage1[0].Id.Should().Be(page1[0].Id);
        backToPage1[1].Id.Should().Be(page1[1].Id);
        backToPage1.HasPreviousPage.Should().BeFalse();
        backToPage1.HasNextPage.Should().BeTrue();
    }

    [SkippableFact]
    public async Task RealMongoLinq3_DateTimeMillisecondPrecision_And_StringKeyset_RoundTrip()
    {
        EnsureDockerAvailable();

        var p1 = await _collection.AsQueryable()
            .ToCursorPagedListAsync(x => x.CreatedAt, new CursorPaginationParameters { First = 2 }, SortDirection.Ascending);

        p1.Count.Should().Be(2);
        var p2 = await _collection.AsQueryable()
            .ToCursorPagedListAsync(x => x.CreatedAt, new CursorPaginationParameters { First = 2, After = p1.EndCursor }, SortDirection.Ascending);

        p2.Count.Should().Be(2);
        p2.Select(x => x.Id).Should().NotIntersectWith(p1.Select(x => x.Id));
    }

    [SkippableFact]
    public async Task RealMongoLinq3_WithTenant_UnconditionallyForbidsLegacyV1Cursors_AndCrossTenantCursors()
    {
        EnsureDockerAvailable();
        using var encoder = new HmacCursorEncoder("MongoTenantParitySecretKey_32CharsMinimum!");

        var tenantAPage1 = await _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .WithTenant("tenant-a")
            .Ascending(x => x.Priority)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        // Cross-tenant replay rejected via FNV-1a schema fingerprint
        var actCrossTenant = () => _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 2, After = tenantAPage1.EndCursor }, cursorEncoder: encoder)
            .WithTenant("tenant-b")
            .Ascending(x => x.Priority)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        await actCrossTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Even when acceptLegacyCursors: true is passed, WithTenant MUST unconditionally reject legacy v1 cursors
        string? legacyV1Cursor = encoder.Encode("M|1|" + tenantAPage1[0].Id);
        var actLegacyWithTenant = () => _collection.AsQueryable()
            .Keyset(new CursorPaginationParameters { First = 2, After = legacyV1Cursor }, cursorEncoder: encoder, acceptLegacyCursors: true)
            .WithTenant("tenant-a")
            .Ascending(x => x.Priority)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();

        var ex = await actLegacyWithTenant.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.Which.Message.Should().Contain("WithTenant");
    }

    [Fact]
    public async Task DecodeAsync_IsUsedAcrossAllAsyncCursorPaths()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.DecodeAsync("OPAQUE_1", Arg.Any<CancellationToken>())
            .Returns(new ValueTask<string?>("2"));
        mockEncoder.Encode(Arg.Any<string?>()).Returns("ENC");

        var users = Enumerable.Range(1, 5).Select(i => new User { Id = i, Name = $"U{i}" }).ToList();
        var query = new MockMongoQueryable<User>(users);

        var res1 = await query.ToCursorPagedListAsync(
            u => u.Id,
            new CursorPaginationParameters { First = 2, After = "OPAQUE_1" },
            cursorEncoder: mockEncoder);
        res1.Should().HaveCount(2);

        var res2 = await query.ToCursorPagedListAsync(
            u => u.Id,
            u => u.Name,
            new CursorPaginationParameters { First = 2, After = "OPAQUE_1" },
            cursorEncoder: mockEncoder);
        res2.Should().HaveCount(2);

        await mockEncoder.Received(2).DecodeAsync("OPAQUE_1", Arg.Any<CancellationToken>());
        mockEncoder.DidNotReceive().Decode(Arg.Any<string?>());

        var builderEncoder = Substitute.For<ICursorEncoder>();
        string fp = query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: builderEncoder)
            .Ascending(u => u.Id)
            .GetKeysetSchemaFingerprint();
        builderEncoder.DecodeAsync("OPAQUE_KEYSET", Arg.Any<CancellationToken>())
            .Returns(new ValueTask<string?>($"M|v2|{fp}|2"));
        builderEncoder.Encode(Arg.Any<string?>()).Returns("ENC_K");

        var res3 = await query.Keyset(new CursorPaginationParameters { First = 2, After = "OPAQUE_KEYSET" }, cursorEncoder: builderEncoder)
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
        res3.Should().HaveCount(2);
        res3[0].Id.Should().Be(3);

        await builderEncoder.Received(1).DecodeAsync("OPAQUE_KEYSET", Arg.Any<CancellationToken>());
        builderEncoder.DidNotReceive().Decode(Arg.Any<string?>());
    }

    [Fact]
    public async Task MongoKeysetBuilder_ValidatesSchemaFingerprint_LegacyV1Default_AndColumnLimits()
    {
        var users = Enumerable.Range(1, 6).Select(i => new User { Id = i, Name = $"U{i}" }).ToList();
        var query = new MockMongoQueryable<User>(users);

        var builder = query.Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending("Name")
            .Descending("Id");

        string fp1 = builder.GetKeysetSchemaFingerprint();
        string fp2 = query.Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(u => u.Name)
            .Descending(u => u.Id)
            .GetKeysetSchemaFingerprint();
        fp1.Should().Be(fp2);

        // Legacy v1 cursor rejected by default in v3.0.0
        string? legacy = HmacCursorEncoder.DevelopmentDefault.Encode("M|U1|1");
        var actLegacyRejected = () => query.Keyset(new CursorPaginationParameters { First = 2, After = legacy })
            .Ascending(u => u.Name)
            .Descending(u => u.Id)
            .ToCursorPagedListAsync();
        await actLegacyRejected.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Accepted when explicitly enabled without WithTenant
        var legacyAllowed = await query.Keyset(new CursorPaginationParameters { First = 2, After = legacy }, acceptLegacyCursors: true)
            .Ascending(u => u.Name)
            .Descending(u => u.Id)
            .ToCursorPagedListAsync();
        legacyAllowed.Should().NotBeEmpty();

        // S| single-column cursor rejected
        string? singleCursor = HmacCursorEncoder.DevelopmentDefault.Encode("S|1");
        var actSingle = () => query.Keyset(new CursorPaginationParameters { First = 2, After = singleCursor })
            .Ascending(u => u.Id)
            .ToCursorPagedListAsync();
        await actSingle.Should().ThrowAsync<InvalidPaginationCursorException>();

        // 17th column rejected
        var sixteen = query.Keyset(new CursorPaginationParameters { First = 2 });
        for (int i = 0; i < 16; i++)
        {
            sixteen = sixteen.Ascending(u => u.Id);
        }

        var act17 = () => sixteen.Ascending(u => u.Id);
        act17.Should().Throw<InvalidOperationException>().WithMessage("*at most 16 columns*");
    }

    [Fact]
    public async Task MongoOffset_ProjectedWithoutCount_ClampedByMaxPageSize_PreservesEffectivePageSize()
    {
        var users = Enumerable.Range(1, 10).Select(i => new User { Id = i, Name = $"U{i}" }).ToList();
        var query = new MockMongoQueryable<User>(users);

        var result = await query.ToPagedListAsync(
            u => u.Name,
            PaginationParameters.Create(1, 50),
            countTotal: false,
            maxPageSize: 3);

        result.Count.Should().Be(3);
        result.PageSize.Should().Be(3);
        result.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task MongoExtensions_GuardClauses_ThrowExpectedExceptions()
    {
        var users = new List<User> { new() { Id = 1, Name = "A" } };
        var query = new MockMongoQueryable<User>(users);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToPagedListAsync(PaginationParameters.Default, maxPageSize: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToPagedListAsync(u => u.Id, PaginationParameters.Default, maxPageSize: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            query.ToPagedAsyncEnumerable(PaginationParameters.Default, maxPageSize: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToCursorPagedListAsync(u => u.Id, CursorPaginationParameters.Default, maxPageSize: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToCursorPagedListAsync(u => u.Id, u => u.Name, CursorPaginationParameters.Default, maxPageSize: 0));

        // Non-Mongo provider on projected overload
        var nonMongo = users.AsQueryable();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nonMongo.ToCursorPagedListAsync(u => u.Id, u => u.Name, CursorPaginationParameters.Default));

        // Dynamic SortBy on MongoKeysetBuilder
        var sorted = await query.Keyset(CursorPaginationParameters.Default)
            .SortBy(SortParameters.From("Name desc, Id asc"))
            .ToCursorPagedListAsync();
        sorted.Should().ContainSingle();
    }
}
