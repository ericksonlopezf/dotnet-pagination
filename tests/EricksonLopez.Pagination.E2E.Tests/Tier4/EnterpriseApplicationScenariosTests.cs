// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier4;

/// <summary>
/// Tier 4: Real-World Enterprise Application Scenarios.
/// 1. High-throughput log stream pagination (deduplication & zero drift)
/// 2. E-commerce catalog keyset traversal (forward & backward continuity)
/// 3. Multi-tenant SaaS pagination isolation (strict boundary separation)
/// </summary>
public class EnterpriseApplicationScenariosTests
{
    private const string SecretKey = "enterprise-scenario-test-key-32b!!";

    // Scenario 1: High-Throughput Log Stream Pagination

    private sealed record LogRecord(DateTimeOffset Timestamp, long Id, string Message);

    [Fact]
    public void Scenario1_HighThroughputLogStream_TraversesEntireStreamWithoutDuplicatesOrDrift()
    {
        // 1,000 log entries, generated with occasional identical timestamps
        var baseTime = new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);
        var sourceLogs = new List<LogRecord>(1000);

        for (int i = 1; i <= 1000; i++)
        {
            // Every 5 items share the same timestamp to stress composite sorting
            var timestamp = baseTime.AddMilliseconds(i / 5 * 10);
            sourceLogs.Add(new LogRecord(timestamp, i, $"Log entry #{i}"));
        }

        // Ordered by Timestamp ASC, Id ASC
        var orderedSource = sourceLogs.OrderBy(l => l.Timestamp).ThenBy(l => l.Id).ToList();

        using var encoder = new HmacCursorEncoder(SecretKey);
        int pageSize = 50;
        var collectedLogs = new List<LogRecord>();
        string? currentCursor = null;

        while (true)
        {
            // Filter stream based on cursor if provided
            IEnumerable<LogRecord> query = orderedSource;
            if (currentCursor != null)
            {
                var decoded = encoder.Decode(currentCursor)!;
                var parts = decoded.Split('|');
                var cursorTime = DateTimeOffset.Parse(parts[0], CultureInfo.InvariantCulture);
                var cursorId = long.Parse(parts[1], CultureInfo.InvariantCulture);

                query = query.Where(l => l.Timestamp > cursorTime || (l.Timestamp == cursorTime && l.Id > cursorId));
            }

            // Probe N+1 items
            var probeList = query.Take(pageSize + 1).ToList();
            bool hasNext = probeList.Count > pageSize;
            var pageItems = probeList.Take(pageSize).ToList();

            if (pageItems.Count == 0)
                break;

            collectedLogs.AddRange(pageItems);

            var lastItem = pageItems.Last();
            currentCursor = encoder.Encode($"{lastItem.Timestamp:O}|{lastItem.Id}");

            if (!hasNext)
                break;
        }

        // Assertions: 1000 items retrieved, 0 duplicates, strictly ordered
        collectedLogs.Count.Should().Be(1000);
        collectedLogs.Select(l => l.Id).Distinct().Count().Should().Be(1000);

        for (int i = 0; i < collectedLogs.Count; i++)
        {
            collectedLogs[i].Id.Should().Be(orderedSource[i].Id);
        }
    }

    // Scenario 2: E-Commerce Catalog Keyset Traversal

    private sealed record CatalogProduct(int Id, string Name, decimal Price);

    [Fact]
    public void Scenario2_EcommerceCatalog_ForwardAndBackwardContinuity()
    {
        // 100 catalog products ordered by Price ASC, Id ASC
        var catalog = Enumerable.Range(1, 100)
            .Select(i => new CatalogProduct(i, $"Product {i:D3}", (i * 3.5m) % 50 + 10))
            .OrderBy(p => p.Price)
            .ThenBy(p => p.Id)
            .ToList();

        using var encoder = new HmacCursorEncoder(SecretKey);
        int pageSize = 10;

        // Traverse forward 3 pages (pages 1, 2, 3 -> 30 items)
        var forwardPages = new List<List<CatalogProduct>>();
        string? afterCursor = null;

        for (int page = 0; page < 3; page++)
        {
            IEnumerable<CatalogProduct> query = catalog;
            if (afterCursor != null)
            {
                var decoded = encoder.Decode(afterCursor)!;
                var parts = decoded.Split('|');
                var cPrice = decimal.Parse(parts[0], CultureInfo.InvariantCulture);
                var cId = int.Parse(parts[1], CultureInfo.InvariantCulture);
                query = query.Where(p => p.Price > cPrice || (p.Price == cPrice && p.Id > cId));
            }

            var items = query.Take(pageSize).ToList();
            forwardPages.Add(items);

            var last = items.Last();
            afterCursor = encoder.Encode($"{last.Price.ToString(CultureInfo.InvariantCulture)}|{last.Id}");
        }

        forwardPages.Count.Should().Be(3);
        forwardPages[0].Count.Should().Be(10);
        forwardPages[1].Count.Should().Be(10);
        forwardPages[2].Count.Should().Be(10);

        // Now reverse backward from the start of page 3: should recover page 2!
        var page3FirstItem = forwardPages[2].First();
        var beforeCursor = encoder.Encode($"{page3FirstItem.Price.ToString(CultureInfo.InvariantCulture)}|{page3FirstItem.Id}");

        var decodedBefore = encoder.Decode(beforeCursor)!;
        var bParts = decodedBefore.Split('|');
        var bPrice = decimal.Parse(bParts[0], CultureInfo.InvariantCulture);
        var bId = int.Parse(bParts[1], CultureInfo.InvariantCulture);

        var backwardItems = catalog
            .Where(p => p.Price < bPrice || (p.Price == bPrice && p.Id < bId))
            .OrderByDescending(p => p.Price)
            .ThenByDescending(p => p.Id)
            .Take(pageSize)
            .OrderBy(p => p.Price)
            .ThenBy(p => p.Id)
            .ToList();

        backwardItems.Count.Should().Be(10);
        // The recovered page must match forwardPages[1] (page 2) exactly!
        for (int i = 0; i < pageSize; i++)
        {
            backwardItems[i].Id.Should().Be(forwardPages[1][i].Id);
        }
    }

    // Scenario 3: Multi-Tenant SaaS Pagination Isolation

    [Fact]
    public void Scenario3_MultiTenantSaasIsolation_BlocksCrossTenantCursorInjection()
    {
        string currentTenant = "tenant-apple";
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => currentTenant);

        // Tenant Apple queries their customer list and gets end cursor
        string appleCursor = encoder.Encode("customer_id=10042")!;
        appleCursor.Should().NotBeNullOrEmpty();

        // Customer under Tenant Banana attempts to pass Apple's cursor
        currentTenant = "tenant-banana";

        var act = () => encoder.Decode(appleCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*cursor is invalid for the current tenant context*");
    }
}
