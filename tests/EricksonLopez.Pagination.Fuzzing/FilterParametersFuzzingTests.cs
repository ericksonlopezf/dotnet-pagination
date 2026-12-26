// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using FsCheck;
using FsCheck.Xunit;
using Xunit;

namespace EricksonLopez.Pagination.Fuzzing;

/// <summary>
/// Fuzzing Test Harness for FilterParameters.Parse and TryParse.
/// Target: 0 unhandled crashes under arbitrary byte sequences, ReDoS strings, SQL injection vectors, and malformed syntax.
/// </summary>
public class FilterParametersFuzzingTests
{
    private static readonly string[] SqlInjectionVectors =
    [
        "field=' OR '1'='1",
        "field=val; DROP TABLE Users;--",
        "field=val' UNION SELECT null, username, password FROM users--",
        "field=1; EXEC xp_cmdshell('dir');--",
        "field=admin'--",
        "field=1 OR 1=1/*comment*/",
        "field=SLEEP(5)",
        "field=BENCHMARK(50000000,MD5(1))",
        "field='; WAITFOR DELAY '0:0:5'--"
    ];

    private static readonly string[] ReDoSPatterns =
    [
        new string(',', 5000),
        new string(' ', 5000),
        new string('=', 5000),
        string.Concat(System.Linq.Enumerable.Repeat("a=b,", 1000)),
        string.Concat(System.Linq.Enumerable.Repeat("col~=val|", 1000)),
        "a" + new string('~', 4000) + "=b",
        string.Concat(System.Linq.Enumerable.Repeat("a=1|b=2|c=3|d=4,", 200))
    ];

    [Fact]
    public void Fuzz_SqlInjectionVectors_DoNotCrash()
    {
        foreach (var vector in SqlInjectionVectors)
        {
            Action parseAct = () => FilterParameters.Parse(vector, null);
            try
            {
                var result = FilterParameters.Parse(vector, null);
                result.HasValue.Should().BeTrue();
            }
            catch (FormatException)
            {
                // Clean format rejection
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on SQLi vector '{vector}': {ex.GetType().Name} - {ex.Message}");
            }

            bool tryResult = FilterParameters.TryParse(vector, null, out _);
            // TryParse must never throw
        }
    }

    [Fact]
    public void Fuzz_ReDoSPatterns_DoNotHangOrCrash()
    {
        foreach (var pattern in ReDoSPatterns)
        {
            try
            {
                FilterParameters.TryParse(pattern, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on ReDoS pattern: {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Fact]
    public void Fuzz_ArbitraryBytes_DoNotCrash()
    {
        var rng = new Random(42);
        for (int i = 0; i < 500; i++)
        {
            int length = rng.Next(1, 2048);
            byte[] bytes = new byte[length];
            rng.NextBytes(bytes);

            string s = Encoding.UTF8.GetString(bytes);

            try
            {
                FilterParameters.TryParse(s, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on random UTF8 input: {ex.GetType().Name} - {ex.Message}");
            }

            string latin = Encoding.Latin1.GetString(bytes);
            try
            {
                FilterParameters.TryParse(latin, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on random Latin1 input: {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Property]
    public void Fuzz_ArbitraryStrings_TryParseNeverThrows(NonNull<string> input)
    {
        string s = input.Get;
        Action act = () => FilterParameters.TryParse(s, null, out _);
        act.Should().NotThrow();
    }
}
