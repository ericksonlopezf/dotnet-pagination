// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using MongoDB.Bson;

namespace EricksonLopez.Pagination.Showcase.Support;

public sealed record ShowcaseProductDto(
    int Id,
    string TenantId,
    string Name,
    string Category,
    decimal Price,
    bool IsActive,
    DateTimeOffset CreatedAt);

public sealed class ShowcaseDapperProductRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
    public long TotalRows { get; set; }
}

/// <summary>
/// Strongly-typed cursor key implementing <see cref="IParsable{TSelf}"/> so
/// <c>CursorDecoderGenerator</c> emits a compile-time AOT decoder registration.
/// </summary>
public readonly record struct ProductCursorKey(int Value) : IParsable<ProductCursorKey>, IComparable<ProductCursorKey>
{
    public int CompareTo(ProductCursorKey other) => Value.CompareTo(other.Value);
    public static bool operator <(ProductCursorKey left, ProductCursorKey right) => left.Value < right.Value;
    public static bool operator <=(ProductCursorKey left, ProductCursorKey right) => left.Value <= right.Value;
    public static bool operator >(ProductCursorKey left, ProductCursorKey right) => left.Value > right.Value;
    public static bool operator >=(ProductCursorKey left, ProductCursorKey right) => left.Value >= right.Value;

    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static ProductCursorKey Parse(string s, IFormatProvider? provider)
        => new(int.Parse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture));

    public static bool TryParse(
        [NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out ProductCursorKey result)
    {
        if (int.TryParse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture, out int parsed))
        {
            result = new ProductCursorKey(parsed);
            return true;
        }

        result = default;
        return false;
    }
}

public sealed class ShowcaseMongoDocument
{
    public ObjectId Id { get; set; }
    public int Sequence { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

public sealed class ShowcaseCosmosItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

[global::LinqToDB.Mapping.Table("LinqProducts")]
public sealed class ShowcaseLinqProduct
{
    [global::LinqToDB.Mapping.PrimaryKey]
    public int Id { get; set; }

    [global::LinqToDB.Mapping.Column]
    public string Name { get; set; } = string.Empty;

    [global::LinqToDB.Mapping.Column]
    public decimal Price { get; set; }

    [global::LinqToDB.Mapping.Column]
    public string TenantId { get; set; } = string.Empty;
}

public sealed class ShowcaseElasticDoc
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public decimal Price { get; set; }
}
