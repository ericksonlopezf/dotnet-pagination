// Copyright © Erickson Lopez. MIT License.
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F07 — Keyset Schema Fingerprint.
/// </summary>
public class F07_SchemaFingerprintTests
{
    private sealed class CatalogItem
    {
        public int Id { get; set; }
        public string Sku { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }

    private sealed class OrderItem
    {
        public int Id { get; set; }
        public string Sku { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }

    [Fact]
    public void F07_01_SameSchema_ProducesDeterministicEightCharHexFingerprint()
    {
        var query = Enumerable.Empty<CatalogItem>().AsQueryable();

        var builder1 = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);
        var builder2 = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);

        var fp1 = builder1.GetKeysetSchemaFingerprint();
        var fp2 = builder2.GetKeysetSchemaFingerprint();

        fp1.Should().HaveLength(8);
        fp1.Should().MatchRegex("^[0-9A-F]{8}$");
        fp1.Should().Be(fp2);
    }

    [Fact]
    public void F07_02_DifferentColumns_ProducesDifferentFingerprint()
    {
        var query = Enumerable.Empty<CatalogItem>().AsQueryable();

        var singleCol = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);
        var multiCol = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id).Ascending(x => x.Sku);

        singleCol.GetKeysetSchemaFingerprint().Should().NotBe(multiCol.GetKeysetSchemaFingerprint());
    }

    [Fact]
    public void F07_03_DifferentSortDirection_ProducesDifferentFingerprint()
    {
        var query = Enumerable.Empty<CatalogItem>().AsQueryable();

        var asc = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Price);
        var desc = query.Keyset(CursorPaginationParameters.Default).Descending(x => x.Price);

        asc.GetKeysetSchemaFingerprint().Should().NotBe(desc.GetKeysetSchemaFingerprint());
    }

    [Fact]
    public void F07_04_DifferentEntityType_ProducesDifferentFingerprint()
    {
        var catalogQuery = Enumerable.Empty<CatalogItem>().AsQueryable();
        var orderQuery = Enumerable.Empty<OrderItem>().AsQueryable();

        var catalogBuilder = catalogQuery.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);
        var orderBuilder = orderQuery.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);

        catalogBuilder.GetKeysetSchemaFingerprint().Should().NotBe(orderBuilder.GetKeysetSchemaFingerprint());
    }

    [Fact]
    public void F07_05_TenantScoping_ProducesDifferentFingerprint()
    {
        var query = Enumerable.Empty<CatalogItem>().AsQueryable();

        var baseBuilder = query.Keyset(CursorPaginationParameters.Default).Ascending(x => x.Id);
        var tenantBuilder1 = query.Keyset(CursorPaginationParameters.Default).WithTenant("tenant-1").Ascending(x => x.Id);
        var tenantBuilder2 = query.Keyset(CursorPaginationParameters.Default).WithTenant("tenant-2").Ascending(x => x.Id);

        baseBuilder.GetKeysetSchemaFingerprint().Should().NotBe(tenantBuilder1.GetKeysetSchemaFingerprint());
        tenantBuilder1.GetKeysetSchemaFingerprint().Should().NotBe(tenantBuilder2.GetKeysetSchemaFingerprint());
    }
}
