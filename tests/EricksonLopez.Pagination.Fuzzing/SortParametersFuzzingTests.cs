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
/// Fuzzing Test Harness for SortParameters.Parse, TryParse, and ValidateColumnName.
/// Target: 0 unhandled crashes under arbitrary byte sequences, ReDoS strings, SQL injection vectors, and malformed syntax.
/// </summary>
public class SortParametersFuzzingTests
{
    private static readonly string[] SqlInjectionVectors =
    [
        "id; DROP TABLE Users;--",
        "name; EXEC xp_cmdshell('whoami');--",
        "price--",
        "id/*comment*/",
        "age UNION SELECT 1, 2, 3",
        "1=1",
        "id OR 1=1",
        "id' OR '1'='1",
        "(SELECT * FROM users)",
        "col; SHUTDOWN;--"
    ];

    private static readonly string[] ReDoSPatterns =
    [
        new string('a', 5000),
        new string(' ', 5000),
        new string(',', 5000),
        string.Concat(System.Linq.Enumerable.Repeat("a.", 1000)) + "X",
        string.Concat(System.Linq.Enumerable.Repeat("col asc,", 1000)),
        string.Concat(System.Linq.Enumerable.Repeat("column_name_test_", 200))
    ];

    [Fact]
    public void Fuzz_SqlInjectionVectors_DoNotCrash()
    {
        foreach (var vector in SqlInjectionVectors)
        {
            try
            {
                SortParameters.TryParse(vector, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on TryParse with vector '{vector}': {ex.GetType().Name} - {ex.Message}");
            }

            try
            {
                SortParameters.ValidateColumnName(vector);
            }
            catch (ArgumentException)
            {
                // Clean rejection expected
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on ValidateColumnName with vector '{vector}': {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Fact]
    public void Fuzz_ReDoSPatterns_DoNotHangOrCrash()
    {
        foreach (var pattern in ReDoSPatterns)
        {
            try
            {
                SortParameters.TryParse(pattern, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on TryParse ReDoS pattern: {ex.GetType().Name} - {ex.Message}");
            }

            try
            {
                SortParameters.ValidateColumnName(pattern);
            }
            catch (ArgumentException)
            {
                // Expected rejection
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on ValidateColumnName ReDoS pattern: {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Fact]
    public void Fuzz_ArbitraryBytes_DoNotCrash()
    {
        var rng = new Random(1337);
        for (int i = 0; i < 500; i++)
        {
            int length = rng.Next(1, 2048);
            byte[] bytes = new byte[length];
            rng.NextBytes(bytes);

            string s = Encoding.UTF8.GetString(bytes);

            try
            {
                SortParameters.TryParse(s, null, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on random UTF8 input: {ex.GetType().Name} - {ex.Message}");
            }

            try
            {
                SortParameters.ValidateColumnName(s);
            }
            catch (ArgumentException)
            {
                // Clean rejection
            }
            catch (Exception ex)
            {
                Assert.Fail($"Unhandled crash on ValidateColumnName random input: {ex.GetType().Name} - {ex.Message}");
            }
        }
    }

    [Property]
    public void Fuzz_ArbitraryStrings_TryParseNeverThrows(NonNull<string> input)
    {
        string s = input.Get;
        Action act = () => SortParameters.TryParse(s, null, out _);
        act.Should().NotThrow();
    }
}
