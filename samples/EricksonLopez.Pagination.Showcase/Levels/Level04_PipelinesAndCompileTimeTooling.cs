// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Generated;
using EricksonLopez.Pagination.Showcase.Support;
using EricksonLopez.Pagination.Showcase.Support.Generated;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level04_PipelinesAndCompileTimeTooling : ILevel
{
    public int LevelNumber => 4;
    public string Title => "Advanced Pipelines, Endpoint Filters & Compile-Time Source Generators";

    public async Task RunAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPagination(
            configure: options =>
            {
                options.MaxPageSize = 50;
                options.Cursor.Encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes());
            },
            configureAspNetCore: asp => asp.ClampPageSizeToMax = false);
        services.AddPaginationCursorEncoder();
        services.AddAotCursorDecoders();

        await using var sp = services.BuildServiceProvider();

        // 1. Verify Source-Generated FilterProvider (IFilterProvider<ShowcaseProduct>)
        IFilterProvider<ShowcaseProduct> filterProvider = ShowcaseProductFilterProvider.Instance;
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level04_PipelinesAndCompileTimeTooling));

        var filtered = await db.Products
            .AsNoTracking()
            .ApplyFilter(filterProvider, FilterParameters.From("Category=Cloud,unit_price>=100,IsActive=true"))
            .OrderBy(p => p.Id)
            .ToPagedListAsync(new PaginationParameters(1, 10));

        if (filtered.Count == 0)
        {
            throw new InvalidOperationException("Source-generated FilterProvider returned zero matches.");
        }

        // 2. Verify Source-Generated CursorDecoderRegistryFactory with IParsable & Enum keys
        var encoder = sp.GetRequiredService<ICursorEncoder>();
        ICursorDecoderRegistry sharedRegistry = CursorDecoderRegistryFactory.SharedRegistry;
        ICursorDecoderRegistry createdRegistry = CursorDecoderRegistryFactory.CreateRegistry();

        var typedCursor = new CursorPaginationParameters { After = encoder.Encode("42") };
        ProductCursorKey? decodedKey = typedCursor.DecodeAfter<ProductCursorKey>(encoder, sharedRegistry);
        var enumCursor = new CursorPaginationParameters { After = encoder.Encode(nameof(ShowcaseProductStatus.Active)) };
        ShowcaseProductStatus? decodedStatus = enumCursor.DecodeAfter<ShowcaseProductStatus>(encoder, createdRegistry);

        if (decodedKey?.Value != 42 || decodedStatus != ShowcaseProductStatus.Active)
        {
            throw new InvalidOperationException("Source-generated CursorDecoderRegistryFactory failed.");
        }

        // 3. Verify PaginationEndpointFilter & AddPaginationValidation
        var endpointFilter = new PaginationEndpointFilter();
        var validCtx = new DefaultEndpointFilterInvocationContext(
            new DefaultHttpContext { RequestServices = sp },
            new PaginationParameters(1, 25));
        object? validRes = await endpointFilter.InvokeAsync(validCtx, _ => ValueTask.FromResult<object?>("OK"));

        var invalidCtx = new DefaultEndpointFilterInvocationContext(
            new DefaultHttpContext { RequestServices = sp },
            new PaginationParameters(1, 999));
        object? invalidRes = await endpointFilter.InvokeAsync(invalidCtx, _ => ValueTask.FromResult<object?>("SHOULD_NOT_RUN"));

        if (!Equals(validRes, "OK") || invalidRes is not IStatusCodeHttpResult { StatusCode: 400 })
        {
            throw new InvalidOperationException("PaginationEndpointFilter enforcement failed.");
        }

        // 4. Verify RouteGroupBuilder & RouteHandlerBuilder extensions
        var appBuilder = WebApplication.CreateBuilder();
        appBuilder.Services.AddPagination(o => o.Cursor.Encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes()));
        await using var webApp = appBuilder.Build();
        RouteGroupBuilder group = webApp.MapGroup("/api/v1").AddPaginationValidation();
        group.MapGet("/products", ([AsParameters] PaginationParameters p) => Results.Ok(p)).AddPaginationValidation();

        Console.WriteLine($"  SourceGen Filter  : matched={filtered.TotalCount} Cloud items >= 100");
        Console.WriteLine($"  SourceGen Decoder : key={decodedKey?.Value}, enum={decodedStatus}");
        Console.WriteLine("  EndpointFilter    : valid=200/OK, oversized=400/BadRequest");
    }
}
