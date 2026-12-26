// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Represents parameters for requesting a cursor-based paginated result set.
/// Supports both forward (<c>First</c>/<c>After</c>) and backward (<c>Last</c>/<c>Before</c>) pagination,
/// following the GraphQL Relay Cursor Connections Specification.
/// </summary>
public readonly record struct CursorPaginationParameters : IParsable<CursorPaginationParameters>
{
    private readonly int? _first;
    private readonly int? _last;
    private readonly string? _after;
    private readonly string? _before;

    /// <summary>
    /// Gets the number of items to take from the beginning of the result set in forward pagination.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="Last"/> and <see cref="Before"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is less than 1 or greater than 100,000.</exception>
    /// <exception cref="ArgumentException"><see cref="Last"/> or <see cref="Before"/> is already specified.</exception>
    public int? First
    {
        get => _first;
        init
        {
            if (value.HasValue)
            {
                if (value.Value < 1) throw new ArgumentOutOfRangeException(nameof(value), value.Value, "First must be greater than or equal to 1.");
                if (value.Value > 100_000) throw new ArgumentOutOfRangeException(nameof(value), value.Value, "First cannot exceed the absolute maximum of 100,000 to prevent memory exhaustion.");
                if (_last.HasValue) throw new ArgumentException("First and Last are mutually exclusive and cannot both be specified.", nameof(value));
                if (_before is not null) throw new ArgumentException("First and Before are mutually exclusive and cannot both be specified.", nameof(value));
            }
            _first = value;
        }
    }

    /// <summary>
    /// Gets the opaque cursor after which to take items in forward pagination.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="Last"/> and <see cref="Before"/>.
    /// </remarks>
    /// <exception cref="ArgumentException"><see cref="Last"/> or <see cref="Before"/> is already specified.</exception>
    public string? After
    {
        get => _after;
        init
        {
            if (value is not null)
            {
                if (_last.HasValue) throw new ArgumentException("After and Last are mutually exclusive and cannot both be specified.", nameof(value));
                if (_before is not null) throw new ArgumentException("After and Before are mutually exclusive and cannot both be specified.", nameof(value));
            }
            _after = value;
        }
    }

    /// <summary>
    /// Gets the number of items to take from the end of the result set in backward pagination.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="First"/> and <see cref="After"/>. Used in conjunction with <see cref="Before"/> for backward traversal.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is less than 1 or greater than 100,000.</exception>
    /// <exception cref="ArgumentException"><see cref="First"/> or <see cref="After"/> is already specified.</exception>
    public int? Last
    {
        get => _last;
        init
        {
            if (value.HasValue)
            {
                if (value.Value < 1) throw new ArgumentOutOfRangeException(nameof(value), value.Value, "Last must be greater than or equal to 1.");
                if (value.Value > 100_000) throw new ArgumentOutOfRangeException(nameof(value), value.Value, "Last cannot exceed the absolute maximum of 100,000 to prevent memory exhaustion.");
                if (_first.HasValue) throw new ArgumentException("First and Last are mutually exclusive and cannot both be specified.", nameof(value));
                if (_after is not null) throw new ArgumentException("Last and After are mutually exclusive and cannot both be specified.", nameof(value));
            }
            _last = value;
        }
    }

    /// <summary>
    /// Gets the opaque cursor before which to take items in backward pagination.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="First"/> and <see cref="After"/>.
    /// </remarks>
    /// <exception cref="ArgumentException"><see cref="First"/> or <see cref="After"/> is already specified.</exception>
    public string? Before
    {
        get => _before;
        init
        {
            if (value is not null)
            {
                if (_first.HasValue) throw new ArgumentException("Before and First are mutually exclusive and cannot both be specified.", nameof(value));
                if (_after is not null) throw new ArgumentException("Before and After are mutually exclusive and cannot both be specified.", nameof(value));
            }
            _before = value;
        }
    }

    /// <summary>
    /// Creates a validated <see cref="CursorPaginationParameters"/> instance.
    /// </summary>
    /// <param name="first">The number of items to take forward.</param>
    /// <param name="after">The forward cursor.</param>
    /// <param name="last">The number of items to take backward.</param>
    /// <param name="before">The backward cursor.</param>
    /// <returns>A validated <see cref="CursorPaginationParameters"/> instance.</returns>
    public static CursorPaginationParameters Create(int? first = null, string? after = null, int? last = null, string? before = null) => new()
    {
        First = first,
        After = after,
        Last = last,
        Before = before
    };

    /// <inheritdoc />
    public bool Equals(CursorPaginationParameters other) =>
        _first == other._first &&
        _last == other._last &&
        string.Equals(_after, other._after, StringComparison.Ordinal) &&
        string.Equals(_before, other._before, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_first);
        hash.Add(_last);
        hash.Add(_after, StringComparer.Ordinal);
        hash.Add(_before, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Calculates the effective page size resolved from <see cref="First"/> or <see cref="Last"/>, falling back to the specified default size.
    /// </summary>
    /// <remarks>
    /// Pass the application-configured default rather than a hardcoded value to preserve configuration-driven policy.
    /// </remarks>
    /// <param name="defaultSize">The fallback page size when neither <see cref="First"/> nor <see cref="Last"/> is set. Must be at least 1.</param>
    /// <returns>The resolved page size.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultSize"/> is less than 1.</exception>
    public int GetPageSize(int defaultSize = 10)
    {
        if (defaultSize < 1) throw new ArgumentOutOfRangeException(nameof(defaultSize), defaultSize, "Default page size must be greater than or equal to 1.");
        return First ?? Last ?? defaultSize;
    }

    /// <summary>
    /// Represents the default cursor pagination parameters configured for forward pagination with 10 items.
    /// </summary>
    public static readonly CursorPaginationParameters Default = new() { First = 10 };

    /// <summary>
    /// Converts the string representation of cursor pagination parameters to a <see cref="CursorPaginationParameters"/> instance.
    /// </summary>
    /// <param name="s">The string representation of the cursor pagination parameters to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <returns>The parsed <see cref="CursorPaginationParameters"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not in a valid format.</exception>
    public static CursorPaginationParameters Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!TryParse(s, provider, out var result))
        {
            throw new FormatException($"Cannot parse '{s}' as {nameof(CursorPaginationParameters)}.");
        }
        return result;
    }

    /// <summary>
    /// Attempts to convert the string representation of cursor pagination parameters to a <see cref="CursorPaginationParameters"/> instance.
    /// </summary>
    /// <param name="s">The string representation of the cursor pagination parameters to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <param name="result">When this method returns, contains the parsed <see cref="CursorPaginationParameters"/> instance if the conversion succeeded, or the default value if it failed.</param>
    /// <returns><see langword="true"/> if <paramref name="s"/> was converted successfully; otherwise, <see langword="false"/>.</returns>
    /// <remarks>This implementation does not accept null or whitespace strings.</remarks>
    public static bool TryParse(
        [NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out CursorPaginationParameters result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s) || s.Length > 16_384)
        {
            return false;
        }

        int? first = null;
        string? after = null;
        int? last = null;
        string? before = null;

        bool anyValuefulParam = false;

        var span = s.AsSpan();
        while (!span.IsEmpty)
        {
            int ampIndex = span.IndexOf('&');
            var pair = ampIndex >= 0 ? span[..ampIndex] : span;
            span = ampIndex >= 0 ? span[(ampIndex + 1)..] : ReadOnlySpan<char>.Empty;

            int eqIndex = pair.IndexOf('=');
            if (eqIndex < 0) continue;

            var key = pair[..eqIndex].Trim();
            if (key.Length == 0) return false;

            var valueSpan = pair[(eqIndex + 1)..].Trim();

            if (!TryProcessCursorPair(key, valueSpan, ref first, ref after, ref last, ref before, ref anyValuefulParam))
            {
                return false;
            }
        }

        if ((first.HasValue && last.HasValue) ||
            (first.HasValue && before is not null) ||
            (last.HasValue && after is not null) ||
            (after is not null && before is not null))
        {
            result = default;
            return false;
        }

        if (!anyValuefulParam)
        {
            result = default;
            return false;
        }

        result = new CursorPaginationParameters
        {
            First = first,
            After = after,
            Last = last,
            Before = before
        };
        return true;
    }

    private static bool TryProcessCursorPair(
        ReadOnlySpan<char> key,
        ReadOnlySpan<char> valueSpan,
        ref int? first,
        ref string? after,
        ref int? last,
        ref string? before,
        ref bool anyValuefulParam)
    {
        if (key.Equals("first", StringComparison.OrdinalIgnoreCase))
        {
            if (valueSpan.IsEmpty) return true;
            if (!int.TryParse(valueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var f) || f < 1 || f > 100_000) return false;
            first = f;
            anyValuefulParam = true;
        }
        else if (key.Equals("after", StringComparison.OrdinalIgnoreCase))
        {
            if (valueSpan.IsEmpty) return true;
            if (valueSpan.Length > 8_192) return false;
            after = Uri.UnescapeDataString(valueSpan.ToString());
            anyValuefulParam = true;
        }
        else if (key.Equals("last", StringComparison.OrdinalIgnoreCase))
        {
            if (valueSpan.IsEmpty) return true;
            if (!int.TryParse(valueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var l) || l < 1 || l > 100_000) return false;
            last = l;
            anyValuefulParam = true;
        }
        else if (key.Equals("before", StringComparison.OrdinalIgnoreCase))
        {
            if (valueSpan.IsEmpty) return true;
            if (valueSpan.Length > 8_192) return false;
            before = Uri.UnescapeDataString(valueSpan.ToString());
            anyValuefulParam = true;
        }
        return true;
    }
}



