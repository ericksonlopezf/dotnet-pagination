// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier3;

/// <summary>
/// Tier 3: Cross-Feature Combinatorial (Pairwise Coverage).
/// Covers:
/// 1. Offset Pagination + Approximate Counting
/// 2. Keyset Pagination + Multi-Tenancy + Replay Protection
/// 3. Sort DSL + Filter DSL Combinatorial Validation
/// </summary>
public class CrossFeatureCombinatorialTests
{
    private const string SecretKey = "cross-feature-combinatorial-key-32b";

    // 1. Offset + Approximate Count Combinatorial

    [Fact]
    public void Tier3_01_OffsetPlusApproximateCount_CalculatesCorrectPagesAndNavigation()
    {
        // Massive table estimated at 50,000,000 rows
        long approximateCount = 50_000_000L;
        int pageSize = 100;

        // Page 1
        var page1 = PagedList<int>.WithCount(
            Enumerable.Range(1, pageSize).ToList(),
            PaginationParameters.Create(1, pageSize),
            approximateCount);

        page1.TotalPages.Should().Be(500_000L);
        page1.HasNextPage.Should().BeTrue();
        page1.HasPreviousPage.Should().BeFalse();

        // Mid-way page
        var page5000 = PagedList<int>.WithCount(
            Enumerable.Range(1, pageSize).ToList(),
            PaginationParameters.Create(5_000, pageSize),
            approximateCount);

        page5000.HasNextPage.Should().BeTrue();
        page5000.HasPreviousPage.Should().BeTrue();

        // Final page
        var pageLast = PagedList<int>.WithCount(
            Enumerable.Range(1, pageSize).ToList(),
            PaginationParameters.Create(500_000, pageSize),
            approximateCount);

        pageLast.HasNextPage.Should().BeFalse();
        pageLast.HasPreviousPage.Should().BeTrue();
    }

    // 2. Keyset + Multi-Tenant + Replay Protection Combinatorial

    [Fact]
    public void Tier3_02_KeysetPlusMultiTenantPlusReplay_EnforcesStrictSecurityMatrix()
    {
        var replayStore = new InMemoryCursorReplayStore();
        string activeTenant = "tenant-enterprise-001";

        using var encoder = new HmacCursorEncoder(
            secretKey: SecretKey,
            timeToLive: TimeSpan.FromMinutes(15),
            clockSkewTolerance: TimeSpan.FromSeconds(30),
            replayStore: replayStore,
            tenantContextProvider: () => activeTenant);

        string rawCursor = "id=10500|timestamp=2026-10-31T23:00:00Z";
        var token = encoder.Encode(rawCursor);
        token.Should().NotBeNullOrEmpty();

        // Test 1: Cross-tenant attack attempt: Tenant B tries to consume Tenant A's token
        activeTenant = "tenant-enterprise-002";
        var attackAct = () => encoder.Decode(token);
        attackAct.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*cursor is invalid for the current tenant context*");

        // Test 2: Legitimate Tenant A consumes the token on first attempt
        activeTenant = "tenant-enterprise-001";
        var decoded = encoder.Decode(token);
        decoded.Should().Be(rawCursor);

        // Test 3: Replay attack: Tenant A tries to reuse the already consumed token
        var replayAct = () => encoder.Decode(token);
        replayAct.Should().Throw<ReplayedPaginationCursorException>()
            .WithMessage("*cursor has already been consumed*");
    }

    // 3. Sort DSL + Filter DSL Pairwise Combinatorial

    [Theory]
    [InlineData("name asc", "age>=18")]
    [InlineData("name asc,createdAt desc", "status=active|status=pending,priority<=3")]
    [InlineData("category asc,price desc,id asc", "title~=dotnet,inStock=true,score>4.5")]
    [InlineData("rating desc", "code^=PROMO,tag$=2026,amount!=0")]
    public void Tier3_03_SortDslAndFilterDsl_PairwiseParsing_ValidatesBothGrammars(string sortDsl, string filterDsl)
    {
        // Parse Sort DSL
        var sortParams = SortParameters.Parse(sortDsl, null);
        sortParams.HasValue.Should().BeTrue();
        sortParams.Value.Should().Be(sortDsl);

        // Parse Filter DSL
        var filterParams = FilterParameters.Parse(filterDsl, null);
        filterParams.HasValue.Should().BeTrue();
        filterParams.Value.Should().Be(filterDsl);
    }

    [Theory]
    [InlineData("invalid col name; DROP TABLE--", "age>=18")]
    [InlineData("name asc", "no_operator_clause")]
    public void Tier3_04_SortDslAndFilterDsl_RejectsCorruptInputInEitherGrammar(string sortDsl, string filterDsl)
    {
        bool sortValid = SortParameters.TryParse(sortDsl, null, out _);
        bool filterValid = FilterParameters.TryParse(filterDsl, null, out _);

        (sortValid && filterValid).Should().BeFalse();
    }
}
