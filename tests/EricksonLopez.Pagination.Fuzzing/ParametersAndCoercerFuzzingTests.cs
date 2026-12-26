// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace EricksonLopez.Pagination.Fuzzing;

public class ParametersAndCoercerFuzzingTests
{
    [Property]
    public void PaginationParameters_TryParse_NeverThrowsOnArbitraryStrings(NonNull<string> input)
    {
        Action act = () => PaginationParameters.TryParse(input.Get, null, out _);
        act.Should().NotThrow();
    }

    [Property]
    public void CursorPaginationParameters_TryParse_NeverThrowsOnArbitraryStrings(NonNull<string> input)
    {
        Action act = () => CursorPaginationParameters.TryParse(input.Get, null, out _);
        act.Should().NotThrow();
    }

    [Property]
    public void Base64CursorEncoder_Decode_NeverCrashesUnhandled(NonNull<string> input)
    {
        try
        {
            Base64CursorEncoder.Default.Decode(input.Get);
        }
        catch (InvalidPaginationCursorException)
        {
            // Expected clean rejection
        }
        catch (Exception ex)
        {
            Assert.Fail($"Unhandled exception on Base64CursorEncoder.Decode: {ex.GetType().Name} - {ex.Message}");
        }
    }

    [Fact]
    public async Task HmacCursorEncoder_DecodeAsync_RandomInputs_NeverCrashUnhandled()
    {
        using var encoder = new HmacCursorEncoder("hmac-fuzzing-harness-secret-key-32b!");
        var rng = new Random(2026);
        for (int i = 0; i < 200; i++)
        {
            byte[] buf = new byte[rng.Next(1, 512)];
            rng.NextBytes(buf);
            string s = Encoding.UTF8.GetString(buf);
            try
            {
                await encoder.DecodeAsync(s);
            }
            catch (InvalidPaginationCursorException)
            {
                // Expected clean rejection
            }
        }
    }

    [Fact]
    public void CursorDecode_RandomPayloadsAcrossPrimitiveTypes_OnlyThrowsInvalidPaginationCursorException()
    {
        var rng = new Random(2026);
        for (int i = 0; i < 200; i++)
        {
            byte[] buf = new byte[rng.Next(1, 64)];
            rng.NextBytes(buf);
            string raw = Encoding.UTF8.GetString(buf);
            var encoded = Base64CursorEncoder.Default.Encode(raw);
            var cp = new CursorPaginationParameters { First = 10, After = encoded };

            TryDecodeType<int>(cp);
            TryDecodeType<long>(cp);
            TryDecodeType<double>(cp);
            TryDecodeType<decimal>(cp);
            TryDecodeType<bool>(cp);
            TryDecodeType<Guid>(cp);
            TryDecodeType<DateTime>(cp);
            TryDecodeType<DateTimeOffset>(cp);
            TryDecodeType<DateOnly>(cp);
            TryDecodeType<TimeOnly>(cp);
            TryDecodeType<TimeSpan>(cp);
            TryDecodeType<DayOfWeek>(cp);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026")]
    private static void TryDecodeType<T>(CursorPaginationParameters cp) where T : struct
    {
        try
        {
            cp.TryDecodeAfter<T>(out _, Base64CursorEncoder.Default);
        }
        catch (InvalidPaginationCursorException)
        {
            // Expected clean rejection
        }
        catch (Exception ex)
        {
            Assert.Fail($"Unhandled exception decoding {typeof(T).Name}: {ex.GetType().Name} - {ex.Message}");
        }
    }
}
