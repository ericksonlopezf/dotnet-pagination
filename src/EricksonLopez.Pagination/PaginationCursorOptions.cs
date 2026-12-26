// Copyright © Erickson Lopez. MIT License.
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

/// <summary>
/// Represents configuration options for keyset and cursor-based pagination.
/// </summary>
public class PaginationCursorOptions
{
    /// <summary>
    /// Gets or sets the encoder used to serialize and deserialize pagination cursors.
    /// </summary>
    /// <value>
    /// An <see cref="ICursorEncoder"/> instance, or <see langword="null"/>. The default value is <see langword="null"/>,
    /// in which case <c>AddPagination()</c> substitutes <see cref="HmacCursorEncoder.DevelopmentDefault"/> and logs
    /// a startup warning.
    /// </value>
    public ICursorEncoder? Encoder { get; set; }

    /// <summary>
    /// Gets or sets an optional delegate used to resolve the current tenant identifier.
    /// When configured, HMAC cursors are cryptographically bound to the current tenant,
    /// preventing cross-tenant cursor replay attacks.
    /// </summary>
    /// <value>A delegate returning the current tenant identifier, or <see langword="null"/>. The default value is <see langword="null"/>.</value>
    public System.Func<string?>? TenantContextProvider { get; set; }
}

