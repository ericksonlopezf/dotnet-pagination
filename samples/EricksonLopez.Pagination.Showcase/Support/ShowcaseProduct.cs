// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Showcase.Support;

/// <summary>
/// Catalog product entity decorated with <see cref="GenerateFilterProviderAttribute"/>
/// to trigger compile-time Native AOT filter provider generation.
/// </summary>
[GenerateFilterProvider]
public sealed class ShowcaseProduct
{
    [Filterable]
    public int Id { get; set; }

    [Filterable]
    public string TenantId { get; set; } = string.Empty;

    [Filterable]
    public string Name { get; set; } = string.Empty;

    [Filterable]
    public string Category { get; set; } = string.Empty;

    [Filterable("unit_price")]
    public decimal Price { get; set; }

    [Filterable]
    public bool IsActive { get; set; }

    [Filterable]
    public DateTimeOffset CreatedAt { get; set; }

    [Filterable]
    public ShowcaseProductStatus Status { get; set; } = ShowcaseProductStatus.Active;
}

/// <summary>
/// Lifecycle status used to verify enum cursor decoding in source generators.
/// </summary>
public enum ShowcaseProductStatus
{
    Draft = 0,
    Active = 1,
    Archived = 2
}
