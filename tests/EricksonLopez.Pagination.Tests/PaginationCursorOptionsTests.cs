// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class PaginationCursorOptionsTests
{
    [Fact]
    public void DefaultValues_AreCorrect()
    {
        var options = new PaginationCursorOptions();

        options.Encoder.Should().BeNull();
        options.TenantContextProvider.Should().BeNull();
    }

    [Fact]
    public void Encoder_SetterAndGetter_RoundtripsSuccessfully()
    {
        var options = new PaginationCursorOptions();
        var base64 = new Base64CursorEncoder();
        var hmac = new HmacCursorEncoder("01234567890123456789012345678901");

        options.Encoder = base64;
        options.Encoder.Should().BeSameAs(base64);

        options.Encoder = hmac;
        options.Encoder.Should().BeSameAs(hmac);

        options.Encoder = null;
        options.Encoder.Should().BeNull();
    }

    [Fact]
    public void TenantContextProvider_SetterAndGetter_ExecutesConfiguredDelegate()
    {
        var options = new PaginationCursorOptions();
        Func<string?> tenantDelegate = () => "tenant-alpha-123";

        options.TenantContextProvider = tenantDelegate;
        options.TenantContextProvider.Should().BeSameAs(tenantDelegate);
        options.TenantContextProvider!().Should().Be("tenant-alpha-123");

        options.TenantContextProvider = () => null;
        options.TenantContextProvider!().Should().BeNull();

        options.TenantContextProvider = null;
        options.TenantContextProvider.Should().BeNull();
    }

    [Fact]
    public void PaginationCoreOptions_Cursor_InitializesAndAllowsMutation()
    {
        var coreOptions = new PaginationCoreOptions();
        coreOptions.Cursor.Should().NotBeNull();
        coreOptions.Cursor.Encoder.Should().BeNull();

        var customEncoder = new Base64CursorEncoder();
        coreOptions.Cursor.Encoder = customEncoder;
        coreOptions.Cursor.TenantContextProvider = () => "tenant-di-test";

        coreOptions.Cursor.Encoder.Should().BeSameAs(customEncoder);
        coreOptions.Cursor.TenantContextProvider!().Should().Be("tenant-di-test");
    }
}
