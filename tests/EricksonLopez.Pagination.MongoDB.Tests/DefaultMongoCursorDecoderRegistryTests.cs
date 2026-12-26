// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Bson;
using Xunit;

namespace EricksonLopez.Pagination.MongoDB.Tests;

public class DefaultMongoCursorDecoderRegistryTests
{
    [Fact]
    public void Instance_ProvidesObjectIdDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        registry.Should().NotBeNull();

        var success = registry.TryGetDecoder<ObjectId>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var oid = ObjectId.GenerateNewId();
        var decoded = decoder!(oid.ToString());
        decoded.Should().Be(oid);
    }

    [Fact]
    public void Instance_ProvidesGuidDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        var success = registry.TryGetDecoder<Guid>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var guid = Guid.NewGuid();
        var decoded = decoder!(guid.ToString());
        decoded.Should().Be(guid);
    }

    [Fact]
    public void Instance_ProvidesDateTimeOffsetDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        var success = registry.TryGetDecoder<DateTimeOffset>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var now = DateTimeOffset.UtcNow;
        var str = now.ToString("o", CultureInfo.InvariantCulture);
        var decoded = decoder!(str);
        decoded.Should().Be(DateTimeOffset.Parse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
    }

    [Fact]
    public void Instance_ProvidesIntDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        var success = registry.TryGetDecoder<int>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var decoded = decoder!("12345");
        decoded.Should().Be(12345);
    }

    [Fact]
    public void Instance_ProvidesLongDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        var success = registry.TryGetDecoder<long>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var decoded = decoder!("9876543210");
        decoded.Should().Be(9876543210L);
    }

    [Fact]
    public void Instance_ProvidesStringDecoder()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        var success = registry.TryGetDecoder<string>(out var decoder);
        success.Should().BeTrue();
        decoder.Should().NotBeNull();

        var decoded = decoder!("hello-world");
        decoded.Should().Be("hello-world");
    }

    [Fact]
    public void GetEffectiveRegistry_WithCustomRegistry_ReturnsCustomRegistry()
    {
        var custom = new InMemoryCursorDecoderRegistry();
        var effective = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(custom);
        effective.Should().BeSameAs(custom);
    }

    [Fact]
    public void GetEffectiveRegistry_WithNull_ReturnsDefaultInstance()
    {
        var effective = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(null);
        effective.Should().BeSameAs(DefaultMongoCursorDecoderRegistry.Instance);
    }

    [Theory]
    [InlineData("not-an-objectid")]
    [InlineData("1234")]
    [InlineData("")]
    public void Instance_ObjectIdDecoder_WhenInvalid_ThrowsInvalidPaginationCursorException(string invalidOid)
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        registry.TryGetDecoder<ObjectId>(out var decoder).Should().BeTrue();

        var act = () => decoder!(invalidOid);
        var ex = act.Should().Throw<InvalidPaginationCursorException>();
        ex.Which.OpaqueCursor.Should().Be(invalidOid);
    }

    [Fact]
    public void Instance_ProvidesDateTimeDecoder_WithRoundtripPrecision()
    {
        var registry = DefaultMongoCursorDecoderRegistry.Instance;
        registry.TryGetDecoder<DateTime>(out var decoder).Should().BeTrue();

        var dt = new DateTime(2026, 6, 15, 10, 20, 30, 456, DateTimeKind.Utc);
        var formatted = dt.ToString("O", CultureInfo.InvariantCulture);
        var decoded = decoder!(formatted);

        decoded.Should().Be(dt);
        decoded.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void CreateDefaultRegistry_RegistersAllPrimitiveAndMongoTypes_WithInvariantCultureAndExactErrors()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
            var registry = DefaultMongoCursorDecoderRegistry.CreateDefaultRegistry();

            registry.TryGetDecoder<ObjectId>(out var oidDecoder).Should().BeTrue();
            var oid = ObjectId.GenerateNewId();
            oidDecoder!(oid.ToString()).Should().Be(oid);

            var badOidEx = Assert.Throws<InvalidPaginationCursorException>(() => oidDecoder!("not-an-oid"));
            badOidEx.OpaqueCursor.Should().Be("not-an-oid");
            badOidEx.Message.Should().Contain("not-an-oid").And.Contain("ObjectId");

            registry.TryGetDecoder<Guid>(out var guidDecoder).Should().BeTrue();
            var guid = Guid.NewGuid();
            guidDecoder!(guid.ToString("D")).Should().Be(guid);

            registry.TryGetDecoder<DateTime>(out var dtDecoder).Should().BeTrue();
            var localDt = new DateTime(2026, 6, 15, 10, 20, 30, DateTimeKind.Local);
            dtDecoder!(localDt.ToString("O", CultureInfo.InvariantCulture)).Kind.Should().Be(DateTimeKind.Local);

            registry.TryGetDecoder<DateTimeOffset>(out var dtoDecoder).Should().BeTrue();
            var dto = new DateTimeOffset(2026, 6, 15, 10, 20, 30, TimeSpan.FromHours(-4));
            dtoDecoder!(dto.ToString("O", CultureInfo.InvariantCulture)).Should().Be(dto);

            registry.TryGetDecoder<int>(out var intDecoder).Should().BeTrue();
            intDecoder!("-12345").Should().Be(-12345);

            registry.TryGetDecoder<long>(out var longDecoder).Should().BeTrue();
            longDecoder!("9876543210123").Should().Be(9876543210123L);

            registry.TryGetDecoder<string>(out var strDecoder).Should().BeTrue();
            strDecoder!("hello-world").Should().Be("hello-world");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}

