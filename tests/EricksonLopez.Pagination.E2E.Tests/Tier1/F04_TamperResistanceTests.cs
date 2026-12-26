// Copyright © Erickson Lopez. MIT License.
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F04 — Keyset Tamper Resistance.
/// </summary>
public class F04_TamperResistanceTests
{
    private const string SecretKey = "a-very-secure-32-byte-secret-key!!";

    [Fact]
    public void F04_01_TamperedPayload_ThrowsInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var validCursor = encoder.Encode("original-id-100")!;

        // Decode outer Base64 layer (<frameBase64Url>.<tagBase64Url>) and tamper with the frame payload bytes
        var rawOuter = Base64CursorEncoder.Default.Decode(validCursor)!;
        var dotIndex = rawOuter.IndexOf('.');
        var frameSegment = rawOuter[..dotIndex];
        var sigSegment = rawOuter[(dotIndex + 1)..];
        var frameBase64 = frameSegment.Replace('-', '+').Replace('_', '/');
        switch (frameBase64.Length % 4)
        {
            case 2: frameBase64 += "=="; break;
            case 3: frameBase64 += "="; break;
        }
        var frameBytes = System.Convert.FromBase64String(frameBase64);
        frameBytes[^1] ^= 0x01; // Tamper last byte of payload inside v3 binary frame
        var tamperedFrame = System.Convert.ToBase64String(frameBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tamperedCursor = Base64CursorEncoder.Default.Encode($"{tamperedFrame}.{sigSegment}")!;

        var act = () => encoder.Decode(tamperedCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*signature is invalid*Tampering detected*");
    }

    [Fact]
    public void F04_02_TamperedSignature_ThrowsInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var validCursor = encoder.Encode("sample-data")!;

        var rawPayload = Base64CursorEncoder.Default.Decode(validCursor)!;
        var dotIndex = rawPayload.LastIndexOf('.');
        // Mutate last character of the HMAC signature
        var mutatedSig = rawPayload[(dotIndex + 1)..^1] + (rawPayload[^1] == 'a' ? 'b' : 'a');
        var tamperedPayload = rawPayload[..(dotIndex + 1)] + mutatedSig;
        var tamperedCursor = Base64CursorEncoder.Default.Encode(tamperedPayload)!;

        var act = () => encoder.Decode(tamperedCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*signature is invalid*Tampering detected*");
    }

    [Fact]
    public void F04_03_MissingSignatureDelimiter_ThrowsInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        // Payload without dot
        var invalidCursor = Base64CursorEncoder.Default.Encode("N:payloadWithoutDot")!;

        var act = () => encoder.Decode(invalidCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*The cursor is not signed correctly.*");
    }

    [Fact]
    public void F04_04_CursorExceedingMaxInputLength8192_ThrowsInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var giganticCursor = new string('A', 8193);

        var act = () => encoder.Decode(giganticCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*exceeds the maximum allowed length of 8192 characters*");
    }

    [Fact]
    public void F04_05_DifferentKey_FailsSignatureValidation()
    {
        using var encoder1 = new HmacCursorEncoder("key-number-one-with-32-bytes-len!");
        using var encoder2 = new HmacCursorEncoder("key-number-two-with-32-bytes-len!");

        var cursor = encoder1.Encode("cross-key-payload");

        var act = () => encoder2.Decode(cursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*signature is invalid*Tampering detected*");
    }
}
