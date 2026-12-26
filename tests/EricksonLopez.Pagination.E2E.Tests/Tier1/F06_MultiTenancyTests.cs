// Copyright © Erickson Lopez. MIT License.
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F06 — Keyset Multi-Tenancy.
/// </summary>
public class F06_MultiTenancyTests
{
    private const string SecretKey = "secure-multi-tenant-test-key-32b!!";

    [Fact]
    public void F06_01_MultiTenantCursor_RoundTripsUnderSameTenant()
    {
        string currentTenant = "tenant-alpha";
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => currentTenant);

        var cursor = encoder.Encode("user_id=101");
        cursor.Should().NotBeNullOrEmpty();

        var decoded = encoder.Decode(cursor);
        decoded.Should().Be("user_id=101");
    }

    [Fact]
    public void F06_02_MultiTenantCursor_RejectedUnderDifferentTenant()
    {
        string activeTenant = "tenant-alpha";
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => activeTenant);

        var cursor = encoder.Encode("secret-financial-record-999");

        // Switch tenant context to tenant-beta
        activeTenant = "tenant-beta";

        var act = () => encoder.Decode(cursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*cursor is invalid for the current tenant context*");
    }

    [Fact]
    public void F06_03_TenantCursor_RejectedWhenNoTenantIsExpected()
    {
        string? activeTenant = "tenant-isolated";
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => activeTenant);

        var cursor = encoder.Encode("payroll-data");

        // Clear tenant context
        activeTenant = null;

        var act = () => encoder.Decode(cursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*scoped to a specific tenant but no tenant context was provided*");
    }

    [Fact]
    public void F06_04_NonTenantCursor_RejectedWhenTenantContextIsActive()
    {
        // Encoder without tenant context
        using var globalEncoder = new HmacCursorEncoder(SecretKey);
        var globalCursor = globalEncoder.Encode("public-data");

        // Context-aware encoder
        using var tenantEncoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => "tenant-corporate");

        var act = () => tenantEncoder.Decode(globalCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*cursor is missing required tenant context*");
    }

    [Fact]
    public void F06_05_TenantWithSpecialCharacters_EscapesAndValidatesCorrectly()
    {
        string specialTenant = "tenant/with:special&characters=yes";
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            tenantContextProvider: () => specialTenant);

        var cursor = encoder.Encode("data=special");
        var decoded = encoder.Decode(cursor);

        decoded.Should().Be("data=special");
    }
}
