// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EricksonLopez.Pagination.E2E.Tests.Properties;

/// <summary>
/// Property-Based Invariant Tests using FsCheck.Xunit (Phase 16 / Section 17).
/// Verifies mathematical, traversal, serialization, and cryptographic properties across arbitrary inputs.
/// </summary>
public class PropertyBasedInvariantTests
{
    private const string SecretKey = "property-based-testing-secret-key-32b";

    public sealed record SampleEntity(int Id, int GroupKey, string Label);

    private sealed class SampleDbContext : DbContext
    {
        public SampleDbContext(DbContextOptions<SampleDbContext> options)
            : base(options)
        {
        }

        public DbSet<SampleEntity> Entities => Set<SampleEntity>();
    }

    // Property 1: Sequential traversal produces zero duplicates & full ordered set

    [Property(MaxTest = 100)]
    public void Property1_OffsetSequentialTraversal_ProducesZeroDuplicatesAndExactOrderedDataset(
        byte countSeed,
        PositiveInt pageSizeSeed)
    {
        int totalItems = countSeed % 120; // 0..119 items including empty, 1, exact boundary, > boundary
        int pageSize = (pageSizeSeed.Get % 25) + 1; // 1..25

        var dataset = Enumerable.Range(1, totalItems)
            .Select(i => new SampleEntity(i, i % 7, $"Item-{i}"))
            .ToList();

        var seenIds = new HashSet<int>();
        var reconstructed = new List<SampleEntity>();

        int currentPage = 1;
        while (true)
        {
            var parameters = PaginationParameters.Create(currentPage, pageSize);
            var pageItems = dataset
                .OrderBy(x => x.Id)
                .Skip((parameters.Page - 1) * parameters.PageSize)
                .Take(parameters.PageSize)
                .ToList();

            var paged = PagedList<SampleEntity>.WithCount(pageItems, parameters, dataset.Count);

            foreach (var item in paged)
            {
                seenIds.Add(item.Id).Should().BeTrue("sequential pages must never emit duplicate items");
                reconstructed.Add(item);
            }

            if (!paged.HasNextPage || paged.Count == 0)
            {
                break;
            }

            currentPage++;
        }

        reconstructed.Should().Equal(dataset);
    }

    // Property 2: Every returned element belongs to the original dataset

    [Property(MaxTest = 100)]
    public void Property2_AllReturnedElements_BelongToOriginalDataset(
        int[] rawValues,
        PositiveInt pageSeed,
        PositiveInt pageSizeSeed)
    {
        var values = (rawValues ?? []).Take(150).ToList();
        var dataset = values
            .Select((val, idx) => new SampleEntity(idx + 1, val, $"V:{val}"))
            .ToList();
        var originalSet = new HashSet<SampleEntity>(dataset);

        int page = (pageSeed.Get % 12) + 1;
        int pageSize = (pageSizeSeed.Get % 20) + 1;
        var parameters = PaginationParameters.Create(page, pageSize);

        var slice = dataset
            .OrderBy(x => x.GroupKey)
            .ThenBy(x => x.Id)
            .Skip((parameters.Page - 1) * parameters.PageSize)
            .Take(parameters.PageSize)
            .ToList();

        var paged = PagedList<SampleEntity>.WithCount(slice, parameters, dataset.Count);

        foreach (var element in paged)
        {
            originalSet.Contains(element).Should().BeTrue();
        }
    }

    // Property 3: Returned count never exceeds pageSize

    [Property(MaxTest = 100)]
    public void Property3_ReturnedCount_NeverExceedsPageSize(
        byte countSeed,
        PositiveInt pageSeed,
        PositiveInt pageSizeSeed)
    {
        int totalItems = countSeed; // 0..255
        int page = (pageSeed.Get % 30) + 1;
        int pageSize = (pageSizeSeed.Get % 50) + 1;

        var dataset = Enumerable.Range(1, totalItems).ToList();
        var parameters = PaginationParameters.Create(page, pageSize);

        var sliceWithExtra = dataset
            .Skip((parameters.Page - 1) * parameters.PageSize)
            .Take(parameters.PageSize + 1)
            .ToList();

        bool hasNext = sliceWithExtra.Count > parameters.PageSize;
        if (hasNext)
        {
            sliceWithExtra.RemoveAt(sliceWithExtra.Count - 1);
        }

        var withCount = PagedList<int>.WithCount(sliceWithExtra, parameters, totalItems);
        var withoutCount = PagedList<int>.WithoutCount(sliceWithExtra, parameters, hasNext);

        withCount.Count.Should().BeLessThanOrEqualTo(pageSize);
        withoutCount.Count.Should().BeLessThanOrEqualTo(pageSize);
    }

