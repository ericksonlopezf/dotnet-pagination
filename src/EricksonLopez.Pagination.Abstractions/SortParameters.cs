// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Represents structured sorting parameters for paginated queries, following the same
/// convention as <see cref="FilterParameters"/>.
/// </summary>
/// <remarks>
/// <para>
/// The sort string uses a simple DSL: comma-separated property names, optionally followed
/// by <c>asc</c> or <c>desc</c>.
/// Example: <c>name asc,age desc</c>.
/// </para>
/// <para>
/// Zero-dependency contract: This type resides in the abstractions assembly and has no query-provider
/// dependency; expression translation is performed by dedicated provider packages.
/// </para>
/// </remarks>
public readonly partial record struct SortParameters : IParsable<SortParameters>
{
    /// <summary>
    /// Gets the raw sort expression string.
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// Gets a value indicating whether this instance contains a non-empty sort expression.
    /// </summary>
    public bool HasValue => !string.IsNullOrWhiteSpace(Value);

    /// <summary>
    /// Represents an empty sort parameter instance with no sorting applied.
    /// </summary>
    public static readonly SortParameters Empty;

    /// <summary>
    /// Creates a new <see cref="SortParameters"/> instance initialized with the specified raw sort string.
    /// </summary>
    /// <param name="sort">The sort expression string.</param>
    /// <returns>A new <see cref="SortParameters"/> instance.</returns>
    public static SortParameters From(string? sort) => new() { Value = sort };

    /// <summary>
    /// Converts the string representation of sort parameters to a <see cref="SortParameters"/> instance.
    /// </summary>
    /// <param name="s">The sort DSL string to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <returns>A <see cref="SortParameters"/> instance representing the parsed sort expression.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid sort expression.</exception>
    public static SortParameters Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (TryParse(s, provider, out var result))
            return result;
        throw new FormatException($"The string '{s}' is not a valid sort expression.");
    }


    /// <summary>
    /// Attempts to convert the string representation of sort parameters to a <see cref="SortParameters"/> instance.
    /// </summary>
    /// <param name="s">The sort DSL string to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <param name="result">When this method returns, contains the parsed <see cref="SortParameters"/> if the conversion succeeded; otherwise, the default empty instance.</param>
    /// <returns><see langword="true"/> if <paramref name="s"/> was converted successfully; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out SortParameters result)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > 5000)
        {
            result = Empty;
            return false;
        }

        var span = s.AsSpan();
        bool hasValidPart = false;
        while (!span.IsEmpty)
        {
            int commaIdx = span.IndexOf(',');
            var segment = commaIdx != -1 ? span[..commaIdx] : span;
            span = commaIdx != -1 ? span[(commaIdx + 1)..] : ReadOnlySpan<char>.Empty;

            var part = segment.Trim();
            if (part.IsEmpty) continue;

            if (!IsValidSortSegment(part))
            {
                result = default;
                return false;
            }
            hasValidPart = true;
        }

        if (!hasValidPart)
        {
            result = default;
            return false;
        }

        result = From(s);
        return true;
    }

    private static bool IsValidSortSegment(ReadOnlySpan<char> part)
    {
        var spaceIndex = part.LastIndexOf(' ');
        if (spaceIndex != -1)
        {
            var suffix = part[(spaceIndex + 1)..];
            if (!suffix.Equals("asc", StringComparison.OrdinalIgnoreCase) &&
                !suffix.Equals("desc", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            var colName = part[..spaceIndex].Trim();
            if (colName.IndexOf(' ') != -1)
            {
                return false;
            }
        }
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;

    /// <inheritdoc />
    public bool Equals(SortParameters other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => Value is null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*(\.[a-zA-Z_][a-zA-Z0-9_]*)*$")]
    private static partial System.Text.RegularExpressions.Regex ValidColumnNameRegex();

    private static void ValidateColumnNameSyntax(string columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            throw new ArgumentException("Column name cannot be null or whitespace.", nameof(columnName));
        }

        // Reject implausibly long column names in O(1) before invoking the regex engine.
        // This guards against ReDoS: the pattern (\.[a-zA-Z_][a-zA-Z0-9_]*)* can exhibit
        // super-linear backtracking on crafted inputs of the form 'a.a.a...X' without this check.
        // No legitimate column name exceeds 200 characters.
        if (columnName.Length > 200)
        {
            throw new ArgumentException($"Sort column name exceeds the maximum allowed length of 200 characters: '{columnName.Substring(0, 20)}...'.");
        }

        if (!ValidColumnNameRegex().IsMatch(columnName))
        {
            throw new ArgumentException($"Invalid characters in sort column name: '{columnName}'. Column names must be alphanumeric.");
        }
    }

    /// <summary>
    /// Validates that the specified column name is a permitted sort column.
    /// </summary>
    /// <param name="columnName">The dot-separated column name to validate.</param>
    /// <param name="allowedProperties">An optional collection of permitted column names.</param>
    /// <exception cref="ArgumentException"><paramref name="columnName"/> is null, whitespace, exceeds 200 characters, or contains invalid characters.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="allowedProperties"/> is provided and <paramref name="columnName"/> is not in the allowlist.</exception>
    public static void ValidateColumnName(string columnName, IEnumerable<string>? allowedProperties = null)
    {
        ValidateColumnNameSyntax(columnName);

        if (allowedProperties is null)
        {
            return;
        }

        // Fast path: if the caller already has a set, use it directly (O(1) per lookup, no delegate allocation).
        if (allowedProperties is IReadOnlySet<string> set)
        {
            ValidateMembership(columnName, set);
        }
        else
        {
            // Slow path: materialize the enumerable into a temporary HashSet and probe via zero-allocation span lookup.
            var tempSet = new HashSet<string>(allowedProperties, StringComparer.OrdinalIgnoreCase);
            ValidateMembership(columnName, tempSet.GetAlternateLookup<ReadOnlySpan<char>>());
        }
    }

    /// <summary>
    /// Validates that the specified column name is present in the permitted property set.
    /// </summary>
    /// <param name="columnName">The dot-separated column name to validate.</param>
    /// <param name="allowedProperties">A non-null set of permitted column names or root segments.</param>
    /// <exception cref="ArgumentException"><paramref name="columnName"/> is null, whitespace, exceeds 200 characters, or contains invalid characters.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="allowedProperties"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="columnName"/> is not in <paramref name="allowedProperties"/>.</exception>
    public static void ValidateColumnName(string columnName, IReadOnlySet<string> allowedProperties)
    {
        ArgumentNullException.ThrowIfNull(allowedProperties);

        ValidateColumnNameSyntax(columnName);
        ValidateMembership(columnName, allowedProperties);
    }

    private static void ValidateMembership(string columnName, IReadOnlySet<string> allowedProperties)
    {
        if (allowedProperties is HashSet<string> hashSet &&
            hashSet.TryGetAlternateLookup<ReadOnlySpan<char>>(out var hashLookup))
        {
            ValidateMembership(columnName, hashLookup);
            return;
        }

        if (allowedProperties is FrozenSet<string> frozenSet &&
            frozenSet.TryGetAlternateLookup<ReadOnlySpan<char>>(out var frozenLookup))
        {
            ValidateMembership(columnName, frozenLookup);
            return;
        }

        // F-011 fix: check both exact match AND root-segment match.
        var dotIndex = columnName.IndexOf('.');
        var rootSegment = dotIndex != -1 ? columnName.Substring(0, dotIndex) : columnName;

        bool exactMatch = allowedProperties.Contains(columnName);
        bool rootMatch = dotIndex != -1 && allowedProperties.Contains(rootSegment);

        if (!exactMatch && !rootMatch)
        {
            throw new InvalidOperationException($"Sorting on property '{columnName}' is not permitted.");
        }
    }

    private static void ValidateMembership(string columnName, HashSet<string>.AlternateLookup<ReadOnlySpan<char>> allowedLookup)
    {
        var span = columnName.AsSpan();
        int dotIndex = span.IndexOf('.');

        bool exactMatch = allowedLookup.Contains(span);
        bool rootMatch = dotIndex != -1 && allowedLookup.Contains(span[..dotIndex]);

        if (!exactMatch && !rootMatch)
        {
            throw new InvalidOperationException($"Sorting on property '{columnName}' is not permitted.");
        }
    }

    private static void ValidateMembership(string columnName, FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> allowedLookup)
    {
        var span = columnName.AsSpan();
        int dotIndex = span.IndexOf('.');

        bool exactMatch = allowedLookup.Contains(span);
        bool rootMatch = dotIndex != -1 && allowedLookup.Contains(span[..dotIndex]);

        if (!exactMatch && !rootMatch)
        {
            throw new InvalidOperationException($"Sorting on property '{columnName}' is not permitted.");
        }
    }
}




