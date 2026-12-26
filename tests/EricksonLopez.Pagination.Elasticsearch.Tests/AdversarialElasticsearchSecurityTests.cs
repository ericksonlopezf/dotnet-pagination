// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Elasticsearch;
using Xunit;

namespace EricksonLopez.Pagination.Elasticsearch.Tests;

[Collection("ElasticsearchDefaultEncoder")]
public class AdversarialElasticsearchSecurityTests
{
    private static HmacCursorEncoder CreateProductionEncoder(string secret = "SuperSecretEnterpriseKey_AdversarialChallenge2026!")
    {
        return new HmacCursorEncoder(secret);
    }

    [Theory]
    [InlineData("user\x1Fadmin")]
    [InlineData("user%1Fadmin")]
    [InlineData("user%251Fadmin")]
    [InlineData("user%25admin")]
    [InlineData("\x1F")]
    [InlineData("%1F")]
    [InlineData("%25")]
    [InlineData("\x1F%1F%251F%25%")]
    [InlineData("prefix\x1Fmiddle%1Fsuffix")]
    [InlineData("admin\x1F12345\x1Ftrue")]
    public void DelimiterInjection_SingleField_PreservesFieldCountAndExactContent(string adversarialValue)
    {
        var sortFields = new List<FieldValue> { FieldValue.String(adversarialValue) };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNullOrWhiteSpace();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(1, because: "delimiter injection must not fracture a single field into multiple search_after fields");
        decoded[0].ToString().Should().Be(adversarialValue);
    }

    [Fact]
    public void DelimiterInjection_MultiFieldArray_PreservesFieldCountTypesAndValues()
    {
        var sortFields = new List<FieldValue>
        {
            FieldValue.String("admin\x1Frole=super"),
            FieldValue.Long(9876543210L),
            FieldValue.String("tag%1Fescaped%25value"),
            FieldValue.Double(3.14159),
            FieldValue.Boolean(true),
            FieldValue.String("\x1F%1F%25")
        };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNullOrWhiteSpace();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(6);
        decoded[0].ToString().Should().Be("admin\x1Frole=super");
        decoded[1].ToString().Should().Be("9876543210");
        decoded[2].ToString().Should().Be("tag%1Fescaped%25value");
        decoded[3].ToString().Should().Be("3.14159");
        decoded[4].ToString().Should().Be(true.ToString());
        decoded[5].ToString().Should().Be("\x1F%1F%25");
    }

    [Fact]
    public void CursorIntegrity_ForgedWithDevKey_RejectedByProductionEncoder()
    {
        var productionEncoder = CreateProductionEncoder();
        var sortFields = new List<FieldValue> { FieldValue.String("test-val") };

        // Forged with DevelopmentDefault key
        var devCursor = ElasticsearchCursorHelper.EncodeSort(sortFields, HmacCursorEncoder.DevelopmentDefault);
        devCursor.Should().NotBeNull();

        // Decoding with production encoder must fail
        var act = () => ElasticsearchCursorHelper.DecodeSort(devCursor, productionEncoder);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void CursorIntegrity_UnsignedBase64Cursor_RejectedByDefaultEncoder()
    {
        // Attacker creates raw unsigned cursor
        var unsignedPayload = Base64CursorEncoder.Default.Encode("forged\x1Fdata");

        var act = () => ElasticsearchCursorHelper.DecodeSort(unsignedPayload);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void CursorIntegrity_TamperedHmacCursor_RejectedByDefaultEncoder()
    {
        var sortFields = new List<FieldValue> { FieldValue.String("authentic_value"), FieldValue.Long(100) };
        var cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNull();

        // Flip character in signature
        var chars = cursor!.ToCharArray();
        chars[^2] = chars[^2] == 'A' ? 'B' : 'A';
        var tampered = new string(chars);

        var act = () => ElasticsearchCursorHelper.DecodeSort(tampered);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void DefaultEncoder_WhenOverriddenGlobally_UsesConfiguredHmacEncoder()
    {
        var originalDefault = ElasticsearchCursorHelper.DefaultEncoder;
        var customEncoder = CreateProductionEncoder("GlobalCustomKeyForElasticsearchAdversarial2026!");
        try
        {
            ElasticsearchCursorHelper.DefaultEncoder = customEncoder;

            var sortFields = new List<FieldValue> { FieldValue.String("test_payload") };
            var cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);

            // Attempting to decode with DevelopmentDefault key must fail
            var actDev = () => ElasticsearchCursorHelper.DecodeSort(cursor, HmacCursorEncoder.DevelopmentDefault);
            actDev.Should().Throw<InvalidPaginationCursorException>();

            // Decoding with global default should succeed
            var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
            decoded.Should().NotBeNull();
            decoded![0].ToString().Should().Be("test_payload");
        }
        finally
        {
            ElasticsearchCursorHelper.DefaultEncoder = originalDefault;
        }
    }

    [Theory]
    [InlineData("FV2\u001Fl:not_a_long")]
    [InlineData("FV2\u001Fd:not_a_double")]
    [InlineData("FV2\u001Fx:unknown_tag")]
    public void MalformedTypedFieldValue_ThrowsInvalidPaginationCursorException(string malformedRawPayload)
    {
        using var encoder = CreateProductionEncoder();
        string? signedMalformed = encoder.Encode(malformedRawPayload);

        var act = () => ElasticsearchCursorHelper.DecodeSort(signedMalformed, encoder);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void LocaleInvariance_DoubleFieldValue_RoundTripsUnderCommaDecimalLocale()
    {
        var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-ES");
            var fields = new List<FieldValue> { FieldValue.Double(123.456789) };
            string? cursor = ElasticsearchCursorHelper.EncodeSort(fields);

            var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
            decoded.Should().NotBeNull();
            decoded![0].IsDouble.Should().BeTrue();
            decoded[0].TryGetDouble(out var value).Should().BeTrue();
            value.Should().Be(123.456789);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