    // Property 4: Metadata is mathematically consistent

    [Property(MaxTest = 150)]
    public void Property4_Metadata_IsMathematicallyConsistent(
        NonNegativeInt totalCountSeed,
        PositiveInt pageSeed,
        PositiveInt pageSizeSeed)
    {
        long totalCount = totalCountSeed.Get;
        int page = Math.Clamp(pageSeed.Get, 1, 1_000_000);
        int pageSize = Math.Clamp(pageSizeSeed.Get, 1, 100_000);

        var parameters = PaginationParameters.Create(page, pageSize);
        long skip = ((long)page - 1L) * pageSize;
        int materializedCount = skip >= totalCount
            ? 0
            : (int)Math.Min(pageSize, totalCount - skip);

        var items = new int[Math.Min(materializedCount, 32)]; // Representative slice metadata check
        var paged = PagedList<int>.WithCount(items, parameters, totalCount);

        paged.Page.Should().Be(page);
        paged.PageSize.Should().Be(pageSize);
        paged.TotalCount.Should().Be(totalCount);
        paged.TotalPages.Should().NotBeNull();

        long expectedTotalPages = totalCount == 0
            ? 0L
            : ((totalCount - 1L) / pageSize) + 1L;

        paged.TotalPages!.Value.Should().Be(expectedTotalPages);
        paged.HasPreviousPage.Should().Be(page > 1);
        paged.HasNextPage.Should().Be(expectedTotalPages > 0 && page < expectedTotalPages);
    }

    // Property 5: Invalid Page or PageSize never produces an invalid state

