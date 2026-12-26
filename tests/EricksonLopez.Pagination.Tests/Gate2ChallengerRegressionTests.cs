// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class Gate2ChallengerRegressionTests
{
    private sealed class NullableStringModel
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    [Theory]
    [InlineData("Name~=lic", false)]
    [InlineData("Name^=Bo", false)]
    [InlineData("Name$=ce", false)]
    [InlineData("!Name~=lic", true)]
    [InlineData("!Name^=Bo", true)]
    [InlineData("!Name$=ce", true)]
    public void FilterExpression_StringOperators_NullPropertyValue_DoesNotThrowNullReferenceException(string filterDsl, bool expectedResult)
    {
        var expr = FilterExpression.Build<NullableStringModel>(FilterParameters.From(filterDsl));
        expr.Should().NotBeNull();

        var compiled = expr!.Compile();
        var entity = new NullableStringModel { Id = 1, Name = null };

        compiled(entity).Should().Be(expectedResult);
    }

    [Fact]
    public void Base64CursorEncoder_Decode_UnpaddedNonZeroTrailingBits_ThrowsInvalidPaginationCursorExceptionOnAllTfms()
    {
        // "a" encodes to "YQ" (low 4 bits of 'Q' are 0000).
        // "YR" flips the lowest unused bit ('R' = 010001) and is rejected by .NET 9+ Base64Url.DecodeFromChars.
        Base64CursorEncoder.Default.Decode("YQ").Should().Be("a");

        Action act = () => Base64CursorEncoder.Default.Decode("YR");
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void HmacCursorEncoder_Decode_MutatedUnusedTrailingBitInUnpaddedOuterCursor_ThrowsInvalidPaginationCursorExceptionOnAllTfms()
    {
        using var encoder = new HmacCursorEncoder("01234567890123456789012345678901");
        string? opaque = null;
        for (int len = 1; len <= 10; len++)
        {
            var candidate = encoder.Encode(new string('x', len))!;
            if (candidate.Length % 4 is 2 or 3)
            {
                opaque = candidate;
                break;
            }
        }

        opaque.Should().NotBeNull();
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        int lastIdx = alphabet.IndexOf(opaque![^1]);
        string mutated = opaque[..^1] + alphabet[lastIdx ^ 1];

        Action act = () => encoder.Decode(mutated);
        act.Should().Throw<InvalidPaginationCursorException>();
    }
}
