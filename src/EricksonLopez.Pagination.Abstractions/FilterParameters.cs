// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Represents a structured filter expression for paginated queries, following the same
/// convention as <see cref="PaginationParameters"/> and <see cref="CursorPaginationParameters"/>.
/// </summary>
/// <remarks>
/// <para>
/// The filter string uses a simple, URL-friendly DSL:
/// <c>field=value</c> for equality, <c>field!=value</c> for inequality,
/// <c>field&gt;value</c>, <c>field&lt;value</c>, <c>field&gt;=value</c>, <c>field&lt;=value</c>
/// for comparisons, <c>field~=value</c> for string contains, <c>field^=value</c> for starts-with,
/// <c>field$=value</c> for ends-with. Multiple filters are separated by commas.
/// </para>
/// <para>
/// Example: <c>name~=John,age&gt;=18,isActive=true</c>.
/// </para>
/// <para>
/// Zero-dependency contract: This type resides in the abstractions assembly and has no query-provider
/// dependency; expression translation is performed by dedicated provider packages.
/// </para>
/// <para>
/// String Case-Sensitivity: String matching operators (<c>~=</c>, <c>^=</c>, <c>$=</c>) translate to
/// standard framework methods (such as <c>string.Contains</c>) without an explicit <c>StringComparison</c>.
/// When executed against a relational database provider, case-sensitivity is determined by the database
/// column collation. When executed in-memory against <c>IEnumerable&lt;T&gt;</c>, string matching is case-sensitive.
/// </para>
/// <para>
/// Minimal API binding: Implements <see cref="IParsable{TSelf}"/> to support automatic
/// binding in endpoint handlers or from query strings. The <c>TryParse</c> implementation applies
/// syntax and bounds validation so invalid inputs do not fail silently.
/// </para>
/// </remarks>
public readonly record struct FilterParameters : IParsable<FilterParameters>
{
    /// <summary>
    /// Gets the raw filter expression string.
    /// </summary>
    public string? Value { get; init; }

    /// <summary>
    /// Represents the maximum character length permitted for a filter expression string.
    /// </summary>
    public const int AbsoluteMaxLength = 4096;

    /// <summary>
    /// Represents the maximum number of filter clauses permitted in an expression.
    /// </summary>
    public const int AbsoluteMaxComplexity = 50;

    /// <summary>
    /// Gets a value indicating whether this instance contains a non-empty filter expression.
    /// </summary>
    public bool HasValue => !string.IsNullOrWhiteSpace(Value);

    /// <summary>
    /// Represents an empty filter parameter instance with no filter applied.
    /// </summary>
    public static readonly FilterParameters Empty;

    /// <summary>
    /// Creates a new <see cref="FilterParameters"/> instance initialized with the specified raw filter string.
    /// </summary>
    /// <param name="filter">The filter expression string.</param>
    /// <returns>A new <see cref="FilterParameters"/> instance.</returns>
    public static FilterParameters From(string? filter) => new() { Value = filter };

    /// <summary>
    /// Converts the string representation of filter parameters to a <see cref="FilterParameters"/> instance.
    /// </summary>
    /// <param name="s">The filter DSL string to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <returns>A <see cref="FilterParameters"/> instance representing the parsed filter.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not a valid filter expression.</exception>
    public static FilterParameters Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (TryParse(s, provider, out var result))
            return result;
        throw new FormatException($"The string '{s}' is not a valid filter expression.");
    }

    /// <summary>
    /// Attempts to convert the string representation of filter parameters to a <see cref="FilterParameters"/> instance.
    /// </summary>
    /// <param name="s">The filter DSL string to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <param name="result">
    /// When this method returns, contains the parsed <see cref="FilterParameters"/> if the conversion succeeded;
    /// otherwise, the default value.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="s"/> was successfully parsed; otherwise, <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Two-layer validation design: This method performs syntax-only validation, clause count validation
    /// (up to <see cref="AbsoluteMaxComplexity"/>), and total string length checks (up to
    /// <see cref="AbsoluteMaxLength"/> = 4096 characters). Individual filter value length limits
    /// (to guard against oversized pattern matching) are enforced at expression build time using the
    /// runtime-configured <see cref="IPaginationOptions.MaxFilterValueLength"/>. This separation keeps the
    /// abstractions contract free of runtime dependencies.
    /// </para>
    /// <para>
    /// When this method returns <see langword="false"/>, <paramref name="result"/> contains
    /// <see langword="default"/> (<see cref="Empty"/>). Both are equivalent because
    /// <c>default(FilterParameters)</c> and <see cref="Empty"/> have identical runtime
    /// behavior (<see cref="HasValue"/> returns <see langword="false"/> in both cases).
    /// </para>
    /// </remarks>
    public static bool TryParse(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out FilterParameters result)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > AbsoluteMaxLength)
        {
            result = default;
            return false;
        }

        var span = s.AsSpan();
        bool hasAnyValidSegment = false;
        int clauseCount = 0;

        while (!span.IsEmpty)
        {
            int commaIdx = span.IndexOf(',');
            var clause = commaIdx >= 0 ? span[..commaIdx] : span;
            span = commaIdx >= 0 ? span[(commaIdx + 1)..] : ReadOnlySpan<char>.Empty;

            if (clause.IsWhiteSpace()) continue;
            if (++clauseCount > AbsoluteMaxComplexity)
            {
                result = default;
                return false;
            }

            if (!TryValidateClause(clause, ref hasAnyValidSegment))
            {
                result = default;
                return false;
            }
        }

        if (!hasAnyValidSegment)
        {
            result = default;
            return false;
        }

        result = From(s);
        return true;
    }

    private static bool TryValidateClause(ReadOnlySpan<char> clause, ref bool hasAnyValidSegment)
    {
        bool hasAnyOrSegment = false;
        var segment = clause;
        while (!segment.IsEmpty)
        {
            int pipeIdx = segment.IndexOf('|');
            var orSegment = pipeIdx >= 0 ? segment[..pipeIdx] : segment;
            segment = pipeIdx >= 0 ? segment[(pipeIdx + 1)..] : ReadOnlySpan<char>.Empty;

            if (orSegment.IsWhiteSpace()) continue;
            hasAnyOrSegment = true;
            hasAnyValidSegment = true;

            var trimmed = orSegment.TrimStart('!').Trim();
            // We just need to verify that a valid operator symbol is present and not at index 0.
            // Operators involve: =, >, <, ~, ^, $
            var idx = trimmed.IndexOfAny("=><~^$".AsSpan());

            if (idx <= 0)
            {
                return false;
            }
        }

        return hasAnyOrSegment;
    }

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;

    /// <inheritdoc />
    public bool Equals(FilterParameters other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => Value is null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
}



