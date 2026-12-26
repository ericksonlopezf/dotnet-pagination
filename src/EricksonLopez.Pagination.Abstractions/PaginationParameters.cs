// Copyright © Erickson Lopez. MIT License.
using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Represents parameters for requesting a paginated result set using offset pagination.
/// </summary>
/// <remarks>
/// Page numbers are 1-indexed.
/// <para>
/// Validation contract: The <c>init</c> accessors of <see cref="Page"/> and
/// <see cref="PageSize"/> throw <see cref="ArgumentOutOfRangeException"/> for values
/// below 1 (or above 100,000 for <see cref="PageSize"/>). The parameterless default constructor produces a
/// zero-initialized struct whose getters return the defaults (<c>Page = 1</c>, <c>PageSize = 10</c>) to
/// allow zero-initialization during model binding before validation runs. Consumer code should prefer
/// <see cref="Create"/> or object-initializer syntax.
/// </para>
/// <para>
/// Minimal API binding: Implements <see cref="IParsable{TSelf}"/> to support
/// query-string binding via <c>page={n}&amp;pageSize={m}</c>. Invalid values produce <see cref="FormatException"/>.
/// </para>
/// </remarks>
public readonly record struct PaginationParameters : IParsable<PaginationParameters>
{
    private readonly int _pageSize;
    private readonly int _page;

    /// <summary>
    /// Gets the current page number (1-indexed).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is less than 1.</exception>
    public int Page
    {
        get => _page <= 0 ? 1 : _page;
        [System.Diagnostics.StackTraceHidden]
        init
        {
            if (value < 1) throw new ArgumentOutOfRangeException(nameof(value), value, "Page must be greater than or equal to 1.");
            _page = value;
        }
    }

    /// <summary>
    /// Gets the number of items per page.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is less than 1 or greater than 100,000.</exception>
    public int PageSize
    {
        get => _pageSize <= 0 ? 10 : _pageSize;
        [System.Diagnostics.StackTraceHidden]
        init
        {
            if (value < 1) throw new ArgumentOutOfRangeException(nameof(value), value, "PageSize must be greater than or equal to 1.");
            if (value > 100_000) throw new ArgumentOutOfRangeException(nameof(value), value, "PageSize cannot exceed the absolute maximum of 100,000 to prevent memory exhaustion.");
            _pageSize = value;
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PaginationParameters"/> struct with validated defaults.
    /// </summary>
    /// <param name="page">The page number (1-indexed). Defaults to 1.</param>
    /// <param name="pageSize">The number of items per page. Defaults to 10.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> or <paramref name="pageSize"/> is less than 1, or <paramref name="pageSize"/> is greater than 100,000.</exception>
    public PaginationParameters(int page = 1, int pageSize = 10)
    {
        Page = page;
        PageSize = pageSize;
    }

    /// <summary>
    /// Represents the default pagination parameters configured for page 1 with 10 items per page.
    /// </summary>
    public static readonly PaginationParameters Default = new() { Page = 1, PageSize = 10 };

    /// <summary>
    /// Creates a new <see cref="PaginationParameters"/> instance with the specified page number and page size.
    /// </summary>
    /// <param name="page">The page number (1-indexed). Must be at least 1.</param>
    /// <param name="pageSize">The number of items per page. Must be between 1 and 100,000.</param>
    /// <returns>A new <see cref="PaginationParameters"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="page"/> or <paramref name="pageSize"/> is less than 1, or <paramref name="pageSize"/> is greater than 100,000.</exception>
    public static PaginationParameters Create(int page, int pageSize) => new()
    {
        Page = page,
        PageSize = pageSize
    };

    /// <summary>
    /// Calculates the zero-based row offset (<c>(long)(Page - 1) * PageSize</c>) without 32-bit integer overflow.
    /// </summary>
    /// <returns>The 64-bit zero-based offset.</returns>
    public long GetOffset() => (long)(Page - 1) * PageSize;

    /// <summary>
    /// Calculates the zero-based row offset as a 32-bit integer, throwing <see cref="ArgumentOutOfRangeException"/>
    /// if <c>(long)(Page - 1) * PageSize</c> exceeds <see cref="int.MaxValue"/>.
    /// </summary>
    /// <returns>The 32-bit zero-based offset suitable for <c>Skip(int)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The computed offset exceeds <see cref="int.MaxValue"/>.</exception>
    public int GetCheckedSkip()
    {
        long offset = GetOffset();
        if (offset > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Page),
                Page,
                $"The requested offset ((Page - 1) * PageSize = {offset}) exceeds Int32.MaxValue ({int.MaxValue}). Use keyset pagination for deep offsets.");
        }

        return (int)offset;
    }

    /// <inheritdoc />
    public bool Equals(PaginationParameters other) => Page == other.Page && PageSize == other.PageSize;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Page, PageSize);

    /// <summary>
    /// Converts the string representation of pagination parameters to a <see cref="PaginationParameters"/> instance.
    /// </summary>
    /// <param name="s">The string representation of the pagination parameters to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <returns>The parsed <see cref="PaginationParameters"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="s"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="s"/> is not in a valid format.</exception>
    public static PaginationParameters Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (!TryParse(s, provider, out var result))
        {
            throw new FormatException(
                $"Cannot parse '{s}' as {nameof(PaginationParameters)}. " +
                "Expected format: 'page=<n>&pageSize=<m>' where n and m are positive integers.");
        }
        return result;
    }

    /// <summary>
    /// Attempts to convert the string representation of pagination parameters to a <see cref="PaginationParameters"/> instance.
    /// </summary>
    /// <param name="s">The string representation of the pagination parameters to parse.</param>
    /// <param name="provider">An object that provides culture-specific formatting information. Ignored.</param>
    /// <param name="result">When this method returns, contains the parsed <see cref="PaginationParameters"/> instance if the conversion succeeded, or the default value if it failed.</param>
    /// <returns><see langword="true"/> if <paramref name="s"/> was converted successfully; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(
        [NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out PaginationParameters result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s) || s.Length > 4096)
        {
            return false;
        }

        int page = 1;
        int pageSize = 10;
        bool anyValuefulParam = false;

        // Parse key=value pairs separated by '&'
        var span = s.AsSpan();
        while (!span.IsEmpty)
        {
            int ampIndex = span.IndexOf('&');
            var pair = ampIndex >= 0 ? span[..ampIndex] : span;
            span = ampIndex >= 0 ? span[(ampIndex + 1)..] : ReadOnlySpan<char>.Empty;

            if (!TryParsePair(pair, ref page, ref pageSize, ref anyValuefulParam))
            {
                result = default;
                return false;
            }
        }

        if (!anyValuefulParam)
        {
            result = default;
            return false;
        }

        result = Create(page, pageSize);
        return true;
    }

    private static bool TryParsePair(ReadOnlySpan<char> pair, ref int page, ref int pageSize, ref bool anyValuefulParam)
    {
        int eqIndex = pair.IndexOf('=');
        if (eqIndex < 0) return true;

        var key = pair[..eqIndex].Trim();
        if (key.Length == 0) return false;

        var value = pair[(eqIndex + 1)..].Trim();

        if (key.Equals("page", StringComparison.OrdinalIgnoreCase))
        {
            if (value.IsEmpty) return true;
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPage) || parsedPage < 1)
            {
                return false;
            }
            page = parsedPage;
            anyValuefulParam = true;
        }
        else if (key.Equals("pageSize", StringComparison.OrdinalIgnoreCase))
        {
            if (value.IsEmpty) return true;
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSize) || parsedSize < 1 || parsedSize > 100_000)
            {
                return false;
            }
            pageSize = parsedSize;
            anyValuefulParam = true;
        }

        return true;
    }
}



