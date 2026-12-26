// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.Blazor;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level02_ConfigurationAndAot : ILevel
{
    public int LevelNumber => 2;
    public string Title => "Complete Configuration, Parameter Parsing & Native AOT Serialization";

    public async Task RunAsync()
    {
        using var encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes(), timeToLive: TimeSpan.FromMinutes(30));

        var coreOptions = new PaginationCoreOptions
        {
            DefaultPageSize = 20,
            MaxPageSize = 200,
            DeepOffsetWarningThreshold = 500,
            MaxFilterStringLength = 1024,
            MaxPropertyDepth = 3,
            MaxFilterValueLength = 256,
            MaxSortStringLength = 512,
            MaxFilterComplexity = 25,
            AcceptLegacyCursors = false,
            AllowDevelopmentDefaultInProduction = false,
            CursorDecoderRegistry = new InMemoryCursorDecoderRegistry(),
            Cursor = new PaginationCursorOptions
            {
                Encoder = encoder,
                TenantContextProvider = static () => "tenant-alpha"
            }
        };

        var validationErrors = coreOptions.Validate(new ValidationContext(coreOptions)).ToList();
        if (validationErrors.Count > 0)
        {
            throw new InvalidOperationException("Valid PaginationCoreOptions failed DataAnnotations validation.");
        }

        var optionsValidator = new PaginationCoreOptionsValidator();
        ValidateOptionsResult validateResult = optionsValidator.Validate(Options.DefaultName, coreOptions);
        if (!validateResult.Succeeded)
        {
            throw new InvalidOperationException("PaginationCoreOptionsValidator rejected valid options.");
        }

        var aspNetOptions = new PaginationAspNetCoreOptions
        {
            ModelBinderProviderInsertIndex = 0,
            ClampPageSizeToMax = false
        };
        var etagOptions = new PaginationETagOptions
        {
            CustomETagFactory = static obj => $"custom-{obj.GetType().Name}",
            CustomCursorETagFactory = static obj => $"cursor-{obj.GetType().Name}"
        };

        // Parameter parsing & offset helpers
        PaginationParameters parsedOffset = PaginationParameters.Parse("page=2&pageSize=15", CultureInfo.InvariantCulture);
        bool tryOffset = PaginationParameters.TryParse("page=3&pageSize=25", CultureInfo.InvariantCulture, out var tryOffsetVal);
        long offsetLong = parsedOffset.GetOffset();
        int checkedSkip = parsedOffset.GetCheckedSkip();

        CursorPaginationParameters createdCursor = CursorPaginationParameters.Create(first: 12, after: "tok");
        CursorPaginationParameters parsedCursor = CursorPaginationParameters.Parse("first=10&after=abc", CultureInfo.InvariantCulture);
        bool tryCursor = CursorPaginationParameters.TryParse("last=5&before=xyz", CultureInfo.InvariantCulture, out var tryCursorVal);
        int cursorPageSize = createdCursor.GetPageSize(coreOptions.DefaultPageSize);

        FilterParameters parsedFilter = FilterParameters.Parse("Category=Cloud,Price>=100", CultureInfo.InvariantCulture);
        bool tryFilter = FilterParameters.TryParse("Name~=Item", CultureInfo.InvariantCulture, out var tryFilterVal);
        SortParameters parsedSort = SortParameters.Parse("Price desc, Id asc", CultureInfo.InvariantCulture);
        bool trySort = SortParameters.TryParse("Name asc", CultureInfo.InvariantCulture, out var trySortVal);

        IReadOnlySet<string> allowedSortCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Price", "Id", "CreatedAt" };
        SortParameters.ValidateColumnName("Price", allowedSortCols);
        SortParameters.ValidateColumnName("Name", (IEnumerable<string>)allowedSortCols);

        if (!tryOffset || !tryCursor || !tryFilter || !trySort || offsetLong != 15 || checkedSkip != 15 || cursorPageSize != 12)
        {
            throw new InvalidOperationException("Parameter parsing or offset arithmetic failed.");
        }

        // Blazor UI presets
        var uiOptions = PaginationUIOptions.Tailwind;
        uiOptions.ContainerClass = "nav-container";
        _ = PaginationUIOptions.Bootstrap;
        _ = PaginationUIOptions.Bootstrap5;

        // Query + Native AOT JSON serialization
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level02_ConfigurationAndAot));
        var projected = await db.Products
            .AsNoTracking()
            .ToPagedListAsync(
                FilterParameters.From("Price>=50"),
                SortParameters.From("Price desc, Id asc"),
                p => new ShowcaseProductDto(p.Id, p.TenantId, p.Name, p.Category, p.Price, p.IsActive, p.CreatedAt),
                PaginationParameters.Create(1, 5),
                allowedProperties: allowedSortCols,
                options: coreOptions);

        var response = projected.ToPagedResponse("/api/catalog");
        string aotJson = JsonSerializer.Serialize(response, ShowcaseJsonSerializerContext.Default.PagedResponseShowcaseProductDto);
        string metaJson = JsonSerializer.Serialize(new RelayPageInfo { HasNextPage = true, HasPreviousPage = false }, PaginationJsonSerializerContext.Default.RelayPageInfo);

        if (string.IsNullOrWhiteSpace(aotJson) || string.IsNullOrWhiteSpace(metaJson))
        {
            throw new InvalidOperationException("Native AOT JSON serialization produced empty output.");
        }

        Console.WriteLine($"  Validated Options : Default={coreOptions.DefaultPageSize}, Max={coreOptions.MaxPageSize}, InsertIdx={aspNetOptions.ModelBinderProviderInsertIndex}");
        Console.WriteLine($"  Parsed Params     : offset={offsetLong}, skip={checkedSkip}, filter={tryFilterVal}, sort={trySortVal}, cursor={tryCursorVal}");
        Console.WriteLine($"  AOT JSON bytes    : response={aotJson.Length}, metadata={metaJson.Length}, ETagFactory={etagOptions.CustomETagFactory is not null}");
    }
}
