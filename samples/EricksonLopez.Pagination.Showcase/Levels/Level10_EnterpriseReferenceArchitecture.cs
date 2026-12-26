// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level10_EnterpriseReferenceArchitecture : ILevel
{
    public int LevelNumber => 10;
    public string Title => "Enterprise Reference Architecture (Clean Architecture + RFC 7232 ETags)";

    public async Task RunAsync()
    {
        byte[] key = ShowcaseCryptoHelper.CreateEphemeralKeyBytes();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPagination(o =>
        {
            o.DefaultPageSize = 10;
            o.MaxPageSize = 100;
            o.Cursor.Encoder = new HmacCursorEncoder(key, timeToLive: TimeSpan.FromMinutes(20));
        });
        services.AddScoped(_ => ShowcaseDbContext.CreateSeeded(nameof(Level10_EnterpriseReferenceArchitecture)));
        services.AddScoped<GetCatalogPageHandler>();

        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<GetCatalogPageHandler>();
        var encoder = scope.ServiceProvider.GetRequiredService<ICursorEncoder>();

        // 1. Offset flow + RFC 7232 ETag 200 -> 304 Not Modified
        IPagedList<ShowcaseProductDto> offsetPage = await handler.HandleOffsetAsync(
            new PaginationParameters(1, 5),
            FilterParameters.From("IsActive=true"),
            SortParameters.From("Price desc, Id asc"),
            CancellationToken.None);

        var httpCtx1 = new DefaultHttpContext();
        httpCtx1.Request.Scheme = "https";
        httpCtx1.Request.Host = new HostString("api.ericksonlopez.dev");
        httpCtx1.Request.Path = "/api/v1/catalog";
        httpCtx1.Response.Body = new MemoryStream();

        var pagedResponse = offsetPage.ToPagedResponse(httpCtx1.Request);
        bool notModifiedFirst = pagedResponse.ApplyETagHeaders(httpCtx1, maxAge: TimeSpan.FromMinutes(5));
        string etag = httpCtx1.Response.Headers.ETag.ToString();

        var httpCtx2 = new DefaultHttpContext();
        httpCtx2.Request.Headers.IfNoneMatch = etag;
        bool notModifiedSecond = pagedResponse.ApplyETagHeaders(httpCtx2, maxAge: TimeSpan.FromMinutes(5));

        IResult pagedResult = offsetPage.ToPagedResult(httpCtx1.Request, TimeSpan.FromMinutes(5));

        // 2. Cursor flow + ApplyETagHeaders<T> for CursorPagedResponse + ToCursorPagedResult
        ICursorPagedList<ShowcaseProductDto> cursorPage = await handler.HandleCursorAsync(
            new CursorPaginationParameters { First = 5 },
            CancellationToken.None);

        var cursorResponse = cursorPage.ToCursorPagedResponse(p => p.Id, encoder);
        var cursorHttpCtx = new DefaultHttpContext();
        bool cursorNotModified = cursorResponse.ApplyETagHeaders(cursorHttpCtx, TimeSpan.FromMinutes(2));
        IResult cursorResult = cursorPage.ToCursorPagedResult(p => p.Id, encoder, TimeSpan.FromMinutes(2));

        // 3. Serialize response cleanly with Native AOT context
        string json = JsonSerializer.Serialize(cursorResponse, ShowcaseJsonSerializerContext.Default.CursorPagedResponseShowcaseProductDto);

        if (notModifiedFirst || !notModifiedSecond || string.IsNullOrEmpty(etag) ||
            cursorNotModified || pagedResult is null || cursorResult is null || string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationException("Enterprise ETag or AOT reference flow assertion failed.");
        }

        Console.WriteLine($"  RFC 7232 ETag : generated={etag}, hit1NotModified={notModifiedFirst}, hit2NotModified={notModifiedSecond}");
        Console.WriteLine($"  Enterprise    : cursorEdges={cursorResponse.Edges.Count}, aotJsonBytes={json.Length}");
    }

    private sealed class GetCatalogPageHandler
    {
        private readonly ShowcaseDbContext _db;
        private readonly ICursorEncoder _encoder;

        public GetCatalogPageHandler(ShowcaseDbContext db, ICursorEncoder encoder)
        {
            _db = db;
            _encoder = encoder;
        }

        public Task<IPagedList<ShowcaseProductDto>> HandleOffsetAsync(
            PaginationParameters pagination,
            FilterParameters filter,
            SortParameters sort,
            CancellationToken ct)
        {
            return _db.Products
                .AsNoTracking()
                .ToPagedListAsync(
                    filter,
                    sort,
                    p => new ShowcaseProductDto(p.Id, p.TenantId, p.Name, p.Category, p.Price, p.IsActive, p.CreatedAt),
                    pagination,
                    cancellationToken: ct);
        }

        public Task<ICursorPagedList<ShowcaseProductDto>> HandleCursorAsync(
            CursorPaginationParameters cursor,
            CancellationToken ct)
        {
            return _db.Products
                .AsNoTracking()
                .Keyset(cursor, cursorEncoder: _encoder)
                .Ascending(p => p.Id)
                .ToCursorPagedListAsync(
                    p => new ShowcaseProductDto(p.Id, p.TenantId, p.Name, p.Category, p.Price, p.IsActive, p.CreatedAt),
                    cancellationToken: ct);
        }
    }
}
