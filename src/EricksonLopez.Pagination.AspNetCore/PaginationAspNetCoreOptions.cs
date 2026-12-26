// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Pagination.AspNetCore;

/// <summary>
/// Represents configuration options for integrating pagination with the ASP.NET Core pipeline.
/// </summary>
public class PaginationAspNetCoreOptions
{
    /// <summary>
    /// Gets or sets the zero-based index at which the model binder provider is inserted into the MVC provider list.
    /// </summary>
    /// <value>
    /// A zero-based insertion index, or <see langword="null"/> to insert at index <c>0</c>. Negative values or values
    /// greater than or equal to the provider count append at the end of the list. The default value is <c>0</c>.
    /// </value>
    public int? ModelBinderProviderInsertIndex { get; set; } = 0;

    /// <summary>
    /// Gets or sets a value indicating whether page sizes exceeding <see cref="PaginationCoreOptions.MaxPageSize"/>
    /// are clamped to the maximum instead of rejected with HTTP 400 Bad Request.
    /// </summary>
    /// <value><see langword="true"/> to clamp oversized page sizes; otherwise, <see langword="false"/>. The default value is <see langword="false"/>.</value>
    public bool ClampPageSizeToMax { get; set; }
}
