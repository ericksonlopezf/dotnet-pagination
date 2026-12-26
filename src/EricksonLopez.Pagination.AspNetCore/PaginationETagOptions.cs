// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Represents configuration options for ETag generation in pagination result extensions.
/// </summary>
public sealed class PaginationETagOptions
{
    /// <summary>
    /// Gets or sets a custom ETag factory for offset-paginated responses.
    /// </summary>
    /// <value>A delegate generating an ETag string from a response object, or <see langword="null"/> to use SHA-256 content hashing. The default value is <see langword="null"/>.</value>
    public Func<object, string>? CustomETagFactory { get; init; }

    /// <summary>
    /// Gets or sets a custom ETag factory for cursor-paginated responses.
    /// </summary>
    /// <value>A delegate generating an ETag string from a cursor response object, or <see langword="null"/> to use SHA-256 content hashing. The default value is <see langword="null"/>.</value>
    public Func<object, string>? CustomCursorETagFactory { get; init; }

    /// <summary>
    /// Represents default ETag generation options using SHA-256 content hashing.
    /// </summary>
    public static readonly PaginationETagOptions Default = new();
}
