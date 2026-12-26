// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace EricksonLopez.Pagination.Fuzzing;

/// <summary>
/// Fuzzing Test Harness for HmacCursorEncoder.Decode.
/// Target: 0 unhandled crashes under arbitrary byte sequences, ReDoS strings, SQL injection vectors, and malformed cursors.
/// </summary>
public class HmacCursorEncoderFuzzingTests
{
    private const string SecretKey = "hmac-fuzzing-harness-secret-key-32b!";

    private static readonly string[] MalformedCursorPatterns =
    [
        "",
        "   ",
        "!!!",
        "abc",
        "abc.def",
        "abc.def.ghi.jkl",
        "....",
        "T123456789",
        "T-99999999:payload.sig",
        "T99999999999999999999999999999999999999:payload.sig",
        "Tabc:payload.sig",
        "CTX:::payload.sig",
        "CTX:tenant:payload.sig",
        "CTX:tenant:R:payload.sig",
        "CTX:tenant:Rinvalidguid:payload.sig",
        "R:payload.sig",
        "R123:payload.sig",
        "N:payload.sig",
        "N:CTX::payload.sig",
        "======",
        "-----",
        "%%%%%%",
        new string('A', 8192),
        new string('A', 8193),
        new string('B', 20000),
        "dXNlcl9pZD0xMDA=.invalid_signature_part",
        "dXNlcl9pZD0xMDA=.",
        ".dXNlcl9pZD0xMDA="
    ];

    [Fact]
    public void Fuzz_MalformedCursorPatterns_DoNotCrashUnhandled()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);

        foreach (var pattern in MalformedCursorPatterns)
        {
            try
            {
                encoder.Decode(pattern);
            }
            catch (InvalidPaginationCursorException)
            {
                // Expected clean rejection (covers InvalidPaginationCursorException, ExpiredPaginationCursorException, ReplayedPaginationCursorException)
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on cursor pattern '{pattern}': {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Fact]
    public void Fuzz_ArbitraryBytes_DoNotCrashUnhandled()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var rng = new Random(2026);

        for (int i = 0; i < 500; i++)
        {
            int length = rng.Next(1, 1000);
            byte[] bytes = new byte[length];
            rng.NextBytes(bytes);

            // 1. Raw UTF-8 string
            string rawStr = Encoding.UTF8.GetString(bytes);
            TryDecodeSafely(encoder, rawStr);

            // 2. Base64 string from random bytes
            string base64Str = Convert.ToBase64String(bytes);
            TryDecodeSafely(encoder, base64Str);

            // 3. String with dots
            string dottedStr = $"{base64Str}.{Convert.ToBase64String(bytes.AsSpan(0, Math.Min(32, bytes.Length)))}";
            TryDecodeSafely(encoder, dottedStr);
        }
    }

    [Property]
    public void Fuzz_ArbitraryStrings_DecodeNeverCrashesUnhandled(NonNull<string> input)
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        string s = input.Get;
        TryDecodeSafely(encoder, s);
    }

    private static void TryDecodeSafely(HmacCursorEncoder encoder, string input)
    {
        try
        {
            encoder.Decode(input);
        }
        catch (InvalidPaginationCursorException)
        {
            // Expected clean rejection
        }
        catch (Exception ex)
        {
            Assert.Fail($"Unhandled crash on input (length {input.Length}): {ex.GetType().Name} - {ex.Message}");
        }
    }
}
