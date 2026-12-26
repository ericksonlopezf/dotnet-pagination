// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

/// <summary>
/// Represents core options for configuring pagination limits and behavior.
/// </summary>
public class PaginationCoreOptions : IValidatableObject, IPaginationOptions
{
    /// <summary>
    /// Gets or sets the maximum allowed page size.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>100,000</c> items per page. The default value is <c>1000</c>.</value>
    [Range(1, 100_000, ErrorMessage = "MaxPageSize must be between 1 and 100,000.")]
    public int MaxPageSize { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the default page size applied when none is specified.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>10,000</c> items per page, which must not exceed <see cref="MaxPageSize"/>. The default value is <c>10</c>.</value>
    [Range(1, 10_000, ErrorMessage = "DefaultPageSize must be between 1 and 10,000.")]
    public int DefaultPageSize { get; set; } = 10;

    /// <summary>
    /// Gets or sets the options specific to keyset and cursor-based pagination.
    /// </summary>
    /// <value>A <see cref="PaginationCursorOptions"/> instance. Defaults to a new instance with default settings.</value>
    public PaginationCursorOptions Cursor { get; set; } = new();

    /// <summary>
    /// Gets or sets the registry for AOT-compatible cursor decoders.
    /// </summary>
    /// <value>An <see cref="ICursorDecoderRegistry"/> instance, or <see langword="null"/> if not configured. The default value is <see langword="null"/>.</value>
    public ICursorDecoderRegistry? CursorDecoderRegistry { get; set; }

    /// <summary>
    /// Gets or sets the row offset threshold above which a warning log is generated.
    /// </summary>
    /// <value>The zero-based row offset threshold in rows. The default value is <c>1000</c>.</value>
    public int DeepOffsetWarningThreshold { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the maximum allowed length of a filter DSL string.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>4096</c> characters. The default value is <c>1000</c>.</value>
    [Range(1, 4096, ErrorMessage = "MaxFilterStringLength must be between 1 and 4096 (the absolute binding-layer cap).")]
    public int MaxFilterStringLength { get; set; } = 1000;

    /// <summary>
    /// Gets or sets the maximum allowed depth of nested property navigation in filter expressions.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>20</c> navigation levels. The default value is <c>3</c>.</value>
    [Range(1, 20, ErrorMessage = "MaxPropertyDepth must be between 1 and 20.")]
    public int MaxPropertyDepth { get; set; } = 3;

    /// <summary>
    /// Gets or sets the maximum allowed length of an individual filter value.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>2000</c> characters. The default value is <c>200</c>.</value>
    [Range(1, 2_000, ErrorMessage = "MaxFilterValueLength must be between 1 and 2,000.")]
    public int MaxFilterValueLength { get; set; } = 200;

    /// <summary>
    /// Gets or sets the maximum allowed length of a sort DSL string.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>5000</c> characters. The default value is <c>500</c>.</value>
    [Range(1, 5_000, ErrorMessage = "MaxSortStringLength must be between 1 and 5,000.")]
    public int MaxSortStringLength { get; set; } = 500;

    /// <summary>
    /// Gets or sets the maximum allowed clause complexity for filter expressions.
    /// </summary>
    /// <value>An integer between <c>1</c> and <c>100</c> filter clauses. The default value is <c>20</c>.</value>
    [Range(1, 100, ErrorMessage = "MaxFilterComplexity must be between 1 and 100.")]
    public int MaxFilterComplexity { get; set; } = 20;

    /// <summary>
    /// Gets or sets a value indicating whether legacy cursor formats are accepted.
    /// </summary>
    /// <value><see langword="true"/> to accept legacy cursors; otherwise, <see langword="false"/>. The default value is <see langword="false"/>.</value>
    public bool AcceptLegacyCursors { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="HmacCursorEncoder.DevelopmentDefault"/> is permitted
    /// when running in a production host environment.
    /// </summary>
    /// <value><see langword="true"/> to allow the development default encoder in production; otherwise, <see langword="false"/> (fail-closed). The default value is <see langword="false"/>.</value>
    public bool AllowDevelopmentDefaultInProduction { get; set; }

    /// <summary>
    /// Validates cross-property invariants on this options instance, ensuring <see cref="DefaultPageSize"/> does not exceed <see cref="MaxPageSize"/>.
    /// </summary>
    /// <param name="validationContext">The validation context describing the object being validated.</param>
    /// <returns>A sequence of <see cref="ValidationResult"/> entries describing any validation failures, or an empty sequence if valid.</returns>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (DefaultPageSize > MaxPageSize)
        {
            yield return new ValidationResult("DefaultPageSize cannot be greater than MaxPageSize.", new[] { nameof(DefaultPageSize), nameof(MaxPageSize) });
        }
    }
}

