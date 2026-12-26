// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level01_QuickStart : ILevel
{
    public int LevelNumber => 1;
    public string Title => "Quick Start (DI Registration, Offset & Keyset Responses)";

    public async Task RunAsync()
    {
        var secretKey = ShowcaseCryptoHelper.CreateEphemeralKeyBytes();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPagination(options =>
        {
            options.DefaultPageSize = 10;
            options.MaxPageSize = 100;
            options.Cursor.Encoder = new HmacCursorEncoder(secretKey, timeToLive: TimeSpan.FromMinutes(15));
        });

        await using var provider = services.BuildServiceProvider();
        var encoder = provider.GetRequiredService<ICursorEncoder>();
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level01_QuickStart));

        var pagination = new PaginationParameters(page: 1, pageSize: 10);
        var paged = await db.Products
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .ToPagedListAsync(pagination);

        var pagedResponse = paged.ToPagedResponse("/api/products");

        var cursorParams = new CursorPaginationParameters { First = 10 };
        var cursorPage = await db.Products
            .AsNoTracking()
            .Keyset(cursorParams, cursorEncoder: encoder)
            .Descending(p => p.CreatedAt)
            .Ascending(p => p.Id)
            .ToCursorPagedListAsync();

        var cursorResponse = cursorPage.ToCursorPagedResponse(p => $"{p.CreatedAt:O}|{p.Id}", encoder);

        if (pagedResponse.Items.Count != 10 || pagedResponse.NextPageUrl is null)
        {
            throw new InvalidOperationException("QuickStart PagedResponse validation failed.");
        }

        if (cursorResponse.Edges.Count != 10 || !cursorResponse.PageInfo.HasNextPage || string.IsNullOrEmpty(cursorResponse.PageInfo.EndCursor))
        {
            throw new InvalidOperationException("QuickStart CursorPagedResponse validation failed.");
        }

        Console.WriteLine($"  PagedResponse       : items={pagedResponse.Items.Count}, total={pagedResponse.TotalCount}, next={pagedResponse.NextPageUrl}");
        Console.WriteLine($"  CursorPagedResponse : edges={cursorResponse.Edges.Count}, hasNext={cursorResponse.PageInfo.HasNextPage}");
    }
}