    [Property(MaxTest = 150)]
    public void Property5_InvalidPageOrPageSize_NeverProducesInvalidState(int rawPage, int rawPageSize)
    {
        bool validPage = rawPage >= 1;
        bool validPageSize = rawPageSize >= 1 && rawPageSize <= 100_000;

        if (!validPage || !validPageSize)
        {
            Action createOffset = () => PaginationParameters.Create(rawPage, rawPageSize);
            createOffset.Should().Throw<ArgumentOutOfRangeException>();

            bool parsed = PaginationParameters.TryParse(
                $"page={rawPage}&pageSize={rawPageSize}",
                provider: null,
                out var parsedResult);
            parsed.Should().BeFalse();
            parsedResult.Should().Be(default(PaginationParameters));
        }
        else
        {
            var valid = PaginationParameters.Create(rawPage, rawPageSize);
            valid.Page.Should().Be(rawPage);
            valid.PageSize.Should().Be(rawPageSize);
        }

        if (!validPageSize)
        {
            Action createFirst = () => _ = new CursorPaginationParameters { First = rawPageSize };
            createFirst.Should().Throw<ArgumentOutOfRangeException>();

            Action createLast = () => _ = new CursorPaginationParameters { Last = rawPageSize };
            createLast.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    // Property 6: Serialization -> Deserialization preserves pagination contracts

    [Property(MaxTest = 100)]
    public void Property6_JsonSerializationRoundTrip_PreservesPaginationContract(
        byte countSeed,
        PositiveInt pageSeed,
        PositiveInt pageSizeSeed)
    {
        int itemCount = countSeed % 20;
        int page = (pageSeed.Get % 10) + 1;
        int pageSize = Math.Max(itemCount, (pageSizeSeed.Get % 25) + 1);
        long totalCount = ((long)(page - 1) * pageSize) + itemCount + (countSeed % 5);

        var items = Enumerable.Range(1, itemCount)
            .Select(i => new SampleEntity(i, i * 2, $"Node-{i}"))
            .ToList();

        var pagedList = PagedList<SampleEntity>.WithCount(
            items,
            PaginationParameters.Create(page, pageSize),
            totalCount);

        var offsetResponse = new PagedResponse<SampleEntity>
        {
            Items = pagedList,
            TotalCount = pagedList.TotalCount,
            Page = pagedList.Page,
            PageSize = pagedList.PageSize,
            TotalPages = pagedList.TotalPages,
            HasNextPage = pagedList.HasNextPage,
            HasPreviousPage = pagedList.HasPreviousPage,
            NextPageUrl = pagedList.HasNextPage ? $"/items?page={page + 1}&pageSize={pageSize}" : null,
            PreviousPageUrl = pagedList.HasPreviousPage ? $"/items?page={page - 1}&pageSize={pageSize}" : null
        };

        string offsetJson = JsonSerializer.Serialize(offsetResponse);
        var deserializedOffset = JsonSerializer.Deserialize<PagedResponse<SampleEntity>>(offsetJson);

        deserializedOffset.Should().NotBeNull();
        deserializedOffset!.Items.Should().Equal(items);
        deserializedOffset.TotalCount.Should().Be(pagedList.TotalCount);
        deserializedOffset.Page.Should().Be(pagedList.Page);
        deserializedOffset.PageSize.Should().Be(pagedList.PageSize);
        deserializedOffset.TotalPages.Should().Be(pagedList.TotalPages);
        deserializedOffset.HasNextPage.Should().Be(pagedList.HasNextPage);
        deserializedOffset.HasPreviousPage.Should().Be(pagedList.HasPreviousPage);
        deserializedOffset.NextPageUrl.Should().Be(offsetResponse.NextPageUrl);
        deserializedOffset.PreviousPageUrl.Should().Be(offsetResponse.PreviousPageUrl);

        using var encoder = new HmacCursorEncoder(SecretKey);
        var edges = items
            .Select(x => new Edge<SampleEntity> { Node = x, Cursor = encoder.Encode(x.Id.ToString())! })
            .ToList();

        var cursorResponse = new CursorPagedResponse<SampleEntity>
        {
            Edges = edges,
            PageInfo = new RelayPageInfo
            {
                HasPreviousPage = page > 1,
                HasNextPage = itemCount > 0,
                StartCursor = edges.Count > 0 ? edges[0].Cursor : null,
                EndCursor = edges.Count > 0 ? edges[^1].Cursor : null
            }
        };

        string cursorJson = JsonSerializer.Serialize(cursorResponse);
        var deserializedCursor = JsonSerializer.Deserialize<CursorPagedResponse<SampleEntity>>(cursorJson);

        deserializedCursor.Should().NotBeNull();
        deserializedCursor!.Edges.Should().HaveCount(edges.Count);
        for (int i = 0; i < edges.Count; i++)
        {
            deserializedCursor.Edges[i].Node.Should().Be(edges[i].Node);
            deserializedCursor.Edges[i].Cursor.Should().Be(edges[i].Cursor);
        }

        deserializedCursor.PageInfo.HasPreviousPage.Should().Be(cursorResponse.PageInfo.HasPreviousPage);
        deserializedCursor.PageInfo.HasNextPage.Should().Be(cursorResponse.PageInfo.HasNextPage);
        deserializedCursor.PageInfo.StartCursor.Should().Be(cursorResponse.PageInfo.StartCursor);
        deserializedCursor.PageInfo.EndCursor.Should().Be(cursorResponse.PageInfo.EndCursor);
    }

    // Property 7: Generated cursor -> consumed cursor produces valid continuation

    [Property(MaxTest = 40)]
    public void Property7_GeneratedCursor_ConsumedAcrossPages_ProducesExactKeysetContinuation(
        int[] groupSeeds,
        PositiveInt pageSizeSeed)
    {
        var groups = (groupSeeds ?? []).Take(50).ToArray();
        int pageSize = (pageSizeSeed.Get % 12) + 1;

        var dataset = groups
            .Select((g, idx) => new SampleEntity(idx + 1, Math.Abs(g % 9), $"Row-{idx + 1}"))
            .ToList();

        var expectedOrder = dataset
            .OrderBy(x => x.GroupKey)
            .ThenBy(x => x.Id)
            .ToList();

        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        var dbOptions = new DbContextOptionsBuilder<SampleDbContext>()
            .UseSqlite(connection)
            .Options;

        using var dbContext = new SampleDbContext(dbOptions);
        dbContext.Database.EnsureCreated();
        if (dataset.Count > 0)
        {
            dbContext.Entities.AddRange(dataset);
            dbContext.SaveChanges();
        }

        using var encoder = new HmacCursorEncoder(SecretKey);
        var collectedForward = new List<SampleEntity>();
        string? afterCursor = null;

        while (true)
        {
            var cursorParams = new CursorPaginationParameters
            {
                First = pageSize,
                After = afterCursor
            };

            var page = dbContext.Entities
                .AsNoTracking()
                .Keyset(cursorParams, cursorEncoder: encoder)
                .Ascending(x => x.GroupKey)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync()
                .GetAwaiter()
                .GetResult();

            page.Count.Should().BeLessThanOrEqualTo(pageSize);
            collectedForward.AddRange(page);

            if (!page.HasNextPage || page.EndCursor == null)
            {
                break;
            }

            afterCursor = page.EndCursor;
        }

        collectedForward.Should().Equal(expectedOrder);
    }

    // Additional Invariants: TotalPages monotonicity, HMAC round-trip, Tenant scope

    [Property]
    public void Invariant_CalculateTotalPages_NeverThrows_AndIsMonotonic(
        NonNegativeInt c1Seed,
        NonNegativeInt c2Seed,
        PositiveInt pageSizeSeed)
    {
        long c1 = c1Seed.Get;
        long c2 = c2Seed.Get;
        int pageSize = Math.Clamp(pageSizeSeed.Get, 1, 100_000);

        long countLow = Math.Min(c1, c2);
        long countHigh = Math.Max(c1, c2);

        var pLow = PagedList<int>.WithCount([], PaginationParameters.Create(1, pageSize), countLow);
        var pHigh = PagedList<int>.WithCount([], PaginationParameters.Create(1, pageSize), countHigh);

        pLow.TotalPages.Should().NotBeNull();
        pHigh.TotalPages.Should().NotBeNull();

        long pagesLow = pLow.TotalPages!.Value;
        long pagesHigh = pHigh.TotalPages!.Value;

        pagesLow.Should().BeGreaterThanOrEqualTo(0);
        pagesHigh.Should().BeGreaterThanOrEqualTo(0);
        pagesLow.Should().BeLessThanOrEqualTo(pagesHigh);

        if (countHigh > 0)
        {
            (pagesHigh * (long)pageSize).Should().BeGreaterThanOrEqualTo(countHigh);
            ((pagesHigh - 1) * (long)pageSize).Should().BeLessThan(countHigh);
        }
        else
        {
            pagesHigh.Should().Be(0);
        }
    }

    [Property]
    public void Invariant_HmacEncoding_RoundTrip_PreservesExactValue(NonNull<string> input)
    {
        var raw = input.Get;
        if (raw.Length > 2000)
        {
            raw = raw.Substring(0, 2000);
        }

        using var encoder = new HmacCursorEncoder(SecretKey);
        var encoded = encoder.Encode(raw);

        if (string.IsNullOrWhiteSpace(raw))
        {
            encoded.Should().Be(raw);
        }
        else
        {
            encoded.Should().NotBeNull();
            var decoded = encoder.Decode(encoded);
            decoded.Should().Be(raw);
        }
    }

    [Property]
    public void Invariant_MultiTenantTokens_NeverAcceptedUnderDifferentTenant(
        NonNull<string> payloadGenerator,
        PositiveInt seed1,
        PositiveInt seed2)
    {
        string tenant1 = $"tenant_A_{seed1.Get}";
        string tenant2 = $"tenant_B_{seed2.Get}";
        if (tenant1 == tenant2)
        {
            tenant2 += "_alt";
        }

        string rawPayload = payloadGenerator.Get;
        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            rawPayload = "arbitrary-payload-content";
        }
        else if (rawPayload.Length > 1000)
        {
            rawPayload = rawPayload.Substring(0, 1000);
        }

        string currentTenant = tenant1;
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => currentTenant);

        var token = encoder.Encode(rawPayload);

        currentTenant = tenant2;

        Action act = () => encoder.Decode(token);
        act.Should().Throw<InvalidPaginationCursorException>();
    }
}
